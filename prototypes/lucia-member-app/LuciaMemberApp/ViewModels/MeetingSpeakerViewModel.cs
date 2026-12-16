using CommunityToolkit.Mvvm.ComponentModel;

namespace LuciaMemberApp.ViewModels;

/// <summary>A speaker the member can rename, such as "Speaker 2" to "Jordan".</summary>
public partial class MeetingSpeakerViewModel(string id, string label, bool isHousehold) : ViewModelBase
{
    public string Id { get; } = id;

    public bool IsHousehold { get; } = isHousehold;

    [ObservableProperty]
    private string _label = label;
}
