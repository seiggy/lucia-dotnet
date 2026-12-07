namespace LuciaMemberApp.Models;

/// <summary>What the app remembers between launches. Exactly one of ApiKey or AccessToken is set.</summary>
public sealed record SavedCredentials(string Server, string? ApiKey, string? AccessToken);
