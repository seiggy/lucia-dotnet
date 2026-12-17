using System.Text.Json;
using System.Text.Json.Serialization;
using lucia.Agents.Harness;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// Something for a linked device: "tool_call" (run a call for a run another device started),
/// "consent_answer" (the member's answer to that call's consent request), or "session" (a chat
/// changed on another device), or "run" (a run this device started has something for it again: fetch its step).
/// </summary>
public sealed record DeviceLinkEvent
{
    public const string ToolCallType = "tool_call";
    public const string ConsentAnswerType = "consent_answer";
    public const string SessionType = "session";
    public const string RunType = "run";

    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("runId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RunId { get; init; }

    [JsonPropertyName("conversationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConversationId { get; init; }

    [JsonPropertyName("callId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CallId { get; init; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    [JsonPropertyName("arguments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Arguments { get; init; }

    /// <summary>The device the member asked from.</summary>
    [JsonPropertyName("from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? From { get; init; }

    /// <summary>For an automation's call: the only sites the device's browser may be on. Null for no limit.</summary>
    [JsonPropertyName("allowedSites")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? AllowedSites { get; init; }

    [JsonPropertyName("allow")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Allow { get; init; }

    public static DeviceLinkEvent ForCall(string runId, DeviceToolCall call, string from, string? conversationId) => new()
    {
        Type = ToolCallType,
        RunId = runId,
        CallId = call.CallId,
        Name = call.Name,
        Arguments = call.Arguments,
        From = from,
        ConversationId = conversationId,
    };

    public static DeviceLinkEvent ForConsent(string runId, string callId, bool allow) => new()
    {
        Type = ConsentAnswerType,
        RunId = runId,
        CallId = callId,
        Allow = allow,
    };

    public static DeviceLinkEvent ForSession(string conversationId) => new() { Type = SessionType, ConversationId = conversationId };

    public static DeviceLinkEvent ForRun(string runId, string? conversationId) => new() { Type = RunType, RunId = runId, ConversationId = conversationId };
}
