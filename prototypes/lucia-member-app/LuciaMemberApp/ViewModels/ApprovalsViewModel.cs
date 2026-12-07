using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;

namespace LuciaMemberApp.ViewModels;

public partial class ApprovalsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Approvals";

    public override string Description => "Requests waiting for your decision. Approving lets them ask again and have it done once.";

    public override string IconKey => "IconShieldCheck";

    public ObservableCollection<ActionItemViewModel> Items { get; } = [];

    public bool IsEmpty => !IsBusy && Items.Count == 0;

    protected override async Task LoadAsync()
    {
        var items = await Client.GetApprovalsAsync();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(new ActionItemViewModel(item));
        }
        Changed();
    }

    [RelayCommand]
    private Task Approve(ActionItemViewModel item) => DecideAsync(item, approve: true);

    [RelayCommand]
    private Task Deny(ActionItemViewModel item) => DecideAsync(item, approve: false);

    private Task DecideAsync(ActionItemViewModel item, bool approve) => RunAsync(async () =>
    {
        await Client.DecideAsync(item.View.Id, approve);
        Items.Remove(item);
        Changed();
    });

    private void Changed()
    {
        Badge = Items.Count;
        OnPropertyChanged(nameof(IsEmpty));
    }
}
