using System.Text.Json;

namespace LuciaMemberApp.Services.DeviceTools.Mcp;

/// <summary>
/// The member's MCP servers as two device tools. Calls to tools their server marks read-only
/// run without asking; everything else asks first.
/// </summary>
public static class McpTools
{
    public static IReadOnlyList<DeviceTool> Create(McpHub hub)
    {
        if (!hub.HasActive)
        {
            return [];
        }

        var servers = string.Join(", ", hub.Active.Select(s => s.Name));
        return
        [
            new DeviceTool("SearchMcpTools", $"Finds tools on the MCP servers connected to this computer ({servers}) and returns each tool's server, name, description, and argument schema. Search with a few words, or leave the query empty to list everything.",
                """{"type":"object","properties":{"query":{"type":"string"}}}""", false,
                args => Query(args) is { Length: > 0 } q ? $"Looked for MCP tools about \u201c{q}\u201d" : "Looked at your MCP tools",
                args => hub.SearchAsync(Query(args))),
            new DeviceTool("CallMcpTool", "Calls a tool on one of this computer's MCP servers. Find the server, tool name, and argument schema with SearchMcpTools first.",
                """{"type":"object","properties":{"server":{"type":"string"},"tool":{"type":"string"},"arguments":{"type":"object"}},"required":["server","tool"]}""", true,
                args => $"Use {Str(args, "tool")} on {Str(args, "server")}",
                args => hub.CallAsync(Str(args, "server"), Str(args, "tool"), args.TryGetProperty("arguments", out var a) ? a : default),
                args => !hub.IsReadOnly(Str(args, "server"), Str(args, "tool"))),
        ];
    }

    private static string? Query(JsonElement args) =>
        args.TryGetProperty("query", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Str(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new KeyNotFoundException(name);
}
