using System.Text;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace LuciaMemberApp.Services.Sandbox;

/// <summary>
/// Hyperlight through mcp-server-hyperlight (option B), started with uvx. It runs full CPython
/// with numpy and pandas in a hluk micro-VM, keeps variables between calls like a notebook, and
/// works on Windows, Linux, and Apple silicon. It has no network at all, whatever is allowed.
/// Needs uv and the hluk binary.
/// </summary>
public sealed class McpHyperlightSandbox : ICodeSandbox, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private McpClient? _client;

    public string Id => "hyperlight-mcp";

    public string Name => "Hyperlight micro-VM (mcp-server-hyperlight)";

    public string Capabilities =>
        "CPython 3.12 with numpy, pandas, scipy, scikit-learn, matplotlib, pillow, and requests. Variables persist between runs like a notebook. No network at all. A run is stopped after 30 seconds.";

    public static bool IsSupported => OnPath("uvx") && (OnPath("hluk") || Environment.GetEnvironmentVariable("HLUK_INSTALL_DIR") is { Length: > 0 }
        || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin", OperatingSystem.IsWindows() ? "hluk.exe" : "hluk")));

    public async Task<string> RunPythonAsync(string code, IReadOnlyList<string> allowedDomains, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Pulling the micro-VM image the first time can take minutes.
            _client ??= await McpClient.CreateAsync(
                new StdioClientTransport(new StdioClientTransportOptions { Name = "hyperlight", Command = "uvx", Arguments = ["mcp-server-hyperlight"] }),
                new McpClientOptions { ProtocolVersion = "2026-07-28" },
                cancellationToken: cancellationToken);
            var result = await _client.CallToolAsync("run_python", new Dictionary<string, object?> { ["code"] = code }, cancellationToken: cancellationToken);
            var text = new StringBuilder(result.IsError == true ? "The sandbox reported an error: " : string.Empty);
            foreach (var block in result.Content.OfType<TextContentBlock>())
            {
                text.AppendLine(block.Text);
            }
            return text.ToString().Trim();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
            _client = null;
        }
    }

    private static bool OnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => File.Exists(Path.Combine(dir, OperatingSystem.IsWindows() ? $"{name}.exe" : name)));
}
