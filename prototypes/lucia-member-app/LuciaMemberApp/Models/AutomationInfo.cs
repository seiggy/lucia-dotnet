namespace LuciaMemberApp.Models;

/// <summary>A scheduled agent run, with the actions it may take on its own.</summary>
public sealed record AutomationInfo(
    string Id,
    string Name,
    string Prompt,
    string Cron,
    string TimeZone,
    bool Enabled,
    string? AgentId,
    string? ModelProviderId,
    string? Reasoning,
    IReadOnlyList<string> Allowed,
    IReadOnlyList<string> Blocked,
    DateTimeOffset? NextRunAt,
    IReadOnlyList<AutomationRunInfo> Runs,
    string? DeviceId = null,
    IReadOnlyList<string>? DeviceTools = null,
    IReadOnlyList<string>? Sites = null,
    int? TimeoutMinutes = TimeoutOption.DefaultMinutes);
