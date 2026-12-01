using lucia.AgentHost.Auth;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using Microsoft.AspNetCore.Mvc;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Single sign-on settings for the portal and the family-member apps. Authentication schemes
/// are built at startup, so a saved change takes effect after the next restart.
/// </summary>
public static class OidcSettingsApi
{
    private const string Prefix = OidcAuthOptions.SectionName + ":";

    public static WebApplication MapOidcSettingsApi(this WebApplication app, bool requireAdministrator)
    {
        var group = app.MapGroup("/api/settings/oidc")
            .WithTags("Family Members");
        if (requireAdministrator)
        {
            group.RequireAuthorization(AuthOptions.AdministratorPolicy);
        }
        else
        {
            group.RequireAuthorization();
        }

        group.MapGet("/", GetAsync);
        group.MapPut("/", SaveAsync);
        return app;
    }

    private static async Task<IResult> GetAsync(
        IConfigStoreWriter configStore,
        OidcAuthOptions active,
        IConfiguration configuration,
        HttpContext httpContext)
    {
        var stored = await ReadAsync(configStore, httpContext.RequestAborted).ConfigureAwait(false);
        return Results.Ok(Describe(stored, active, configuration, httpContext));
    }

    private static async Task<IResult> SaveAsync(
        [FromBody] OidcSettingsRequest request,
        IConfigStoreWriter configStore,
        OidcAuthOptions active,
        IConfiguration configuration,
        HttpContext httpContext)
    {
        var authority = Clean(request.Authority);
        var metadataAddress = Clean(request.MetadataAddress);
        var audience = Clean(request.Audience);
        var appClientId = Clean(request.AppClientId);
        var appScopes = Clean(request.AppScopes);
        var portalClientId = Clean(request.PortalClientId);
        if (request.Enabled || request.PortalEnabled)
        {
            if (!IsAllowedUrl(authority, request.RequireHttpsMetadata))
            {
                return Results.BadRequest(new { error = "The authority must be an absolute https URL." });
            }
            if (metadataAddress is not null && !IsAllowedUrl(metadataAddress, request.RequireHttpsMetadata))
            {
                return Results.BadRequest(new { error = "The discovery document must be an absolute https URL." });
            }
        }
        if (request.Enabled)
        {
            if (audience is null)
            {
                return Results.BadRequest(new { error = "The audience is required." });
            }
            if (appClientId is null)
            {
                return Results.BadRequest(new { error = "The app client ID is required." });
            }
        }
        if (request.PortalEnabled && portalClientId is null)
        {
            return Results.BadRequest(new { error = "The portal client ID is required." });
        }

        var ct = httpContext.RequestAborted;
        const string updatedBy = "sso-settings";
        Task Set(string name, string? value, bool isSensitive = false) =>
            configStore.SetAsync(Prefix + name, value, updatedBy, isSensitive, ct);

        await Set(nameof(OidcAuthOptions.Enabled), request.Enabled ? "true" : "false").ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.PortalEnabled), request.PortalEnabled ? "true" : "false").ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.Authority), authority).ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.MetadataAddress), metadataAddress).ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.RequireHttpsMetadata), request.RequireHttpsMetadata ? "true" : "false").ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.Audience), audience).ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.AppClientId), appClientId).ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.AppScopes), appScopes).ConfigureAwait(false);
        await Set(nameof(OidcAuthOptions.PortalClientId), portalClientId).ConfigureAwait(false);
        if (request.ClearPortalClientSecret)
        {
            await Set(nameof(OidcAuthOptions.PortalClientSecret), null, isSensitive: true).ConfigureAwait(false);
        }
        else if (!string.IsNullOrWhiteSpace(request.PortalClientSecret))
        {
            await Set(nameof(OidcAuthOptions.PortalClientSecret), request.PortalClientSecret.Trim(), isSensitive: true).ConfigureAwait(false);
        }

        var stored = await ReadAsync(configStore, ct).ConfigureAwait(false);
        return Results.Ok(Describe(stored, active, configuration, httpContext));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsAllowedUrl(string? value, bool requireHttps) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (!requireHttps && uri.Scheme == Uri.UriSchemeHttp));

    private static async Task<OidcAuthOptions> ReadAsync(IConfigStoreWriter configStore, CancellationToken ct)
    {
        async Task<string?> Get(string name) =>
            await configStore.GetAsync(Prefix + name, ct).ConfigureAwait(false);

        return new OidcAuthOptions
        {
            Enabled = bool.TryParse(await Get(nameof(OidcAuthOptions.Enabled)).ConfigureAwait(false), out var enabled) && enabled,
            PortalEnabled = bool.TryParse(await Get(nameof(OidcAuthOptions.PortalEnabled)).ConfigureAwait(false), out var portal) && portal,
            Authority = await Get(nameof(OidcAuthOptions.Authority)).ConfigureAwait(false),
            MetadataAddress = await Get(nameof(OidcAuthOptions.MetadataAddress)).ConfigureAwait(false),
            RequireHttpsMetadata = !bool.TryParse(await Get(nameof(OidcAuthOptions.RequireHttpsMetadata)).ConfigureAwait(false), out var https) || https,
            Audience = await Get(nameof(OidcAuthOptions.Audience)).ConfigureAwait(false),
            AppClientId = await Get(nameof(OidcAuthOptions.AppClientId)).ConfigureAwait(false),
            AppScopes = await Get(nameof(OidcAuthOptions.AppScopes)).ConfigureAwait(false),
            PortalClientId = await Get(nameof(OidcAuthOptions.PortalClientId)).ConfigureAwait(false),
            PortalClientSecret = await Get(nameof(OidcAuthOptions.PortalClientSecret)).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// The secret is reported only as present or absent; it never leaves the server.
    /// </summary>
    private static object Describe(
        OidcAuthOptions stored,
        OidcAuthOptions active,
        IConfiguration configuration,
        HttpContext httpContext) => new
    {
        enabled = stored.Enabled,
        portalEnabled = stored.PortalEnabled,
        authority = stored.Authority,
        metadataAddress = stored.MetadataAddress,
        requireHttpsMetadata = stored.RequireHttpsMetadata,
        audience = stored.Audience,
        appClientId = stored.AppClientId,
        appScopes = stored.AppScopes,
        defaultAppScopes = OidcAuthOptions.DefaultAppScopes,
        portalClientId = stored.PortalClientId,
        hasPortalClientSecret = !string.IsNullOrEmpty(stored.PortalClientSecret),
        active = active.IsConfigured,
        portalActive = active.IsPortalConfigured,
        restartRequired = RestartRequired(stored, active),
        portalRedirectUris = PortalRedirectUris(configuration, httpContext),
        appRedirectUris = OidcAppRedirectUris.Planned.Select(app => new { platform = app.Platform, uri = app.Uri }),
    };

    /// <summary>
    /// The handler builds its redirect URI from the address the browser used, so list that one,
    /// plus the public address when it differs, because both may reach the portal.
    /// </summary>
    private static List<string> PortalRedirectUris(IConfiguration configuration, HttpContext httpContext)
    {
        var request = httpContext.Request;
        List<string> uris = [$"{request.Scheme}://{request.Host}{request.PathBase}{OidcPortalDefaults.CallbackPath}"];
        var publicBaseUrl = configuration["Auth:PublicBaseUrl"];
        if (Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var publicBase))
        {
            var uri = publicBase.GetLeftPart(UriPartial.Path).TrimEnd('/') + OidcPortalDefaults.CallbackPath;
            if (!uris.Contains(uri, StringComparer.OrdinalIgnoreCase))
            {
                uris.Add(uri);
            }
        }
        return uris;
    }

    private static bool RestartRequired(OidcAuthOptions stored, OidcAuthOptions active)
    {
        if (stored.IsConfigured != active.IsConfigured || stored.IsPortalConfigured != active.IsPortalConfigured)
        {
            return true;
        }
        if (!stored.IsConfigured && !stored.IsPortalConfigured)
        {
            return false;
        }

        var providerChanged = stored.Authority != active.Authority
            || stored.MetadataAddress != active.MetadataAddress
            || stored.RequireHttpsMetadata != active.RequireHttpsMetadata;
        var appsChanged = stored.IsConfigured
            && (stored.Audience != active.Audience
                || stored.AppClientId != active.AppClientId
                || stored.AppScopes != active.AppScopes);
        var portalChanged = stored.IsPortalConfigured
            && (stored.PortalClientId != active.PortalClientId
                || stored.PortalClientSecret != active.PortalClientSecret);
        return providerChanged || appsChanged || portalChanged;
    }
}
