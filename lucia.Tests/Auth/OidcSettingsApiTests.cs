using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FakeItEasy;
using lucia.AgentHost.Apis;
using lucia.AgentHost.Auth;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Family;
using lucia.Data.Sqlite;
using lucia.Tests.Data.Providers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace lucia.Tests.Auth;

public sealed class OidcSettingsApiTests : IAsyncLifetime
{
    private const string SecretKey = "Auth:Oidc:PortalClientSecret";

    private SqliteStoreEnvironment _environment = null!;
    private SqliteConfigStoreWriter _config = null!;
    private WebApplication _app = null!;
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        _environment = await SqliteStoreEnvironment.CreateAsync();
        _config = new SqliteConfigStoreWriter(_environment.Config);
        var keys = new SqliteApiKeyService(_environment.Config, NullLogger<SqliteApiKeyService>.Instance);
        var adminKey = (await keys.CreateKeyAsync("portal")).Key;

        var members = A.Fake<IFamilyMemberStore>();
        A.CallTo(() => members.FindByIdentityAsync(A<MemberIdentityKind>._, A<string>._, A<string>._, A<CancellationToken>._))
            .Returns((FamilyMember?)null);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["Auth:PublicBaseUrl"] = "https://lucia.example/";
        builder.Services.AddSingleton<IApiKeyService>(keys);
        builder.Services.AddSingleton(members);
        builder.Services.AddSingleton(A.Fake<IDevicePairingStore>());
        builder.Services.AddSingleton(A.Fake<ILlmUsageStore>());
        builder.Services.AddSingleton(A.Fake<IModelProviderRepository>());
        builder.Services.AddSingleton<IConfigStoreWriter>(_config);
        builder.Services.AddSingleton(A.Fake<ISessionService>());
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.Configure<AuthOptions>(_ => { });
        builder.Services.AddLuciaFamilyAccess(new OidcAuthOptions());

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapOidcSettingsApi(requireAdministrator: false);
        await _app.StartAsync();
        _admin = _app.GetTestClient();
        _admin.DefaultRequestHeaders.Add(AuthOptions.ApiKeyHeaderName, adminKey);
    }

    public async Task DisposeAsync()
    {
        _admin.Dispose();
        await _app.DisposeAsync();
        _environment.Dispose();
    }

    private static object Settings(
        string? portalClientSecret = null,
        bool clearPortalClientSecret = false,
        string? portalClientId = "lucia-portal",
        string? appClientId = "lucia-apps") => new
    {
        enabled = true,
        portalEnabled = true,
        authority = "https://id.example",
        metadataAddress = "https://id.example/custom/.well-known/openid-configuration",
        requireHttpsMetadata = true,
        portalClientId,
        portalClientSecret,
        clearPortalClientSecret,
        appClientId,
        audience = "api://lucia",
        appScopes = "openid offline_access api://lucia/access",
    };

    private async Task<(HttpResponseMessage Response, string Text)> SaveAsync(object body)
    {
        var response = await _admin.PutAsJsonAsync("/api/settings/oidc", body);
        return (response, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Save_StoresEverySettingAndTheSecretAsSensitive()
    {
        var (response, text) = await SaveAsync(Settings(portalClientSecret: "s3cret"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("s3cret", text);
        var body = JsonDocument.Parse(text).RootElement;
        Assert.True(body.GetProperty("portalEnabled").GetBoolean());
        Assert.Equal("lucia-portal", body.GetProperty("portalClientId").GetString());
        Assert.True(body.GetProperty("hasPortalClientSecret").GetBoolean());
        Assert.Equal("lucia-apps", body.GetProperty("appClientId").GetString());
        Assert.Equal("openid offline_access api://lucia/access", body.GetProperty("appScopes").GetString());
        Assert.Equal("https://id.example/custom/.well-known/openid-configuration", body.GetProperty("metadataAddress").GetString());
        Assert.True(body.GetProperty("restartRequired").GetBoolean());

        Assert.Equal("s3cret", await _config.GetAsync(SecretKey));
        var entries = await _config.GetEntriesByKeyPrefixAsync(SecretKey);
        Assert.True(Assert.Single(entries).IsSensitive);
    }

    [Fact]
    public async Task Save_WithoutASecret_KeepsTheStoredOne()
    {
        await SaveAsync(Settings(portalClientSecret: "s3cret"));

        var (response, text) = await SaveAsync(Settings());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(JsonDocument.Parse(text).RootElement.GetProperty("hasPortalClientSecret").GetBoolean());
        Assert.Equal("s3cret", await _config.GetAsync(SecretKey));
    }

    [Fact]
    public async Task Save_ClearingTheSecret_RemovesIt()
    {
        await SaveAsync(Settings(portalClientSecret: "s3cret"));

        var (_, text) = await SaveAsync(Settings(clearPortalClientSecret: true));

        Assert.False(JsonDocument.Parse(text).RootElement.GetProperty("hasPortalClientSecret").GetBoolean());
        Assert.True(string.IsNullOrEmpty(await _config.GetAsync(SecretKey)));
    }

    [Fact]
    public async Task Save_PortalWithoutAClientId_IsRejected()
    {
        var (response, _) = await SaveAsync(Settings(portalClientId: " "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Save_AppsWithoutAClientId_IsRejected()
    {
        var (response, _) = await SaveAsync(Settings(appClientId: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Save_AnInsecureDiscoveryDocument_IsRejectedWhileHttpsIsRequired()
    {
        var (response, _) = await SaveAsync(new
        {
            enabled = false,
            portalEnabled = true,
            authority = "https://id.example",
            metadataAddress = "http://id.example/.well-known/openid-configuration",
            requireHttpsMetadata = true,
            portalClientId = "lucia-portal",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_ListsTheRedirectUrisToRegister()
    {
        var body = await _admin.GetFromJsonAsync<JsonElement>("/api/settings/oidc");

        var portal = body.GetProperty("portalRedirectUris").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("http://localhost/api/auth/oidc/callback", portal);
        Assert.Contains("https://lucia.example/api/auth/oidc/callback", portal);

        var apps = body.GetProperty("appRedirectUris").EnumerateArray().ToList();
        Assert.NotEmpty(apps);
        Assert.All(apps, app =>
        {
            Assert.False(string.IsNullOrWhiteSpace(app.GetProperty("platform").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(app.GetProperty("uri").GetString()));
        });
        Assert.False(body.TryGetProperty("portalClientSecret", out _));
    }
}
