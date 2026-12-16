namespace lucia.Agents.Family;

/// <summary>
/// The family member a request runs for, carried through agent and tool execution for one
/// request. No scope means the request is not attributed to a member and is not mediated.
/// </summary>
public sealed class MemberActionScope : IDisposable
{
    private static readonly AsyncLocal<MemberActionScope?> s_current = new();
    private readonly MemberActionScope? _previous;
    private bool _disposed;

    private MemberActionScope(FamilyMember member, ActionBroker broker, string? conversationId, string? timeZone)
    {
        TimeZone = timeZone;
        _previous = s_current.Value;
        Member = member;
        Broker = broker;
        ConversationId = conversationId;
        s_current.Value = this;
    }

    public FamilyMember Member { get; }

    public ActionBroker Broker { get; }

    /// <summary>The conversation this request belongs to, so model usage can be shown per chat.</summary>
    public string? ConversationId { get; }

    /// <summary>The IANA time zone the member's device reported, when it did.</summary>
    public string? TimeZone { get; }

    public static MemberActionScope? Current => s_current.Value;

    public static MemberActionScope Begin(FamilyMember member, ActionBroker broker, string? conversationId = null, string? timeZone = null) =>
        new(member, broker, conversationId, timeZone);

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
