namespace LuciaMemberApp.Models;

/// <summary>How long an automation's run may work before Lucia stops it. Null minutes means no limit.</summary>
public sealed record TimeoutOption(int? Minutes, string Label)
{
    public const int DefaultMinutes = 30;

    public static IReadOnlyList<TimeoutOption> All { get; } =
    [
        new(15, "15 minutes"),
        new(30, "30 minutes"),
        new(60, "1 hour"),
        new(120, "2 hours"),
        new(240, "4 hours"),
        new(null, "No limit"),
    ];

    public static TimeoutOption For(int? minutes) => All.FirstOrDefault(o => o.Minutes == minutes) ?? All[1];

    public override string ToString() => Label;
}
