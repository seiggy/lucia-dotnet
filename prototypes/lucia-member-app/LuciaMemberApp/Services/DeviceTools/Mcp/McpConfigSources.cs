using System.Text.Json;
using System.Text.RegularExpressions;

namespace LuciaMemberApp.Services.DeviceTools.Mcp;

/// <summary>
/// Reads MCP servers from Lucia's own mcp.json and imports the ones configured for VS Code,
/// Claude Desktop, and GitHub Copilot CLI. Both the "servers" and "mcpServers" layouts are read.
/// The first source to define a name wins, so Lucia's own file can override an imported server.
/// </summary>
public static partial class McpConfigSources
{
    public static string OwnFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LuciaMemberApp", "mcp.json");

    public static IReadOnlyList<(string Source, string Path)> Files { get; } =
    [
        ("Lucia", OwnFile),
        ("VS Code", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Code", "User", "mcp.json")),
        ("Claude Desktop", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude_desktop_config.json")),
        ("Copilot CLI", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "mcp-config.json")),
    ];

    public static IReadOnlyList<McpServerEntry> Load()
    {
        var found = new Dictionary<string, McpServerEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (source, path) in Files)
        {
            foreach (var entry in Read(source, path))
            {
                found.TryAdd(entry.Name, entry);
            }
        }
        return [.. found.Values];
    }

    public static IEnumerable<McpServerEntry> Read(string source, string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = document.RootElement;
            var servers = root.TryGetProperty("servers", out var s) ? s : root.TryGetProperty("mcpServers", out var m) ? m : default;
            return servers.ValueKind == JsonValueKind.Object
                ? [.. servers.EnumerateObject().Select(server => Parse(source, server.Name, server.Value))]
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static McpServerEntry Parse(string source, string name, JsonElement server)
    {
        string? problem = null;
        string? Expand(string? value)
        {
            if (value is null)
            {
                return null;
            }
            return Variable().Replace(value, match =>
            {
                var expression = match.Groups[1].Value;
                if (expression.StartsWith("env:", StringComparison.Ordinal))
                {
                    return Environment.GetEnvironmentVariable(expression[4..]) ?? string.Empty;
                }
                if (expression.StartsWith("input:", StringComparison.Ordinal) || expression.Contains("workspaceFolder", StringComparison.Ordinal))
                {
                    problem ??= $"Uses {match.Value}, which only VS Code can fill in. Copy it into Lucia's own mcp.json with a real value.";
                    return match.Value;
                }
                var parts = expression.Split(":-", 2);
                return Environment.GetEnvironmentVariable(parts[0]) ?? (parts.Length == 2 ? parts[1] : string.Empty);
            });
        }

        string? Str(string property) => server.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? Expand(v.GetString()) : null;

        Dictionary<string, string?> Map(string property) =>
            server.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Object
                ? v.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.Null ? null : Expand(p.Value.ToString()))
                : [];

        var url = Str("url");
        // Copilot CLI calls stdio servers "local".
        var type = Str("type") is { } declared ? (declared == "local" ? "stdio" : declared) : url is null ? "stdio" : "http";
        var args = server.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => Expand(x.ToString()) ?? string.Empty).ToList()
            : [];
        var entry = new McpServerEntry(
            name,
            source,
            type,
            Str("command"),
            args,
            Map("env"),
            Str("cwd"),
            Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null,
            Map("headers").Where(h => h.Value is not null).ToDictionary(h => h.Key, h => h.Value!),
            null);

        problem ??= type switch
        {
            "stdio" when string.IsNullOrWhiteSpace(entry.Command) => "Has no command to run.",
            "http" or "sse" when entry.Url is null => "Has no valid URL.",
            "stdio" or "http" or "sse" => null,
            _ => $"Uses the \"{type}\" transport, which this app doesn't support.",
        };
        return entry with { Problem = problem };
    }

    [GeneratedRegex(@"\$\{([^}]+)\}")]
    private static partial Regex Variable();
}
