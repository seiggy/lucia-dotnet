using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// Builds a five-field cron expression from plain choices: every few minutes, hourly, daily, on
/// chosen weekdays, monthly, or a custom expression. Loading a cron it can't express opens Custom.
/// </summary>
public partial class ScheduleBuilderViewModel : ViewModelBase
{
    public const string Minutes = "minutes", Hourly = "hourly", Daily = "daily", Weekly = "weekly", Monthly = "monthly", Custom = "custom";

    public ScheduleBuilderViewModel()
    {
        Days =
        [
            new(1, "Mon", true, Changed), new(2, "Tue", true, Changed), new(3, "Wed", true, Changed),
            new(4, "Thu", true, Changed), new(5, "Fri", true, Changed), new(6, "Sat", false, Changed), new(0, "Sun", false, Changed),
        ];
    }

    /// <summary>Raised whenever the schedule changes.</summary>
    public event Action? ScheduleChanged;

    public IReadOnlyList<WeekdayToggleViewModel> Days { get; }

    public IReadOnlyList<int> MinuteIntervals { get; } = [5, 10, 15, 30];

    public IReadOnlyList<TimePresetViewModel> TimePresets { get; } =
        [new(new TimeSpan(7, 0, 0)), new(new TimeSpan(12, 0, 0)), new(new TimeSpan(18, 0, 0)), new(new TimeSpan(22, 0, 0))];

    [RelayCommand]
    private void SetTime(TimePresetViewModel preset) => Time = preset.At;

