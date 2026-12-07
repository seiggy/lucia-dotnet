namespace LuciaMemberApp.Models;

public sealed record UsageRecord(string Id, DateTime Timestamp, string? ProviderId, string? Model, long InputTokens, long OutputTokens, decimal CostUsd);
