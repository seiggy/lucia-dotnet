using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

public partial class KnowledgeViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Knowledge";

    public override string Description => "What Lucia remembers about you. Forget anything you don't want it to keep.";

    public override string IconKey => "IconBrain";

    public ObservableCollection<KnowledgeEntry> Items { get; } = [];

    public bool IsEmpty => !IsBusy && Items.Count == 0;

    public string EmptyText => string.IsNullOrWhiteSpace(Query)
        ? "Nothing saved yet. Ask Lucia to remember something, here or by voice, like \"remember I take my coffee black\". To share memories between voice and this app, ask an administrator to link your voice profile under Family."
        : $"Nothing matches \"{Query}\".";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private string _query = string.Empty;

    protected override async Task LoadAsync()
    {
        var items = await Client.GetKnowledgeAsync(Query);
        Items.Clear();
        foreach (var item in items.OrderBy(i => i.Key, StringComparer.OrdinalIgnoreCase))
        {
            Items.Add(item);
        }
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private Task Forget(KnowledgeEntry entry) => RunAsync(async () =>
    {
        await Client.ForgetAsync(entry);
        Items.Remove(entry);
        OnPropertyChanged(nameof(IsEmpty));
    });
}
