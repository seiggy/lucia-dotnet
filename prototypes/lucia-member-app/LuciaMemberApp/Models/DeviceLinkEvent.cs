using System.Text.Json;

namespace LuciaMemberApp.Models;

/// <summary>
/// From the server for this device: tool_call (run a call another device's chat asked for),
/// consent_answer (the member's answer to this device's consent request), or session (a chat changed).
/// An automation's calls carry AllowedSites: the only sites the browser may be on for them.
/// </summary>
public sealed record DeviceLinkEvent(string Type, string? RunId, string? ConversationId, string? CallId, string? Name, JsonElement? Arguments, string? From, bool? Allow, IReadOnlyList<string>? AllowedSites = null);
