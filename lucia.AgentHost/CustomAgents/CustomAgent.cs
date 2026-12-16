using System.Text.Json.Serialization;

namespace lucia.AgentHost.CustomAgents;

/// <summary>
/// A member's own agent: instructions added to Lucia's, and the model and reasoning its chats
/// start with. <see cref="Shared"/> agents are usable by the whole family; only the owner edits them.
/// </summary>
public sealed record CustomAgent
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("ownerId")]
    public required string OwnerId { get; init; }

    [JsonPropertyName("ownerName")]
    public string? OwnerName { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("instructions")]
    public required string Instructions { get; init; }

    [JsonPropertyName("modelProviderId")]
    public string? ModelProviderId { get; init; }

    [JsonPropertyName("reasoningEffort")]
    public string? ReasoningEffort { get; init; }

    [JsonPropertyName("shared")]
    public bool Shared { get; init; }

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; init; }
}
