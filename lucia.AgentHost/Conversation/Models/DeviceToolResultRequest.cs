using System.Text.Json.Serialization;

namespace lucia.AgentHost.Conversation.Models;

/// <summary>
/// What the device did with a parked tool call: <c>ok</c>, <c>error</c>, or <c>declined</c>.
/// </summary>
public sealed record DeviceToolResultRequest
{
    [JsonPropertyName("callId")]
    public required string CallId { get; init; }

    [JsonPropertyName("status")]
    public required string Status { get; init; }

    [JsonPropertyName("output")]
    public string Output { get; init; } = string.Empty;
}
