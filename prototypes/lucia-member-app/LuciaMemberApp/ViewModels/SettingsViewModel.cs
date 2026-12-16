using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LuciaMemberApp.Services.Sandbox;
using LuciaMemberApp.Services.Shells;

namespace LuciaMemberApp.ViewModels;

/// <summary>
/// This device's settings: appearance, the shell Lucia may use, and the account it's signed in with.
/// Opened from the gear at the bottom of the rail rather than listed with the pages.
/// </summary>
public partial class SettingsViewModel : PageViewModel
{
    public SettingsViewModel(ShellViewModel shell) : base(shell)
    {
        var shells = shell.Shells;
        var fallback = CommandShellDetector.DefaultFrom(shells.Detected);
        ShellOptions = [.. shells.Detected.Select(s => new ShellOptionViewModel(s, s == fallback)), new ShellOptionViewModel(null, false)];
        _selectedShell = ShellOptions.FirstOrDefault(o => o.Id == (shells.Current?.Id ?? CommandShell.NoneId));
    }

    public override string Title => "Settings";

    public override string Description => "Settings for this device.";

    public override string IconKey => "IconSettings";

    public override bool CanRefresh => true;

    public ShellViewModel Owner => Shell;

    /// <summary>The tray exists only in the desktop app.</summary>
    public bool CanUseTray => (Avalonia.Application.Current as App)?.Tray is not null;

    /// <summary>Minimizing or closing keeps Lucia running in the system tray.</summary>
    public bool MinimizeToTray
    {
        get => Owner.AppSettings.MinimizeToTray;
        set
        {
            Owner.AppSettings.MinimizeToTray = value;
            Owner.AppSettings.Save();
            if ((Avalonia.Application.Current as App)?.Tray is { } tray)
            {
                tray.Enabled = value;
            }
            OnPropertyChanged();
        }
    }

    public LuciaMemberApp.Services.Updates.AppUpdater Updates => Shell.Updates;

    [RelayCommand]
    private Task CheckForUpdatesAsync() => Shell.Updates.CheckAsync();

    [RelayCommand]
    private void RestartToUpdate() => Shell.Updates.RestartToUpdate();

    public IReadOnlyList<ShellOptionViewModel> ShellOptions { get; }

    public string ShellHelp => OperatingSystem.IsWindows()
        ? "The shell Lucia runs commands in, and that runs your skills' PowerShell and shell scripts. Every command asks you first."
        : "The shell Lucia runs commands in, and that runs your skills' shell scripts. Every command asks you first.";

    [ObservableProperty]
    private ShellOptionViewModel? _selectedShell;

    partial void OnSelectedShellChanged(ShellOptionViewModel? value)
    {
        if (value is not null)
        {
            Shell.Shells.Choose(value.Id);
        }
    }

    public bool HostCodeAllowed => Shell.HostCodeAllowed;

    public string ShellLockedText => "Your administrator hasn't allowed Lucia to run code directly on your devices. Lucia can still run Python in the code sandbox below.";

    public ObservableCollection<SandboxOptionViewModel> SandboxOptions { get; } = [];

    public string SandboxHelp =>
        "Where Lucia runs Python. Every sandbox is a Hyperlight micro-VM that can't see this computer's files. " +
        (Shell.SandboxDomains.Count == 0 ? "Your administrator hasn't allowed any web access." : $"It can reach {string.Join(", ", Shell.SandboxDomains)}.");

    [ObservableProperty]
    private SandboxOptionViewModel? _selectedSandbox;

    [ObservableProperty]
    private string? _sandboxTestResult;

    private bool _loadingSandboxes;

    partial void OnSelectedSandboxChanged(SandboxOptionViewModel? value)
    {
        if (value is not null && !_loadingSandboxes)
        {
            Shell.Sandboxes.Choose(value.Id);
            SandboxTestResult = null;
        }
    }

