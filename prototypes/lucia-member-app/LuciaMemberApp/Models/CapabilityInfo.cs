namespace LuciaMemberApp.Models;

/// <summary>Something an automation can pre-approve or block: one of Lucia's agents, or device tools.</summary>
public sealed record CapabilityInfo(string Id, string Name, string? Description);
