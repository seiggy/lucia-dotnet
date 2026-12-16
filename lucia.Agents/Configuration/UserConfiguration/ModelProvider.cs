
namespace lucia.Agents.Configuration.UserConfiguration;

/// <summary>
/// User-configured LLM provider connection stored in the database.
/// Each provider maps to a unique key and produces an IChatClient at runtime.
/// </summary>
public sealed class ModelProvider
{
    /// <summary>
    /// Unique key for this provider (e.g., "gpt4o-prod", "claude-sonnet").
    /// Used as the reference key in agent definitions.
    /// </summary>
    public string Id { get; set; } = default!;

    /// <summary>
    /// Human-readable display name (e.g., "GPT-4o Production").
    /// </summary>
    public string Name { get; set; } = default!;

    /// <summary>
    /// The LLM provider SDK to use for creating the client.
    /// </summary>
    public ProviderType ProviderType { get; set; }

    /// <summary>
    /// Whether this provider produces a chat client or an embedding generator.
    /// Defaults to <see cref="ModelPurpose.Chat"/> for backward compatibility.
    /// </summary>
    public ModelPurpose Purpose { get; set; } = ModelPurpose.Chat;

    /// <summary>
    /// Base endpoint URL. Required for most providers, optional for cloud defaults
    /// (e.g., OpenAI uses api.openai.com by default if null).
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Model or deployment name (e.g., "gpt-4o", "claude-sonnet-4-20250514", "phi3:mini").
    /// </summary>
    public string ModelName { get; set; } = default!;

    /// <summary>
    /// Authentication configuration for this provider.
    /// </summary>
    public ModelAuthConfig Auth { get; set; } = new();

    /// <summary>
    /// Optional metadata from GitHub Copilot CLI model discovery.
    /// Only populated for <see cref="ProviderType.GitHubCopilot"/> providers.
    /// </summary>
    public CopilotModelMetadata? CopilotMetadata { get; set; }

    /// <summary>
    /// Whether this provider is available for use by agents.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Indicates the provider was seeded from environment/connection-string configuration.
    /// Built-in providers cannot be deleted, only edited.
    /// </summary>
    public bool IsBuiltIn { get; set; }

    /// <summary>
    /// Price per million input tokens, used to estimate family members' spending. Null is free
    /// (for example, a local model).
    /// </summary>
    public decimal? InputCostPerMillionTokensUsd { get; set; }

    /// <summary>
    /// Price per million output tokens. Null is free.
    /// </summary>
    public decimal? OutputCostPerMillionTokensUsd { get; set; }

    /// <summary>The model's context window in tokens, used to size context compaction and the app's context meter.</summary>
    public int? ContextWindowTokens { get; set; }

    /// <summary>The most tokens the model writes in one response.</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>The model accepts a reasoning effort (low, medium, high), so members can pick one.</summary>
    public bool SupportsReasoning { get; set; }

    /// <summary>The model reads images, so attached photos reach it as images rather than as a note.</summary>
    public bool SupportsVision { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public const string CollectionName = "model_providers";
}
