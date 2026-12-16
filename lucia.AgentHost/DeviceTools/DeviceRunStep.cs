using lucia.AgentHost.Conversation;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// What the member app should do next: handle <see cref="Prompt"/> (run a call, or ask the member
/// about another device's call), or show <see cref="Result"/>.
/// </summary>
public sealed record DeviceRunStep(DeviceRunPrompt? Prompt, ProcessingResult? Result)
{
    public DeviceToolCall? Call => Prompt?.Call;

    public static DeviceRunStep Next(DeviceRunPrompt prompt) => new(prompt, null);

    public static DeviceRunStep Finished(ProcessingResult result) => new(null, result);
}
