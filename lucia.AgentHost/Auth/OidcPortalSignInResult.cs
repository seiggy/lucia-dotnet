using lucia.Agents.Family;

namespace lucia.AgentHost.Auth;

/// <summary>
/// Outcome of portal single sign-on. <see cref="Member"/> is set only on success.
/// </summary>
public sealed record OidcPortalSignInResult(
    OidcPortalSignInError Error,
    FamilyMember? Member,
    string? Issuer,
    string? Subject);
