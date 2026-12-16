using System.Text.Json;

namespace LuciaMemberApp.Services.DeviceTools.Mcp;

/// <summary>
/// Which MCP servers this member turned on. Imported servers start off: turning one on runs
/// its command on this computer, so the member decides.
/// </summary>
public static class McpSettings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LuciaMemberApp", "mcp-enabled.json");

    public static HashSet<string> LoadEnabled()
    {
        try
        {
            return File.Exists(FilePath)
                ? new HashSet<string>(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? [], StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void SaveEnabled(IEnumerable<string> keys)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(keys.Order().ToList()));
    }
}
