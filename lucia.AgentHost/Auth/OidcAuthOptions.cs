namespace lucia.AgentHost.Auth;

/// <summary>
/// Optional OpenID Connect sign-in. Family-member apps send bearer tokens from a shared public
/// client; the portal signs administrators in with the authorization code flow. Either way, an
/// account is accepted only after an administrator links it to a family member.
/// </summary>
public sealed class OidcAuthOptions
{
    public const string SectionName = "Auth:Oidc";

    public const string DefaultAppScopes = "openid profile offline_access";

    /// <summary>
    /// Accept bearer tokens from the family-member apps.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Offer provider sign-in on the portal login page.
    /// </summary>
    public bool PortalEnabled { get; set; }

    /// <summary>
    /// Issuer URL used for discovery, e.g. https://login.microsoftonline.com/{tenant}/v2.0.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Discovery document URL, for providers that don't serve it at
    /// <c>{Authority}/.well-known/openid-configuration</c>.
    /// </summary>
    public string? MetadataAddress { get; set; }

    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>
    /// Expected <c>aud</c> claim of access tokens sent by the apps.
    /// </summary>
    public string? Audience { get; set; }

    /// <summary>
    /// Public client (authorization code with PKCE, no secret) shared by every Lucia app.
    /// </summary>
    public string? AppClientId { get; set; }

    /// <summary>
    /// Space-separated scopes the apps request, including the API scope that yields <see cref="Audience"/>.
    /// </summary>
    public string? AppScopes { get; set; }

    /// <summary>
    /// Web client the portal signs in with.
    /// </summary>
    public string? PortalClientId { get; set; }

    /// <summary>
    /// Secret for <see cref="PortalClientId"/>. Optional because some providers allow a public
    /// client with PKCE; Microsoft Entra ID and Google require one for web apps.
    /// </summary>
    public string? PortalClientSecret { get; set; }

    public bool IsConfigured =>
        Enabled && !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(Audience);

    public bool IsPortalConfigured =>
        PortalEnabled && !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(PortalClientId);

    public bool IsAppDiscoveryAvailable => IsConfigured && !string.IsNullOrWhiteSpace(AppClientId);
}
