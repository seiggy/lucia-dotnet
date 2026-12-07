namespace LuciaMemberApp.Models;

/// <summary>A chat model this member may pick, from GET /api/me/models.</summary>
public sealed record ModelOption(string Id, string Name, string Model, bool IsDefault)
{
    public string Label => $"{Name} · {Model}";
}
