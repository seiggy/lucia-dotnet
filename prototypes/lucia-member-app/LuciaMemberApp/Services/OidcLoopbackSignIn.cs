using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LuciaMemberApp.Models;

namespace LuciaMemberApp.Services;

/// <summary>
/// Authorization code flow with PKCE and an RFC 8252 loopback redirect
/// (http://127.0.0.1:{port}/oauth/callback), as the member app guide specifies for desktop.
/// </summary>
public static class OidcLoopbackSignIn
{
    public static async Task<string> SignInAsync(OidcAppSettings settings, Func<Uri, Task> openBrowser, CancellationToken ct)
    {
        using var http = new HttpClient();
        var discoveryUrl = settings.MetadataAddress
            ?? $"{settings.Authority.TrimEnd('/')}/.well-known/openid-configuration";
        using var discovery = JsonDocument.Parse(await http.GetStringAsync(discoveryUrl, ct));
        var authorizeEndpoint = discovery.RootElement.GetProperty("authorization_endpoint").GetString()!;
        var tokenEndpoint = discovery.RootElement.GetProperty("token_endpoint").GetString()!;

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var port = FreeLoopbackPort();
        var redirectUri = $"http://127.0.0.1:{port}/oauth/callback";

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/oauth/callback/");
        listener.Start();

        var query = string.Join('&', new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = settings.ClientId,
            ["redirect_uri"] = redirectUri,
            ["scope"] = settings.Scopes,
            ["state"] = state,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        }.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
        await openBrowser(new Uri($"{authorizeEndpoint}?{query}"));

        var context = await listener.GetContextAsync().WaitAsync(ct);
        var callback = System.Web.HttpUtility.ParseQueryString(context.Request.Url!.Query);
        await RespondAsync(context.Response, callback["error"] is null
            ? "You're signed in to Lucia. You can close this tab."
            : "Sign-in didn't finish. Return to Lucia and try again.");

        if (callback["error"] is { } error)
        {
            throw new LuciaApiException($"Single sign-on failed: {callback["error_description"] ?? error}.");
        }
        if (callback["state"] != state || callback["code"] is not { } code)
        {
            throw new LuciaApiException("Single sign-on returned an unexpected response. Try again.");
        }

        var token = await http.PostAsync(tokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = settings.ClientId,
            ["code_verifier"] = verifier,
        }), ct);
        using var tokenBody = JsonDocument.Parse(await token.Content.ReadAsStringAsync(ct));
        if (!token.IsSuccessStatusCode || !tokenBody.RootElement.TryGetProperty("access_token", out var accessToken))
        {
            throw new LuciaApiException("The sign-in provider didn't issue an access token.");
        }
        return accessToken.GetString()!;
    }

    private static int FreeLoopbackPort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task RespondAsync(HttpListenerResponse response, string message)
    {
        var html = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Lucia</title><p style=\"font:16px system-ui;margin:4rem auto;max-width:32rem\">{WebUtility.HtmlEncode(message)}</p>");
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = html.Length;
        await response.OutputStream.WriteAsync(html);
        response.Close();
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
