using System.Globalization;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>A day in the next-week strip: lit when the schedule runs that day.</summary>
public sealed class ScheduleDayTileViewModel(ScheduleDayInfo day, DateOnly today)
{
    public string Weekday { get; } = day.Date.ToString("ddd", CultureInfo.CurrentCulture);

    public string DayNumber { get; } = day.Date.Day.ToString(CultureInfo.CurrentCulture);

    public bool HasRuns => day.Runs > 0;

    public bool IsToday => day.Date == today;

    /// <summary>The run's time, or how many runs when there are several.</summary>
    public string Detail => day.Runs switch
    {
        0 => "—",
        1 => day.First!.Value.ToString("t", CultureInfo.CurrentCulture),
        _ => $"{day.Runs} runs",
    };

    public override string ToString() => $"{Weekday} {DayNumber}: {(HasRuns ? Detail : "no runs")}";
}
