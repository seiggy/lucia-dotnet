using System.Security.Claims;
using System.Text.Encodings.Web;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Family;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace lucia.AgentHost.Auth;

/// <summary>
/// ASP.NET Core authentication handler that validates API keys from the X-API-Key header
/// or session cookies. API key header takes precedence when both are present.
/// </summary>
public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IApiKeyService _apiKeyService;
    private readonly ISessionService _sessionService;
    private readonly MemberPrincipalResolver _memberResolver;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IApiKeyService apiKeyService,
        ISessionService sessionService,
        MemberPrincipalResolver memberResolver)
        : base(options, logger, encoder)
    {
        _apiKeyService = apiKeyService;
        _sessionService = sessionService;
        _memberResolver = memberResolver;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // 1. Check X-API-Key header first (explicit > implicit)
        if (Request.Headers.TryGetValue(AuthOptions.ApiKeyHeaderName, out var apiKeyHeader))
        {
            var apiKey = apiKeyHeader.ToString();
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                return await ValidateApiKeyAsync(apiKey).ConfigureAwait(false);
            }
        }

        // 2. Check session cookie
        var authOptions = Context.RequestServices.GetService<IOptions<AuthOptions>>()?.Value
            ?? new AuthOptions();

        if (Request.Cookies.TryGetValue(authOptions.CookieName, out var cookieValue)
            && !string.IsNullOrWhiteSpace(cookieValue))
        {
            return await ValidateSessionCookieAsync(cookieValue)
                .ConfigureAwait(false);
        }

        return AuthenticateResult.NoResult();
    }

    private async Task<AuthenticateResult> ValidateApiKeyAsync(string apiKey)
    {
        var entry = await _apiKeyService.ValidateKeyAsync(apiKey, Context.RequestAborted).ConfigureAwait(false);
        if (entry is null)
        {
            return AuthenticateResult.Fail("Invalid or revoked API key.");
        }

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, entry.Id),
            new Claim(ClaimTypes.Name, entry.Name),
            new Claim("auth_method", "api_key"),
            new Claim("key_prefix", entry.KeyPrefix),
        };
        foreach (var scope in entry.Scopes)
        {
            claims.Add(new Claim(LuciaClaims.Scope, scope));
        }

        var member = await _memberResolver
            .ResolveAsync(MemberIdentityKind.ApiKey, string.Empty, entry.Id, Context.RequestAborted)
            .ConfigureAwait(false);
        if (member is not null)
        {
            MemberPrincipalResolver.AddMemberClaims(claims, member);
        }
        else if (!ApiKeyScopes.HasFullAccess(entry.Scopes))
        {
            return AuthenticateResult.Fail("API key is not linked to an active family member.");
        }

        if (entry.Scopes.Contains(
                AuthOptions.AdministratorScope,
                StringComparer.Ordinal))
        {
            claims.Add(new Claim(
                ClaimTypes.Role,
                AuthOptions.AdministratorRole));
        }

        var identity = new ClaimsIdentity(claims, AuthOptions.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, AuthOptions.AuthenticationScheme);

        return AuthenticateResult.Success(ticket);
    }

    private async Task<AuthenticateResult> ValidateSessionCookieAsync(
        string cookieValue)
    {
        var claims = _sessionService.ValidateSession(cookieValue);
        if (claims is null)
        {
            return AuthenticateResult.Fail("Invalid or expired session.");
        }

        var claimList = claims.ToList();
        // Portal login accepts only full-access keys, so a valid session carries full access.
        claimList.Add(new Claim(LuciaClaims.Scope, ApiKeyScopes.Full));
        if (claimList.Any(claim => claim.Type == "auth_method" && claim.Value == ISessionService.OidcAuthMethod))
        {
            // A single sign-on session lasts only while the account is still linked to the same
            // active administrator, so unlinking, pausing, or demoting the member ends it.
            var member = await _memberResolver
                .ResolveAsync(
                    MemberIdentityKind.Oidc,
                    claimList.FirstOrDefault(claim => claim.Type == LuciaClaims.SessionIssuer)?.Value ?? string.Empty,
                    claimList.FirstOrDefault(claim => claim.Type == LuciaClaims.SessionSubject)?.Value ?? string.Empty,
                    Context.RequestAborted)
                .ConfigureAwait(false);
            var memberId = claimList.FirstOrDefault(claim => claim.Type == ClaimTypes.NameIdentifier)?.Value;
            if (member is null || member.Id != memberId || member.Role != FamilyRole.Administrator)
            {
                return AuthenticateResult.Fail("Single sign-on account is no longer linked to an active administrator.");
            }
            MemberPrincipalResolver.AddMemberClaims(claimList, member);
        }
        else if (claimList.Any(claim =>
                claim.Type == ClaimTypes.Role
                && claim.Value == AuthOptions.AdministratorRole))
        {
            var keyId = claimList.FirstOrDefault(
                claim => claim.Type == ClaimTypes.NameIdentifier)?.Value;
            var key = await _apiKeyService
                .GetKeyAsync(keyId ?? string.Empty, Context.RequestAborted)
                .ConfigureAwait(false);
            if (key is null
                || key.IsRevoked
                || key.ExpiresAt <= DateTime.UtcNow
                || !key.Scopes.Contains(
                    AuthOptions.AdministratorScope,
                    StringComparer.Ordinal))
            {
                return AuthenticateResult.Fail(
                    "Administrator session key is revoked, expired, or no longer authorized.");
            }
        }

        var identity = new ClaimsIdentity(
            claimList,
            AuthOptions.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, AuthOptions.AuthenticationScheme);

        return AuthenticateResult.Success(ticket);
    }
}
