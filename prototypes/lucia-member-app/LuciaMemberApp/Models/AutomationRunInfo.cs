namespace LuciaMemberApp.Models;

/// <summary>One automation run: <c>reported</c>, <c>quiet</c> or <c>failed</c>.</summary>
public sealed record AutomationRunInfo(DateTimeOffset At, string Status, string Summary, string? ConversationId, IReadOnlyList<string> Refused, bool Unread);
