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

    /// <summary>What the member calls this device, such as "Alex's iPhone".</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>Another of the member's linked devices whose tools this request may also use.</summary>
    [JsonPropertyName("targetDeviceId")]
    public string? TargetDeviceId { get; init; }

    [JsonPropertyName("platform")]
    public string? Platform { get; init; }

    /// <summary>The shell the device runs commands in, such as "PowerShell 7.6", so the assistant writes for it.</summary>
    [JsonPropertyName("shell")]
    public string? Shell { get; init; }

    [JsonPropertyName("tools")]
    public IReadOnlyList<DeviceToolDeclaration> Tools { get; init; } = [];
}
