using System.Text.Json;

namespace lucia.Agents.Harness;

/// <summary>
/// A device tool call parked until the device posts its result.
/// </summary>
public sealed class DeviceToolCall(string name, JsonElement arguments)
{
    public string CallId { get; } = Guid.NewGuid().ToString("N");

    public string Name { get; } = name;

    public JsonElement Arguments { get; } = arguments;

    /// <summary>The device that runs the call: the requesting device, or another of the member's devices.</summary>
    public string DeviceId { get; init; } = string.Empty;

    internal TaskCompletionSource<DeviceToolResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
