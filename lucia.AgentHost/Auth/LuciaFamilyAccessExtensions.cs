using System.Threading.RateLimiting;
using lucia.AgentHost.Apis;
using lucia.AgentHost.Family;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Family;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace lucia.AgentHost.Auth;

public static class LuciaFamilyAccessExtensions
{
    /// <summary>
    /// Registers authentication (API key/session, internal token, optional OIDC), authorization
    /// policies, pairing rate limits, and the family services they depend on. Stores come from
    /// the data provider registration.
    /// </summary>
    public static IServiceCollection AddLuciaFamilyAccess(this IServiceCollection services, OidcAuthOptions oidcOptions)
    {
        services.AddSingleton<MemberPrincipalResolver>();
        services.AddSingleton<ActionBroker>();
        services.AddSingleton<MemberConversationPolicy>();
        services.AddSingleton<lucia.AgentHost.CodeExecution.ServerCodeSandbox>();
        services.AddSingleton<lucia.AgentHost.Harness.AssistantHarnessRunner>();
        services.AddSingleton<lucia.AgentHost.DeviceTools.HibernatedRunStore>();
        services.AddSingleton(sp => new lucia.AgentHost.DeviceTools.DeviceRunRegistry(
            sp.GetRequiredService<lucia.AgentHost.DeviceTools.HibernatedRunStore>(),
            sp.GetService<TimeProvider>(),
            sp.GetService<ILogger<lucia.AgentHost.DeviceTools.DeviceRunRegistry>>()));
        services.AddSingleton<lucia.AgentHost.DeviceTools.DeviceRunWaker>();
        services.AddSingleton<lucia.AgentHost.CustomAgents.CustomAgentService>();
        services.AddSingleton<lucia.AgentHost.Automations.AutomationService>();
        services.AddSingleton<lucia.AgentHost.DeviceTools.ConversationPages>();
        services.AddSingleton(sp => new lucia.AgentHost.DeviceTools.DeviceLinkRegistry(sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<DevicePairingService>();
        services.AddSingleton(sp => new FamilyMemberService(
            sp.GetRequiredService<IFamilyMemberStore>(),
            sp.GetRequiredService<IApiKeyService>(),
            sp.GetRequiredService<ILlmUsageStore>(),
            sp.GetRequiredService<IModelProviderRepository>(),
            sp.GetService<lucia.Wyoming.Diarization.ISpeakerProfileStore>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(oidcOptions);
        services.AddSingleton<OidcPortalSignIn>();

        var authentication = services.AddAuthentication(options =>
            {
                options.DefaultScheme = "MultiScheme";
                options.DefaultChallengeScheme = "MultiScheme";
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                AuthOptions.AuthenticationScheme, _ => { })
            .AddScheme<AuthenticationSchemeOptions, InternalTokenAuthenticationHandler>(
                InternalTokenDefaults.AuthenticationScheme, _ => { })
            .AddPolicyScheme("MultiScheme", "API Key, Internal Token or OIDC", options =>
            {
                options.ForwardDefaultSelector = context =>
                    LuciaAuthorization.SelectScheme(context, oidcOptions.IsConfigured);
            });
        if (oidcOptions.IsConfigured)
        {
            authentication.AddJwtBearer(LuciaAuthorization.OidcScheme, options =>
            {
                options.Authority = oidcOptions.Authority;
                if (!string.IsNullOrWhiteSpace(oidcOptions.MetadataAddress))
                {
                    options.MetadataAddress = oidcOptions.MetadataAddress;
                }
                options.Audience = oidcOptions.Audience;
                options.RequireHttpsMetadata = oidcOptions.RequireHttpsMetadata;
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var resolver = context.HttpContext.RequestServices.GetRequiredService<MemberPrincipalResolver>();
                        if (!await OidcMemberMapper.MapAsync(context.Principal!, resolver, context.HttpContext.RequestAborted)
                                .ConfigureAwait(false))
                        {
                            context.Fail("OIDC identity is not linked to an active family member.");
                        }
                    },
                };
            });
        }
        if (oidcOptions.IsPortalConfigured)
        {
            AddPortalSignIn(authentication, oidcOptions);
        }

        services.AddAuthorization(LuciaAuthorization.ConfigurePolicies);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(PairingApi.RedeemRateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });
        return services;
    }

    /// <summary>
    /// Authorization code flow with PKCE for the portal. The provider identity lands in a
    /// short-lived cookie that <see cref="Apis.OidcAuthApi"/> exchanges for a Lucia session.
    /// </summary>
    private static void AddPortalSignIn(AuthenticationBuilder authentication, OidcAuthOptions oidcOptions)
    {
        authentication
            .AddCookie(OidcPortalDefaults.ExternalCookieScheme, options =>
            {
                options.Cookie.Name = OidcPortalDefaults.ExternalCookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                options.SlidingExpiration = false;
            })
            .AddOpenIdConnect(OidcPortalDefaults.Scheme, options =>
            {
                options.SignInScheme = OidcPortalDefaults.ExternalCookieScheme;
                options.Authority = oidcOptions.Authority;
                if (!string.IsNullOrWhiteSpace(oidcOptions.MetadataAddress))
                {
                    options.MetadataAddress = oidcOptions.MetadataAddress;
                }
                options.RequireHttpsMetadata = oidcOptions.RequireHttpsMetadata;
                options.ClientId = oidcOptions.PortalClientId;
                options.ClientSecret = string.IsNullOrWhiteSpace(oidcOptions.PortalClientSecret)
                    ? null
                    : oidcOptions.PortalClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.CallbackPath = OidcPortalDefaults.CallbackPath;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.MapInboundClaims = false;
                options.SaveTokens = false;
                options.GetClaimsFromUserInfoEndpoint = false;
                options.ClaimActions.Remove("iss");

                // Appliances are often reached over plain HTTP on the home network. A query
                // response with Lax cookies works there; form_post needs SameSite=None, which
                // browsers only accept on HTTPS.
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

                options.Events = new OpenIdConnectEvents
                {
                    OnRemoteFailure = context =>
                    {
                        context.Response.Redirect(OidcPortalDefaults.LoginError("provider"));
                        context.HandleResponse();
                        return Task.CompletedTask;
                    },
                };
            });
    }
}

