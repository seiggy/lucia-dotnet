using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Velopack;
using Velopack.Sources;

namespace LuciaMemberApp.Services.Updates;

/// <summary>
/// Keeps the installed app current with Velopack. The feed is the "feedUrl" in update.json next
/// to the app, packaged by build-release.ps1, or else the member-app/releases folder of the Lucia
/// server this device is paired with, so a household's app updates from its own server. Updates
/// download in the background and apply when the member restarts the app.
/// </summary>
public sealed partial class AppUpdater : ObservableObject
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);
    private readonly UpdateManager? _manager;
    private UpdateInfo? _ready;
    private Timer? _timer;

    public AppUpdater(string server)
    {
        FeedUrl = ConfiguredFeed() ?? $"{server.TrimEnd('/')}/member-app/releases";
        try
        {
            _manager = new UpdateManager(new SimpleWebSource(FeedUrl, new PinnedFileDownloader()));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status = $"Updates are unavailable: {ex.Message}";
        }
        IsInstalled = _manager?.IsInstalled == true;
        Version = _manager?.CurrentVersion?.ToString() ?? typeof(AppUpdater).Assembly.GetName().Version?.ToString(3) ?? "dev";
        if (!IsInstalled)
        {
            _status = "This copy isn't installed, so it doesn't update itself. Install it from your Lucia portal.";
        }
    }

    public string FeedUrl { get; }

    public bool IsInstalled { get; }

    public string Version { get; }

    [ObservableProperty]
    private string _status = "Up to date.";

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _isReady;

    // Checks run on the UI thread, so status changes can update bindings.
    public void Start() => _timer ??= new Timer(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = CheckAsync()), null, TimeSpan.FromSeconds(10), CheckEvery);

    public async Task CheckAsync()
    {
        if (_manager is null || !IsInstalled || IsChecking || IsReady)
        {
            return;
        }
        IsChecking = true;
        try
        {
            Status = "Checking for updates…";
            var update = await _manager.CheckForUpdatesAsync();
            if (update is null)
            {
                Status = $"Up to date. Checked {DateTime.Now:t}.";
                return;
            }
            var version = update.TargetFullRelease.Version;
            await _manager.DownloadUpdatesAsync(update, percent =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Status = $"Downloading version {version}… {percent}%"));
            _ready = update;
            IsReady = true;
            Status = $"Version {version} is ready. Restart to finish updating.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status = $"Couldn't check for updates: {ex.Message}";
        }
        finally
        {
            IsChecking = false;
        }
    }

    public void RestartToUpdate()
    {
        if (_manager is not null && _ready is not null)
        {
            _manager.ApplyUpdatesAndRestart(_ready.TargetFullRelease);
        }
    }

    // The packaged update.json can pin a feed, such as a public mirror; null means "the paired server".
    private static string? ConfiguredFeed()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "update.json");
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            return json.RootElement.TryGetProperty("feedUrl", out var feed) && feed.ValueKind == JsonValueKind.String
                && Uri.TryCreate(feed.GetString(), UriKind.Absolute, out _) ? feed.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
