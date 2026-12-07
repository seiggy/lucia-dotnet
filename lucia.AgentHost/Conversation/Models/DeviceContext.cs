using System.Text.Json.Serialization;
using lucia.Agents.Harness;

namespace lucia.AgentHost.Conversation.Models;

/// <summary>
/// The member's device and the tools it offers for this request. Only the member app sends it.
/// </summary>
public sealed record DeviceContext
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("platform")]
    public string? Platform { get; init; }

    [JsonPropertyName("tools")]
    public IReadOnlyList<DeviceToolDeclaration> Tools { get; init; } = [];
}
