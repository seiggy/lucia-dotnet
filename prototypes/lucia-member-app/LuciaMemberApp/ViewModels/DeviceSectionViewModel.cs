using Avalonia;
using Avalonia.Media;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// One device on the phone's home screen with the chats whose actions run on it, newest first.
/// A chat another device changed stays lit until the member opens it.
/// </summary>
public sealed class DeviceSectionViewModel(PhoneShellViewModel phone, DeviceTargetOption target, IReadOnlyList<ConversationViewModel> chats, int moreCount)
{
    public PhoneShellViewModel Phone { get; } = phone;

    public DeviceTargetOption Target { get; } = target;

    public bool IsThisDevice => Target.Id is null;

    public string Name => IsThisDevice ? Phone.Shell.DeviceName : Target.Label;

    public string Status => IsThisDevice ? "This device" : Target.Online ? $"Online · {Target.Platform}" : $"Offline · {Target.Platform}";

    public bool IsOnline => IsThisDevice || Target.Online;

    public Geometry? Icon => Application.Current!.TryGetResource(
        (IsThisDevice ? Services.DeviceIdentity.Platform : Target.Platform) is "ios" or "android" ? "IconSmartphone" : "IconMonitor", null, out var icon) ? icon as Geometry : null;

    public IReadOnlyList<ConversationViewModel> Chats { get; } = chats;

    public bool HasChats => Chats.Count > 0;

    public bool HasMore => moreCount > 0;

    public string MoreText => $"{moreCount} more in Chats";

    public string NewChatTip => IsThisDevice ? "New chat" : $"New chat on {Target.Label}";

    public string EmptyText => IsThisDevice ? "No chats yet. Start one below." : $"Start a chat here and Lucia can act on {Target.Label}.";
}
