namespace LuciaMemberApp.Services.DeviceTools.Web;

/// <summary>Whether a web address is on an automation's sites: the site itself or one of its subdomains.</summary>
public static class SiteList
{
    public static bool Allows(IReadOnlyList<string> sites, Uri? address) =>
        address is { Scheme: "https" or "http" }
        && sites.Any(site => address.Host.Equals(site, StringComparison.OrdinalIgnoreCase)
            || address.Host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase));

    public static bool Allows(IReadOnlyList<string> sites, string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var address) && Allows(sites, address);
}
