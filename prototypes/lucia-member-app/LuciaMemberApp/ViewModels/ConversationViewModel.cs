using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;
using LuciaMemberApp.Services.DeviceTools;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// One chat. A new chat has no ConversationId until Lucia's first reply assigns one.
/// </summary>
public partial class ConversationViewModel : ViewModelBase
{
    private const int MaxTitleLength = 80;
    private readonly ShellViewModel _shell;
    private bool _loaded;

    public ConversationViewModel(ShellViewModel shell, SessionSummary? summary = null)
    {
        _shell = shell;
        Messages.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasMessages));
            OnPropertyChanged(nameof(IsEmpty));
        };
        if (summary is not null)
        {
            ConversationId = summary.ConversationId;
            _title = summary.Title;
            _lastActiveAt = summary.LastActiveAt;
        }
        else
        {
            _loaded = true;
        }
    }

    public string? ConversationId { get; private set; }

    public ShellViewModel Shell => _shell;

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    public IReadOnlyList<string> Suggestions { get; } =
    [
        "Turn on the kitchen lights",
        "What's the temperature upstairs?",
        "Is the front door locked?",
    ];

    public string Greeting => $"What can I do for you, {_shell.MemberName}?";

    public bool IsEmpty => Messages.Count == 0 && !IsLoading;

    public bool HasMessages => Messages.Count > 0;

    public bool IsActive => _shell.ActiveConversation == this;

    [ObservableProperty]
    private string _title = "New chat";

    [ObservableProperty]
    private bool _isArchived;

    public string ArchiveLabel => IsArchived ? "Restore chat" : "Archive chat";

    public Avalonia.Media.Geometry? ArchiveIcon =>
        Avalonia.Application.Current!.TryGetResource(IsArchived ? "IconArchiveRestore" : "IconArchive", null, out var icon) ? icon as Avalonia.Media.Geometry : null;

    partial void OnIsArchivedChanged(bool value)
    {
        OnPropertyChanged(nameof(ArchiveLabel));
        OnPropertyChanged(nameof(ArchiveIcon));
    }

    [ObservableProperty]
    private DateTime _lastActiveAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTime))]
    private bool _hasUnread;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTime), nameof(ShowWaiting))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isSending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTime), nameof(ShowWaiting))]
    private bool _needsInput;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _draft = string.Empty;

    [ObservableProperty]
    private string? _error;

    public bool ShowWaiting => NeedsInput && !IsSending;

    public bool ShowTime => !IsSending && !ShowWaiting;

    // Screen readers announce list rows by their item's text.
    public override string ToString() => HasUnread ? $"{Title}, new reply" : Title;

    /// <summary>Called when the member opens this chat.</summary>
    public async Task OpenAsync()
    {
        HasUnread = false;
        MarkSeen();
        if (_loaded || ConversationId is null)
        {
            return;
        }

        IsLoading = true;
        await GuardAsync(async () =>
        {
            var turns = await _shell.Client.GetSessionAsync(ConversationId);
            Messages.Clear();
            foreach (var turn in turns)
            {
                Messages.Add(new ChatMessageViewModel(turn.UserMessage, isUser: true));
                Messages.Add(new ChatMessageViewModel(turn.AssistantResponse, isUser: false));
            }
            _loaded = true;
        });
        IsLoading = false;
    }

    /// <summary>Applies a server refresh. Newer activity elsewhere marks the chat unread and reloads it on open.</summary>
    public void Apply(SessionSummary summary, bool isUnread)
    {
        if (summary.LastActiveAt <= LastActiveAt)
        {
            return;
        }

        LastActiveAt = summary.LastActiveAt;
        _loaded = false;
        if (IsActive)
        {
            _ = OpenAsync();
        }
        else if (isUnread)
        {
            HasUnread = true;
        }
    }

    private bool CanSend() => !IsSending && !string.IsNullOrWhiteSpace(Draft);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var text = Draft.Trim();
        Draft = string.Empty;
        if (Messages.Count == 0)
        {
            Title = text.Length <= MaxTitleLength ? text : text[..(MaxTitleLength - 1)] + "…";
        }
        Messages.Add(new ChatMessageViewModel(text, isUser: true));
        IsSending = true;
        NeedsInput = false;
        _shell.Touch(this);

        await GuardAsync(async () =>
        {
            var reply = await _shell.Client.SendAsync(text, ConversationId, _shell.DevicePayload(), _shell.SelectedModel?.Id);
            while (reply is { Type: "tool_call", RunId: { } runId, ToolCall: { } call })
            {
                _runId = runId;
                var (status, output) = await RunDeviceToolAsync(call);
                if (_stopping)
                {
                    reply = new ConversationReply("llm", "Stopped. Nothing else was done.", ConversationId, false);
                    break;
                }
                reply = await _shell.Client.PostToolResultAsync(runId, call.CallId, status, output);
            }

            var isNew = ConversationId is null;
            ConversationId = reply.ConversationId ?? ConversationId;
            Messages.Add(new ChatMessageViewModel(reply.Text ?? string.Empty, isUser: false, reply.Type, reply.NeedsInput));
            NeedsInput = reply.NeedsInput;
            if (isNew && ConversationId is not null)
            {
                _shell.Promote(this);
            }
        });
        _runId = null;
        _stopping = false;
        PendingConsent = null;
        if (Error is not null)
        {
            Messages.Add(new ChatMessageViewModel(Error, isUser: false, "error"));
            Error = null;
        }

        IsSending = false;
        LastActiveAt = DateTime.UtcNow;
        _shell.Touch(this);
        if (IsActive)
        {
            MarkSeen();
        }
        else
        {
            HasUnread = true;
        }
    }

    [RelayCommand]
    private void UseSuggestion(string text) => Draft = text;

    [ObservableProperty]
    private ConsentViewModel? _pendingConsent;

    private string? _runId;
    private bool _stopping;

    /// <summary>Stops whatever Lucia is doing on this device. A pending consent counts as declined.</summary>
    [RelayCommand]
    private async Task StopAsync()
    {
        _stopping = true;
        PendingConsent?.Deny();
        if (_runId is { } runId)
        {
            await GuardAsync(() => _shell.Client.StopRunAsync(runId));
        }
    }

    // Local policy first, then the member's yes or no for anything that changes state, then run and audit.
    private async Task<(string Status, string Output)> RunDeviceToolAsync(DeviceToolCallRequest call)
    {
        var memberId = _shell.Member.Id;
        var tool = _shell.DeviceTools.FirstOrDefault(t => t.Name == call.Name);
        if (tool is null || _shell.DevicePolicy.RuleFor(memberId, call.Name) == DeviceToolRule.Deny)
        {
            DeviceAudit.Write(memberId, ConversationId, call.Name, call.Arguments, "blocked", "Device policy");
            Messages.Add(new ChatMessageViewModel($"This computer's settings don't allow {call.Name}", isUser: false, "tool-failed"));
            return (DeviceToolResultStatus.Error, "This device's owner doesn't allow that tool.");
        }

        string action;
        try
        {
            action = tool.Describe(call.Arguments);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            action = call.Name;
        }

        var decision = "auto";
        if (tool.ChangesState)
        {
            PendingConsent = new ConsentViewModel(action, call.Arguments);
            var allowed = await PendingConsent.Answer;
            PendingConsent = null;
            if (!allowed)
            {
                DeviceAudit.Write(memberId, ConversationId, call.Name, call.Arguments, "declined", string.Empty);
                Messages.Add(new ChatMessageViewModel($"You declined: {action}", isUser: false, "tool-declined"));
                return (DeviceToolResultStatus.Declined, string.Empty);
            }
            decision = "allowed";
        }

        try
        {
            var output = await tool.RunAsync(call.Arguments);
            DeviceAudit.Write(memberId, ConversationId, call.Name, call.Arguments, decision, output);
            Messages.Add(new ChatMessageViewModel(action, isUser: false, "tool"));
            return (DeviceToolResultStatus.Ok, output);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Any tool failure goes back to the model as a result rather than ending the run.
            DeviceAudit.Write(memberId, ConversationId, call.Name, call.Arguments, decision, $"error: {ex.Message}");
            Messages.Add(new ChatMessageViewModel($"Couldn't: {action}. {ex.Message}", isUser: false, "tool-failed"));
            return (DeviceToolResultStatus.Error, ex.Message);
        }
    }

    private void MarkSeen()
    {
        if (ConversationId is not null)
        {
            _shell.Seen.MarkSeen(ConversationId, LastActiveAt);
        }
    }

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (LuciaAuthException ex)
        {
            _shell.SignOut(ex.Message);
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            Error = ErrorText.Describe(ex, _shell.Server);
        }
    }
}