    /// <summary>Picks a common set of days: weekdays, weekends, or every day.</summary>
    [RelayCommand]
    private void SetDays(string which)
    {
        foreach (var day in Days)
        {
            day.IsOn = which switch
            {
                "weekdays" => day.Day is >= 1 and <= 5,
                "weekends" => day.Day is 0 or 6,
                _ => true,
            };
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMinutes), nameof(IsHourly), nameof(NeedsTime), nameof(IsWeekly), nameof(IsMonthly), nameof(IsCustom))]
    private string _frequency = Daily;

    public bool IsMinutes => Frequency == Minutes;

    public bool IsHourly => Frequency == Hourly;

    public bool NeedsTime => Frequency is Daily or Weekly or Monthly;

    public bool IsWeekly => Frequency == Weekly;

    public bool IsMonthly => Frequency == Monthly;

    public bool IsCustom => Frequency == Custom;

    [ObservableProperty]
    private TimeSpan? _time = new(7, 0, 0);

    [ObservableProperty]
    private int _everyMinutes = 15;

    [ObservableProperty]
    private decimal? _minuteOfHour = 0;

    [ObservableProperty]
    private decimal? _dayOfMonth = 1;

    [ObservableProperty]
    private string _customCron = "0 7 * * *";

    [RelayCommand]
    private void SetFrequency(string frequency)
    {
        if (frequency == Custom && Frequency != Custom)
        {
            CustomCron = Cron;
        }
        Frequency = frequency;
    }

    partial void OnFrequencyChanged(string value) => Changed();

    partial void OnTimeChanged(TimeSpan? value) => Changed();

    partial void OnEveryMinutesChanged(int value) => Changed();

    partial void OnMinuteOfHourChanged(decimal? value) => Changed();

    partial void OnDayOfMonthChanged(decimal? value) => Changed();

    partial void OnCustomCronChanged(string value) => Changed();

    private TimeSpan At => Time ?? TimeSpan.Zero;

    private string WeekdayField => string.Join(',', Days.Where(d => d.IsOn).Select(d => d.Day).Order());

    public string Cron => Frequency switch
    {
        Minutes => $"*/{EveryMinutes} * * * *",
        Hourly => $"{(int)(MinuteOfHour ?? 0)} * * * *",
        Daily => $"{At.Minutes} {At.Hours} * * *",
        Weekly => $"{At.Minutes} {At.Hours} * * {(WeekdayField.Length == 0 ? "*" : WeekdayField)}",
        Monthly => $"{At.Minutes} {At.Hours} {(int)(DayOfMonth ?? 1)} * *",
        _ => CustomCron.Trim(),
    };

    public string Summary
    {
        get
        {
            var time = DateTime.Today.Add(At).ToString("t", CultureInfo.CurrentCulture);
            return Frequency switch
            {
                Minutes => $"Every {EveryMinutes} minutes",
                Hourly => (int)(MinuteOfHour ?? 0) == 0 ? "Every hour, on the hour" : $"Every hour at {(int)(MinuteOfHour ?? 0)} minutes past",
                Daily => $"Every day at {time}",
                Weekly => $"{DaysText()} at {time}",
                Monthly => (DayOfMonth ?? 1) > 28
                    ? $"Day {(int)(DayOfMonth ?? 1)} of each month at {time}; months without that day are skipped"
                    : $"Day {(int)(DayOfMonth ?? 1)} of each month at {time}",
                _ => "Custom schedule",
            };
        }
    }

    private string DaysText()
    {
        var on = Days.Where(d => d.IsOn).Select(d => d.Day).ToHashSet();
        return on.Count switch
        {
            0 or 7 => "Every day",
            5 when !on.Contains(0) && !on.Contains(6) => "Weekdays",
            2 when on.Contains(0) && on.Contains(6) => "Weekends",
            _ => string.Join(", ", Days.Where(d => d.IsOn).Select(d => d.Label)),
        };
    }

    /// <summary>Shows a saved schedule in the simplest builder that expresses it.</summary>
    public void Load(string cron)
    {
        var f = cron.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        CustomCron = cron.Trim();
        if (f.Length != 5)
        {
            Frequency = Custom;
            return;
        }
        if (f[0].StartsWith("*/", StringComparison.Ordinal) && int.TryParse(f[0][2..], out var every) && MinuteIntervals.Contains(every) && f[1..].All(x => x == "*"))
        {
            EveryMinutes = every;
            Frequency = Minutes;
        }
        else if (int.TryParse(f[0], out var minute) && f[1..].All(x => x == "*"))
        {
            MinuteOfHour = minute;
            Frequency = Hourly;
        }
        else if (int.TryParse(f[0], out minute) && int.TryParse(f[1], out var hour) && f[3] == "*")
        {
            Time = new TimeSpan(hour, minute, 0);
            if (f[2] == "*" && f[4] == "*")
            {
                Frequency = Daily;
            }
            else if (f[2] == "*" && ParseDays(f[4]) is { } days)
            {
                foreach (var day in Days)
                {
                    day.IsOn = days.Contains(day.Day);
                }
                Frequency = Weekly;
            }
            else if (int.TryParse(f[2], out var dayOfMonth) && f[4] == "*")
            {
                DayOfMonth = dayOfMonth;
                Frequency = Monthly;
            }
            else
            {
                Frequency = Custom;
            }
        }
        else
        {
            Frequency = Custom;
        }
        Changed();
    }

    // "1-5", "0,6", "1,3,5"; cron's 7 is also Sunday.
    private static HashSet<int>? ParseDays(string field)
    {
        var days = new HashSet<int>();
        foreach (var part in field.Split(','))
        {
            var range = part.Split('-');
            if (range.Length == 1 && int.TryParse(range[0], out var single) && single is >= 0 and <= 7)
            {
                days.Add(single % 7);
            }
            else if (range.Length == 2 && int.TryParse(range[0], out var from) && int.TryParse(range[1], out var to) && from <= to && to <= 7)
            {
                for (var d = from; d <= to; d++)
                {
                    days.Add(d % 7);
                }
            }
            else
            {
                return null;
            }
        }
        return days;
    }

    private void Changed()
    {
        foreach (var preset in TimePresets)
        {
            preset.IsOn = Time is { } at && at.Hours == preset.At.Hours && at.Minutes == preset.At.Minutes;
        }
        OnPropertyChanged(nameof(Cron));
        OnPropertyChanged(nameof(Summary));
        ScheduleChanged?.Invoke();
    }
}
