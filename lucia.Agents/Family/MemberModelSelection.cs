namespace lucia.Agents.Family;

/// <summary>
/// The model provider a member picked for one request. <see cref="MemberModelChatClient"/>
/// uses it only when the member's controls allow that provider.
/// </summary>
public sealed class MemberModelSelection : IDisposable
{
    private static readonly AsyncLocal<MemberModelSelection?> s_current = new();
    private readonly MemberModelSelection? _previous;
    private bool _disposed;

    private MemberModelSelection(string providerId)
    {
        _previous = s_current.Value;
        ProviderId = providerId;
        s_current.Value = this;
    }

    public string ProviderId { get; }

    public static string? Current => s_current.Value?.ProviderId;

    public static MemberModelSelection Begin(string providerId) => new(providerId);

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
