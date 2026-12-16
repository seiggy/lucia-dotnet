namespace lucia.Agents.Harness;

/// <summary>
/// Something the requesting device must handle: run <see cref="Call"/> itself, or, when
/// <see cref="ConsentAction"/> is set, ask the member whether another of their devices may run it.
/// </summary>
public sealed record DeviceRunPrompt(DeviceToolCall Call, string? ConsentAction = null)
{
    public bool IsConsent => ConsentAction is not null;
}
