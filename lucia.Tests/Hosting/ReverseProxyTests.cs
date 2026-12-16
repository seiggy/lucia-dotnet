using lucia.AgentHost.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

namespace lucia.Tests.Hosting;

public sealed class ReverseProxyTests
{
    private static async Task<string> SeenAsync(bool enabled)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["ReverseProxy:Enabled"] = enabled ? "true" : "false";
        builder.AddLuciaReverseProxy();
        await using var app = builder.Build();
        app.UseLuciaReverseProxy();
        app.MapGet("/seen", (HttpContext context) => $"{context.Request.Scheme}://{context.Request.Host}");
        await app.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/seen");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", "lucia.example.com");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");
        var response = await app.GetTestClient().SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task BehindAProxy_LuciaSeesThePublicSchemeAndHost()
    {
        Assert.Equal("https://lucia.example.com", await SeenAsync(enabled: true));
    }

    [Fact]
    public async Task WithoutTheSetting_ForwardedHostIsIgnored()
    {
        // Proto from loopback was always honored; only the host name is new behind the setting.
        Assert.EndsWith("://localhost", await SeenAsync(enabled: false));
    }
}
