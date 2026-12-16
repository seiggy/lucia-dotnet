using System.Text.Json.Serialization;

namespace lucia.AgentHost.Conversation.Models;

/// <summary>
/// Structured request from Home Assistant's conversation pipeline.
/// Separates user speech text from device/session context for optimized command parsing.
/// </summary>
public sealed record ConversationRequest
{
    [JsonPropertyName("text")]
    public required string Text { get; init; }

    [JsonPropertyName("context")]
    public required ConversationContext Context { get; init; }

    /// <summary>
    /// Optional system prompt override. When set, replaces the default prompt template
    /// used for LLM fallback requests.
    /// </summary>
    [JsonPropertyName("promptOverride")]
    public string? PromptOverride { get; init; }

    /// <summary>
    /// The member app's device and the tools it offers. Ignored outside the member endpoint.
    /// </summary>
    [JsonPropertyName("device")]
    public DeviceContext? Device { get; init; }

    /// <summary>Ids from <c>POST /api/me/attachments</c> sent with this message. Only the member app sends them.</summary>
    [JsonPropertyName("attachments")]
    public IReadOnlyList<string> Attachments { get; init; } = [];

    /// <summary>The member's custom agent for this chat, from <c>GET /api/me/agents</c>. Only the member app sends it.</summary>
    [JsonPropertyName("agentId")]
    public string? AgentId { get; init; }

    /// <summary>
    /// A model provider the member picked for this request, from <c>GET /api/me/models</c>.
    /// Used only on the member endpoint, and only when the member may use that provider.
    /// </summary>
    [JsonPropertyName("modelProviderId")]
    public string? ModelProviderId { get; init; }

    /// <summary>
    /// How hard the model should think: none, low, medium, high, or extra-high. Member endpoint only;
    /// models that don't take a reasoning effort ignore it.
    /// </summary>
    [JsonPropertyName("reasoningEffort")]
    public string? ReasoningEffort { get; init; }
}

