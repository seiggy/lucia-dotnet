namespace LuciaMemberApp.Models;

/// <summary>The next times a schedule runs, and the coming week day by day.</summary>
public sealed record SchedulePreview(IReadOnlyList<DateTimeOffset> Next, IReadOnlyList<ScheduleDayInfo>? Days = null);
