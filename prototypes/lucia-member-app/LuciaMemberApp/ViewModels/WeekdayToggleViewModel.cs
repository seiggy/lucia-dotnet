using CommunityToolkit.Mvvm.ComponentModel;

namespace LuciaMemberApp.ViewModels;

/// <summary>One day of the week in the schedule builder. <see cref="Day"/> is cron's number, 0 for Sunday.</summary>
public partial class WeekdayToggleViewModel(int day, string label, bool isOn, Action changed) : ViewModelBase
{
    public int Day { get; } = day;

    public string Label { get; } = label;

    /// <summary>Two letters, so Tuesday and Thursday stay apart in a round chip.</summary>
    public string Short => Label[..2];

    [ObservableProperty]
    private bool _isOn = isOn;

    partial void OnIsOnChanged(bool value) => changed();
}
