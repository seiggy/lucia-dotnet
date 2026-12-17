namespace lucia.AgentHost.Automations;

/// <summary>
/// One run of an automation. <see cref="Status"/> is <c>reported</c> (its chat needs a look),
/// <c>quiet</c> (nothing to report; the chat is archived), <c>waiting</c> (hibernated until its
/// device answers or comes back online; replaced by how it ends) or <c>failed</c>.
/// </summary>
public sealed record AutomationRun(
    DateTimeOffset At,
    string Status,
    string Summary,
    string? ConversationId,
    IReadOnlyList<string> Refused,
    bool Unread);
