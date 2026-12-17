namespace lucia.AgentHost.Automations;

/// <summary>What a member sends to create or change an automation.</summary>
public sealed record AutomationRequest
{
    public string Name { get; init; } = string.Empty;

    public string Prompt { get; init; } = string.Empty;

    public string Cron { get; init; } = string.Empty;

    public string TimeZone { get; init; } = string.Empty;

    public bool Enabled { get; init; } = true;

    public string? AgentId { get; init; }

    public string? ModelProviderId { get; init; }

    public string? Reasoning { get; init; }

    public IReadOnlyList<string> Allowed { get; init; } = [];

    public IReadOnlyList<string> Blocked { get; init; } = [];

    /// <summary>A linked device the run uses, from <c>GET /api/me/devices</c>; null for none.</summary>
    public string? DeviceId { get; init; }

    /// <summary>That device's tools the run may use, all pre-approved. It gets no others.</summary>
    public IReadOnlyList<string> DeviceTools { get; init; } = [];

    /// <summary>The only sites the device's browser may open, subdomains included.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];

    /// <summary>Minutes a run may work: one of <see cref="AutomationService.TimeoutPresets"/>, or null for no limit.</summary>
    public int? TimeoutMinutes { get; init; } = AutomationService.DefaultTimeoutMinutes;
}
