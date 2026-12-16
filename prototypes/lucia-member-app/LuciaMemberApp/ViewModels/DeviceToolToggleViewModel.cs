using CommunityToolkit.Mvvm.ComponentModel;

namespace LuciaMemberApp.ViewModels;

/// <summary>One of the chosen device's tools, on when the automation may use it.</summary>
public partial class DeviceToolToggleViewModel(string name, bool isOn) : ViewModelBase
{
    public string Name { get; } = name;

    [ObservableProperty]
    private bool _isOn = isOn;
}
