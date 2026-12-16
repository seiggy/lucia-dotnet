namespace lucia.AgentHost.Family;

/// <summary>One line of a member's usage breakdown: an agent, a chat, or a model.</summary>
public sealed record UsageSlice(string Key, string Label, decimal CostUsd, long InputTokens, long OutputTokens, int Calls);
