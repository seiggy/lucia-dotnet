using System.Collections.Concurrent;

namespace lucia.Agents.Family;

/// <summary>
/// The permissions of a scheduled automation run, which has nobody watching to approve anything.
/// While it is active the broker mediates every tool call: blocked capabilities are always denied,
/// read-only tools proceed, and a state-changing tool proceeds only when the automation pre-approved
/// it (by agent ID or tool name). Everything is still subject to the member's family rules.
/// </summary>
public sealed class AutomationPolicyScope : IDisposable
{
    private static readonly AsyncLocal<AutomationPolicyScope?> s_current = new();
    private readonly AutomationPolicyScope? _previous;
    private readonly HashSet<string> _allowed;
    private readonly HashSet<string> _blocked;
    private readonly ConcurrentQueue<string> _refused = new();
    private bool _disposed;

    private AutomationPolicyScope(string name, IEnumerable<string> allowed, IEnumerable<string> blocked, IEnumerable<string>? sites)
    {
        Sites = sites?.ToArray();
        _previous = s_current.Value;
        Name = name;
        _allowed = allowed.Select(CapabilityIds.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _blocked = blocked.Select(CapabilityIds.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        s_current.Value = this;
    }

    public string Name { get; }

    /// <summary>The only sites its device's browser may open, subdomains included; null when it has no browser limit.</summary>
    public IReadOnlyList<string>? Sites { get; }

    /// <summary>Tools this run wanted but wasn't allowed to use, in the order it tried them.</summary>
    public IReadOnlyList<string> Refused => [.. _refused];

    public static AutomationPolicyScope? Current => s_current.Value;

    public static AutomationPolicyScope Begin(string name, IEnumerable<string> allowed, IEnumerable<string> blocked, IEnumerable<string>? sites = null) =>
        new(name, allowed, blocked, sites);

    /// <summary>Why the automation may not open <paramref name="url"/>, or null when it may.</summary>
    public string? SiteRefusal(string url)
    {
        if (Sites is null || IsAllowedSite(url, Sites))
        {
            return null;
        }
        _refused.Enqueue($"open {url}");
        return $"The automation \"{Name}\" may only open {(Sites.Count == 0 ? "no websites" : string.Join(", ", Sites))}. Don't try another site.";
    }

    /// <summary>True when the URL is http(s) on one of the sites or a subdomain of one.</summary>
    public static bool IsAllowedSite(string url, IReadOnlyList<string> sites) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"
        && sites.Any(site => uri.Host.Equals(site, StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase));

    /// <summary>Why the automation may not run this tool, or null when it may.</summary>
    public string? Refusal(string agentId, string toolName)
    {
        var tool = CapabilityIds.Normalize(toolName);
        if (_blocked.Contains(tool) || _blocked.Contains(agentId))
        {
            _refused.Enqueue(tool);
            return $"The automation \"{Name}\" blocks {tool}. Do not try another way to do it.";
        }
        if (!RolePresets.IsReadOnly(tool) && !_allowed.Contains(tool) && !_allowed.Contains(agentId))
        {
            _refused.Enqueue(tool);
            return $"This was not done: {tool} is not pre-approved for the automation \"{Name}\". "
                + "Don't try another way. Say what you would have done so the member can decide.";
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        s_current.Value = _previous;
        _disposed = true;
    }
}
