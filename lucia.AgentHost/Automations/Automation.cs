namespace lucia.AgentHost.Automations;

/// <summary>
/// A member's scheduled agent run. It runs <see cref="Prompt"/> as the member on <see cref="Cron"/>
/// in <see cref="TimeZone"/>. Read-only tools always run; state-changing tools run only when listed
/// in <see cref="Allowed"/>, and anything in <see cref="Blocked"/> never runs.
/// </summary>
public sealed record Automation
{
    public required string Id { get; init; }

    public required string OwnerId { get; init; }

    public required string Name { get; init; }

    public required string Prompt { get; init; }

    /// <summary>A five-field cron expression: minute, hour, day of month, month, day of week.</summary>
    public required string Cron { get; init; }

    /// <summary>An IANA time zone such as <c>America/Chicago</c>; the schedule follows its daylight saving.</summary>
    public required string TimeZone { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>A custom agent from <c>GET /api/me/agents</c> to run as.</summary>
    public string? AgentId { get; init; }

    public string? ModelProviderId { get; init; }

    public string? Reasoning { get; init; }

    /// <summary>Agent IDs or tool names the automation may use to change things.</summary>
    public IReadOnlyList<string> Allowed { get; init; } = [];

    /// <summary>Agent IDs or tool names the automation may never use, read-only ones included.</summary>
    public IReadOnlyList<string> Blocked { get; init; } = [];

    /// <summary>A linked device the run uses, from <c>GET /api/me/devices</c>; null for none.</summary>
    public string? DeviceId { get; init; }

    /// <summary>That device's tools the run may use, all pre-approved. It gets no others.</summary>
    public IReadOnlyList<string> DeviceTools { get; init; } = [];

    /// <summary>The only sites the device's browser may open, subdomains included.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];

    /// <summary>
    /// How long a run may work before Lucia stops it: one of <see cref="AutomationService.TimeoutPresets"/>,
    /// or null for no limit. Time spent hibernated, waiting on a person or an offline device, doesn't count.
    /// </summary>
    public int? TimeoutMinutes { get; init; } = AutomationService.DefaultTimeoutMinutes;
    public DateTimeOffset? NextRunAt { get; init; }

    /// <summary>The most recent runs, newest first.</summary>
    public IReadOnlyList<AutomationRun> Runs { get; init; } = [];
}
