using lucia.AgentHost.Conversation;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// What the member app should do next: handle <see cref="Prompt"/> (run a call, or ask the member
/// about another device's call), show <see cref="Result"/>, or know the run is paused on
/// <see cref="Waiting"/> and will carry on by itself.
/// </summary>
public sealed record DeviceRunStep(DeviceRunPrompt? Prompt, ProcessingResult? Result, DeviceToolCall? Waiting = null)
{
    public DeviceToolCall? Call => Prompt?.Call;

    public static DeviceRunStep Next(DeviceRunPrompt prompt) => new(prompt, null);

    public static DeviceRunStep Finished(ProcessingResult result) => new(null, result);

    public static DeviceRunStep Paused(DeviceToolCall call, ProcessingResult? result = null) => new(null, result, call);
}
