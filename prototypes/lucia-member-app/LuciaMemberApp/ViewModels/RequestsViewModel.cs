using System.Collections.ObjectModel;

namespace LuciaMemberApp.ViewModels;

public partial class RequestsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "My requests";

    public override string Description => "Things you asked for that needed a guardian's OK, newest first.";

    public override string IconKey => "IconListChecks";

    public ObservableCollection<ActionItemViewModel> Items { get; } = [];

    public bool IsEmpty => !IsBusy && Items.Count == 0;

    protected override async Task LoadAsync()
    {
        var items = await Client.GetRequestsAsync();
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(new ActionItemViewModel(item));
        }
        OnPropertyChanged(nameof(IsEmpty));
    }
}
