using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Services;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// A destination in the shell's navigation. Loads its own data and reports failures in place.
/// </summary>
public abstract partial class PageViewModel(ShellViewModel shell) : ViewModelBase
{
    protected ShellViewModel Shell { get; } = shell;

    protected LuciaClient Client => Shell.Client;

    public abstract string Title { get; }

    public abstract string Description { get; }

    public abstract string IconKey { get; }

    public Geometry? Icon => Application.Current!.TryGetResource(IconKey, null, out var icon) ? icon as Geometry : null;

    public virtual bool CanRefresh => true;

    // Screen readers announce list rows by their item's text.
    public override string ToString() => Title;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    private int _badge;

    public bool HasBadge => Badge > 0;

    // Pages expose IsEmpty from IsBusy and their items; refresh it whenever loading starts or ends.
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged("IsEmpty");

    [RelayCommand]
    public Task RefreshAsync() => RunAsync(LoadAsync);

    protected abstract Task LoadAsync();

    protected async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        Error = null;
        try
        {
            await action();
        }
        catch (LuciaAuthException)
        {
            Shell.SignOut("This device is no longer signed in. Pair it again or sign in.");
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            Error = ErrorText.Describe(ex, Shell.Server);
        }
        finally
        {
            IsBusy = false;
        }
    }
}



