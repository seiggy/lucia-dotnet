namespace LuciaMemberApp.Models;

/// <summary>A reply, a device tool call to run and post back under RunId (tool_call), or another device's call to approve (consent).</summary>
public sealed record ConversationReply(string Type, string? Text, string? ConversationId, bool NeedsInput, string? RunId = null, DeviceToolCallRequest? ToolCall = null, DeviceConsentPrompt? Consent = null);
