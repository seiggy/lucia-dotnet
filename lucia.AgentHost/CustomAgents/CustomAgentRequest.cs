using System.Text.Json.Serialization;

namespace lucia.AgentHost.CustomAgents;

/// <summary>What a member sends to create or change one of their agents.</summary>
public sealed record CustomAgentRequest
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("instructions")]
    public string Instructions { get; init; } = string.Empty;

    [JsonPropertyName("modelProviderId")]
    public string? ModelProviderId { get; init; }

    [JsonPropertyName("reasoningEffort")]
    public string? ReasoningEffort { get; init; }

    [JsonPropertyName("shared")]
    public bool Shared { get; init; }
}
