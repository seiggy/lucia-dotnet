namespace lucia.Agents.Family;

/// <summary>
/// The agent making the model calls inside it, so a member's usage can be broken down by agent.
/// Every agent's chat client is wrapped by the tracing client, which begins one around each call.
/// </summary>
public sealed class UsageAgentScope : IDisposable
{
    private static readonly AsyncLocal<string?> s_current = new();
    private readonly string? _previous;

    private UsageAgentScope(string agentId)
    {
        _previous = s_current.Value;
        s_current.Value = agentId;
    }

    public static string? Current => s_current.Value;

    public static UsageAgentScope Begin(string agentId) => new(agentId);

    public void Dispose() => s_current.Value = _previous;
}
