using System.Text.Json;

namespace LuciaMemberApp.Services.DeviceTools;

/// <summary>
/// One line per device tool call in %LocalAppData%\LuciaMemberApp\device-audit.jsonl.
/// Decision is auto (read-only), allowed, declined, or blocked (by device policy).
/// </summary>
public static class DeviceAudit
{
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LuciaMemberApp", "device-audit.jsonl");

    private static readonly Lock Gate = new();

    public static void Write(string memberId, string? conversationId, string tool, JsonElement arguments, string decision, string result)
    {
        var line = JsonSerializer.Serialize(new
        {
            time = DateTime.UtcNow,
            memberId,
            conversationId,
            tool,
            arguments,
            decision,
            result = result.Length > 500 ? result[..500] : result,
        });
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, line + Environment.NewLine);
        }
    }
}
