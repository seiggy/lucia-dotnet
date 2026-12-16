using System.Text.Json;

namespace LuciaMemberApp.Services.DeviceTools.Web;

/// <summary>
/// The in-app browser as device tools. Opening a page and calling a page's tool always ask:
/// a page's own description of its tools is untrusted, so "read-only" claims aren't believed.
/// </summary>
public static class WebTools
{
    public static IReadOnlyList<DeviceTool> Create(WebBridge web) =>
    [
        new DeviceTool("OpenWebPage", "Opens a web page in the browser panel of the Lucia app and lists the tools the page offers through WebMCP. Pages share the app's browser profile, not the user's main browser.",
            """{"type":"object","properties":{"url":{"type":"string"}},"required":["url"]}""", true,
            args => $"Open {Str(args, "url")}", args => web.OpenAsync(Str(args, "url"))),
        new DeviceTool("ListPageTools", "Lists the WebMCP tools the open page offers, with their argument schemas.",
            """{"type":"object","properties":{}}""", false,
            _ => $"Looked at the tools {web.Current?.Host ?? "the page"} offers", _ => web.ListToolsAsync()),
        new DeviceTool("ReadPage", "Reads the open page's title and visible text.",
            """{"type":"object","properties":{}}""", false,
            _ => $"Read {web.Current?.Host ?? "the page"}", _ => web.ReadPageAsync()),
        new DeviceTool("CallPageTool", "Calls a WebMCP tool on the open page. Use ListPageTools first for names and schemas.",
            """{"type":"object","properties":{"tool":{"type":"string"},"arguments":{"type":"object"}},"required":["tool"]}""", true,
            args => $"Use {Str(args, "tool")} on {web.Current?.Host ?? "the page"}",
            args => web.CallToolAsync(Str(args, "tool"), args.TryGetProperty("arguments", out var a) ? a : default)),
    ];

    private static string Str(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new KeyNotFoundException(name);
}
