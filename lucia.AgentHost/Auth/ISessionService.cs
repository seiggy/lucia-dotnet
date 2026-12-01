using System.Security.Claims;

namespace lucia.AgentHost.Auth;

/// <summary>
/// Manages session cookie creation and validation using HMAC-SHA256 signing.
/// </summary>
public interface ISessionService
{
    /// <summary>
    /// <c>auth_method</c> claim value of a session started by portal single sign-on.
    /// </summary>
    const string OidcAuthMethod = "oidc_session";

    /// <summary>
    /// Creates a signed session cookie value for the given API key entry.
    /// </summary>
    string CreateSession(
        string keyId,
        string keyName,
        bool isAdministrator = false);

    /// <summary>
    /// Creates a signed administrator session for a provider account linked to a family member.
    /// The link is re-checked on every request, so unlinking or demoting the member ends it.
    /// </summary>
    string CreateMemberSession(
        string memberId,
        string displayName,
        string issuer,
        string subject);

    /// <summary>
    /// Validates a session cookie value and returns claims if valid, null if invalid/expired.
    /// </summary>
    IEnumerable<Claim>? ValidateSession(string cookieValue);
}
