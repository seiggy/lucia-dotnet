namespace lucia.Agents.Models;

/// <summary>
/// One stored exchange. <see cref="ConversationId"/> is null for turns recorded before
/// conversation IDs were kept, or when the request had none.
/// </summary>
public sealed record ChatHistoryTurn(string? ConversationId, string UserMessage, string AssistantResponse, DateTime CreatedAt);
