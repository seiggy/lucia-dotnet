using System.Text.Json;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// A device run saved while it waits on a person or an offline device: how to rebuild it, the call
/// it's waiting on, and the agent's messages so far (as Microsoft.Extensions.AI chat messages).
/// </summary>
public sealed record HibernatedRun
{
    public required string RunId { get; init; }

    public required DeviceRunRecipe Recipe { get; init; }

    public required HibernatedCall Call { get; init; }

    public required JsonElement Messages { get; init; }

    public required DateTimeOffset At { get; init; }
}
