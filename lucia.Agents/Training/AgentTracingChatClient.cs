using System.Text.Json;
using lucia.Agents.Orchestration;
using lucia.Agents.Orchestration.Models;
using lucia.Agents.Training.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace lucia.Agents.Training;

/// <summary>
/// DelegatingChatClient that captures the full IChatClient conversation
/// (system prompts, user messages, tool calls, tool results, assistant responses)
/// and persists each agent invocation as a separate <see cref="ConversationTrace"/>
/// linked by session ID for training data collection.
/// </summary>
public sealed class AgentTracingChatClient : DelegatingChatClient
{
    private readonly string _agentId;
    private readonly ITraceRepository _repository;
    private readonly ILogger<AgentTracingChatClient> _logger;
    private readonly LiveActivityChannel? _liveChannel;
    private readonly TraceCaptureOptions _traceOptions;
    private readonly ToolResultCapturePolicy _resultPolicy;

    /// <summary>
    /// AsyncLocal session ID shared across the orchestrator request.
    /// Set by <see cref="SetSessionId"/> before the workflow executes.
    /// </summary>
    private static readonly AsyncLocal<string?> CurrentSessionId = new();

    public AgentTracingChatClient(
        IChatClient innerClient,
        string agentId,
        ITraceRepository repository,
        ILogger<AgentTracingChatClient> logger,
        LiveActivityChannel? liveChannel = null,
        IOptions<TraceCaptureOptions>? traceOptions = null)
        : base(innerClient)
    {
        _agentId = agentId;
        _repository = repository;
        _logger = logger;
        _liveChannel = liveChannel;
        _traceOptions = traceOptions?.Value ?? new TraceCaptureOptions();
        _resultPolicy = new ToolResultCapturePolicy(_traceOptions);
    }

    /// <summary>
    /// Sets the session ID for the current async context so that per-agent
    /// traces can be correlated with the orchestrator trace.
    /// </summary>
    public static void SetSessionId(string sessionId)
    {
        CurrentSessionId.Value = sessionId;
    }

    // Accumulators that survive across multiple GetResponseAsync rounds
    // within a single agent invocation (planning → tool execution → summary)
    private readonly List<TracedMessage> _accumulatedMessages = [];
    private readonly List<TracedToolCall> _accumulatedToolCalls = [];
    private readonly HashSet<ChatMessage> _toolResultScannedMessages = [];
    private List<string>? _availableToolsSnapshot;
    private double _totalElapsedMs;
    private int _roundCount;

