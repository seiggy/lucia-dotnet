using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>An automation in the list, with its schedule and how its last run went.</summary>
public partial class AutomationRowViewModel(AutomationInfo automation, string scheduleText) : ViewModelBase
{
    public AutomationInfo Automation { get; } = automation;

    public string Name => Automation.Name;

    public string Schedule { get; } = scheduleText;

    public AutomationRunInfo? LastRun => Automation.Runs.FirstOrDefault();

    public bool HasLastRun => LastRun is not null;

    public string NextText => !Automation.Enabled ? "Paused"
        : Automation.NextRunAt is { } next ? $"Next {next.ToLocalTime().ToString("ddd MMM d, h:mm tt", CultureInfo.CurrentCulture)}" : "Not scheduled";

    public string LastText => LastRun is null ? "Hasn't run yet" : LastRun.Status switch
    {
        "quiet" => "Nothing to report",
        "failed" => "Failed",
        "waiting" => "Paused until its device is back",
        _ => LastRun.Refused.Count > 0 ? $"Needs you: {LastRun.Refused.Count} action(s) held" : "Has a report",
    };

    public string LastClass => LastRun?.Status switch
    {
        "quiet" => "positive",
        "failed" => "negative",
        "reported" or "waiting" => "pending",
        _ => string.Empty,
    };

    public bool IsQuiet => LastRun?.Status == "quiet";

    public bool IsFailed => LastRun?.Status == "failed";

    public bool IsReported => LastRun?.Status is "reported" or "waiting";

    public bool CanOpenLastRun => LastRun is { ConversationId: not null } && !IsQuiet;

    [ObservableProperty]
    private bool _isRunning;

    public override string ToString() => Name;
}
