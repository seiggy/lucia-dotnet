namespace LuciaMemberApp.Models;

public sealed record KnowledgeEntry(string ProfileId, string Key, string Value, DateTime CreatedAt, DateTime? ExpiresAt);
