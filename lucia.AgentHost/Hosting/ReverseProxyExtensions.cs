using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace lucia.AgentHost.Hosting;

/// <summary>
/// Wires forwarded headers. Off: only X-Forwarded-For and -Proto from loopback, as before.
/// On: For, Proto, and Host from the configured proxies (or private networks when none are
/// set), so Lucia sees the public scheme and host name. Pairing links, sign-in redirects,
/// cookies, and the desktop app's update feed then use the address people actually visit.
/// </summary>
public static class ReverseProxyExtensions
{
    private static readonly string[] PrivateNetworks = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "fc00::/7", "::1/128"];

    public static IHostApplicationBuilder AddLuciaReverseProxy(this IHostApplicationBuilder builder)
    {
        var proxy = builder.Configuration.GetSection(ReverseProxyOptions.SectionName).Get<ReverseProxyOptions>() ?? new();
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            if (!proxy.Enabled)
            {
                return;
            }

            options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost;
            options.KnownProxies.Clear();
#pragma warning disable ASPDEPR005
            options.KnownNetworks.Clear();
#pragma warning restore ASPDEPR005
            options.KnownIPNetworks.Clear();
            foreach (var address in proxy.KnownProxies)
            {
                options.KnownProxies.Add(IPAddress.Parse(address));
            }
            foreach (var network in proxy.KnownProxies.Length == 0 && proxy.KnownNetworks.Length == 0 ? PrivateNetworks : proxy.KnownNetworks)
            {
                var parts = network.Split('/');
                // A NuGet package also named System.Net.IPNetwork hides the BCL type here.
#pragma warning disable ASPDEPR005
                options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse(parts[0]), int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
#pragma warning restore ASPDEPR005
            }
        });
        return builder;
    }

    /// <summary>Must run before anything that reads the scheme, host, or client address.</summary>
    public static IApplicationBuilder UseLuciaReverseProxy(this IApplicationBuilder app) => app.UseForwardedHeaders();
}
