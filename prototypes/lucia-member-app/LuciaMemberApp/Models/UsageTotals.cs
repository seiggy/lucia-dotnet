namespace LuciaMemberApp.Models;

public sealed record UsageTotals(int Calls, long InputTokens, long OutputTokens, decimal CostUsd);
