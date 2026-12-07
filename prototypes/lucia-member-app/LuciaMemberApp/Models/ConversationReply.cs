namespace LuciaMemberApp.Models;

/// <summary>A reply, or (type tool_call) a device tool call to run and post back under RunId.</summary>
public sealed record ConversationReply(string Type, string? Text, string? ConversationId, bool NeedsInput, string? RunId = null, DeviceToolCallRequest? ToolCall = null);
