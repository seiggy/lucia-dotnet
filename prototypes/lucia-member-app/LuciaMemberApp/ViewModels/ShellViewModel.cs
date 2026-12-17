using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;
using LuciaMemberApp.Services.DeviceTools;
using LuciaMemberApp.Services.DeviceTools.Mcp;
using LuciaMemberApp.Services.DeviceTools.Skills;
using LuciaMemberApp.Services.DeviceTools.Web;
using LuciaMemberApp.Services.Sandbox;
using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// Signed-in shell: a chat list on the left (new chat, then recent chats by last activity)
/// plus a few member pages. Exactly one of a chat or a page fills the main area.
/// </summary>
public partial class ShellViewModel : ViewModelBase
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _poll;

    public ShellViewModel(MainViewModel main, SavedCredentials credentials, LuciaClient client, MemberSummary member)
    {
        _main = main;
        Client = client;
        Server = credentials.Server;
        Member = member;
        SignInMethod = credentials.ApiKey is not null ? "Paired device" : "Single sign-on";
        Approvals = new ApprovalsViewModel(this);
        Pages = [Approvals, new MeetingsViewModel(this), new AgentsViewModel(this), new AutomationsViewModel(this), new ToolsViewModel(this), new RequestsViewModel(this), new KnowledgeViewModel(this), new UsageViewModel(this)];
        _activeConversation = new ConversationViewModel(this);
        Shells = new ShellChoice(AppSettings);
        Sandboxes = new SandboxChoice(AppSettings) { ServerAvailable = member.CodeExecution?.ServerSandbox ?? false };
        FinalPass = new LuciaMemberApp.Services.Meetings.AudioCppFinalPass(AppSettings);
        Updates = new LuciaMemberApp.Services.Updates.AppUpdater(credentials.Server);
        Settings = new SettingsViewModel(this);
        Link = new DeviceLink(this);
        DeviceTargets.Add(ThisDevice);
        _theme = AppSettings.Theme;
        ApplyTheme(_theme);
        _poll = new DispatcherTimer { Interval = PollInterval };
        _poll.Tick += async (_, _) => await PollAsync();
        DevicePolicy = DevicePolicy.Load();
        _computerTools = DeviceToolCatalog.Create(() => DevicePolicy.AppsFor(Member.Id));
        Web.OpenRequested += uri =>
        {
            BrowserAddress = uri.ToString();
            IsBrowserOpen = true;
        };
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Stops the MCP servers this app started, so none outlive it.
            desktop.Exit += (_, _) =>
            {
                Link.Stop();
                Task.WhenAll(Mcp.DisposeAsync().AsTask(), Sandboxes.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(5));
            };
        }
    }

    private readonly IReadOnlyList<DeviceTool> _computerTools;

    public McpHub Mcp { get; } = new();

    public AppSettings AppSettings { get; } = AppSettings.Load();

    public ShellChoice Shells { get; }

    public SandboxChoice Sandboxes { get; }

    public LuciaMemberApp.Services.Updates.AppUpdater Updates { get; } = null!;

    public LuciaMemberApp.Services.Meetings.AudioCppFinalPass FinalPass { get; private set; } = null!;

    /// <summary>An administrator lets this member run code directly on their devices (a shell, skill scripts).</summary>
    // Servers from before code-execution controls don't say; administrators were always allowed.
    public bool HostCodeAllowed => Member.CodeExecution?.HostAllowed ?? Member.Role == "Administrator";

    public IReadOnlyList<string> SandboxDomains => Member.CodeExecution?.SandboxAllowedDomains ?? [];

    public SettingsViewModel Settings { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage), nameof(IsPageShown), nameof(IsConversationShown))]
    private bool _isSettingsShown;

    /// <summary>The page in the main area: a rail page, or Settings.</summary>
    public PageViewModel? CurrentPage => IsSettingsShown ? Settings : SelectedPage;

    [RelayCommand]
    private void OpenSettings()
    {
        SelectedConversation = null;
        SelectedPage = null;
        IsSettingsShown = true;
        Settings.RefreshCommand.Execute(null);
    }

    public WebBridge Web { get; } = new();

    [ObservableProperty]
    private bool _isBrowserOpen;

    [ObservableProperty]
    private string _browserAddress = string.Empty;

    [RelayCommand]
    private void CloseBrowser() => IsBrowserOpen = false;

    /// <summary>Opens a page in the browser panel, such as one a chat opened on another device.</summary>
    public void OpenPage(string url)
    {
        BrowserAddress = url;
        IsBrowserOpen = true;
        GoCommand.Execute(null);
    }

    [ObservableProperty]
    private string? _browserError;

    [RelayCommand]
    private async Task GoAsync()
    {
        var address = BrowserAddress.Trim();
        if (address.Length == 0)
        {
            return;
        }
        BrowserError = null;
        try
        {
            await Web.OpenAsync(address.Contains("://", StringComparison.Ordinal) ? address : $"https://{address}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            BrowserError = ex.Message;
        }
    }

    public DevicePolicy DevicePolicy { get; }

    /// <summary>
    /// Computer use, skills, MCP, and the in-app browser. Rebuilt on each read so a skill dropped
    /// into a folder or a server turned on works on the next message.
    /// </summary>
    // A phone offers only its own sensor tools; the Windows phone preview offers none.
    public IReadOnlyList<DeviceTool> DeviceTools => OperatingSystem.IsIOS() || DeviceIdentity.IsPhonePreview ? _computerTools :
        [
            .. _computerTools,
            .. HostCodeAllowed ? ShellTools.Create(Shells) : [],
            .. SkillTools.Create(SkillCatalog.Load(), Shells, HostCodeAllowed),
            .. SandboxTools.Create(Sandboxes.Current, () => SandboxDomains),
            .. McpTools.Create(Mcp),
            .. WebTools.Create(Web),
        ];

    public static string DeviceId => DeviceIdentity.Id;

    /// <summary>What the member's other devices call this one.</summary>
    public string DeviceName
    {
        get => !DeviceIdentity.IsPhonePreview && AppSettings.DeviceName is { Length: > 0 } name ? name : DeviceIdentity.DefaultName;
        set
        {
            AppSettings.DeviceName = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            AppSettings.Save();
            OnPropertyChanged();
        }
    }

    public DeviceLink Link { get; }

    private PhoneShellViewModel? _phone;

    /// <summary>The phone layout's navigation, created when a phone shows this shell.</summary>
    public PhoneShellViewModel Phone => _phone ??= new PhoneShellViewModel(this);

    /// <summary>The latest thing another device asked this one to do, shown so nothing happens unseen.</summary>
    [ObservableProperty]
    private string? _lastRemoteAction;

    private static readonly DeviceTargetOption ThisDevice = new(null, "This device", DeviceIdentity.Platform, true);

    /// <summary>This device first, then the member's other devices with Lucia open.</summary>
    public ObservableCollection<DeviceTargetOption> DeviceTargets { get; } = [];

    public bool HasOtherDevices => DeviceTargets.Count > 1;

    private IReadOnlyList<object> OfferedTools() => DeviceTools
        .Where(tool => DevicePolicy.RuleFor(Member.Id, tool.Name) != DeviceToolRule.Deny)
        .Select(tool => (object)new
        {
            name = tool.Name,
            description = tool.Description,
            inputSchema = System.Text.Json.JsonDocument.Parse(tool.InputSchemaJson).RootElement,
        })
        .ToList();

    private string? ShellLabel => !OperatingSystem.IsIOS() && HostCodeAllowed && Shells.Current is { } shell ? $"{shell.Name} ({shell.Language})" : null;

    /// <summary>
    /// The tools this member may offer Lucia from this device, as the server expects them, plus the
    /// other device whose tools this chat should also use.
    /// </summary>
    public object? DevicePayload(string? targetDeviceId = null)
    {
        var offered = OfferedTools();
        return offered.Count == 0 && targetDeviceId is null ? null : new
        {
            id = DeviceId,
            name = DeviceName,
            targetDeviceId,
            platform = DeviceToolCatalog.Platform,
            shell = ShellLabel,
            tools = offered,
        };
    }

    /// <summary>What the member's other devices may ask this one to do.</summary>
    public object LinkRegistration() => new
    {
        name = DeviceName,
        platform = DeviceToolCatalog.Platform,
        shell = ShellLabel,
        tools = OfferedTools(),
    };

    public ConversationViewModel? FindConversation(string? conversationId) =>
        conversationId is null ? null
        : ActiveConversation?.ConversationId == conversationId ? ActiveConversation
        : Conversations.FirstOrDefault(c => c.ConversationId == conversationId);

    private bool _refreshing;

    /// <summary>Refreshes chats now, such as when another device changed one.</summary>
    public async Task RefreshSessionsAsync()
    {
        if (_refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            await PollAsync();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task RefreshDevicesAsync()
    {
        try
        {
            var others = (await Client.GetDevicesAsync()).Where(d => d.Id != DeviceId)
                .Select(d => new DeviceTargetOption(d.Id, d.Name, d.Platform, d.Online)).ToList();
            if (others.SequenceEqual(DeviceTargets.Skip(1)))
            {
                return;
            }
            while (DeviceTargets.Count > 1)
            {
                DeviceTargets.RemoveAt(1);
            }
            foreach (var other in others)
            {
                DeviceTargets.Add(other);
            }
            OnPropertyChanged(nameof(HasOtherDevices));
            ActiveConversation?.TargetsChanged();
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Older servers can't link devices; this device stays the only target.
        }
    }

    public LuciaClient Client { get; }

    public string Server { get; }

    public MemberSummary Member { get; private set; }

    /// <summary>Re-reads what an administrator allows, so changes in the portal apply without signing in again.</summary>
    public async Task RefreshMemberAsync()
    {
        try
        {
            Member = await Client.GetMeAsync();
            Sandboxes.ServerAvailable = Member.CodeExecution?.ServerSandbox ?? false;
            OnPropertyChanged(nameof(Member));
            OnPropertyChanged(nameof(HostCodeAllowed));
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Keep what we had; the next refresh tries again.
        }
    }

    public SeenStore Seen { get; } = SeenStore.Load();

    public string MemberName => Member.DisplayName ?? "Family member";

    public string MemberInitial => MemberName[..1].ToUpperInvariant();

    public string MemberDetail => $"{Member.Role ?? "Member"} · {SignInMethod}";

    public string SignInMethod { get; }

    public ApprovalsViewModel Approvals { get; }

    public IReadOnlyList<PageViewModel> Pages { get; }

    public ObservableCollection<ConversationViewModel> Conversations { get; } = [];

    public bool HasConversations => Conversations.Count > 0;

    /// <summary>The chat in the main area: a recent chat, or an unsent new chat that isn't listed yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConversationShown))]
    private ConversationViewModel? _activeConversation;

    [ObservableProperty]
    private ConversationViewModel? _selectedConversation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageShown), nameof(IsConversationShown), nameof(CurrentPage))]
    private PageViewModel? _selectedPage;

    [ObservableProperty]
    private string _theme;

    public bool IsPageShown => CurrentPage is not null;

    public bool IsConversationShown => CurrentPage is null && ActiveConversation is not null;

    partial void OnSelectedConversationChanged(ConversationViewModel? value)
    {
        if (value is null)
        {
            return;
        }
        SelectedPage = null;
        IsSettingsShown = false;
        ActiveConversation = value;
        _ = value.OpenAsync();
    }

    partial void OnSelectedPageChanged(PageViewModel? value)
    {
        if (value is null)
        {
            return;
        }
        SelectedConversation = null;
        IsSettingsShown = false;
        value.RefreshCommand.Execute(null);
    }

    partial void OnThemeChanged(string value)
    {
        AppSettings.Theme = value;
        AppSettings.Save();
        ApplyTheme(value);
    }

    private static void ApplyTheme(string value)
    {
        Application.Current!.RequestedThemeVariant = value switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    public async Task StartAsync()
    {
        if (!OperatingSystem.IsIOS())
        {
            Updates.Start();
        }
        Link.Start();
        // An iPhone can't start processes, so it has no local sandboxes to look for.
        await Task.WhenAll(Approvals.RefreshAsync(), PollAsync(), LoadModelsAsync(), LoadAgentsAsync(), OperatingSystem.IsIOS() ? Task.CompletedTask : Sandboxes.DetectAsync(), RefreshMemberAsync());
        _poll.Start();
    }

    public ObservableCollection<ModelOption> Models { get; } = [];

    public bool HasModelChoice => Models.Count > 1;

    /// <summary>
    /// The model new chats start with, saved on this device; null lets the server decide. Each chat
    /// can switch its own. The server ignores a model the member may not use.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultSupportsReasoning))]
    private ModelOption? _defaultModel;

    public IReadOnlyList<ReasoningOption> ReasoningOptions => ReasoningOption.All;

    /// <summary>How hard new chats' model thinks; only offered for models an administrator marked as supporting it.</summary>
    [ObservableProperty]
    private ReasoningOption _defaultReasoning = ReasoningOption.All[0];

    public bool DefaultSupportsReasoning => DefaultModel?.SupportsReasoning == true;

    private bool _loadingModels;

    partial void OnDefaultModelChanged(ModelOption? value)
    {
        // Reloading the list clears the picker for a moment; that isn't the member's choice.
        if (_loadingModels || value is null)
        {
            return;
        }
        AppSettings.DefaultModelId = value.Id;
        AppSettings.Save();
    }

    partial void OnDefaultReasoningChanged(ReasoningOption value)
    {
        if (_loadingModels || value is null)
        {
            return;
        }
        AppSettings.DefaultReasoning = value.Value;
        AppSettings.Save();
    }

    private async Task LoadModelsAsync()
    {
        try
        {
            var models = await Client.GetModelsAsync();
            _loadingModels = true;
            Models.Clear();
            foreach (var model in models)
            {
                Models.Add(model);
            }
            // The saved default if the member may still use it, else the server's.
            DefaultModel = models.FirstOrDefault(m => m.Id == AppSettings.DefaultModelId)
                ?? models.FirstOrDefault(m => m.IsDefault) ?? models.FirstOrDefault();
            DefaultReasoning = ReasoningOption.All.FirstOrDefault(r => r.Value == AppSettings.DefaultReasoning) ?? ReasoningOption.All[0];
            OnPropertyChanged(nameof(HasModelChoice));
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Older servers have no model list; the server's own choice still applies.
        }
        finally
        {
            _loadingModels = false;
        }
    }
    /// <summary>The member's custom agents and the family's shared ones.</summary>
    public ObservableCollection<CustomAgentInfo> Agents { get; } = [];

    public bool HasAgents => Agents.Count > 0;

    /// <summary>Re-reads the agent list, such as after the member saved one.</summary>
    public async Task LoadAgentsAsync()
    {
        try
        {
            SetAgents(await Client.GetAgentsAsync());
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Older servers have no custom agents; chats use Lucia on its own.
        }
    }

    public void SetAgents(IEnumerable<CustomAgentInfo> agents)
    {
        Agents.Clear();
        foreach (var agent in agents)
        {
            Agents.Add(agent);
        }
        OnPropertyChanged(nameof(HasAgents));
        foreach (var conversation in Conversations.Append(ActiveConversation).OfType<ConversationViewModel>())
        {
            conversation.AgentsChanged();
        }
    }

    /// <summary>Opens a new chat that uses the agent.</summary>
    public void StartChat(CustomAgentInfo agent)
    {
        NewChat();
        ActiveConversation?.ChooseAgent(agent);
    }

    /// <summary>Opens a listed chat, such as an automation's run.</summary>
    public void OpenChat(string conversationId)
    {
        if (Conversations.FirstOrDefault(c => c.ConversationId == conversationId) is { } conversation)
        {
            SelectedConversation = conversation;
        }
    }

    [RelayCommand]
    private void NewChat()
    {
        SelectedPage = null;
        IsSettingsShown = false;
        SelectedConversation = null;
        // Reuse an untouched new chat instead of stacking empty ones.
        if (ActiveConversation is not { ConversationId: null, Messages.Count: 0 })
        {
            ActiveConversation = new ConversationViewModel(this);
        }
        OnPropertyChanged(nameof(IsConversationShown));
    }

    /// <summary>A new chat got its ID from Lucia's first reply: list it, replacing any copy a refresh already added.</summary>
    public void Promote(ConversationViewModel conversation)
    {
        if (Conversations.FirstOrDefault(c => c != conversation && c.ConversationId == conversation.ConversationId) is { } copy)
        {
            Conversations.Remove(copy);
        }
        if (!Conversations.Contains(conversation))
        {
            Conversations.Insert(0, conversation);
            OnPropertyChanged(nameof(HasConversations));
        }
        if (ActiveConversation == conversation && SelectedPage is null)
        {
            SelectedConversation = conversation;
        }
    }

    /// <summary>Keeps the list ordered by last activity; a chat Lucia is working on counts as newest.</summary>
    public void Touch(ConversationViewModel conversation) => SortByActivity();

    private void SortByActivity()
    {
        var ordered = Conversations.OrderByDescending(c => c.IsSending ? DateTime.MaxValue : c.LastActiveAt.ToUniversalTime()).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var from = Conversations.IndexOf(ordered[i]);
            if (from != i)
            {
                Conversations.Move(from, i);
            }
        }
    }

    public ObservableCollection<ConversationViewModel> ArchivedConversations { get; } = [];

    [ObservableProperty]
    private bool _showArchived;

    partial void OnShowArchivedChanged(bool value)
    {
        if (value)
        {
            _ = LoadArchivedAsync();
        }
    }

    private async Task LoadArchivedAsync()
    {
        try
        {
            var archived = await Client.GetSessionsAsync(archived: true);
            ArchivedConversations.Clear();
            foreach (var session in archived)
            {
                ArchivedConversations.Add(new ConversationViewModel(this, session) { IsArchived = true });
            }
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // The list stays as it was; the member can toggle again.
        }
    }

    [RelayCommand]
    private async Task ToggleArchiveAsync(ConversationViewModel conversation)
    {
        if (conversation.ConversationId is not { } id)
        {
            return;
        }
        try
        {
            if (conversation.IsArchived)
            {
                await Client.UnarchiveSessionAsync(id);
                ArchivedConversations.Remove(conversation);
                conversation.IsArchived = false;
                Conversations.Add(conversation);
                SortByActivity();
            }
            else
            {
                await Client.ArchiveSessionAsync(id);
                Conversations.Remove(conversation);
                conversation.IsArchived = true;
                if (ShowArchived)
                {
                    ArchivedConversations.Insert(0, conversation);
                }
                if (ActiveConversation == conversation)
                {
                    NewChat();
                }
            }
            OnPropertyChanged(nameof(HasConversations));
        }
        catch (LuciaAuthException ex)
        {
            SignOut(ex.Message);
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Nothing changed on the server, so nothing changes here.
        }
    }

    [RelayCommand]
    private void SetTheme(string theme) => Theme = theme;

    [RelayCommand]
    public void SignOut(string? message = null)
    {
        _poll.Stop();
        Link.Stop();
        _ = Mcp.DisposeAsync();
        CredentialStore.Clear();
        SeenStore.Clear();
        _main.ShowSignIn(message);
    }

    // Picks up conversations from other devices and activity that happened while this chat wasn't open.
    private async Task PollAsync()
    {
        List<SessionSummary> sessions;
        try
        {
            sessions = await Client.GetSessionsAsync();
            await Task.WhenAll(Approvals.RefreshAsync(), RefreshDevicesAsync());
        }
        catch (LuciaAuthException ex)
        {
            SignOut(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Offline or the server is restarting; the next tick tries again.
            return;
        }

        foreach (var session in sessions.OrderBy(s => s.LastActiveAt))
        {
            var isUnread = session.Unread || Seen.IsUnread(session.ConversationId, session.LastActiveAt);
            var existing = Conversations.FirstOrDefault(c => c.ConversationId == session.ConversationId);
            if (existing is null)
            {
                Conversations.Add(new ConversationViewModel(this, session) { HasUnread = isUnread });
            }
            else if (!existing.IsSending)
            {
                existing.Apply(session, isUnread);
            }

            if (Seen.IsFirstRun)
            {
                Seen.MarkSeen(session.ConversationId, session.LastActiveAt);
            }
        }

        // Archived on another device: drop it unless it's open, Lucia is mid-reply, or its run is paused (it has no history yet).
        var listed = sessions.Select(s => s.ConversationId).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in Conversations.Where(c => c.ConversationId is { } id && !listed.Contains(id) && c != ActiveConversation && !c.IsSending && !c.IsPaused).ToList())
        {
            Conversations.Remove(gone);
        }
        SortByActivity();
        OnPropertyChanged(nameof(HasConversations));
    }
}

