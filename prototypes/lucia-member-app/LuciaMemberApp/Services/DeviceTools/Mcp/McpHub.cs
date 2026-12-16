using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace LuciaMemberApp.Services.DeviceTools.Mcp;

/// <summary>
/// Connects to the MCP servers the member turned on, the first time Lucia needs them, and keeps
/// them running until the app closes. Lucia finds tools with SearchMcpTools and calls one with
/// CallMcpTool, so any number of servers fits in the device's small tool budget.
/// </summary>
public sealed class McpHub : IAsyncDisposable
{
    private const int MaxListedTools = 40;
    private const int MaxSchemaChars = 2000;
    private const int MaxResultChars = 16000;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, McpClient> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IList<McpClientTool>> _tools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _errors = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Enabled { get; } = McpSettings.LoadEnabled();

    public IReadOnlyList<McpServerEntry> Servers { get; private set; } = McpConfigSources.Load();

    public IEnumerable<McpServerEntry> Active => Servers.Where(s => s.Problem is null && Enabled.Contains(s.Key));

    public bool HasActive => Active.Any();

    public string StatusOf(McpServerEntry server) =>
        server.Problem ?? (_errors.TryGetValue(server.Name, out var error) ? $"Couldn't connect: {error}"
            : _tools.TryGetValue(server.Name, out var tools) ? $"Connected · {tools.Count} tools"
            : Enabled.Contains(server.Key) ? "On · connects when Lucia first needs it" : "Off");

    public void Reload() => Servers = McpConfigSources.Load();

    public async Task SetEnabledAsync(McpServerEntry server, bool enabled)
    {
        if (enabled ? Enabled.Add(server.Key) : Enabled.Remove(server.Key))
        {
            McpSettings.SaveEnabled(Enabled);
        }
        if (!enabled)
        {
            await DisconnectAsync(server.Name);
        }
    }

    public async Task<string> SearchAsync(string? query, CancellationToken ct = default)
    {
        var words = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var text = new StringBuilder();
        var listed = 0;
        foreach (var server in Active)
        {
            var tools = await ToolsAsync(server, ct);
            if (tools is null)
            {
                text.Append("## ").Append(server.Name).Append(" (unavailable: ").Append(_errors.GetValueOrDefault(server.Name)).AppendLine(")");
                continue;
            }

            var matches = tools.Where(t => words.All(w =>
                t.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || t.Description.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0)
            {
                continue;
            }
            text.Append("## server: ").AppendLine(server.Name);
            foreach (var tool in matches.TakeWhile(_ => listed++ < MaxListedTools))
            {
                var schema = tool.JsonSchema.GetRawText();
                text.Append("- tool: ").Append(tool.Name);
                if (tool.ProtocolTool.Annotations?.ReadOnlyHint == true)
                {
                    text.Append(" (read-only)");
                }
                text.AppendLine().Append("  ").AppendLine(tool.Description.ReplaceLineEndings(" "))
                    .Append("  arguments: ").AppendLine(schema.Length <= MaxSchemaChars ? schema : schema[..MaxSchemaChars] + "…");
            }
        }

        if (listed > MaxListedTools)
        {
            text.AppendLine($"More tools match; search with more specific words.");
        }
        return text.Length == 0 ? (HasActive ? "No MCP tools matched." : "No MCP servers are turned on in the app.") : text.ToString();
    }

    public bool IsReadOnly(string server, string tool) =>
        _tools.TryGetValue(server, out var tools) && tools.FirstOrDefault(t => t.Name == tool)?.ProtocolTool.Annotations?.ReadOnlyHint == true;

    public async Task<string> CallAsync(string serverName, string toolName, JsonElement arguments, CancellationToken ct = default)
    {
        var server = Active.FirstOrDefault(s => string.Equals(s.Name, serverName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No MCP server named \"{serverName}\" is turned on.");
        if (await ToolsAsync(server, ct) is null || !_clients.TryGetValue(server.Name, out var client))
        {
            throw new InvalidOperationException($"Couldn't connect to {server.Name}: {_errors.GetValueOrDefault(server.Name)}");
        }

        var args = arguments.ValueKind == JsonValueKind.Object
            ? arguments.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone())
            : [];
        var result = await client.CallToolAsync(toolName, args, cancellationToken: ct);
        var text = new StringBuilder();
        if (result.IsError == true)
        {
            text.Append("The tool reported an error: ");
        }
        foreach (var block in result.Content)
        {
            text.AppendLine(block switch
            {
                TextContentBlock t => t.Text,
                ImageContentBlock => "[image]",
                EmbeddedResourceBlock r => r.Resource is TextResourceContents rt ? rt.Text : $"[resource {r.Resource.Uri}]",
                _ => $"[{block.Type}]",
            });
        }
        if (result.StructuredContent is { } structured && result.Content.Count == 0)
        {
            text.Append(structured.GetRawText());
        }
        var output = text.ToString().Trim();
        return output.Length <= MaxResultChars ? output : output[..MaxResultChars] + "\n[truncated]";
    }

    private async Task<IList<McpClientTool>?> ToolsAsync(McpServerEntry server, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_tools.TryGetValue(server.Name, out var cached))
            {
                return cached;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ConnectTimeout);
            try
            {
                IClientTransport transport = server.Type == "stdio"
                    ? new StdioClientTransport(new StdioClientTransportOptions
                    {
                        Name = server.Name,
                        Command = server.Command!,
                        Arguments = [.. server.Args],
                        WorkingDirectory = server.WorkingDirectory,
                        EnvironmentVariables = server.Env.ToDictionary(),
                    })
                    : new HttpClientTransport(new HttpClientTransportOptions
                    {
                        Name = server.Name,
                        Endpoint = server.Url!,
                        TransportMode = server.Type == "sse" ? HttpTransportMode.Sse : HttpTransportMode.AutoDetect,
                        AdditionalHeaders = server.Headers.ToDictionary(),
                    });
                var client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
                var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
                _clients[server.Name] = client;
                _tools[server.Name] = tools;
                _errors.Remove(server.Name);
                return tools;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _errors[server.Name] = ex is OperationCanceledException ? "it didn't answer within 30 seconds" : ex.Message;
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync(string name)
    {
        _tools.Remove(name);
        _errors.Remove(name);
        if (_clients.Remove(name, out var client))
        {
            await client.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var name in _clients.Keys.ToList())
        {
            await DisconnectAsync(name);
        }
    }
}
