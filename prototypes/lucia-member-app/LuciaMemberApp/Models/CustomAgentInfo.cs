namespace LuciaMemberApp.Models;

/// <summary>A member's saved agent: instructions Lucia follows on top of its own, with an optional default model.</summary>
public sealed record CustomAgentInfo(
    string Id,
    string OwnerId,
    string? OwnerName,
    string Name,
    string? Description,
    string Instructions,
    string? ModelProviderId,
    string? ReasoningEffort,
    bool Shared,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Stands for "no custom agent" in pickers: Lucia on its own.</summary>
    public override string ToString() => Name;

    public static CustomAgentInfo None { get; } = new(string.Empty, string.Empty, null, "Lucia", "No custom agent", string.Empty, null, null, false, default);
}
