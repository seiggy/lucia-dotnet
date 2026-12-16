using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// Root of the window: the sign-in screen until a credential works, then the member shell.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    private ViewModelBase _content;

    public MainViewModel(string? pairingUri = null)
    {
        var signIn = new SignInViewModel(this);
        if (pairingUri is not null)
        {
            signIn.Code = pairingUri;
        }
        _content = signIn;

        if (pairingUri is null && CredentialStore.Load() is { } saved)
        {
            _ = ResumeAsync(saved, signIn);
        }
    }

    public ILauncher? Launcher { get; set; }

    public async Task ShowShellAsync(SavedCredentials credentials)
    {
        var client = new LuciaClient(credentials);
        var member = await client.GetMeAsync();
        var shell = new ShellViewModel(this, credentials, client, member);
        Content = shell;
        await shell.StartAsync();
    }

    /// <summary>A lucia://pair link opened the app: fill in the pairing form if it's showing.</summary>
    public void OfferPairing(string pairingUri)
    {
        if (Content is SignInViewModel signIn)
        {
            signIn.Code = pairingUri;
        }
    }

    public void ShowSignIn(string? message)
    {
        Content = new SignInViewModel(this) { Error = message };
    }

    private async Task ResumeAsync(SavedCredentials saved, SignInViewModel signIn)
    {
        signIn.Server = saved.Server;
        signIn.IsBusy = true;
        try
        {
            await ShowShellAsync(saved);
        }
        catch (LuciaAuthException ex)
        {
            CredentialStore.Clear();
            signIn.Error = ex.Message;
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException)
        {
            signIn.Error = ErrorText.Describe(ex, saved.Server);
        }
        finally
        {
            signIn.IsBusy = false;
        }
    }
}
