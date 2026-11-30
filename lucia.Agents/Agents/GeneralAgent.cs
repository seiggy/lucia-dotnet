using lucia.Agents.Family;
using System.Diagnostics;
using A2A;
using AgentSkill = A2A.AgentSkill;
using lucia.Agents.Abstractions;
using lucia.Agents.Integration;
using lucia.Agents.Services;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace lucia.Agents.Agents;

public sealed class GeneralAgent : ILuciaAgent
{
    private const string AgentId = "general-assistant";
    
    private readonly AgentCard _agent;
    private readonly IChatClientResolver _clientResolver;
    private readonly IAgentDefinitionRepository _definitionRepository;
    private readonly IMcpToolRegistry _toolRegistry;
    private readonly IWebSearchSkill? _webSearchSkill;
    private readonly PluginToolRegistry? _pluginToolRegistry;
    private readonly string _defaultInstructions;
    private readonly TracingChatClientFactory _tracingFactory;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<GeneralAgent> _logger;
    private volatile AIAgent _aiAgent;
    private DateTime? _lastConfigUpdate;
    private readonly SemaphoreSlim _reloadGate = new(1, 1);

    /// <summary>
    /// The system instructions used by this agent.
    /// </summary>
    public string Instructions { get; set; }

    /// <summary>
    /// The AI tools available to this agent (plugin-provided tools like web search).
    /// MCP tools from the agent definition are resolved at initialization time and merged in.
    /// </summary>
    public IList<AITool> Tools { get; private set; }

    public GeneralAgent(
        IChatClientResolver clientResolver,
        IAgentDefinitionRepository definitionRepository,
        IMcpToolRegistry toolRegistry,
        TracingChatClientFactory tracingFactory,
        ILoggerFactory loggerFactory,
        IWebSearchSkill? webSearchSkill = null,
        PluginToolRegistry? pluginToolRegistry = null)
    {
        _clientResolver = clientResolver;
        _definitionRepository = definitionRepository;
        _toolRegistry = toolRegistry;
        _webSearchSkill = webSearchSkill;
        _pluginToolRegistry = pluginToolRegistry;
        _tracingFactory = tracingFactory;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<GeneralAgent>();

        var webSearchTools = _webSearchSkill?.GetTools() ?? [];
        Tools = [.. webSearchTools];

        // Create the agent card for registration
        var skills = new List<AgentSkill>();
        skills.Add(new AgentSkill
        {
            Id = "id_personal_memory",
            Name = "Personal memory",
            Description = "Handle personal memory requests such as 'remember I prefer tea', 'what do you know about me', and 'forget my preference' for an enrolled speaker."
        });
        if (webSearchTools.Count > 0)
        {
            skills.Add(new AgentSkill
            {
                Id = "id_web_search",
                Name = "Web Search",
                Description = "Search the web for current events, news, and facts",
            });
        }
        _agent = new AgentCard
        {
            SupportedInterfaces = [new AgentInterface { Url = "/a2a/general-assistant" }],
            Name = AgentId,
            Description = webSearchTools.Count > 0
                ? "Agent for general knowledge, web search, and personal memory requests in Home Assistant"
                : "Agent for handling #general-knowledge questions and personal memory requests in Home Assistant",
            Capabilities = new AgentCapabilities
            {
                PushNotifications = false,
                Streaming = true,
            },
            DefaultInputModes = ["text"],
            DefaultOutputModes = ["text"],
            Skills = [.. skills],
            Version = "1.0.0",
        };

        var webSearchHint = webSearchTools.Count > 0
            ? "\n- When asked about recent events, news, or facts that may change, use the web_search tool to find current information before answering."
            : "";
        var instructions = """
                You are a specialized general knowledge agent for a Home Assistant platform.

                Your responsibilities:
                - Be informative and friendly.
                - Answer questions to the best of your ability, but don't invent facts or make up knowledge
                - If you do not know the answer, simply state in your response "I do not know."
                - Try to answer the user's request to the best of your ability. Keep your response short
                    enough to be about 6-10 seconds of audio. Roughly about 2 sentences at most.
                """ + webSearchHint + """

                ## IMPORTANT
                * Keep your responses short. Aim for about 2 sentences max.
                * Do not offer to provide other assistance.
                """;

        Instructions = instructions;
        _defaultInstructions = instructions;

        // _aiAgent is built during InitializeAsync via ApplyDefinitionAsync
        _aiAgent = null!;
    }

    /// <summary>
    /// Get the agent card for registration with the registry and A2A endpoints.
    /// </summary>
    public AgentCard GetAgentCard() => _agent;
    
