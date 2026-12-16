using System.Text.Json.Serialization;

namespace lucia.AgentHost.Conversation.Models;

/// <summary>
/// Device and session context from the Home Assistant voice pipeline.
/// Extracted from the request body so the command parser can use it for entity resolution
/// and the LLM fallback can reconstruct it as a system prompt.
/// </summary>
public sealed record ConversationContext
{
    [JsonPropertyName("timestamp")]
    /// <summary>
    /// When the user spoke or typed, in their local time. Without one, the server's local time is used.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;

    [JsonPropertyName("conversationId")]
    public string? ConversationId { get; init; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }

    [JsonPropertyName("deviceArea")]
    public string? DeviceArea { get; init; }

    [JsonPropertyName("deviceType")]
    public string? DeviceType { get; init; }

    [JsonPropertyName("userId")]
    public string? UserId { get; init; }

    /// <summary>
    /// Speaker name identified by the Wyoming voice platform's speaker verification.
    /// Populated server-side by stripping the <c>&lt;Name /&gt;</c> tag from the transcript.
    /// This display name is not a trusted identity for memory access.
    /// </summary>
    [JsonPropertyName("speakerId")]
    public string? SpeakerId { get; init; }

    [JsonIgnore]
    public string? EnrolledProfileId { get; init; }

    /// <summary>
    /// Family member ID from the authenticated principal. Set server-side only.
    /// </summary>
    [JsonIgnore]
    public string? MemberId { get; init; }

    /// <summary>
    /// Set server-side for requests from a family member's app, which are typed or dictated by
    /// an authenticated member rather than heard by a shared voice satellite.
    /// </summary>
    [JsonIgnore]
    public bool IsMemberApp { get; init; }

    [JsonIgnore]
    public bool IsVoiceRequest { get; init; }

    /// <summary>
    /// Set server-side when the request is authenticated by a dashboard session cookie
    /// rather than an API key, so a simulated Home Assistant device ID is not treated as speech.
    /// </summary>
    [JsonIgnore]
    public bool IsDashboardSession { get; init; }

    [JsonPropertyName("location")]
    public string? Location { get; init; }

    /// <summary>The device's IANA time zone, such as <c>America/Chicago</c>; automations the assistant creates use it.</summary>
    [JsonPropertyName("timeZone")]
    public string? TimeZone { get; init; }
}

