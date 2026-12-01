using System.Security.Claims;
using lucia.Agents.Family;

namespace lucia.AgentHost.Auth;

/// <summary>
/// Decides whether a provider account may sign in to the portal. Only an account an
/// administrator linked to an active <see cref="FamilyRole.Administrator"/> member qualifies;
/// roles in the provider's token are ignored.
/// </summary>
public sealed class OidcPortalSignIn(MemberPrincipalResolver resolver)
{
    public async Task<OidcPortalSignInResult> ResolveAsync(ClaimsPrincipal external, CancellationToken cancellationToken)
    {
        var subjectClaim = external.FindFirst("sub");
        // The OIDC handler drops the iss claim by default; every token claim still records its issuer.
        var issuer = external.FindFirstValue("iss") ?? subjectClaim?.Issuer;
        var subject = subjectClaim?.Value;
        if (string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(subject)
            || issuer == ClaimsIdentity.DefaultIssuer)
        {
            return new OidcPortalSignInResult(OidcPortalSignInError.Failed, null, null, null);
        }

        var member = await resolver
            .ResolveAsync(MemberIdentityKind.Oidc, issuer, subject, cancellationToken)
            .ConfigureAwait(false);
        if (member is null)
        {
            return new OidcPortalSignInResult(OidcPortalSignInError.Unlinked, null, issuer, subject);
        }

        return member.Role == FamilyRole.Administrator
            ? new OidcPortalSignInResult(OidcPortalSignInError.None, member, issuer, subject)
            : new OidcPortalSignInResult(OidcPortalSignInError.NotAdministrator, null, issuer, subject);
    }
}
