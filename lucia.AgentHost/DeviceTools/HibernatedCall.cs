using System.Text.Json;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>The call a hibernated run is waiting on, as saved.</summary>
public sealed record HibernatedCall(string CallId, string Name, JsonElement Arguments, string DeviceId, bool Delivered, string? ConsentAction, string? RecordId, string? ModelCallId)
{
    public static HibernatedCall From(DeviceToolCall call) =>
        new(call.CallId, call.Name, call.Arguments, call.DeviceId, call.Delivered, call.ConsentAction, call.RecordId, call.ModelCallId);

    public DeviceToolCall ToCall() => new(Name, Arguments, CallId)
    {
        DeviceId = DeviceId,
        Delivered = Delivered,
        ConsentAction = ConsentAction,
        RecordId = RecordId,
        ModelCallId = ModelCallId,
    };
}
