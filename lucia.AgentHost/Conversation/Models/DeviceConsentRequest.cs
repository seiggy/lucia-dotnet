using System.Text.Json.Serialization;

namespace lucia.AgentHost.Conversation.Models;

/// <summary>A device running another device's call needs the member's yes; <see cref="Action"/> says what it will do.</summary>
public sealed record DeviceConsentRequest
{
    [JsonPropertyName("callId")]
    public required string CallId { get; init; }

    [JsonPropertyName("action")]
    public required string Action { get; init; }
}
