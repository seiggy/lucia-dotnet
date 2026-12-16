namespace LuciaMemberApp.Models;

/// <summary>One line of the month's usage breakdown: an agent, a chat, or a model.</summary>
public sealed record UsageSlice(string Key, string Label, decimal CostUsd, long InputTokens, long OutputTokens, int Calls);
