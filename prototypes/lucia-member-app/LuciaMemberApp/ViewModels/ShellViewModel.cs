using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;
using LuciaMemberApp.Services.DeviceTools;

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
        Pages = [Approvals, new RequestsViewModel(this), new KnowledgeViewModel(this), new UsageViewModel(this)];
        _activeConversation = new ConversationViewModel(this);
        _theme = Application.Current?.RequestedThemeVariant == ThemeVariant.Light ? "Light"
            : Application.Current?.RequestedThemeVariant == ThemeVariant.Dark ? "Dark" : "System";
        _poll = new DispatcherTimer { Interval = PollInterval };
        _poll.Tick += async (_, _) => await PollAsync();
        DevicePolicy = DevicePolicy.Load();
        DeviceTools = DeviceToolCatalog.Create(() => DevicePolicy.AppsFor(Member.Id));
    }

    public DevicePolicy DevicePolicy { get; }

    public IReadOnlyList<DeviceTool> DeviceTools { get; }

    public static string DeviceId { get; } = $"desktop-{Environment.MachineName}";

    /// <summary>The tools this member may offer Lucia from this device, as the server expects them.</summary>
    public object? DevicePayload()
    {
        var offered = DeviceTools.Where(tool => DevicePolicy.RuleFor(Member.Id, tool.Name) != DeviceToolRule.Deny).ToList();
        return offered.Count == 0 ? null : new
        {
            id = DeviceId,
            platform = DeviceToolCatalog.Platform,
            tools = offered.Select(tool => new
            {
                name = tool.Name,
                description = tool.Description,
                inputSchema = System.Text.Json.JsonDocument.Parse(tool.InputSchemaJson).RootElement,
            }),
        };
    }

    public LuciaClient Client { get; }

    public string Server { get; }

    public MemberSummary Member { get; }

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
    [NotifyPropertyChangedFor(nameof(IsPageShown), nameof(IsConversationShown))]
    private PageViewModel? _selectedPage;

    [ObservableProperty]
    private string _theme;

    public bool IsPageShown => SelectedPage is not null;

    public bool IsConversationShown => SelectedPage is null && ActiveConversation is not null;

    partial void OnSelectedConversationChanged(ConversationViewModel? value)
    {
        if (value is null)
        {
            return;
        }
        SelectedPage = null;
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
        value.RefreshCommand.Execute(null);
    }

    partial void OnThemeChanged(string value)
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
        await Task.WhenAll(Approvals.RefreshAsync(), PollAsync(), LoadModelsAsync());
        _poll.Start();
    }

    public ObservableCollection<ModelOption> Models { get; } = [];

    public bool HasModelChoice => Models.Count > 1;

    /// <summary>The model to ask; null lets the server decide. The server ignores one the member may not use.</summary>
    [ObservableProperty]
    private ModelOption? _selectedModel;

    private async Task LoadModelsAsync()
    {
        try
        {
            var models = await Client.GetModelsAsync();
            Models.Clear();
            foreach (var model in models)
            {
                Models.Add(model);
            }
            SelectedModel = models.FirstOrDefault(m => m.IsDefault) ?? models.FirstOrDefault();
            OnPropertyChanged(nameof(HasModelChoice));
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            // Older servers have no model list; the server's own choice still applies.
        }
    }

    [RelayCommand]
    private void NewChat()
    {
        SelectedPage = null;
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
            await Approvals.RefreshAsync();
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
            var isUnread = Seen.IsUnread(session.ConversationId, session.LastActiveAt);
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

        // Archived on another device: drop it unless it's open or Lucia is mid-reply.
        var listed = sessions.Select(s => s.ConversationId).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in Conversations.Where(c => c.ConversationId is { } id && !listed.Contains(id) && c != ActiveConversation && !c.IsSending).ToList())
        {
            Conversations.Remove(gone);
        }
        SortByActivity();
        OnPropertyChanged(nameof(HasConversations));
    }
}

