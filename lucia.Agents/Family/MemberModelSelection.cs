using Microsoft.Extensions.AI;

namespace lucia.Agents.Family;

/// <summary>
/// The model provider and reasoning level a member picked for one request.
/// <see cref="MemberModelChatClient"/> uses the provider only when the member's controls allow it,
/// and the reasoning level only on models that support one.
/// </summary>
public sealed class MemberModelSelection : IDisposable
{
    private static readonly AsyncLocal<MemberModelSelection?> s_current = new();
    private readonly MemberModelSelection? _previous;
    private bool _disposed;

    private MemberModelSelection(string? providerId, ReasoningEffort? reasoning)
    {
        _previous = s_current.Value;
        ProviderId = providerId;
        Reasoning = reasoning;
        s_current.Value = this;
    }

    public string? ProviderId { get; }

    public ReasoningEffort? Reasoning { get; }

    public static string? Current => s_current.Value?.ProviderId;

    public static ReasoningEffort? CurrentReasoning => s_current.Value?.Reasoning;

    public static MemberModelSelection Begin(string? providerId, ReasoningEffort? reasoning = null) => new(providerId, reasoning);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        s_current.Value = _previous;
        _disposed = true;
    }
}
