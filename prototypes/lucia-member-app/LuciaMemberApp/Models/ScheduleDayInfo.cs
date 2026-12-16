namespace LuciaMemberApp.Models;

/// <summary>One local day of a schedule preview: how many runs, and when the first is.</summary>
public sealed record ScheduleDayInfo(DateOnly Date, int Runs, TimeOnly? First);
