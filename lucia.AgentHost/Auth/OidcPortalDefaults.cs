namespace lucia.AgentHost.Auth;

/// <summary>
/// Scheme names and paths for portal single sign-on and app discovery.
/// </summary>
public static class OidcPortalDefaults
{
    public const string Scheme = "OidcPortal";

    /// <summary>
    /// Short-lived cookie holding the provider's identity between the callback and
    /// <see cref="CompletePath"/>, where it is exchanged for a Lucia session.
    /// </summary>
    public const string ExternalCookieScheme = "OidcPortalExternal";

    public const string ExternalCookieName = ".lucia.oidc";

    /// <summary>
    /// Redirect URI path registered with the provider. It lives under <c>/api</c> so the
    /// dashboard's development proxy forwards it like every other API call.
    /// </summary>
    public const string CallbackPath = "/api/auth/oidc/callback";

    public const string LoginPath = "/api/auth/oidc/login";

    public const string CompletePath = "/api/auth/oidc/complete";

    public const string AppDiscoveryPath = "/api/auth/oidc/app";

    public static string LoginError(string code) => $"/login?sso_error={Uri.EscapeDataString(code)}";
}
