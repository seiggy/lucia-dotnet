using System.Text.Json;

namespace LuciaMemberApp.Services;

/// <summary>
/// PROTOTYPE: remembers when this device last looked at each conversation, so newer
/// activity shows as unread. Lives beside the credentials file.
/// </summary>
public sealed class SeenStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LuciaMemberApp",
        "prototype-seen.json");

    private readonly Dictionary<string, DateTime> _seen;

    private SeenStore(Dictionary<string, DateTime> seen, bool isFirstRun)
    {
        _seen = seen;
        IsFirstRun = isFirstRun;
    }

    /// <summary>With no history yet, existing conversations count as read rather than all unread.</summary>
    public bool IsFirstRun { get; }

    public static SeenStore Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? new SeenStore(JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(FilePath)) ?? [], false)
                : new SeenStore([], true);
        }
        catch (JsonException)
        {
            return new SeenStore([], true);
        }
    }

    public bool IsUnread(string conversationId, DateTime lastActiveAt) =>
        !IsFirstRun && (!_seen.TryGetValue(conversationId, out var seen) || lastActiveAt.ToUniversalTime() > seen);

    public void MarkSeen(string conversationId, DateTime lastActiveAt)
    {
        var at = lastActiveAt.ToUniversalTime();
        if (_seen.TryGetValue(conversationId, out var seen) && seen >= at)
        {
            return;
        }
        _seen[conversationId] = at;
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(_seen));
    }

    public static void Clear() => File.Delete(FilePath);
}
