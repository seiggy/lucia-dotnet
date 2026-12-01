using lucia.Agents.Auth;

namespace lucia.AgentHost.Auth;

/// <summary>
/// Writes the portal session cookie the same way for API key and single sign-on logins.
/// </summary>
public static class PortalSessionCookie
{
    public static void Append(HttpContext httpContext, AuthOptions options, string value) =>
        httpContext.Response.Cookies.Append(options.CookieName, value, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = httpContext.Request.IsHttps,
            MaxAge = options.SessionLifetime,
            Path = "/",
        });
}
