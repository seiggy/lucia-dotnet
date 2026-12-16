using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// The phone's navigation over the shared shell: four tabs (Devices, Chats, Approvals, Settings)
/// and one chat pushed over them. Devices is home: each of the member's devices with the chats
/// whose actions run there, so opening a desktop chat on the phone keeps acting on the desktop.
/// </summary>
public sealed partial class PhoneShellViewModel : ViewModelBase
{
    private const int ChatsPerDevice = 4;

    public PhoneShellViewModel(ShellViewModel shell)
    {
        Shell = shell;
        shell.Conversations.CollectionChanged += (_, _) => Rebuild();
        shell.DeviceTargets.CollectionChanged += (_, _) => Rebuild();
        Rebuild();
    }

    public ShellViewModel Shell { get; }

    public ObservableCollection<DeviceSectionViewModel> Sections { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDevicesTab), nameof(IsChatsTab), nameof(IsApprovalsTab), nameof(IsSettingsTab))]
    private string _tab = "devices";

    public bool IsDevicesTab => Tab == "devices";

    public bool IsChatsTab => Tab == "chats";

    public bool IsApprovalsTab => Tab == "approvals";

    public bool IsSettingsTab => Tab == "settings";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChatOpen))]
    private ConversationViewModel? _openChat;

    public bool IsChatOpen => OpenChat is not null;

    [RelayCommand]
    private void ShowTab(string tab)
    {
        Tab = tab;
        if (tab == "approvals")
        {
            Shell.Approvals.RefreshCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void Open(ConversationViewModel chat)
    {
        Shell.SelectedConversation = chat;
        OpenChat = chat;
    }

    /// <summary>A new chat whose actions run on the given device; null is this one.</summary>
    [RelayCommand]
    private void NewChat(string? deviceId)
    {
        Shell.NewChatCommand.Execute(null);
        var chat = Shell.ActiveConversation!;
        chat.TargetDeviceId = deviceId;
        OpenChat = chat;
    }

    [RelayCommand]
    private void Back()
    {
        OpenChat = null;
        // Nothing stays "active" behind the list, so new replies mark their chat unread.
        Shell.NewChatCommand.Execute(null);
    }

    private void Rebuild()
    {
        var known = Shell.DeviceTargets.Select(t => t.Id).ToHashSet();
        Sections.Clear();
        foreach (var target in Shell.DeviceTargets)
        {
            // Chats for a device the server no longer lists fall back to this one.
            var chats = Shell.Conversations
                .Where(c => c.TargetDeviceId == target.Id || (target.Id is null && !known.Contains(c.TargetDeviceId)))
                .ToList();
            Sections.Add(new DeviceSectionViewModel(this, target, chats.Take(ChatsPerDevice).ToList(), Math.Max(0, chats.Count - ChatsPerDevice)));
        }
    }
}
