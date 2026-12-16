using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;

namespace LuciaMemberApp.Services.DeviceTools.Web;

/// <summary>
/// The in-app browser Lucia can open pages in, and the bridge to WebMCP tools those pages
/// register with document.modelContext. On Windows the bridge script loads before any page
/// script (WebView2 document-created scripts), so tools registered at load are caught. Where
/// a browser has native WebMCP, the bridge uses it instead of its own registry.
/// </summary>
public sealed class WebBridge
{
    private const int MaxResultChars = 16000;
    private static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromSeconds(60);

    // Installs document.modelContext (and the older navigator.modelContext) when the browser has
    // none, and a reply channel for results. Safe to run more than once.
    public const string BridgeScript = """
        (() => {
          if (window.__luciaBridge) return;
          window.__luciaBridge = true;
          if (!document.modelContext) {
            const tools = new Map();
            const context = {
              async registerTool(tool, options) {
                tools.set(tool.name, tool);
                options?.signal?.addEventListener('abort', () => tools.delete(tool.name));
              },
              unregisterTool(name) { tools.delete(name); },
              provideContext(value) { tools.clear(); for (const t of value?.tools ?? []) tools.set(t.name, t); },
              clearContext() { tools.clear(); },
              async getTools() { return [...tools.values()]; },
              async executeTool(tool, input) {
                const found = tools.get(tool.name ?? tool);
                if (!found) throw new Error('No tool named ' + (tool.name ?? tool));
                return await found.execute(input ?? {}, {});
              },
            };
            Object.defineProperty(document, 'modelContext', { value: context, configurable: true });
            if (!navigator.modelContext) Object.defineProperty(navigator, 'modelContext', { value: context, configurable: true });
          }
          window.__luciaReply = (message) => {
            const text = JSON.stringify(message);
            if (window.chrome?.webview?.postMessage) window.chrome.webview.postMessage(text);
            else if (window.invokeCSharpAction) window.invokeCSharpAction(text);
          };
        })();
        """;

    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pending = new();
    private NativeWebView? _view;
    private TaskCompletionSource<NativeWebView> _attached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<bool>? _navigation;

    /// <summary>Raised when Lucia wants the browser panel shown.</summary>
    public event Action<Uri>? OpenRequested;

    public Uri? Current { get; private set; }

    public void Attach(NativeWebView view)
    {
        _view = view;
        view.NavigationCompleted += (_, e) =>
        {
            Current = view.Source;
            _navigation?.TrySetResult(e.IsSuccess);
        };
        view.WebMessageReceived += (_, e) => Receive(e.Body);
        view.AdapterCreated += async (_, _) =>
        {
#if WINDOWS
            await WebView2Scripts.AddOnDocumentCreatedAsync(view, BridgeScript);
#endif
            _attached.TrySetResult(view);
        };
    }

    public void Detach()
    {
        _view = null;
        _attached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public async Task<string> OpenAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            throw new InvalidOperationException("Only http and https pages can be opened.");
        }

        await Dispatcher.UIThread.InvokeAsync(() => OpenRequested?.Invoke(uri));
        var view = await _attached.Task.WaitAsync(NavigationTimeout);
        _navigation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(() => view.Navigate(uri));
        var loaded = await _navigation.Task.WaitAsync(NavigationTimeout);
        await Dispatcher.UIThread.InvokeAsync(() => view.InvokeScript(BridgeScript));
        // Give pages that register tools right after load a moment to do so.
        await Task.Delay(500);
        return loaded ? $"Opened {Current ?? uri}.\n{await ListToolsAsync()}" : $"The page at {uri} didn't load.";
    }

    public async Task<string> ListToolsAsync()
    {
        var tools = await EvaluateAsync("""
            const tools = await document.modelContext.getTools();
            return tools.map(t => ({ name: t.name, description: t.description, inputSchema: t.inputSchema, annotations: t.annotations }));
            """);
        return tools.ValueKind == JsonValueKind.Array && tools.GetArrayLength() > 0
            ? $"Page tools (WebMCP) on {Current}:\n{Clip(tools.GetRawText())}"
            : $"The page at {Current} doesn't offer any WebMCP tools.";
    }

    public async Task<string> CallToolAsync(string tool, JsonElement arguments)
    {
        var args = arguments.ValueKind == JsonValueKind.Object ? arguments.GetRawText() : "{}";
        var result = await EvaluateAsync($$"""
            const context = document.modelContext;
            const tool = (await context.getTools()).find(t => t.name === {{JsonSerializer.Serialize(tool)}});
            if (!tool) throw new Error('This page has no tool named ' + {{JsonSerializer.Serialize(tool)}});
            const result = await context.executeTool(tool, {{args}});
            return typeof result === 'string' ? result : result;
            """);
        return Clip(Text(result));
    }

    public async Task<string> ReadPageAsync()
    {
        var text = await EvaluateAsync("return document.title + '\\n\\n' + (document.body?.innerText ?? '');");
        return Clip(text.ValueKind == JsonValueKind.String ? text.GetString()! : text.GetRawText());
    }

    private async Task<JsonElement> EvaluateAsync(string body)
    {
        var view = _view ?? throw new InvalidOperationException("No page is open. Open one first.");
        var id = Guid.NewGuid().ToString("N");
        var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = reply;
        var script = $$"""
            {{BridgeScript}}
            (async () => {
              try { const value = await (async () => { {{body}} })(); window.__luciaReply({ id: '{{id}}', ok: true, value }); }
              catch (e) { window.__luciaReply({ id: '{{id}}', ok: false, error: String(e?.message ?? e) }); }
            })();
            """;
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() => view.InvokeScript(script));
            return await reply.Task.WaitAsync(ScriptTimeout);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private void Receive(string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return;
        }
        try
        {
            using var outer = JsonDocument.Parse(body);
            // Some adapters deliver the posted string itself as JSON-encoded text.
            using var message = outer.RootElement.ValueKind == JsonValueKind.String ? JsonDocument.Parse(outer.RootElement.GetString()!) : null;
            var root = message?.RootElement ?? outer.RootElement;
            if (!root.TryGetProperty("id", out var id) || !_pending.TryGetValue(id.GetString() ?? string.Empty, out var reply))
            {
                return;
            }
            if (root.GetProperty("ok").GetBoolean())
            {
                reply.TrySetResult(root.TryGetProperty("value", out var value) ? value.Clone() : default);
            }
            else
            {
                reply.TrySetException(new InvalidOperationException(root.GetProperty("error").GetString()));
            }
        }
        catch (JsonException)
        {
            // Not one of the bridge's messages.
        }
    }

    // WebMCP results are plain JSON or MCP-style { content: [{ type: "text", text }] }.
    private static string Text(JsonElement result)
    {
        if (result.ValueKind == JsonValueKind.String)
        {
            return result.GetString()!;
        }
        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            return string.Join('\n', content.EnumerateArray().Select(c => c.TryGetProperty("text", out var t) ? t.GetString() : c.GetRawText()));
        }
        return result.ValueKind == JsonValueKind.Undefined ? "Done." : result.GetRawText();
    }

    private static string Clip(string text) => text.Length <= MaxResultChars ? text : text[..MaxResultChars] + "\n[truncated]";
}
