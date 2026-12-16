namespace lucia.Agents.Family;

/// <summary>
/// The web addresses an administrator lets a member's code sandbox reach. Each entry is a
/// domain with an optional scheme ("pypi.org" means https://pypi.org); paths aren't allowed.
/// </summary>
public static class SandboxDomains
{
    public const int MaxDomains = 20;

    public static (List<string>? Domains, string? Error) Normalize(IEnumerable<string>? entries)
    {
        var domains = new List<string>();
        foreach (var raw in entries ?? [])
        {
            var entry = raw?.Trim() ?? string.Empty;
            if (entry.Length == 0)
            {
                continue;
            }
            var withScheme = entry.Contains("://", StringComparison.Ordinal) ? entry : $"https://{entry}";
            if (!Uri.TryCreate(withScheme, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("https" or "http")
                || Uri.CheckHostName(uri.Host) is not (UriHostNameType.Dns or UriHostNameType.IPv4)
                || uri.AbsolutePath != "/" || uri.Query.Length > 0 || !string.IsNullOrEmpty(uri.UserInfo))
            {
                return (null, $"\"{entry}\" isn't a domain. Use a domain like pypi.org or https://api.github.com, without a path.");
            }
            var normalized = uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
            if (!domains.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                domains.Add(normalized);
            }
        }
        return domains.Count > MaxDomains ? (null, $"Allow at most {MaxDomains} domains.") : (domains, null);
    }
}
