using lucia.AgentHost.Auth;
using lucia.Agents.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Portal single sign-on and the discovery document the family-member apps read before they
/// sign in. The provider round trip itself is handled by the OIDC authentication handler at
/// <see cref="OidcPortalDefaults.CallbackPath"/>.
/// </summary>
public static class OidcAuthApi
{
    public static WebApplication MapOidcAuthApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth/oidc")
            .WithTags("Authentication")
            .AllowAnonymous();

        group.MapGet("/app", GetAppDiscovery);
        group.MapGet("/login", Login);
        group.MapGet("/complete", CompleteAsync);
        return app;
    }

    private static IResult GetAppDiscovery(OidcAuthOptions options)
    {
        if (!options.IsAppDiscoveryAvailable)
        {
            return Results.NotFound(new { error = "App sign-in with an identity provider isn't set up." });
        }

        return Results.Ok(new
        {
            authority = options.Authority,
            metadataAddress = string.IsNullOrWhiteSpace(options.MetadataAddress) ? null : options.MetadataAddress,
            clientId = options.AppClientId,
            audience = options.Audience,
            scopes = string.IsNullOrWhiteSpace(options.AppScopes) ? OidcAuthOptions.DefaultAppScopes : options.AppScopes,
        });
    }

    private static IResult Login(OidcAuthOptions options)
    {
        if (!options.IsPortalConfigured)
        {
            return Results.Redirect(OidcPortalDefaults.LoginError("unavailable"));
        }

        return Results.Challenge(
            new AuthenticationProperties { RedirectUri = OidcPortalDefaults.CompletePath },
            [OidcPortalDefaults.Scheme]);
    }

    private static async Task<IResult> CompleteAsync(
        OidcAuthOptions options,
        OidcPortalSignIn signIn,
        ISessionService sessions,
        IOptions<AuthOptions> authOptions,
        HttpContext httpContext)
    {
        if (!options.IsPortalConfigured)
        {
            return Results.Redirect(OidcPortalDefaults.LoginError("unavailable"));
        }

        var external = await httpContext
            .AuthenticateAsync(OidcPortalDefaults.ExternalCookieScheme)
            .ConfigureAwait(false);
        // The provider identity is only needed for this exchange; never leave it behind.
        await httpContext.SignOutAsync(OidcPortalDefaults.ExternalCookieScheme).ConfigureAwait(false);
        if (!external.Succeeded)
        {
            return Results.Redirect(OidcPortalDefaults.LoginError("failed"));
        }

        var result = await signIn.ResolveAsync(external.Principal, httpContext.RequestAborted).ConfigureAwait(false);
        switch (result.Error)
        {
            case OidcPortalSignInError.Unlinked:
                // Shown to the person who just signed in so they can ask an administrator to link
                // exactly this account; both values are their own and not secret.
                return Results.Redirect(
                    $"{OidcPortalDefaults.LoginError("unlinked")}&iss={Uri.EscapeDataString(result.Issuer!)}&sub={Uri.EscapeDataString(result.Subject!)}");
            case OidcPortalSignInError.NotAdministrator:
                return Results.Redirect(OidcPortalDefaults.LoginError("not-admin"));
            case OidcPortalSignInError.Failed:
                return Results.Redirect(OidcPortalDefaults.LoginError("failed"));
        }

        var member = result.Member!;
        var session = sessions.CreateMemberSession(member.Id, member.DisplayName, result.Issuer!, result.Subject!);
        PortalSessionCookie.Append(httpContext, authOptions.Value, session);
        return Results.Redirect("/");
    }
}
