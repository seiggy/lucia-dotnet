using System.Text.Json.Serialization;

namespace lucia.AgentHost.Conversation.Models;

/// <summary>The member's answer, on the device they're using, to a consent request from another of their devices.</summary>
public sealed record DeviceConsentAnswer
{
    [JsonPropertyName("callId")]
    public required string CallId { get; init; }

    [JsonPropertyName("allow")]
    public bool Allow { get; init; }
}
