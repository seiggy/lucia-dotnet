using System.Text.Json.Serialization;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>A device's registration: its name, platform, shell, and the tools it offers the member's other devices.</summary>
public sealed record DeviceRegistrationRequest
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("platform")]
    public string? Platform { get; init; }

    [JsonPropertyName("shell")]
    public string? Shell { get; init; }

    [JsonPropertyName("tools")]
    public IReadOnlyList<DeviceToolDeclaration> Tools { get; init; } = [];
}
