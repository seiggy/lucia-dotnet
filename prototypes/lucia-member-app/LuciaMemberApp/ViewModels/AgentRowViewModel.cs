using LuciaMemberApp.Models;

namespace LuciaMemberApp.ViewModels;

/// <summary>An agent in the list: the member's own, or one someone shared with the family.</summary>
public sealed class AgentRowViewModel(CustomAgentInfo agent, bool isMine)
{
    public CustomAgentInfo Agent { get; } = agent;

    public bool IsMine { get; } = isMine;

    public string Name => Agent.Name;

    public string Description => string.IsNullOrWhiteSpace(Agent.Description) ? Excerpt(Agent.Instructions) : Agent.Description!;

    public string Owner => IsMine
        ? Agent.Shared ? "Yours · shared with the family" : "Yours · only you"
        : $"Shared by {Agent.OwnerName ?? "a family member"}";

    public override string ToString() => Name;

    private static string Excerpt(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 140 ? line[..140] + "…" : line;
    }
}
