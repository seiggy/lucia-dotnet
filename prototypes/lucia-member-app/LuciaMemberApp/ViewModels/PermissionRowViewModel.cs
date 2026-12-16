using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// What an automation may do with one capability: <c>look</c> (read-only tools only, the default),
/// <c>allow</c> (may also change things) or <c>block</c> (never used).
/// </summary>
public partial class PermissionRowViewModel(CapabilityInfo capability, string mode) : ViewModelBase
{
    public const string Look = "look", Allow = "allow", Block = "block";

    public CapabilityInfo Capability { get; } = capability;

    public string Name => Capability.Name;

    // Agent descriptions tag topics for routing ("#lights"); people read them without the marks.
    public string? Description => Capability.Description?.Replace("#", string.Empty);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLook), nameof(IsAllow), nameof(IsBlock))]
    private string _mode = mode;

    public bool IsLook => Mode == Look;

    public bool IsAllow => Mode == Allow;

    public bool IsBlock => Mode == Block;

    [RelayCommand]
    private void SetMode(string mode) => Mode = mode;
}
