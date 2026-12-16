using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// The member's custom agents: instructions Lucia follows on top of its own, saved to start chats with.
/// Shared agents come from other family members and can only be used, not changed.
/// </summary>
public partial class AgentsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public const int MaxInstructions = 8_000;

    public override string Title => "Agents";

    public override string Description => "Save instructions as an agent, then start chats with it. Lucia's own rules and your permissions still apply.";

    public override string IconKey => "IconBot";

    public ObservableCollection<AgentRowViewModel> Items { get; } = [];

    public bool IsEmpty => !IsBusy && Items.Count == 0 && !IsEditing;

    public IEnumerable<ModelOption> ModelChoices => [ModelOption.ChatDefault, .. Shell.Models];

    public IReadOnlyList<ReasoningOption> ReasoningChoices => ReasoningOption.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(EditorTitle))]
    private bool _isEditing;

    private string? _editingId;

    public string EditorTitle => _editingId is null ? "New agent" : "Edit agent";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(InstructionsCount))]
    private string _instructions = string.Empty;

    public string InstructionsCount => $"{Instructions.Length:N0} / {MaxInstructions:N0}";

    [ObservableProperty]
    private bool _shared;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReasoning))]
    private ModelOption _model = ModelOption.ChatDefault;

    [ObservableProperty]
    private ReasoningOption _reasoning = ReasoningOption.All[0];

    public bool ShowReasoning => Model.SupportsReasoning;

    protected override async Task LoadAsync()
    {
        var agents = await Client.GetAgentsAsync();
        Shell.SetAgents(agents);
        Items.Clear();
        foreach (var agent in agents)
        {
            Items.Add(new AgentRowViewModel(agent, agent.OwnerId == Shell.Member.Id));
        }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ModelChoices));
    }

    [RelayCommand]
    private void New() => Open(null);

    [RelayCommand]
    private void Edit(AgentRowViewModel row) => Open(row.Agent);

    private void Open(CustomAgentInfo? agent)
    {
        _editingId = agent?.Id;
        Name = agent?.Name ?? string.Empty;
        Summary = agent?.Description ?? string.Empty;
        Instructions = agent?.Instructions ?? string.Empty;
        Shared = agent?.Shared ?? false;
        Model = Shell.Models.FirstOrDefault(m => m.Id == agent?.ModelProviderId) ?? ModelOption.ChatDefault;
        Reasoning = ReasoningOption.All.FirstOrDefault(r => r.Value == agent?.ReasoningEffort) ?? ReasoningOption.All[0];
        IsEditing = true;
        OnPropertyChanged(nameof(EditorTitle));
    }

    [RelayCommand]
    private void Cancel() => IsEditing = false;

    private bool CanSave() => Name.Trim().Length is > 0 and <= 60 && Instructions.Trim().Length is > 0 and <= MaxInstructions;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task Save() => RunAsync(async () =>
    {
        await Client.SaveAgentAsync(_editingId, new
        {
            name = Name,
            description = Summary,
            instructions = Instructions,
            shared = Shared,
            modelProviderId = Model.Id.Length == 0 ? null : Model.Id,
            reasoningEffort = ShowReasoning ? Reasoning.Value : null,
        });
        IsEditing = false;
        await LoadAsync();
    });

    [RelayCommand]
    private Task Delete(AgentRowViewModel row) => RunAsync(async () =>
    {
        await Client.DeleteAgentAsync(row.Agent.Id);
        await LoadAsync();
    });

    [RelayCommand]
    private void Chat(AgentRowViewModel row) => Shell.StartChat(row.Agent);
}
