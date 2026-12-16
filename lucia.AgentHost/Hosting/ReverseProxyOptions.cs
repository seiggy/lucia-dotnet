namespace lucia.AgentHost.Hosting;

/// <summary>
/// Settings for running Lucia behind a reverse proxy, such as nginx terminating HTTPS with a
/// public host name. The proxy forwards X-Forwarded-For, -Proto, and -Host; Lucia trusts them
/// only from the proxies listed here, or from private networks when none are listed.
/// </summary>
public sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    public bool Enabled { get; set; }

    /// <summary>Proxy IP addresses, such as 192.168.1.10.</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Proxy networks in CIDR form, such as 192.168.1.0/24.</summary>
    public string[] KnownNetworks { get; set; } = [];
}
