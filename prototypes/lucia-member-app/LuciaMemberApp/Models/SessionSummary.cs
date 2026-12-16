namespace LuciaMemberApp.Models;

/// <summary>
/// A chat; DeviceId is the device its tools run on, when the server remembers it. AgentId is the
/// custom agent it uses, AutomationId the automation that started it, and PageUrl the web page it last opened.
/// </summary>
public sealed record SessionSummary(
    string ConversationId,
    string Title,
    DateTime StartedAt,
    DateTime LastActiveAt,
    int TurnCount,
    string? DeviceId = null,
    string? AgentId = null,
    string? AutomationId = null,
    bool Unread = false,
    string? PageUrl = null);
