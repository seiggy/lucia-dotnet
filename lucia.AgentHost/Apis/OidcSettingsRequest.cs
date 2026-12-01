namespace lucia.AgentHost.Apis;

/// <summary>
/// Single sign-on settings saved from the Configuration page. <see cref="Enabled"/> turns on
/// app sign-in and <see cref="PortalEnabled"/> turns on portal sign-in.
/// </summary>
public sealed record OidcSettingsRequest
{
    public bool Enabled { get; init; }

    public bool PortalEnabled { get; init; }

    public string? Authority { get; init; }

    public string? MetadataAddress { get; init; }

    public bool RequireHttpsMetadata { get; init; } = true;

    public string? PortalClientId { get; init; }

    /// <summary>
    /// A new secret. Null or empty keeps the saved one, because the API never returns it.
    /// </summary>
    public string? PortalClientSecret { get; init; }

    public bool ClearPortalClientSecret { get; init; }

    public string? AppClientId { get; init; }

    public string? Audience { get; init; }

    public string? AppScopes { get; init; }
}
