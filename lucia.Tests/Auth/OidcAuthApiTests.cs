using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FakeItEasy;
using lucia.AgentHost.Apis;
using lucia.AgentHost.Auth;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Family;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace lucia.Tests.Auth;

/// <summary>
/// Portal single sign-on and app discovery over HTTP. The provider round trip is replaced by
/// signing in to the external cookie directly, which is what the OIDC handler does on callback.
/// </summary>
public sealed class OidcAuthApiTests : IAsyncDisposable
{
    private const string Issuer = "https://id.example";

    private static readonly OidcAuthOptions Configured = new()
    {
        Enabled = true,
        PortalEnabled = true,
        Authority = Issuer,
        Audience = "api://lucia",
        PortalClientId = "lucia-portal",
        PortalClientSecret = "portal-secret",
        AppClientId = "lucia-apps",
        AppScopes = "openid offline_access api://lucia/access",
    };

    private readonly IFamilyMemberStore _members = A.Fake<IFamilyMemberStore>();
    private readonly ISessionService _sessions = A.Fake<ISessionService>();
    private WebApplication? _app;

    public OidcAuthApiTests()
    {
        A.CallTo(() => _members.FindByIdentityAsync(A<MemberIdentityKind>._, A<string>._, A<string>._, A<CancellationToken>._))
            .Returns((FamilyMember?)null);
        A.CallTo(() => _sessions.CreateMemberSession(A<string>._, A<string>._, A<string>._, A<string>._))
            .Returns("signed-session");
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    private async Task<HttpClient> StartAsync(OidcAuthOptions options)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(A.Fake<IApiKeyService>());
        builder.Services.AddSingleton(_members);
        builder.Services.AddSingleton(A.Fake<IDevicePairingStore>());
        builder.Services.AddSingleton(A.Fake<ILlmUsageStore>());
        builder.Services.AddSingleton(A.Fake<IModelProviderRepository>());
        builder.Services.AddSingleton(A.Fake<IConfigStoreWriter>());
        builder.Services.AddSingleton(_sessions);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.Configure<AuthOptions>(_ => { });
        builder.Services.AddLuciaFamilyAccess(options);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapAuthApi();
        _app.MapOidcAuthApi();
        _app.MapGet("/test/external-sign-in", async (HttpContext context, string? sub) =>
        {
            var claims = new List<Claim> { new("iss", Issuer, ClaimValueTypes.String, Issuer) };
            if (sub is not null)
            {
                claims.Add(new Claim("sub", sub, ClaimValueTypes.String, Issuer));
            }
            await context.SignInAsync(
                OidcPortalDefaults.ExternalCookieScheme,
                new ClaimsPrincipal(new ClaimsIdentity(claims, OidcPortalDefaults.Scheme)));
        });
        await _app.StartAsync();
        return _app.GetTestClient();
    }

    private void Link(FamilyMember member) =>
        A.CallTo(() => _members.FindByIdentityAsync(MemberIdentityKind.Oidc, Issuer, "sub-1", A<CancellationToken>._))
            .Returns(member);

    private static async Task<HttpResponseMessage> CompleteAsync(HttpClient client, string? sub = "sub-1")
    {
        var signIn = await client.GetAsync(sub is null ? "/test/external-sign-in" : $"/test/external-sign-in?sub={sub}");
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var external = signIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        using var request = new HttpRequestMessage(HttpMethod.Get, OidcPortalDefaults.CompletePath);
        request.Headers.Add("Cookie", external);
        return await client.SendAsync(request);
    }

    private static string? SessionCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(c => c.StartsWith(new AuthOptions().CookieName + "=", StringComparison.Ordinal))
            : null;

    [Fact]
    public async Task AppDiscovery_PublishesOnlyThePublicClientSettings()
    {
        var client = await StartAsync(Configured);

        var response = await client.GetAsync(OidcPortalDefaults.AppDiscoveryPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal(Issuer, body.GetProperty("authority").GetString());
        Assert.Equal("lucia-apps", body.GetProperty("clientId").GetString());
        Assert.Equal("api://lucia", body.GetProperty("audience").GetString());
        Assert.Equal("openid offline_access api://lucia/access", body.GetProperty("scopes").GetString());
        Assert.DoesNotContain("portal-secret", text);
        Assert.DoesNotContain("lucia-portal", text);
    }

    [Fact]
    public async Task AppDiscovery_WithoutAppSignOn_IsNotFound()
    {
        var client = await StartAsync(new OidcAuthOptions());

        var response = await client.GetAsync(OidcPortalDefaults.AppDiscoveryPath);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Status_ReportsWhetherPortalSignOnIsAvailable(bool configured)
    {
        var client = await StartAsync(configured ? Configured : new OidcAuthOptions());

        var body = await client.GetFromJsonAsync<JsonElement>("/api/auth/status");

        Assert.Equal(configured, body.GetProperty("portalSso").GetBoolean());
    }

    [Fact]
    public async Task Login_WithoutPortalSignOn_ReturnsToLoginWithAnError()
    {
        var client = await StartAsync(new OidcAuthOptions());

        var response = await client.GetAsync(OidcPortalDefaults.LoginPath);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login?sso_error=unavailable", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Complete_LinkedAdministrator_StartsAPortalSession()
    {
        Link(new FamilyMember { Id = "owner", DisplayName = "Ada", Role = FamilyRole.Administrator });
        var client = await StartAsync(Configured);

        var response = await CompleteAsync(client);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        var session = SessionCookie(response);
        Assert.NotNull(session);
        Assert.StartsWith(new AuthOptions().CookieName + "=signed-session", session);
        Assert.Contains("httponly", session, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", session, StringComparison.OrdinalIgnoreCase);
        A.CallTo(() => _sessions.CreateMemberSession("owner", "Ada", Issuer, "sub-1")).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Complete_UnlinkedAccount_ShowsTheIdentityToLinkAndStartsNoSession()
    {
        var client = await StartAsync(Configured);

        var response = await CompleteAsync(client);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location?.OriginalString;
        Assert.StartsWith("/login?sso_error=unlinked", location);
        Assert.Contains("iss=https%3A%2F%2Fid.example", location);
        Assert.Contains("sub=sub-1", location);
        Assert.Null(SessionCookie(response));
    }

    [Fact]
    public async Task Complete_MemberWhoIsNotAnAdministrator_StartsNoSession()
    {
        Link(new FamilyMember { Id = "kid", DisplayName = "Sam", Role = FamilyRole.Child });
        var client = await StartAsync(Configured);

        var response = await CompleteAsync(client);

        Assert.Equal("/login?sso_error=not-admin", response.Headers.Location?.OriginalString);
        Assert.Null(SessionCookie(response));
        A.CallTo(() => _sessions.CreateMemberSession(A<string>._, A<string>._, A<string>._, A<string>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Complete_WithoutAProviderSignIn_Fails()
    {
        var client = await StartAsync(Configured);

        var response = await client.GetAsync(OidcPortalDefaults.CompletePath);

        Assert.Equal("/login?sso_error=failed", response.Headers.Location?.OriginalString);
        Assert.Null(SessionCookie(response));
    }
}
