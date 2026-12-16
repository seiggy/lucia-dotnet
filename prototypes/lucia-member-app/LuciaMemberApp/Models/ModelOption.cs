namespace LuciaMemberApp.Models;

/// <summary>A chat model this member may pick, from GET /api/me/models.</summary>
public sealed record ModelOption(string Id, string Name, string Model, bool IsDefault, int? ContextWindowTokens = null, int? MaxOutputTokens = null, bool SupportsReasoning = false)
{
    public string Label => Model.Length == 0 ? Name : $"{Name} · {Model}";

    /// <summary>Stands for "no model of its own" in pickers; the chat's model applies.</summary>
    public override string ToString() => Label;

    public static ModelOption ChatDefault { get; } = new(string.Empty, "Chat default", string.Empty, false);
}
