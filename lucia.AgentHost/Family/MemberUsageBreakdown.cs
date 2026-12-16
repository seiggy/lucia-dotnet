using lucia.Agents.Family;

namespace lucia.AgentHost.Family;

/// <summary>
/// Where a member's spend went this month: by agent, by chat (titled by its first message), and
/// by model. Usage recorded before attribution existed, or outside a chat (voice), is grouped as
/// "other" with an empty key.
/// </summary>
public static class MemberUsageBreakdown
{
    public const string OtherChats = "Voice and other requests";

    public static object Build(
        IReadOnlyList<LlmUsageRecord> records,
        IReadOnlyDictionary<string, string> chatTitles,
        IReadOnlyDictionary<string, string> modelNames) => new
    {
        agents = Slice(records, r => r.AgentId, key => key.Length == 0 ? "Other" : key),
        chats = Slice(records, r => r.ConversationId, key => key.Length == 0 ? OtherChats : chatTitles.GetValueOrDefault(key, "Earlier chat")),
        models = Slice(records, r => r.ProviderId, key => modelNames.GetValueOrDefault(key, key)),
    };

    private static List<UsageSlice> Slice(IReadOnlyList<LlmUsageRecord> records, Func<LlmUsageRecord, string?> key, Func<string, string> label) =>
        [.. records
            .GroupBy(r => key(r) ?? string.Empty)
            .Select(g => new UsageSlice(g.Key, label(g.Key), g.Sum(r => r.CostUsd), g.Sum(r => r.InputTokens), g.Sum(r => r.OutputTokens), g.Count()))
            .OrderByDescending(s => s.CostUsd)
            .ThenByDescending(s => s.InputTokens + s.OutputTokens)];
}
