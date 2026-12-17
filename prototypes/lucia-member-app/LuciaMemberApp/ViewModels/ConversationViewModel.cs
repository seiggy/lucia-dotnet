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
        // A chat that hasn't picked its own model or reasoning follows the defaults in Settings.
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.DefaultModel) && _model is null)
            {
                OnPropertyChanged(nameof(SelectedModel));
                OnPropertyChanged(nameof(ShowReasoning));
            }
            else if (e.PropertyName == nameof(ShellViewModel.DefaultReasoning) && _reasoning is null)
            {
                OnPropertyChanged(nameof(SelectedReasoning));
                OnPropertyChanged(nameof(HasReasoningChoice));
            }
        };
        Attachments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAttachments));
            SendCommand.NotifyCanExecuteChanged();
        };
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
            // A chat started on another device keeps using that device's tools.
            _targetDeviceId = summary.DeviceId is { } home && home != ShellViewModel.DeviceId ? home : null;
            _agentId = summary.AgentId;
            AutomationId = summary.AutomationId;
            _pageUrl = summary.PageUrl;
        }
        else
        {
            _loaded = true;
        }
    }

    public string? ConversationId { get; private set; }

    /// <summary>The web page this chat last opened, on any of the member's devices.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPage), nameof(PageHost))]
    private string? _pageUrl;

    // The desktop's browser panel reopens it; a phone has no panel.
    public bool HasPage => PageUrl is not null && !OperatingSystem.IsIOS() && !DeviceIdentity.IsPhonePreview;

    public string PageHost => Uri.TryCreate(PageUrl, UriKind.Absolute, out var page) ? page.Host : PageUrl ?? string.Empty;

    [RelayCommand]
    private void OpenPage()
    {
        if (PageUrl is { } page)
        {
            _shell.OpenPage(page);
        }
    }

    /// <summary>The automation whose run started this chat.</summary>
    public string? AutomationId { get; private set; }

    public bool IsAutomationRun => AutomationId is not null;

    private string? _agentId;

    /// <summary>The custom agent this chat uses; null for Lucia on its own.</summary>
    public CustomAgentInfo? Agent => _agentId is null ? null : _shell.Agents.FirstOrDefault(a => a.Id == _agentId);

    public bool HasAgent => _agentId is not null;

    public string AgentLabel => Agent?.Name ?? (HasAgent ? "Agent" : "Lucia");

    public IEnumerable<CustomAgentInfo> AgentChoices => [CustomAgentInfo.None, .. _shell.Agents];

    /// <summary>The agent pickers' selection; <see cref="CustomAgentInfo.None"/> for Lucia on its own.</summary>
    public CustomAgentInfo SelectedAgentChoice
    {
        get => Agent ?? CustomAgentInfo.None;
        set
        {
            if (value is not null && value.Id != (_agentId ?? string.Empty))
            {
                ChooseAgent(value.Id.Length == 0 ? null : value);
            }
        }
    }

    /// <summary>Switches this chat's agent. A new chat also takes the agent's default model and reasoning.</summary>
    [RelayCommand]
    public void ChooseAgent(CustomAgentInfo? agent)
    {
        _agentId = agent?.Id;
        if (agent is not null && ConversationId is null)
        {
            if (_shell.Models.FirstOrDefault(m => m.Id == agent.ModelProviderId) is { } model)
            {
                SelectedModel = model;
            }
            if (ReasoningOption.All.FirstOrDefault(r => r.Value == agent.ReasoningEffort && r.Value is not null) is { } reasoning)
            {
                SelectedReasoning = reasoning;
            }
        }
        AgentsChanged();
    }

    /// <summary>The agent list changed; the picker re-reads this chat's agent.</summary>
    public void AgentsChanged()
    {
        OnPropertyChanged(nameof(Agent));
        OnPropertyChanged(nameof(HasAgent));
        OnPropertyChanged(nameof(AgentLabel));
        OnPropertyChanged(nameof(AgentChoices));
        OnPropertyChanged(nameof(SelectedAgentChoice));
    }

    private ModelOption? _model;
    private ReasoningOption? _reasoning;

    /// <summary>This chat's model: the member's pick for this chat, or the default for new chats.</summary>
    public ModelOption? SelectedModel
    {
        get => _model ?? _shell.DefaultModel;
        set
        {
            // The picker clears itself while the model list reloads; that falls back to the default.
            _model = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowReasoning));
        }
    }

    public ReasoningOption SelectedReasoning
    {
        get => _reasoning ?? _shell.DefaultReasoning;
        set
        {
            _reasoning = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasReasoningChoice));
        }
    }

    /// <summary>Reasoning is set to something other than the model's own default.</summary>
    public bool HasReasoningChoice => SelectedReasoning.Value is not null;

    /// <summary>Reasoning is only offered for models an administrator marked as supporting it.</summary>
    public bool ShowReasoning => SelectedModel?.SupportsReasoning == true;

    private string? ReasoningEffort => ShowReasoning ? SelectedReasoning.Value : null;

    /// <summary>The other device whose tools this chat uses as well as this one's; null for this device only.</summary>
    private string? _targetDeviceId;

    public string? TargetDeviceId
    {
        get => _targetDeviceId;
        set
        {
            _targetDeviceId = value;
            TargetsChanged();
        }
    }

    public DeviceTargetOption SelectedTarget
    {
        get => _shell.DeviceTargets.FirstOrDefault(t => t.Id == _targetDeviceId) ?? _shell.DeviceTargets[0];
        set => TargetDeviceId = value?.Id;
    }

    public bool IsRemoteTarget => SelectedTarget.Id is not null;

    /// <summary>The device this chat acts on, by name.</summary>
    public string TargetName => SelectedTarget.Id is null ? _shell.DeviceName : SelectedTarget.Label;

    /// <summary>The device list changed; the picker re-reads its selection.</summary>
    public void TargetsChanged()
    {
        OnPropertyChanged(nameof(TargetDeviceId));
        OnPropertyChanged(nameof(SelectedTarget));
        OnPropertyChanged(nameof(IsRemoteTarget));
        OnPropertyChanged(nameof(TargetName));
    }

    /// <summary>Adds an activity line, such as something another device asked this one to do.</summary>
    public void Note(string text, string kind)
    {
        if (_loaded)
        {
            Messages.Add(new ChatMessageViewModel(text, isUser: false, kind));
        }
    }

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
        if (AutomationId is not null && ConversationId is not null)
        {
            _ = GuardAsync(() => _shell.Client.MarkAutomationChatReadAsync(ConversationId));
        }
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
        await RefreshContextAsync();
    }

    /// <summary>
    /// Automate mode: device actions in this chat run without a consent card. Off for every new chat.
    /// The device owner's policy and the server's family rules still apply, and every action is shown and audited.
    /// </summary>
    [ObservableProperty]
    private bool _isAutomated;

    [RelayCommand]
    private void AllowAll() => IsAutomated = true;

    partial void OnIsAutomatedChanged(bool value)
    {
        // Turning it on while a card is waiting answers that card too.
        if (value)
        {
            PendingConsent?.Allow();
        }
    }

    // The server's assumption when an administrator hasn't set a model's window.
    private const int AssumedWindowTokens = 32_768;

    /// <summary>How full this chat's context was on its latest model call.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContext), nameof(ContextFraction), nameof(ContextText), nameof(ContextTip), nameof(ContextHigh))]
    private SessionContext? _context;

    public bool HasContext => Context is { UsedTokens: > 0 };

    private int Window => Context?.WindowTokens ?? SelectedModel?.ContextWindowTokens ?? AssumedWindowTokens;

    public double ContextFraction => HasContext ? Math.Min(1, Context!.UsedTokens / (double)Window) : 0;

    public bool ContextHigh => ContextFraction >= 0.8;

    public string ContextText => HasContext ? $"{Compact(Context!.UsedTokens)} / {Compact(Window)}" : string.Empty;

    public string ContextTip => !HasContext ? string.Empty
        : $"Context: {ContextFraction:P0} of {Context!.Model ?? "the model"}'s {Window:N0}-token window" +
          (Context.WindowTokens is null ? " (assumed; your administrator hasn't set it)" : string.Empty) +
          ". As it fills, Lucia trims older tool output so the chat keeps working.";

    private static string Compact(long tokens) => tokens >= 1_000_000 ? $"{tokens / 1_000_000d:0.#}M" : tokens >= 1_000 ? $"{tokens / 1_000d:0.#}k" : tokens.ToString("N0");

    private async Task RefreshContextAsync()
    {
        if (ConversationId is null)
        {
            return;
        }
        try
        {
            Context = await _shell.Client.GetSessionContextAsync(ConversationId);
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Older servers don't report context; the meter stays hidden.
        }
    }

    /// <summary>Applies a server refresh. Newer activity elsewhere marks the chat unread and reloads it on open.</summary>
    public void Apply(SessionSummary summary, bool isUnread)
    {
        if (summary.LastActiveAt <= LastActiveAt)
        {
            return;
        }

        LastActiveAt = summary.LastActiveAt;
        // New activity means a paused run finished.
        _pausedRunId = null;
        _agentId = summary.AgentId ?? _agentId;
        PageUrl = summary.PageUrl ?? PageUrl;
        AgentsChanged();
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

    private bool CanSend() => !IsSending && (!string.IsNullOrWhiteSpace(Draft) || Attachments.Count > 0);

    /// <summary>Files attached to the message being written; each starts uploading when added.</summary>
    public ObservableCollection<PendingAttachmentViewModel> Attachments { get; } = [];

    public bool HasAttachments => Attachments.Count > 0;

    /// <summary>Attaches picked, dropped, or pasted files, up to the per-message limit.</summary>
    public async Task AddFilesAsync(IEnumerable<Avalonia.Platform.Storage.IStorageItem> items)
    {
        foreach (var file in items.OfType<Avalonia.Platform.Storage.IStorageFile>())
        {
            if (Attachments.Count >= AttachmentPreparation.MaxPerMessage)
            {
                Error = $"Attach at most {AttachmentPreparation.MaxPerMessage} files to one message.";
                return;
            }
            var size = (long)((await file.GetBasicPropertiesAsync()).Size ?? 0);
            if (size > AttachmentPreparation.MaxBytes)
            {
                Error = $"{file.Name} is larger than {AttachmentPreparation.SizeText(AttachmentPreparation.MaxBytes)}.";
                continue;
            }
            if (AttachmentPreparation.IsImage(file.Name) && size <= AttachmentPreparation.MaxImageInMemory)
            {
                await using var read = await file.OpenReadAsync();
                using var buffer = new MemoryStream();
                await read.CopyToAsync(buffer);
                AddBytes(file.Name, buffer.ToArray());
                continue;
            }
            var name = file.Name;
            var pending = new PendingAttachmentViewModel(name, size, null);
            Attachments.Add(pending);
            pending.Start(async (progress, ct) => await _shell.Client.UploadAttachmentAsync(
                await file.OpenReadAsync(), size, name, AttachmentPreparation.MediaType(name), progress, ct));
        }
    }

    /// <summary>Attaches bytes, such as a pasted screenshot or a camera photo.</summary>
    public void AddBytes(string name, byte[] data)
    {
        if (Attachments.Count >= AttachmentPreparation.MaxPerMessage)
        {
            Error = $"Attach at most {AttachmentPreparation.MaxPerMessage} files to one message.";
            return;
        }
        var (bytes, finalName, mediaType) = AttachmentPreparation.IsImage(name)
            ? AttachmentPreparation.PrepareImage(data, name)
            : (data, name, AttachmentPreparation.MediaType(name));
        var pending = new PendingAttachmentViewModel(finalName, bytes.Length, AttachmentPreparation.IsImage(finalName) ? AttachmentPreparation.Thumbnail(bytes) : null);
        Attachments.Add(pending);
        pending.Start((progress, ct) => _shell.Client.UploadAttachmentAsync(new MemoryStream(bytes), bytes.Length, finalName, mediaType, progress, ct));
    }

    public void AddBitmap(Avalonia.Media.Imaging.Bitmap bitmap, string name)
    {
        using var png = new MemoryStream();
        bitmap.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        AddBytes(name, png.ToArray());
    }

    [RelayCommand]
    private void RemoveAttachment(PendingAttachmentViewModel attachment)
    {
        attachment.Cancel();
        Attachments.Remove(attachment);
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var text = Draft.Trim();
        var attached = Attachments.ToList();
        IsSending = true;
        if (attached.Count > 0)
        {
            // Sending waits for uploads still on their way; a failed one keeps the draft so nothing is lost.
            await Task.WhenAll(attached.Select(a => a.Upload));
            if (attached.FirstOrDefault(a => a.Id is null) is { } failed)
            {
                Error = failed.Error ?? $"{failed.Name} didn't upload. Remove it or attach it again.";
                IsSending = false;
                return;
            }
        }
        Draft = string.Empty;
        Attachments.Clear();
        var title = text.Length > 0 ? text : string.Join(", ", attached.Select(a => a.Name));
        if (Messages.Count == 0)
        {
            Title = title.Length <= MaxTitleLength ? title : title[..(MaxTitleLength - 1)] + "…";
        }
        Messages.Add(new ChatMessageViewModel(text, isUser: true) { Attachments = attached });
        NeedsInput = false;
        _shell.Touch(this);
        var sent = text.Length > 0 ? text : "Please look at the attached file(s).";
        var attachmentIds = attached.Select(a => a.Id!).ToList();

        await GuardAsync(async () =>
        {
            var target = SelectedTarget.Id is { } targetId && SelectedTarget.Online ? targetId : null;
            var reply = await FollowRunAsync(await _shell.Client.SendAsync(sent, ConversationId, _shell.DevicePayload(target), SelectedModel?.Id, ReasoningEffort, attachmentIds, _agentId));

            var isNew = ConversationId is null;
            ConversationId = reply.ConversationId ?? ConversationId;
            Messages.Add(new ChatMessageViewModel(reply.Text ?? string.Empty, isUser: false, reply.Type, reply.NeedsInput));
            NeedsInput = reply.NeedsInput;
            if (isNew && ConversationId is not null)
            {
                _shell.Promote(this);
            }
        });
        FinishRun();
    }

    /// <summary>
    /// A run that paused here needs this device again, such as a call to run or a yes to give after
    /// another device came back: carries it on in this chat.
    /// </summary>
    public async Task ResumeRunAsync(string runId)
    {
        if (IsSending || _runId == runId)
        {
            return;
        }
        IsSending = true;
        await GuardAsync(async () =>
        {
            var reply = await FollowRunAsync(await _shell.Client.GetRunStepAsync(runId));
            ConversationId = reply.ConversationId ?? ConversationId;
            Messages.Add(new ChatMessageViewModel(reply.Text ?? string.Empty, isUser: false, reply.Type, reply.NeedsInput));
            NeedsInput = reply.NeedsInput;
        });
        FinishRun();
    }

    /// <summary>A run of this chat is paused on the server, waiting on the member or another device.</summary>
    public bool IsPaused => _pausedRunId is not null;

    private string? _pausedRunId;

    // Works through a run's steps on this device until it replies or pauses.
    private async Task<ConversationReply> FollowRunAsync(ConversationReply reply)
    {
        while (reply is { Type: "tool_call" or "consent", RunId: { } runId })
        {
            _runId = runId;
            if (reply.Consent is { } consent)
            {
                var allowed = await ApproveRemoteAsync(consent);
                if (_stopping)
                {
                    return new ConversationReply("llm", "Stopped. Nothing else was done.", ConversationId, false);
                }
                reply = await _shell.Client.AnswerConsentAsync(runId, consent.CallId, allowed);
                continue;
            }
            if (reply.ToolCall is not { } call)
            {
                break;
            }
            var (status, output) = await RunDeviceToolAsync(call);
            if (_stopping)
            {
                return new ConversationReply("llm", "Stopped. Nothing else was done.", ConversationId, false);
            }
            reply = await _shell.Client.PostToolResultAsync(runId, call.CallId, status, output);
        }
        _pausedRunId = reply.Type == "waiting" ? reply.RunId ?? _runId : null;
        return reply;
    }

    private void FinishRun()
    {
        _runId = null;
        _stopping = false;
        PendingConsent = null;
        if (Error is not null)
        {
            Messages.Add(new ChatMessageViewModel(Error, isUser: false, "error"));
            Error = null;
        }

        IsSending = false;
        _ = RefreshContextAsync();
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
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            action = call.Name;
        }

        var decision = "auto";
        if (tool.NeedsConsent(call.Arguments) && IsAutomated)
        {
            // Automate mode: the member chose to let this chat act without asking each time.
            decision = "automated";
        }
        else if (tool.NeedsConsent(call.Arguments) && await IsPreApprovedAsync(call.Name, call.Arguments))
        {
            decision = "pre-approved by automation";
        }
        else if (tool.NeedsConsent(call.Arguments))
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

    // Another device will run this once the member says yes here; automate mode says yes for them.
    private async Task<bool> ApproveRemoteAsync(DeviceConsentPrompt consent)
    {
        var action = $"On {consent.DeviceName}: {consent.Action}";
        if (!IsAutomated && !await IsPreApprovedAsync(consent.Name, consent.Arguments, onThisDevice: false))
        {
            PendingConsent = new ConsentViewModel(consent.Action, consent.Arguments, $"on {consent.DeviceName}");
            var allowed = await PendingConsent.Answer;
            PendingConsent = null;
            if (!allowed)
            {
                Messages.Add(new ChatMessageViewModel($"You declined: {action}", isUser: false, "tool-declined"));
                return false;
            }
        }
        Messages.Add(new ChatMessageViewModel(action, isUser: false, "tool"));
        return true;
    }

    private static readonly HashSet<string> PageTools = ["ListPageTools", "ReadPage", "CallPageTool"];
    private AutomationInfo? _automation;

    /// <summary>
    /// In a chat an automation started, the tools and sites the member pre-approved for it run
    /// without a card, so following up ("try again") works the way the automation does. Anything
    /// else still asks.
    /// </summary>
    private async Task<bool> IsPreApprovedAsync(string tool, System.Text.Json.JsonElement arguments, bool onThisDevice = true)
    {
        if (AutomationId is null)
        {
            return false;
        }
        try
        {
            _automation ??= (await _shell.Client.GetAutomationsAsync()).FirstOrDefault(a => a.Id == AutomationId);
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            return false;
        }
        if (_automation?.DeviceTools?.Contains(tool, StringComparer.Ordinal) != true)
        {
            return false;
        }
        var sites = _automation.Sites ?? [];
        if (tool == "OpenWebPage")
        {
            return arguments.TryGetProperty("url", out var url) && url.ValueKind == System.Text.Json.JsonValueKind.String
                && LuciaMemberApp.Services.DeviceTools.Web.SiteList.Allows(sites, url.GetString()!);
        }
        // Page tools act on the open page; only this device's page can be checked here.
        return !PageTools.Contains(tool) || (onThisDevice && LuciaMemberApp.Services.DeviceTools.Web.SiteList.Allows(sites, _shell.Web.Current));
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