    [RelayCommand]
    private async Task TestSandboxAsync()
    {
        if (Shell.Sandboxes.Current is not { } sandbox)
        {
            SandboxTestResult = Shell.Sandboxes.CurrentId == SandboxChoice.ServerId
                ? "Lucia runs code on the server for this choice; try it by asking Lucia to calculate something."
                : "No sandbox is selected.";
            return;
        }
        SandboxTestResult = "Running print(…) in the sandbox…";
        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var output = await sandbox.RunPythonAsync("import sys\nprint('Hello from', sys.platform, sys.version.split()[0])", Shell.SandboxDomains, CancellationToken.None);
            SandboxTestResult = $"{output}\n({stopwatch.Elapsed.TotalSeconds:0.0} s)";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SandboxTestResult = $"It didn't work: {ex.Message}";
        }
    }

    // Meeting transcription (the final pass on an audio.cpp server).

    public string TranscriptionEndpoint
    {
        get => Shell.AppSettings.TranscriptionEndpoint ?? string.Empty;
        set => Update(() => Shell.AppSettings.TranscriptionEndpoint = string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    public bool UseVibeVoice
    {
        get => Shell.AppSettings.TranscriptionEngine == "vibevoice";
        set => Update(() => Shell.AppSettings.TranscriptionEngine = value ? "vibevoice" : "nemotron");
    }

    public bool UseNemotron
    {
        get => !UseVibeVoice;
        set => UseVibeVoice = !value;
    }

    public string DiarizationModel
    {
        get => Shell.AppSettings.DiarizationModel;
        set => Update(() => Shell.AppSettings.DiarizationModel = value.Trim());
    }

    public string AsrModel
    {
        get => Shell.AppSettings.AsrModel;
        set => Update(() => Shell.AppSettings.AsrModel = value.Trim());
    }

    public string VibeVoiceModel
    {
        get => Shell.AppSettings.VibeVoiceModel;
        set => Update(() => Shell.AppSettings.VibeVoiceModel = value.Trim());
    }

    [ObservableProperty]
    private string? _transcriptionTestResult;

    private void Update(Action change)
    {
        change();
        Shell.AppSettings.Save();
        TranscriptionTestResult = null;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private async Task TestTranscriptionAsync()
    {
        if (!Shell.FinalPass.IsConfigured)
        {
            TranscriptionTestResult = "Enter the audio.cpp server's address, such as http://localhost:8080.";
            return;
        }
        TranscriptionTestResult = "Checking…";
        try
        {
            var (needed, missing) = await Shell.FinalPass.CheckAsync();
            TranscriptionTestResult = missing.Count == 0
                ? $"Ready: {string.Join(" and ", needed)} are loaded."
                : $"Connected, but {string.Join(" and ", missing)} isn't loaded on the server. Load it in audio.cpp's Models page.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            TranscriptionTestResult = $"Couldn't reach it: {ex.Message}";
        }
    }

    protected override async Task LoadAsync()
    {
        await Shell.RefreshMemberAsync();
        OnPropertyChanged(nameof(HostCodeAllowed));
        OnPropertyChanged(nameof(SandboxHelp));
        var sandboxes = Shell.Sandboxes;
        if (!sandboxes.Detected)
        {
            await sandboxes.DetectAsync();
        }

        _loadingSandboxes = true;
        SandboxOptions.Clear();
        foreach (var sandbox in sandboxes.Available)
        {
            SandboxOptions.Add(new SandboxOptionViewModel(sandbox.Id, sandbox.Name, sandbox.Capabilities));
        }
        if (sandboxes.ServerAvailable)
        {
            SandboxOptions.Add(new SandboxOptionViewModel(SandboxChoice.ServerId, "On the Lucia server", "Hyperlight on your Lucia server. Works from any device, including phones."));
        }
        SandboxOptions.Add(new SandboxOptionViewModel(SandboxChoice.OffId, "No sandbox", "Lucia can't run code."));
        SelectedSandbox = SandboxOptions.FirstOrDefault(o => o.Id == sandboxes.CurrentId);
        _loadingSandboxes = false;
        OnPropertyChanged(nameof(MissingSandboxes));
    }

    /// <summary>Sandboxes this device could use with a little setup.</summary>
    public string? MissingSandboxes
    {
        get
        {
            var ids = Shell.Sandboxes.Available.Select(s => s.Id).ToHashSet();
            var hints = new List<string>();
            if (!ids.Contains("hyperlight"))
            {
                hints.Add(OperatingSystem.IsWindows() ? "Turn on Windows Hypervisor Platform to run Hyperlight in this app." : "Hyperlight in this app needs KVM on Linux x64 or an Apple silicon Mac.");
            }
            if (!ids.Contains("container"))
            {
                hints.Add("Start Docker Desktop or Podman to use a container sandbox.");
            }
            if (!ids.Contains("hyperlight-mcp"))
            {
                hints.Add("Install uv and hluk (github.com/hyperlight-dev/hyperlight-unikraft) for a sandbox with numpy and pandas.");
            }
            return hints.Count == 0 ? null : string.Join("\n", hints);
        }
    }
}
