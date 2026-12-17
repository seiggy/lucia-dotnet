using lucia.AgentHost.Conversation;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// A device run and the conversation processing it belongs to. <see cref="Recipe"/> lets the run
/// hibernate and be rebuilt; a run without one can't hibernate.
/// </summary>
public sealed record DeviceRunHandle(DeviceRun Run, Task<ProcessingResult> Processing)
{
    /// <summary>Requests waiting for this run's next step right now.</summary>
    public int Waiters;

    public DeviceRunRecipe? Recipe { get; init; }

    public DateTimeOffset Started { get; init; }
}
