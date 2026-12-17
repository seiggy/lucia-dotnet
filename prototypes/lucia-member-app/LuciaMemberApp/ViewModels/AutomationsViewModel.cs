using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// Scheduled agent runs. Each automation runs as the member on its schedule, may change only what
/// it was allowed to, and shows up as an unread chat only when there's something to look at.
/// </summary>
public partial class AutomationsViewModel : PageViewModel
{
    private CancellationTokenSource? _preview;
    private IReadOnlyList<CapabilityInfo> _capabilities = [];
    private string? _editingId;
    private string _timeZone = DeviceIdentity.TimeZone;

    public AutomationsViewModel(ShellViewModel shell) : base(shell)
    {
        Schedule.ScheduleChanged += () => _ = PreviewAsync();
    }

    public override string Title => "Automations";

    public override string Description => "Have Lucia run a prompt on a schedule. You choose what it may change; it tells you only when something needs you.";

    public override string IconKey => "IconCalendarClock";

    public ObservableCollection<AutomationRowViewModel> Items { get; } = [];

    public bool IsEmpty => !IsBusy && Items.Count == 0 && !IsEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(EditorTitle))]
    private bool _isEditing;

    public string EditorTitle => _editingId is null ? "New automation" : "Edit automation";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _prompt = string.Empty;

    [ObservableProperty]
    private bool _enabled = true;

    public IEnumerable<CustomAgentInfo> AgentChoices => [CustomAgentInfo.None, .. Shell.Agents];

    [ObservableProperty]
    private CustomAgentInfo _agent = CustomAgentInfo.None;

    public IEnumerable<ModelOption> ModelChoices => [ModelOption.ChatDefault, .. Shell.Models];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReasoning))]
    private ModelOption _model = ModelOption.ChatDefault;

    public IReadOnlyList<ReasoningOption> ReasoningChoices => ReasoningOption.All;

    [ObservableProperty]
    private ReasoningOption _reasoning = ReasoningOption.All[0];

    public bool ShowReasoning => Model.SupportsReasoning;

    public IReadOnlyList<TimeoutOption> TimeoutChoices => TimeoutOption.All;

    /// <summary>How long a run may work; time paused waiting on you or a device doesn't count.</summary>
    [ObservableProperty]
    private TimeoutOption _timeout = TimeoutOption.For(TimeoutOption.DefaultMinutes);

    public ScheduleBuilderViewModel Schedule { get; } = new();

    /// <summary>The coming week, a tile per day.</summary>
    public ObservableCollection<ScheduleDayTileViewModel> Week { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(HasScheduleError))]
    private string? _scheduleError;

    public bool HasScheduleError => ScheduleError is not null;

    /// <summary>When it runs next, in words.</summary>
    [ObservableProperty]
    private string? _nextText;

    public string TimeZoneText => $"Times are in {_timeZone}.";

    public string TimeZone => _timeZone;

    public ObservableCollection<PermissionRowViewModel> Permissions { get; } = [];

    private static readonly HashSet<string> WebToolNames = ["OpenWebPage", "ListPageTools", "ReadPage", "CallPageTool"];

    public ObservableCollection<AutomationDeviceOption> Devices { get; } = [AutomationDeviceOption.None];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDevice), nameof(HasWebTools))]
    private AutomationDeviceOption _device = AutomationDeviceOption.None;

    public bool HasDevice => Device.Id is not null;

    /// <summary>The chosen device's tools; the automation gets only the ones turned on, without asking.</summary>
    public ObservableCollection<DeviceToolToggleViewModel> DeviceTools { get; } = [];

    public bool HasWebTools => DeviceTools.Any(t => WebToolNames.Contains(t.Name));

    /// <summary>Sites its browser may open, one per line; subdomains are included.</summary>
    [ObservableProperty]
    private string _sitesText = string.Empty;

    private IReadOnlyList<string> _savedDeviceTools = [];

    partial void OnDeviceChanged(AutomationDeviceOption value)
    {
        DeviceTools.Clear();
        foreach (var tool in value.Tools.Order(StringComparer.Ordinal))
        {
            DeviceTools.Add(new DeviceToolToggleViewModel(tool, _savedDeviceTools.Contains(tool, StringComparer.Ordinal)));
        }
        OnPropertyChanged(nameof(HasWebTools));
    }

    private void LoadDevices(IEnumerable<LinkedDeviceInfo> devices, string? savedId, IReadOnlyList<string> savedTools)
    {
        Devices.Clear();
        Devices.Add(AutomationDeviceOption.None);
        foreach (var d in devices)
        {
            Devices.Add(new AutomationDeviceOption(d.Id, d.Online ? d.Name : $"{d.Name} (offline)", d.Tools));
        }
        // A device the server hasn't heard from since it restarted keeps the tools the automation chose.
        if (savedId is not null && Devices.All(d => d.Id != savedId))
        {
            Devices.Add(new AutomationDeviceOption(savedId, $"{savedId} (not connected)", savedTools));
        }
        _savedDeviceTools = savedTools;
        Device = Devices.First(d => d.Id == savedId);
        OnDeviceChanged(Device);
    }

    private List<LinkedDeviceInfo> _linkedDevices = [];
    protected override async Task LoadAsync()
    {
        var automations = Client.GetAutomationsAsync();
        var capabilities = Client.GetCapabilitiesAsync();
        var devices = Client.GetDevicesAsync();
        await Task.WhenAll(automations, capabilities, Shell.LoadAgentsAsync());
        _capabilities = capabilities.Result;
        try
        {
            _linkedDevices = await devices;
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException)
        {
            // Older servers don't link devices; automations run without one.
            _linkedDevices = [];
        }
        Items.Clear();
        foreach (var automation in automations.Result)
        {
            Items.Add(Row(automation));
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(AgentChoices));
        OnPropertyChanged(nameof(ModelChoices));
    }

    private AutomationRowViewModel Row(AutomationInfo automation)
    {
        var builder = new ScheduleBuilderViewModel();
        builder.Load(automation.Cron);
        return new AutomationRowViewModel(automation, builder.IsCustom ? automation.Cron : builder.Summary);
    }

    [RelayCommand]
    private void New() => Open(null);

    [RelayCommand]
    private void Edit(AutomationRowViewModel row) => Open(row.Automation);

    private void Open(AutomationInfo? automation)
    {
        _editingId = automation?.Id;
        _timeZone = automation?.TimeZone ?? DeviceIdentity.TimeZone;
        Name = automation?.Name ?? string.Empty;
        Prompt = automation?.Prompt ?? string.Empty;
        Enabled = automation?.Enabled ?? true;
        Agent = Shell.Agents.FirstOrDefault(a => a.Id == automation?.AgentId) ?? CustomAgentInfo.None;
        Model = Shell.Models.FirstOrDefault(m => m.Id == automation?.ModelProviderId) ?? ModelOption.ChatDefault;
        Reasoning = ReasoningOption.All.FirstOrDefault(r => r.Value == automation?.Reasoning) ?? ReasoningOption.All[0];
        Timeout = TimeoutOption.For(automation is null ? TimeoutOption.DefaultMinutes : automation.TimeoutMinutes);
        Schedule.Load(automation?.Cron ?? "0 7 * * 1-5");
        LoadDevices(_linkedDevices, automation?.DeviceId, automation?.DeviceTools ?? []);
        SitesText = string.Join(Environment.NewLine, automation?.Sites ?? []);

        Permissions.Clear();
        var allowed = automation?.Allowed ?? [];
        var blocked = automation?.Blocked ?? [];
        // Ids the server no longer lists (a removed agent, a tool name) stay as they were.
        var known = _capabilities.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var capabilities = _capabilities.Concat(allowed.Concat(blocked).Where(id => !known.Contains(id)).Distinct(StringComparer.OrdinalIgnoreCase).Select(id => new CapabilityInfo(id, id, null)));
        foreach (var capability in capabilities)
        {
            var mode = blocked.Contains(capability.Id, StringComparer.OrdinalIgnoreCase) ? PermissionRowViewModel.Block
                : allowed.Contains(capability.Id, StringComparer.OrdinalIgnoreCase) ? PermissionRowViewModel.Allow
                : PermissionRowViewModel.Look;
            Permissions.Add(new PermissionRowViewModel(capability, mode));
        }

        IsEditing = true;
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(TimeZoneText));
        OnPropertyChanged(nameof(TimeZone));
    }

    [RelayCommand]
    private void Cancel() => IsEditing = false;

    private bool CanSave() => Name.Trim().Length is > 0 and <= 60 && Prompt.Trim().Length > 0 && ScheduleError is null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task Save() => RunAsync(async () =>
    {
        await Client.SaveAutomationAsync(_editingId, new
        {
            name = Name,
            prompt = Prompt,
            cron = Schedule.Cron,
            timeZone = _timeZone,
            enabled = Enabled,
            agentId = Agent.Id.Length == 0 ? null : Agent.Id,
            modelProviderId = Model.Id.Length == 0 ? null : Model.Id,
            reasoning = ShowReasoning ? Reasoning.Value : null,
            allowed = Permissions.Where(p => p.IsAllow).Select(p => p.Capability.Id),
            blocked = Permissions.Where(p => p.IsBlock).Select(p => p.Capability.Id),
            deviceId = Device.Id,
            deviceTools = DeviceTools.Where(t => t.IsOn).Select(t => t.Name),
            sites = SitesText.Split([',', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries),
            timeoutMinutes = Timeout.Minutes,
        });
        IsEditing = false;
        await LoadAsync();
    });

    [RelayCommand]
    private Task Toggle(AutomationRowViewModel row) => RunAsync(async () =>
    {
        var a = row.Automation;
        await Client.SaveAutomationAsync(a.Id, new
        {
            name = a.Name,
            prompt = a.Prompt,
            cron = a.Cron,
            timeZone = a.TimeZone,
            enabled = !a.Enabled,
            agentId = a.AgentId,
            modelProviderId = a.ModelProviderId,
            reasoning = a.Reasoning,
            allowed = a.Allowed,
            blocked = a.Blocked,
            deviceId = a.DeviceId,
            deviceTools = a.DeviceTools ?? [],
            sites = a.Sites ?? [],
            timeoutMinutes = a.TimeoutMinutes,
        });
        await LoadAsync();
    });

    [RelayCommand]
    private Task Delete(AutomationRowViewModel row) => RunAsync(async () =>
    {
        await Client.DeleteAutomationAsync(row.Automation.Id);
        await LoadAsync();
    });

    [RelayCommand]
    private async Task RunNow(AutomationRowViewModel row)
    {
        row.IsRunning = true;
        AutomationRunInfo? run = null;
        await RunAsync(async () =>
        {
            run = await Client.RunAutomationAsync(row.Automation.Id);
            await LoadAsync();
        });
        row.IsRunning = false;
        if (run is { Status: not "quiet", ConversationId: { } conversationId })
        {
            await OpenRunAsync(conversationId);
        }
    }

    [RelayCommand]
    private Task OpenLastRun(AutomationRowViewModel row) =>
        row.LastRun?.ConversationId is { } id ? OpenRunAsync(id) : Task.CompletedTask;

    private async Task OpenRunAsync(string conversationId)
    {
        await Shell.RefreshSessionsAsync();
        Shell.OpenChat(conversationId);
    }

    // Asks the server when the schedule runs next, after typing settles.
    private async Task PreviewAsync()
    {
        _preview?.Cancel();
        var cts = _preview = new CancellationTokenSource();
        try
        {
            await Task.Delay(350, cts.Token);
            var preview = await Client.PreviewScheduleAsync(Schedule.Cron, _timeZone, cts.Token);
            Week.Clear();
            var today = preview.Days?.FirstOrDefault()?.Date ?? DateOnly.FromDateTime(DateTime.Today);
            foreach (var day in preview.Days ?? [])
            {
                Week.Add(new ScheduleDayTileViewModel(day, today));
            }
            NextText = preview.Next.Count == 0 ? null : $"Next run {preview.Next[0].ToLocalTime().ToString("dddd, MMM d 'at' h:mm tt", CultureInfo.CurrentCulture)}";
            ScheduleError = preview.Next.Count == 0 ? "That schedule never runs." : null;
        }
        catch (OperationCanceledException)
        {
            // A newer change replaced this preview.
        }
        catch (LuciaApiException ex)
        {
            Week.Clear();
            NextText = null;
            ScheduleError = ex.Message;
        }
        catch (HttpRequestException)
        {
            // Offline; saving reports the problem if there is one.
        }
    }


}
