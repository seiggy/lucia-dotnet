namespace LuciaMemberApp.Models;

/// <summary>Where this month's spend went, by agent, by chat, and by model.</summary>
public sealed record UsageBreakdown(List<UsageSlice> Agents, List<UsageSlice> Chats, List<UsageSlice> Models);
