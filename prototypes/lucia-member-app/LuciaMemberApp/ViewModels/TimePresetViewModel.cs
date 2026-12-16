using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LuciaMemberApp.ViewModels;

/// <summary>A common time of day the schedule can jump to; on while it's the chosen time.</summary>
public partial class TimePresetViewModel(TimeSpan at) : ViewModelBase
{
    public TimeSpan At { get; } = at;

    public string Label { get; } = DateTime.Today.Add(at).ToString("t", CultureInfo.CurrentCulture);

    [ObservableProperty]
    private bool _isOn;
}
