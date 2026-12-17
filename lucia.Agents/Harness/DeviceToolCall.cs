using System.Text.Json;

namespace lucia.Agents.Harness;

/// <summary>
/// A device tool call parked until the device posts its result.
/// </summary>
public sealed class DeviceToolCall(string name, JsonElement arguments, string? callId = null)
{
    public string CallId { get; } = callId ?? Guid.NewGuid().ToString("N");

    public string Name { get; } = name;

    public JsonElement Arguments { get; } = arguments;

    /// <summary>The device that runs the call: the requesting device, or another of the member's devices.</summary>
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>False while the call is for a device that was offline and hasn't been sent it yet.</summary>
    public bool Delivered { get; set; } = true;

    /// <summary>What the device asked the member to allow, while that answer is outstanding.</summary>
    public string? ConsentAction { get; set; }

    /// <summary>The audit record the call finishes, when it changes something.</summary>
    public string? RecordId { get; set; }

    /// <summary>The model's id for the tool call this device call answers; its result goes back under that id.</summary>
    public string? ModelCallId { get; set; }

    internal TaskCompletionSource<DeviceToolResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The result, once the device has posted it.</summary>
    public Task<DeviceToolResult> Completion => Result.Task;
}
