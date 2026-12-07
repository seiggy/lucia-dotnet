namespace LuciaMemberApp.Models;

public sealed record SessionSummary(string ConversationId, string Title, DateTime StartedAt, DateTime LastActiveAt, int TurnCount);
