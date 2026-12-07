using lucia.AgentHost.Conversation;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// What the member app should do next: run <see cref="Call"/> on the device, or show <see cref="Result"/>.
/// </summary>
public sealed record DeviceRunStep(DeviceToolCall? Call, ProcessingResult? Result)
{
    public static DeviceRunStep ToolCall(DeviceToolCall call) => new(call, null);

    public static DeviceRunStep Finished(ProcessingResult result) => new(null, result);
}
