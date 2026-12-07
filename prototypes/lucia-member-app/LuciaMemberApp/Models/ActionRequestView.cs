using System.Text.Json;

namespace LuciaMemberApp.Models;

public sealed record ActionRequestView(
    string Id,
    MemberSummary Requester,
    string CapabilityId,
    string? AgentId,
    JsonElement Arguments,
    string Summary,
    string Status,
    DateTime CreatedAt,
    DateTime ExpiresAt);
