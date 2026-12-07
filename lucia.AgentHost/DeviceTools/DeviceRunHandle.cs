using lucia.AgentHost.Conversation;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// A device run and the conversation processing it belongs to.
/// </summary>
public sealed record DeviceRunHandle(DeviceRun Run, Task<ProcessingResult> Processing);