    private void ResetAccumulators()
    {
        _accumulatedMessages.Clear();
        _accumulatedToolCalls.Clear();
        _toolResultScannedMessages.Clear();
        _availableToolsSnapshot = null;
        _totalElapsedMs = 0;
        _roundCount = 0;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        // Attributes the member's model usage to this agent.
        using var usageAgent = lucia.Agents.Family.UsageAgentScope.Begin(_agentId);
        if (!_traceOptions.Enabled)
        {
            ResetAccumulators();
            var untraced = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            foreach (var message in untraced.Messages)
                EmitLiveToolEvents(message);
            return untraced;
        }

        var sessionId = CurrentSessionId.Value ?? Guid.NewGuid().ToString("N");
        var requestMessages = messages.ToList();
        var availableTools = new List<string>();

        // Capture available tools (only on first call — they don't change between rounds)
        if (options?.Tools is { Count: > 0 } && _accumulatedToolCalls.Count == 0)
        {
            foreach (var tool in options.Tools)
            {
                if (tool is AIFunction fn)
                    availableTools.Add(fn.Name);
            }
            _availableToolsSnapshot = availableTools;
        }

        // Capture request messages for this round (skip already captured)
        var capturedMessages = _accumulatedMessages.Select(m => m.MessageId).ToHashSet();
        foreach (var msg in requestMessages.Where(msg => msg.Role != ChatRole.Tool && !capturedMessages.Contains(msg.MessageId)))
        {
            _accumulatedMessages.Add(new TracedMessage
            {
                MessageId = msg.MessageId,
                Role = msg.Role.Value,
                Content = ExtractTextContent(msg)
            });
        }

        // Tool results arrive in the *next* round's request. Attach any
        // FunctionResultContent found on not-yet-seen request messages to the
        // matching captured tool call (identity-based dedup: MessageId can be null).
        foreach (var msg in requestMessages)
        {
            if (_toolResultScannedMessages.Add(msg))
                AttachToolResultsFromMessage(msg);
        }

        var startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        var capturedMessageIds = _accumulatedMessages.Select(m => m.MessageId).ToHashSet();
        try
        {
            var response = await base.GetResponseAsync(requestMessages, options, cancellationToken).ConfigureAwait(false);

            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            _totalElapsedMs += elapsed;

            // Capture response messages (assistant text, tool calls, tool results)
            if (response.Messages is { Count: > 0 })
            {
                foreach (var msg in response.Messages)
                {
                    // grab any non-tool call messages and add to the accumulated data
                    if (msg.Role != ChatRole.Tool && !capturedMessageIds.Contains(msg.MessageId))
                    {
                        _accumulatedMessages.Add(new TracedMessage
                        {
                            MessageId = msg.MessageId,
                            Role = msg.Role.Value,
                            Content = ExtractTextContent(msg)
                        });
                    }

                    // grab the tool calls
                    CaptureToolContentFromMessage(msg, _accumulatedToolCalls);
                    EmitLiveToolEvents(msg);
                }
            }

            _roundCount++;

            // Only persist on the final response — skip intermediate tool-call
            // round-trips so we get one complete trace per agent invocation.
            var hasPendingToolCalls = response.Messages
                .Any(m => m.Contents.OfType<FunctionCallContent>().Any());

            if (hasPendingToolCalls) return response;
            // ChatResponse.Text can include text from tool-role messages as well.
            // Use each message's own Text so separate text parts are not joined with spaces.
            var finalResponse = string.Join(Environment.NewLine, response.Messages
                .Where(message => message.Role == ChatRole.Assistant).Select(message => message.Text));
            var trace = new ConversationTrace
            {
                SystemPrompt = requestMessages.FirstOrDefault(c => c.Role == ChatRole.System)?.Text,
                SessionId = sessionId,
                UserInput = ExtractUserInput(requestMessages),
                FinalResponse = finalResponse,
                TotalDurationMs = _totalElapsedMs,
                Metadata =
                {
                    ["traceType"] = "agent",
                    ["agentId"] = _agentId,
                    ["toolMode"] = options?.ToolMode?.ToString() ?? "auto",
                    ["availableTools"] = string.Join(", ", _availableToolsSnapshot ?? availableTools),
                    ["modelId"] = response.ModelId ?? "unknown",
                    ["llmRounds"] = _roundCount.ToString()
                },
                AgentExecutions =
                [
                    new AgentExecutionRecord
                    {
                        AgentId = _agentId,
                        ModelDeploymentName = response.ModelId,
                        Messages = _accumulatedMessages.ToList(),
                        ToolCalls = _accumulatedToolCalls.ToList(),
                        ExecutionDurationMs = _totalElapsedMs,
                        Success = true,
                        ResponseContent = finalResponse
                    }
                ]
            };

            ResetAccumulators();
            _ = PersistTraceAsync(trace);

            return response;
        }
        catch (Exception ex)
        {
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            _totalElapsedMs += elapsed;

            var trace = new ConversationTrace
            {
                SessionId = sessionId,
                UserInput = ExtractUserInput(requestMessages),
                TotalDurationMs = _totalElapsedMs,
                IsErrored = true,
                ErrorMessage = ex.Message,
                Metadata =
                {
                    ["traceType"] = "agent",
                    ["agentId"] = _agentId,
                    ["availableTools"] = string.Join(", ", _availableToolsSnapshot ?? availableTools),
                    ["llmRounds"] = _roundCount.ToString()
                },
                AgentExecutions =
                [
                    new AgentExecutionRecord
                    {
                        AgentId = _agentId,
                        Messages = _accumulatedMessages.ToList(),
                        ToolCalls = _accumulatedToolCalls.ToList(),
                        ExecutionDurationMs = _totalElapsedMs,
                        Success = false,
                        ErrorMessage = ex.Message
                    }
                ]
            };

            ResetAccumulators();
            _ = PersistTraceAsync(trace);
            throw;
        }
    }

