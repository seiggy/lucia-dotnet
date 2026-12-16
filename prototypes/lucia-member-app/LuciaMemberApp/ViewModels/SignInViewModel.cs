using System.Web;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Models;
using LuciaMemberApp.Services;

namespace LuciaMemberApp.ViewModels;

public partial class SignInViewModel(MainViewModel main) : ViewModelBase
{
    public bool CanUseSingleSignOn => !OperatingSystem.IsIOS();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PairCommand), nameof(SingleSignOnCommand))]
    private string _server = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PairCommand))]
    private string _code = string.Empty;

    [ObservableProperty]
    private string _deviceName = $"{Environment.UserName}'s {DeviceKind()}";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PairCommand), nameof(SingleSignOnCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string? _status;

    // Accept the whole QR payload (lucia://pair?server=...&code=...) pasted into the code field.
    partial void OnCodeChanged(string value)
    {
        if (!value.StartsWith("lucia://pair", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
        {
            return;
        }

        var query = HttpUtility.ParseQueryString(uri.Query);
        if (query["server"] is { } server)
        {
            Server = server;
        }
        if (query["code"] is { } code)
        {
            Code = code;
        }
    }

    private bool CanPair() => !IsBusy && !string.IsNullOrWhiteSpace(Server) && !string.IsNullOrWhiteSpace(Code);

    private bool CanSignOn() => !IsBusy && !string.IsNullOrWhiteSpace(Server);

    [RelayCommand(CanExecute = nameof(CanPair))]
    private Task PairAsync() => RunAsync("Pairing this device…", async () =>
    {
        var server = NormalizedServer();
        var result = await LuciaClient.RedeemAsync(server, Code.Trim(), DeviceName);
        await CompleteAsync(new SavedCredentials(server, result.ApiKey, null));
    });

    [RelayCommand(CanExecute = nameof(CanSignOn))]
    private Task SingleSignOnAsync() => RunAsync("Finish signing in in your browser…", async () =>
    {
        var server = NormalizedServer();
        var settings = await LuciaClient.GetOidcAppAsync(server)
            ?? throw new LuciaApiException("Single sign-on isn't set up on this server. Pair with a code instead.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var token = await OidcLoopbackSignIn.SignInAsync(settings, OpenAsync, timeout.Token);
        await CompleteAsync(new SavedCredentials(server, null, token));
    });

    private async Task CompleteAsync(SavedCredentials credentials)
    {
        await main.ShowShellAsync(credentials);
        CredentialStore.Save(credentials);
    }

    private async Task OpenAsync(Uri uri)
    {
        if (main.Launcher is null || !await main.Launcher.LaunchUriAsync(uri))
        {
            throw new LuciaApiException("Couldn't open a browser for single sign-on.");
        }
    }

    private async Task RunAsync(string status, Func<Task> action)
    {
        IsBusy = true;
        Error = null;
        Status = status;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is LuciaApiException or HttpRequestException or TaskCanceledException or OperationCanceledException or UriFormatException)
        {
            Error = ex is UriFormatException
                ? "Enter the server address shown with the pairing code, like http://lucia.local:7233."
                : ex is OperationCanceledException and not TaskCanceledException
                    ? "Sign-in timed out. Try again."
                    : ErrorText.Describe(ex, Server);
        }
        finally
        {
            IsBusy = false;
            Status = null;
        }
    }

    private string NormalizedServer()
    {
        var server = Server.Trim();
        if (!server.Contains("://", StringComparison.Ordinal))
        {
            server = "http://" + server;
        }
        return new Uri(server).GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private static string DeviceKind() =>
        OperatingSystem.IsWindows() ? "Windows PC" : OperatingSystem.IsMacOS() ? "Mac" : "Linux computer";
}