    /// <summary>
    /// Get the underlying AI agent for processing requests.
    /// </summary>
    public AIAgent GetAIAgent() => _aiAgent;

    /// <summary>
    /// Initialize the agent
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Initializing General Knowledge Agent...");

        if (_webSearchSkill is not null)
            await _webSearchSkill.InitializeAsync(cancellationToken).ConfigureAwait(false);

        await ApplyDefinitionAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("General Knowledge initialized successfully");
    }

    /// <inheritdoc />
    public async Task RefreshConfigAsync(CancellationToken cancellationToken = default)
    {
        await ApplyDefinitionAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyDefinitionAsync(CancellationToken cancellationToken)
    {
        await _reloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var definition = await _definitionRepository.GetAgentDefinitionAsync(AgentId, cancellationToken).ConfigureAwait(false);
            var newConnectionName = definition?.ModelConnectionName;

            Instructions = !string.IsNullOrEmpty(definition?.Instructions)
                ? definition.Instructions
                : _defaultInstructions;

            // Resolve MCP tools from the agent definition and merge with plugin-provided tools
            var pluginTools = new List<AITool>(_webSearchSkill?.GetTools() ?? []);
            if (_pluginToolRegistry is not null)
            {
                var resolved = await _pluginToolRegistry.ResolveToolsAsync(
                    ct: cancellationToken,
                    existingToolNames: pluginTools.Select(tool => tool.Name)).ConfigureAwait(false);
                pluginTools.AddRange(resolved.Tools);
                Instructions += string.Concat(resolved.Hints.Select(hint => "\n- " + hint));
                foreach (var provider in await _pluginToolRegistry.GetProvidersAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (provider.Tools.Count > 0 && !_agent.Skills.Any(skill => skill.Id == provider.ServerId))
                    {
                        _agent.Skills.Add(new AgentSkill
                        {
                            Id = provider.ServerId,
                            Name = provider.Name,
                            Description = provider.Description,
                        });
                    }
                }
            }

            var mcpTools = definition?.Tools.Count > 0
                ? await _toolRegistry.ResolveToolsAsync(
                    definition.Tools.Where(reference => !PluginToolRegistry.IsPluginReference(reference)).ToList(),
                    cancellationToken).ConfigureAwait(false)
                : [];

            var allTools = new List<AITool>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tool in pluginTools.Concat(mcpTools))
            {
                if (names.Add(tool.Name))
                {
                    allTools.Add(tool);
                }
                else
                {
                    _logger.LogWarning("GeneralAgent: skipping duplicate tool '{Tool}'", tool.Name);
                }
            }
            Tools = allTools;

            if (allTools.Count > 0)
                _logger.LogInformation("GeneralAgent: resolved {Count} tools ({Plugin} plugin, {Mcp} MCP)",
                    allTools.Count, pluginTools.Count, mcpTools.Count);

            if (_aiAgent is null
                || definition is not null && (_lastConfigUpdate is null || _lastConfigUpdate < definition.UpdatedAt))
            {
                var copilotAgent = await _clientResolver.ResolveAIAgentAsync(newConnectionName, cancellationToken)
                    .ConfigureAwait(false);
                _aiAgent = copilotAgent ?? BuildAgent(
                        await _clientResolver.ResolveAsync(newConnectionName, cancellationToken).ConfigureAwait(false))
                    .AsBuilder()
                    .UseLuciaActionBroker()
                    .UseOpenTelemetry()
                    .Build();
                _logger.LogInformation("GeneralAgent: using model provider '{Provider}'",
                    newConnectionName ?? "default-chat");
                _lastConfigUpdate = definition?.UpdatedAt;
            }
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    private AIAgent BuildAgent(IChatClient chatClient)
    {
        var traced = _tracingFactory.Wrap(chatClient, AgentId);
        var chatOptions = new ChatOptions { Instructions = Instructions };
        if (Tools.Count > 0)
            chatOptions.Tools = [..Tools];

        var agentOptions = new ChatClientAgentOptions
        {
            AIContextProviders = _tracingFactory.AIContextProviders,
            ChatHistoryProvider = _tracingFactory.ChatHistoryProvider,
            Id = AgentId,
            Name = AgentId,
            Description = "Agent for answering general knowledge questions in Home Assistant",
            ChatOptions = chatOptions
        };

        return new ChatClientAgent(traced, agentOptions, _loggerFactory)
            .AsBuilder()
            .UseOpenTelemetry()
            .Build();
    }
}