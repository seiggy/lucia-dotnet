namespace LuciaMemberApp.Models;

/// <summary>How full a chat's context is: the latest model call's tokens against that model's window.</summary>
public sealed record SessionContext(long UsedTokens, int? WindowTokens, string? Model);
