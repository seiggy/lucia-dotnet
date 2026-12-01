namespace lucia.AgentHost.Auth;

/// <summary>
/// Redirect URIs the Lucia apps are expected to use with the shared public client. The apps
/// haven't shipped yet, so these are planned values the portal shows for registration.
/// </summary>
public static class OidcAppRedirectUris
{
    public static IReadOnlyList<(string Platform, string Uri)> Planned { get; } =
    [
        ("iOS and Android", "lucia://oauth/callback"),
        // RFC 8252 loopback redirect: providers ignore the port, which the desktop app picks at sign-in.
        ("Windows, macOS, and Linux", "http://127.0.0.1/oauth/callback"),
    ];
}
