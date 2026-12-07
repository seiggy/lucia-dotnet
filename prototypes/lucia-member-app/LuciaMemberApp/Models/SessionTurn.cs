namespace LuciaMemberApp.Models;

public sealed record SessionTurn(string UserMessage, string AssistantResponse, DateTime CreatedAt);