    /// <summary>
    /// Emits live tool call/result events for real-time dashboard visualization.
    /// </summary>
    private void EmitLiveToolEvents(ChatMessage message)
    {
        if (_liveChannel is null) return;

        foreach (var content in message.Contents)
        {
            switch (content)
            {
                case FunctionCallContent fc:
                    _liveChannel.Write(new LiveEvent
                    {
                        Type = LiveEvent.Types.ToolCall,
                        AgentName = _agentId,
                        ToolName = fc.Name,
                        State = LiveEvent.States.CallingTools,
                    });
                    break;
                case FunctionResultContent fr:
                    _liveChannel.Write(new LiveEvent
                    {
                        Type = LiveEvent.Types.ToolResult,
                        AgentName = _agentId,
                        ToolName = fr.CallId,
                        State = LiveEvent.States.ProcessingPrompt,
                    });
                    break;
            }
        }
    }

    private async Task PersistTraceAsync(ConversationTrace trace)
    {
        try
        {
            await _repository.InsertTraceAsync(trace).ConfigureAwait(false);
            _logger.LogDebug("Persisted agent trace for {AgentId} (session {SessionId})", _agentId, trace.SessionId);
        }
        // Nothing to propagate here: this has no caller token, and failing would only break best-effort work.
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist agent trace for {AgentId}", _agentId);
        }
    }

    private static string ExtractTextContent(ChatMessage message)
    {
        if (message.Contents is not { Count: > 0 }) return message.Text;
        var textParts = message.Contents.OfType<TextContent>().Select(t => t.Text);
        var text = string.Join(' ', textParts);
        return !string.IsNullOrEmpty(text) ? text : message.Text;
    }

    private static string ExtractUserInput(IList<ChatMessage> messages)
    {
        var userMessages = messages
            .Where(m => m.Role == ChatRole.User)
            .Select(ExtractTextContent)
            .Where(t => !string.IsNullOrWhiteSpace(t));
        return string.Join("\n", userMessages);
    }

    private void CaptureToolContentFromMessage(ChatMessage message, List<TracedToolCall> toolCalls)
    {
        foreach (var content in message.Contents)
        {
            switch (content)
            {
                case FunctionCallContent fc:
                    toolCalls.Add(new TracedToolCall
                    {
                        ToolName = fc.Name,
                        CallId = fc.CallId,
                        Arguments = fc.Arguments is not null
                            ? JsonSerializer.Serialize(fc.Arguments)
                            : null
                    });
                    break;
                case FunctionResultContent fr:
                {
                    var matchingCall = toolCalls.LastOrDefault(tc => tc.CallId == fr.CallId);
                    if (matchingCall is not null)
                    {
                        ApplyToolResult(matchingCall, fr);
                    }
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Attaches any tool results found on a request message to the matching
    /// captured tool call. Tool results are only visible in the request of the
    /// round that follows the call, so without this their Result stays null.
    /// </summary>
    private void AttachToolResultsFromMessage(ChatMessage message)
    {
        if (message.Contents is not { Count: > 0 })
            return;

        foreach (var content in message.Contents)
        {
            if (content is not FunctionResultContent fr)
                continue;

            var target = _accumulatedToolCalls.LastOrDefault(tc => tc.CallId == fr.CallId);
            if (target is not null)
            {
                ApplyToolResult(target, fr);
            }
        }
    }

    private void ApplyToolResult(TracedToolCall target, FunctionResultContent result)
    {
        target.ResultIsError = result.Exception is not null ? true : null;
        if (!_traceOptions.CaptureToolResults)
            return;

        target.Result = _resultPolicy.Sanitize(result.Result, out var truncated);
        target.ResultTruncated = truncated;
    }
}
