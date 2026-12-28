using GitHub.Copilot;
using lucia.Agents.Configuration;
using lucia.Agents.Configuration.UserConfiguration;
using lucia.Agents.Providers;
using lucia.Tests.TestDoubles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace lucia.Tests.Services;

/// <summary>
/// Tests for <see cref="ModelProviderResolver"/> — validates that each supported
/// provider type creates a valid IChatClient and that validation rules are enforced.
/// These tests verify client construction only (no live LLM calls).
/// </summary>
public sealed class ModelProviderResolverTests
{
    private readonly ModelProviderResolver _resolver;

    public ModelProviderResolverTests()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(NullLoggerProvider.Instance));
        var serviceProvider = services.BuildServiceProvider();

        _resolver = new ModelProviderResolver(
            new StubHttpClientFactory(),
            NullLogger<ModelProviderResolver>.Instance,
            serviceProvider);
    }

    [Fact]
    public void ProviderType_ExistingNumericValuesRemainStable()
    {
        Assert.Equal(2, (int)ProviderType.AzureOpenAI);
        Assert.Equal(7, (int)ProviderType.GitHubCopilot);
        Assert.Equal(8, (int)ProviderType.LlamaCpp);
        Assert.Equal(9, (int)ProviderType.TrustedRouter);
    }

    #region Helpers

    private static ModelProvider MakeProvider(
        ProviderType type,
        string? endpoint = null,
        string model = "test-model",
        string? apiKey = "test-key",
        bool useDefaultCredentials = false)
    {
        return new ModelProvider
        {
            Id = $"test-{type.ToString().ToLowerInvariant()}",
            Name = $"Test {type}",
            ProviderType = type,
            Endpoint = endpoint,
            ModelName = model,
            Auth = new ModelAuthConfig
            {
                AuthType = apiKey is not null ? "api-key" : (useDefaultCredentials ? "azure-credential" : "none"),
                ApiKey = apiKey,
                UseDefaultCredentials = useDefaultCredentials,
            },
            Enabled = true,
        };
    }

    #endregion

    #region OpenAI

    [Fact]
    public void CreateClient_OpenAI_WithApiKey_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.OpenAI, model: "gpt-4o");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_OpenAI_WithCustomEndpoint_ReturnsClient()
    {
        // OpenRouter scenario
        var provider = MakeProvider(ProviderType.OpenAI,
            endpoint: "https://openrouter.ai/api/v1",
            model: "openai/gpt-4o");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_OpenAI_WithoutApiKey_UsesPlaceholder()
    {
        var provider = MakeProvider(ProviderType.OpenAI, apiKey: null);
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    #endregion

    #region OpenRouter

    [Fact]
    public void CreateClient_OpenRouter_UsesDefaultEndpoint_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.OpenRouter,
            endpoint: null,
            model: "openai/gpt-4o");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_OpenRouter_WithCustomEndpoint_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.OpenRouter,
            endpoint: "https://custom-openrouter.example/api/v1",
            model: "openai/gpt-4o");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    #endregion

    #region TrustedRouter

    [Theory]
    [InlineData(null, "https://api.trustedrouter.com/v1")]
    [InlineData("https://gateway.example/v1", "https://gateway.example/v1")]
    public void CreateClient_TrustedRouter_ResolvesEndpoint(string? endpoint, string expected)
    {
        var provider = MakeProvider(ProviderType.TrustedRouter, endpoint: endpoint, model: "openai/gpt-4o-mini");
        using var client = _resolver.CreateClient(provider);
        var metadata = Assert.IsType<ChatClientMetadata>(client.GetService(typeof(ChatClientMetadata)));

        Assert.Equal(new Uri(expected), metadata.ProviderUri);
        Assert.Equal("openai/gpt-4o-mini", metadata.DefaultModelId);
    }

    [Theory]
    [InlineData(ProviderType.TrustedRouter, "Lucia")]
    [InlineData(ProviderType.OpenRouter, "")]
    [InlineData(ProviderType.OpenAI, "")]
    public async Task Requests_NameTheAppOnlyForTrustedRouter(ProviderType type, string expectedTitle)
    {
        var requests = new List<(string Path, string Title, string Authorization)>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapPost("/v1/{**path}", (HttpRequest request) =>
        {
            requests.Add((request.Path, request.Headers["X-Title"].ToString(), request.Headers.Authorization.ToString()));
            return request.Path.Value!.EndsWith("/embeddings", StringComparison.Ordinal)
                ? Results.Json(new
                {
                    @object = "list",
                    model = "test-model",
                    data = new[] { new { @object = "embedding", index = 0, embedding = Convert.ToBase64String(new byte[8]) } },
                    usage = new { prompt_tokens = 1, total_tokens = 1 }
                })
                : Results.Json(new
                {
                    id = "chat-1",
                    @object = "chat.completion",
                    created = 0,
                    model = "test-model",
                    choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content = "hello" } } }
                });
        });
        await server.StartAsync();

        var provider = MakeProvider(type, endpoint: server.Urls.Single() + "/v1");
        var chat = await _resolver.TestConnectionAsync(provider);
        var embedding = await _resolver.TestEmbeddingConnectionAsync(provider);

        Assert.True(chat.Success, chat.Message);
        Assert.True(embedding.Success, embedding.Message);
        Assert.Equal(["/v1/chat/completions", "/v1/embeddings"], requests.Select(request => request.Path));
        Assert.All(requests, request => Assert.Equal(expectedTitle, request.Title));
        Assert.All(requests, request => Assert.Equal("Bearer test-key", request.Authorization));
    }

    [Fact]
    public void CreateEmbeddingGenerator_TrustedRouter_UsesDefaultEndpoint()
    {
        var provider = MakeProvider(ProviderType.TrustedRouter, model: "openai/text-embedding-3-small");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        var metadata = Assert.IsType<EmbeddingGeneratorMetadata>(
            generator.GetService(typeof(EmbeddingGeneratorMetadata)));

        Assert.Equal(new Uri("https://api.trustedrouter.com/v1"), metadata.ProviderUri);
    }

    #endregion

    #region llama.cpp

    [Fact]
    public void CreateClient_LlamaCpp_WithoutApiKey_NormalizesEndpoint()
    {
        var provider = MakeProvider(
            ProviderType.LlamaCpp,
            endpoint: "http://localhost:8000/llama/V1",
            model: "qwen3.5-9b",
            apiKey: "");
        using var client = _resolver.CreateClient(provider);
        var metadata = Assert.IsType<ChatClientMetadata>(
            client.GetService(typeof(ChatClientMetadata)));

        Assert.Equal(new Uri("http://localhost:8000/llama/v1"), metadata.ProviderUri);
    }

    #endregion

    #region Azure OpenAI

    [Fact]
    public void CreateClient_AzureOpenAI_WithApiKey_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI,
            endpoint: "https://myinstance.openai.azure.com",
            model: "gpt-4o-deployment");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_AzureOpenAI_WithDefaultCredentials_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI,
            endpoint: "https://myinstance.openai.azure.com",
            model: "gpt-4o-deployment",
            apiKey: null,
            useDefaultCredentials: true);
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_AzureOpenAI_WithoutEndpoint_Throws()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI, endpoint: null);
        var ex = Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
        Assert.Contains("endpoint", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateClient_AzureOpenAI_WithoutAnyAuth_Throws()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI,
            endpoint: "https://myinstance.openai.azure.com",
            apiKey: null,
            useDefaultCredentials: false);
        var ex = Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
        Assert.Contains("API key", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Azure AI Inference

    [Fact]
    public void CreateClient_AzureAIInference_WithApiKey_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.AzureAIInference,
            endpoint: "https://models.inference.ai.azure.com",
            model: "Phi-3-mini-4k-instruct");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_AzureAIInference_WithDefaultCredentials_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.AzureAIInference,
            endpoint: "https://models.inference.ai.azure.com",
            model: "Phi-3-mini-4k-instruct",
            apiKey: null,
            useDefaultCredentials: true);
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_AzureAIInference_WithoutEndpoint_Throws()
    {
        var provider = MakeProvider(ProviderType.AzureAIInference, endpoint: null);
        var ex = Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
        Assert.Contains("endpoint", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateClient_AzureAIInference_WithoutAnyAuth_Throws()
    {
        var provider = MakeProvider(ProviderType.AzureAIInference,
            endpoint: "https://models.inference.ai.azure.com",
            apiKey: null,
            useDefaultCredentials: false);
        var ex = Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
        Assert.Contains("API key", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Ollama

    [Fact]
    public void CreateClient_Ollama_WithEndpoint_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.Ollama,
            endpoint: "http://localhost:11434",
            model: "llama3.2:3b",
            apiKey: null);
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_Ollama_WithoutEndpoint_UsesDefault()
    {
        var provider = MakeProvider(ProviderType.Ollama,
            endpoint: null,
            model: "phi3:mini",
            apiKey: null);
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    #endregion

    #region Anthropic

    [Fact]
    public void CreateClient_Anthropic_WithApiKey_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.Anthropic,
            model: "claude-sonnet-4-20250514",
            apiKey: "sk-ant-test-key");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_Anthropic_WithoutApiKey_Throws()
    {
        var provider = MakeProvider(ProviderType.Anthropic, apiKey: null);
        var ex = Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
        Assert.Contains("API key", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Google Gemini

    [Fact]
    public void CreateClient_GoogleGemini_WithApiKey_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.GoogleGemini,
            model: "gemini-2.0-flash",
            apiKey: "AIza-test-key");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_GoogleGemini_WithCustomEndpoint_ReturnsClient()
    {
        var provider = MakeProvider(ProviderType.GoogleGemini,
            endpoint: "https://custom-gemini.example.com/v1/",
            model: "gemini-2.0-flash",
            apiKey: "AIza-test-key");
        using var client = _resolver.CreateClient(provider);
        Assert.NotNull(client);
    }

    [Fact]
    public void CreateClient_GoogleGemini_WithoutApiKey_Throws()
    {
        var provider = MakeProvider(ProviderType.GoogleGemini, apiKey: null);
        var ex = Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
        Assert.Contains("API key", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region GitHub Copilot

    [Fact]
    public async Task CopilotAdapter_PreservesProviderIdentityWithUpgradedSdk()
    {
        using var client = new CopilotClient();
        var agent = client.AsAIAgent(
            new SessionConfig { Model = "judge-model" },
            ownsClient: false,
            id: "copilot-provider",
            name: "Copilot provider",
            description: "Provider description");
        await using var disposableAgent = Assert.IsAssignableFrom<IAsyncDisposable>(agent);

        Assert.Equal("copilot-provider", agent.Id);
        Assert.Equal("Copilot provider", agent.Name);
        Assert.Equal("Provider description", agent.Description);
    }

    [Fact]
    public void CreateClient_GitHubCopilot_ThrowsInvalidOperation()
    {
        // Copilot providers produce AIAgent directly; CreateClient should reject them
        var provider = MakeProvider(ProviderType.GitHubCopilot,
            model: "claude-sonnet-4",
            apiKey: null);
        Assert.Throws<InvalidOperationException>(() => _resolver.CreateClient(provider));
    }

    [Fact]
    public async Task CreateAIAgentAsync_NonCopilotProvider_ReturnsNull()
    {
        var provider = MakeProvider(ProviderType.OpenAI, model: "gpt-4o");
        var agent = await _resolver.CreateAIAgentAsync(provider);
        Assert.Null(agent);
    }

    #endregion

    #region Unsupported / Edge cases

    [Fact]
    public void CreateClient_UnsupportedProviderType_Throws()
    {
        var provider = MakeProvider((ProviderType)999);
        Assert.Throws<NotSupportedException>(() => _resolver.CreateClient(provider));
    }

    [Fact]
    public async Task TestConnectionAsync_WithBadProvider_ReturnsFailure()
    {
        // Anthropic with a fake key will fail when actually sending a request
        var provider = MakeProvider(ProviderType.Anthropic,
            model: "claude-sonnet-4-20250514",
            apiKey: "sk-ant-fake-key");

        var result = await _resolver.TestConnectionAsync(provider);

        Assert.False(result.Success);
        Assert.Contains("failed", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Embedding Generators

    [Fact]
    public void CreateEmbeddingGenerator_OpenAI_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.OpenAI, model: "text-embedding-3-small");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_OpenAI_WithCustomEndpoint_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.OpenAI,
            endpoint: "https://custom-endpoint.example.com/v1",
            model: "text-embedding-3-small");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        var metadata = Assert.IsType<EmbeddingGeneratorMetadata>(
            generator.GetService(typeof(EmbeddingGeneratorMetadata)));

        Assert.Equal(new Uri("https://custom-endpoint.example.com/v1"), metadata.ProviderUri);
    }

    [Fact]
    public void CreateEmbeddingGenerator_LlamaCpp_AppendsOpenAiVersionPath()
    {
        var provider = MakeProvider(
            ProviderType.LlamaCpp,
            endpoint: "http://localhost:8000/",
            model: "embed-qwen3",
            apiKey: "");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        var metadata = Assert.IsType<EmbeddingGeneratorMetadata>(
            generator.GetService(typeof(EmbeddingGeneratorMetadata)));

        Assert.Equal(new Uri("http://localhost:8000/v1"), metadata.ProviderUri);
    }

    [Fact]
    public void CreateEmbeddingGenerator_OpenRouter_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.OpenRouter, model: "text-embedding-3-small");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_AzureOpenAI_WithApiKey_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI,
            endpoint: "https://myinstance.openai.azure.com",
            model: "text-embedding-ada-002");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_AzureOpenAI_WithDefaultCredentials_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI,
            endpoint: "https://myinstance.openai.azure.com",
            model: "text-embedding-ada-002",
            apiKey: null,
            useDefaultCredentials: true);
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_AzureOpenAI_RequiresEndpoint()
    {
        var provider = MakeProvider(ProviderType.AzureOpenAI, model: "text-embedding-ada-002");
        Assert.Throws<InvalidOperationException>(() => _resolver.CreateEmbeddingGenerator(provider));
    }

    [Fact]
    public void CreateEmbeddingGenerator_AzureAIInference_WithApiKey_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.AzureAIInference,
            endpoint: "https://my-inference.inference.ai.azure.com",
            model: "text-embedding-3-small");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_AzureAIInference_RequiresEndpoint()
    {
        var provider = MakeProvider(ProviderType.AzureAIInference, model: "embed-model");
        Assert.Throws<InvalidOperationException>(() => _resolver.CreateEmbeddingGenerator(provider));
    }

    [Fact]
    public void CreateEmbeddingGenerator_Ollama_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.Ollama,
            model: "nomic-embed-text",
            apiKey: null);
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_Ollama_WithCustomEndpoint_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.Ollama,
            endpoint: "http://gpu-server:11434",
            model: "nomic-embed-text",
            apiKey: null);
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_GoogleGemini_ReturnsGenerator()
    {
        var provider = MakeProvider(ProviderType.GoogleGemini,
            model: "text-embedding-004");
        var generator = _resolver.CreateEmbeddingGenerator(provider);
        Assert.NotNull(generator);
    }

    [Fact]
    public void CreateEmbeddingGenerator_Anthropic_ThrowsNotSupported()
    {
        var provider = MakeProvider(ProviderType.Anthropic, model: "any-model");
        Assert.Throws<NotSupportedException>(() => _resolver.CreateEmbeddingGenerator(provider));
    }

    [Fact]
    public void CreateEmbeddingGenerator_GitHubCopilot_ThrowsNotSupported()
    {
        var provider = MakeProvider(ProviderType.GitHubCopilot, model: "any-model");
        Assert.Throws<NotSupportedException>(() => _resolver.CreateEmbeddingGenerator(provider));
    }

    [Fact]
    public async Task TestEmbeddingConnection_WithFakeKey_ReturnsFailed()
    {
        var provider = MakeProvider(ProviderType.OpenAI, model: "text-embedding-3-small");
        var result = await _resolver.TestEmbeddingConnectionAsync(provider);
        Assert.False(result.Success);
        Assert.Contains("failed", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
