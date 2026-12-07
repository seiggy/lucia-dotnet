namespace LuciaMemberApp.Models;

public sealed record OidcAppSettings(string Authority, string? MetadataAddress, string ClientId, string? Audience, string Scopes);
