namespace LuciaMemberApp.Services.DeviceTools.Mcp;

/// <summary>
/// An MCP server found in a config file. <see cref="Problem"/> says why it can't run here,
/// such as a VS Code input prompt this app can't answer.
/// </summary>
public sealed record McpServerEntry(
    string Name,
    string Source,
    string Type,
    string? Command,
    IReadOnlyList<string> Args,
    IReadOnlyDictionary<string, string?> Env,
    string? WorkingDirectory,
    Uri? Url,
    IReadOnlyDictionary<string, string> Headers,
    string? Problem)
{
    public string Key => $"{Source}:{Name}";

    public string Target => Url?.ToString() ?? string.Join(' ', new[] { Command }.Concat(Args));
}
