using System.ClientModel;
using System.Text.Json;
using AgentEval.Core;
using AgentEval.MAF;
using AgentEval.Metrics.Agentic;
using AgentEval.Models;
using Azure;
using Azure.Identity;
using lucia.Agents.Abstractions;
using lucia.EvalHarness.Configuration;
using lucia.EvalHarness.Infrastructure;
using lucia.EvalHarness.Providers;
using lucia.HomeAssistant.Services;
using Microsoft.Extensions.AI;

namespace lucia.EvalHarness.Evaluation;

/// <summary>
/// Orchestrates AgentEval evaluations across models and agents.
/// Uses <see cref="MAFEvaluationHarness"/> for agent execution,
/// <see cref="ToolSelectionMetric"/> / <see cref="ToolSuccessMetric"/> /
/// <see cref="ToolEfficiencyMetric"/> for code-based metrics,
/// and <see cref="TaskCompletionMetric"/> for LLM-as-judge scoring.
/// </summary>
public sealed class EvalRunner
{
    private readonly HarnessConfiguration _config;
    private readonly IChatClient? _judgeChatClient;
    private readonly TimeProvider _timeProvider;
    private readonly PerformanceCollector _perfCollector = new();

    public EvalRunner(
        HarnessConfiguration config,
        IChatClient? judgeChatClient,
        TimeProvider? timeProvider = null)
    {
        _config = config;
        _judgeChatClient = judgeChatClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    internal Func<TestCase, int, CancellationToken,
        Task<(EvaluationContext Context, PerformanceSnapshot Performance)>>? TestContextFactory { get; init; }

    /// <summary>
    /// Runs evaluation for a real lucia agent instance against its test suite.
    /// The agent is already constructed with the Ollama model wired in.
    /// Reports progress via the provided callback.
    /// </summary>
    public async Task<ModelEvalResult> EvaluateRealAgentAsync(
        string modelName,
        RealAgentInstance agentInstance,
        IReadOnlyList<TestCase> testCases,
        ModelParameterProfile? parameterProfile = null,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        var harness = new MAFEvaluationHarness(verbose: false);
        var options = new EvaluationOptions
        {
            TrackTools = true,
            TrackPerformance = true,
            ModelName = modelName
        };

        var judgeClient = _judgeChatClient is null ? null : new ValidatingJudgeChatClient(_judgeChatClient);
        IAgenticMetric? judgeMetric = judgeClient is null ? null : new TaskCompletionMetric(judgeClient);
        var testCaseResults = new List<TestCaseResult>();
        var perfSnapshots = new List<PerformanceSnapshot>();
        var metricScores = new Dictionary<string, List<double>>
        {
            ["tool_selection"] = [],
            ["tool_success"] = [],
            ["tool_efficiency"] = [],
            ["task_completion"] = []
        };

        // Wrap the real agent's AIAgent for AgentEval
        var aiAgent = agentInstance.Agent.GetAIAgent();
        var evaluableAgent = new MAFAgentAdapter(aiAgent);

        for (var i = 0; i < testCases.Count; i++)
        {
            var tc = testCases[i];
            var metrics = CreateCodeMetrics(tc);
            onProgress?.Invoke($"[{i + 1}/{testCases.Count}] {tc.Name ?? tc.Input[..Math.Min(40, tc.Input.Length)]}...");

            // Reset conversation tracer and agent session for this test case
            agentInstance.Tracer?.Reset();
            await evaluableAgent.ResetSessionAsync(ct);
            using var costScope = agentInstance.BeginCostScope();

            EvaluationContext context;
            PerformanceSnapshot perf;
            string? agentOutput = null;
            IReadOnlyList<ToolCallTrace>? toolCalls = null;

            try
            {
                if (TestContextFactory is not null)
                {
                    (context, perf) = await TestContextFactory(tc, i, ct);
                }
                else
                {
                    var measured = await _perfCollector.MeasureAsync(async () =>
                        await LlmDeadline.RunAsync(
                            token => harness.RunEvaluationAsync(evaluableAgent, tc, options, token),
                            _config.AgentTimeout,
                            _timeProvider,
                            ct,
                            $"Agent '{agentInstance.AgentName}' on model '{modelName}' exceeded the {_config.AgentTimeoutSeconds}s deadline for test case '{tc.Name ?? $"test_{i}"}'."),
                        ct);
                    var evalResult = measured.Result;
                    perf = measured.Perf;
                    agentOutput = evalResult.ActualOutput;
                    toolCalls = CaptureToolCalls(evalResult.ToolUsage);

                    context = new EvaluationContext
                    {
                        Input = tc.Input,
                        Output = evalResult.ActualOutput ?? string.Empty,
                        ToolUsage = evalResult.ToolUsage,
                        Performance = evalResult.Performance,
                        ExpectedTools = tc.ExpectedTools
                    };
                }

                perfSnapshots.Add(perf);
            }
            catch (Exception exception)
                when (exception is HttpRequestException or RequestFailedException or ClientResultException or
                      AuthenticationFailedException or TimeoutException ||
                      exception is OperationCanceledException && !ct.IsCancellationRequested)
            {
                testCaseResults.Add(new TestCaseResult
                {
                    TestCaseId = tc.Name ?? $"test_{i}",
                    Passed = false,
                    Score = null,
                    Latency = TimeSpan.Zero,
                    TimedOut = exception is OperationCanceledException or TimeoutException,
                    FailureReason = exception is OperationCanceledException or TimeoutException
                        ? "Agent provider request timed out."
                        : "Agent provider request failed.",
                    Input = tc.Input,
                    Cost = costScope?.Complete() ?? InferenceCostSummary.Untracked
                });
                continue;
            }

            var cost = costScope?.Complete() ?? InferenceCostSummary.Untracked;
            double selectionScore = 0;
            double successScore = 0;
            double efficiencyScore = 0;

            foreach (var metric in metrics)
            {
                var metricResult = await metric.EvaluateAsync(context, ct);
                switch (metric.Name)
                {
                    case "code_tool_selection":
                        selectionScore = metricResult.Score;
                        metricScores["tool_selection"].Add(selectionScore);
                        break;
                    case "code_tool_success":
                        successScore = metricResult.Score;
                        metricScores["tool_success"].Add(successScore);
                        break;
                    case "code_tool_efficiency":
                        efficiencyScore = metricResult.Score;
                        metricScores["tool_efficiency"].Add(efficiencyScore);
                        break;
                }
            }

            double? completionScore = null;
            string? judgeStatus = null;
            string? judgeReason = null;

            if (judgeMetric is null)
            {
                judgeStatus = JudgeAvailability.NotConfigured;
                judgeReason = JudgeAvailability.Reason(judgeStatus);
            }
            else
            {
                try
                {
                    judgeClient!.ResetFailure();
                    var judgeResult = await LlmDeadline.RunAsync(
                        token => judgeMetric.EvaluateAsync(context, token),
                        _config.JudgeTimeout,
                        _timeProvider,
                        ct,
                        $"Judge metric 'llm_task_completion' exceeded the {_config.JudgeTimeoutSeconds}s deadline for test case '{tc.Name ?? $"test_{i}"}'.");
                    if (!judgeResult.Measured)
                    {
                        // AgentEval reports a failed judge as unmeasured; surface the real cause so it
                        // is classified as unavailable rather than scored as 0.
                        throw judgeClient.LastFailure ?? new JsonException(judgeResult.Explanation ?? "Judge reply could not be read.");
                    }
                    completionScore = judgeResult.Score;
                    metricScores["task_completion"].Add(judgeResult.Score);
                }
                catch (Exception exception)
                    when (JudgeAvailability.TryClassify(exception, ct, out var status))
                {
                    judgeStatus = status;
                    judgeReason = JudgeAvailability.Reason(status);
                }
            }

            var availableScores = new List<double>
            {
                selectionScore,
                successScore,
                efficiencyScore
            };
            if (completionScore.HasValue)
            {
                availableScores.Add(completionScore.Value);
            }

            var averageScore = availableScores.Average();
            testCaseResults.Add(new TestCaseResult
            {
                TestCaseId = tc.Name ?? $"test_{i}",
                Passed = averageScore >= 70,
                Score = averageScore,
                Latency = perf.TotalDuration,
                Input = tc.Input,
                AgentOutput = agentOutput ?? context.Output,
                ToolCalls = toolCalls ?? CaptureToolCalls(context.ToolUsage),
                ConversationHistory = agentInstance.Tracer?.Turns.ToList(),
                JudgeStatus = judgeStatus,
                JudgeReason = judgeReason,
                Cost = cost
            });
        }

        var perfSummary = ModelPerformanceSummary.FromSnapshots(modelName, perfSnapshots);

        var allMetricScores = metricScores.Values.SelectMany(values => values).ToList();
        var taskCompletionStatus = AggregateJudgeStatus(testCaseResults, metricScores["task_completion"].Count);
        var scoredTestCaseCount = metricScores["tool_selection"].Count;
        var hasUnavailableMetrics =
            scoredTestCaseCount < testCaseResults.Count ||
            metricScores.Values.Any(scores => scores.Count < scoredTestCaseCount);
        var overallScoreStatus = allMetricScores.Count switch
        {
            0 => JudgeAvailability.Unavailable,
            _ when hasUnavailableMetrics => JudgeAvailability.Partial,
            _ => null
        };

        return new ModelEvalResult
        {
            ModelName = modelName,
            AgentName = agentInstance.AgentName,
            ToolSelectionScore = AverageOrNull(metricScores["tool_selection"]),
            ToolSuccessScore = AverageOrNull(metricScores["tool_success"]),
            ToolEfficiencyScore = AverageOrNull(metricScores["tool_efficiency"]),
            TaskCompletionScore = AverageOrNull(metricScores["task_completion"]),
            TaskCompletionStatus = taskCompletionStatus,
            TaskCompletionReason = taskCompletionStatus is null
                ? null
                : JudgeAvailability.Reason(taskCompletionStatus),
            OverallScore = allMetricScores.Count > 0 ? allMetricScores.Average() : null,
            OverallScoreStatus = overallScoreStatus,
            OverallScoreReason = overallScoreStatus is null
                ? null
                : JudgeAvailability.Reason(overallScoreStatus),
            TestCaseCount = testCaseResults.Count,
            ScoredTestCaseCount = scoredTestCaseCount,
            PassedCount = testCaseResults.Count(r => r.Passed),
            Performance = perfSummary,
            TestCaseResults = testCaseResults,
            ParameterProfile = parameterProfile
        };
    }

    private static IReadOnlyList<IAgenticMetric> CreateCodeMetrics(TestCase testCase) =>
    [
        new ToolSelectionMetric(testCase.ExpectedTools ?? []),
        new ToolSuccessMetric(),
        new ToolEfficiencyMetric()
    ];

    private static double? AverageOrNull(List<double> values) =>
        values.Count > 0 ? values.Average() : null;

    private static string? AggregateJudgeStatus(
        IReadOnlyList<TestCaseResult> results,
        int availableCount)
    {
        var unavailable = results
            .Select(result => result.JudgeStatus)
            .Where(status => status is not null)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (unavailable.Count == 0)
        {
            return availableCount < results.Count ? JudgeAvailability.Partial : null;
        }

        if (availableCount > 0 || unavailable.Count > 1)
        {
            return JudgeAvailability.Partial;
        }

        return unavailable[0];
    }

    private static IReadOnlyList<ToolCallTrace>? CaptureToolCalls(AgentEval.Models.ToolUsageReport? toolUsage)
    {
        if (toolUsage is null || toolUsage.Count == 0)
            return null;

        return toolUsage.Calls.Select(call => new ToolCallTrace
        {
            ToolName = call.Name,
            Order = call.Order,
            Arguments = call.Arguments?.ToDictionary(
                kvp => kvp.Key,
                kvp => (object?)kvp.Value?.ToString()),
            Result = call.Result?.ToString(),
            Error = call.Exception?.Message,
            DurationMs = call.Duration?.TotalMilliseconds
        }).ToList();
    }

    private static IReadOnlyList<ToolCallTrace>? CaptureToolCalls(
        IReadOnlyList<ConversationTurn> conversation)
    {
        var calls = conversation
            .Where(static turn => turn.ToolCalls is { Count: > 0 })
            .SelectMany(static turn => turn.ToolCalls!)
            .Select((call, index) => new ToolCallTrace
            {
                ToolName = call.Name,
                Order = index,
                Arguments = call.Arguments?.ToDictionary(
                    static argument => argument.Key,
                    static argument => (object?)argument.Value)
            })
            .ToList();

        return calls.Count == 0 ? null : calls;
    }

    private static string BuildScenarioPrompt(TestScenario scenario)
    {
        var sb = new System.Text.StringBuilder();

        if (scenario.SpeakerId is not null || scenario.DeviceArea is not null || scenario.Location is not null)
        {
            sb.Append('[');

            var hasPreviousMetadata = false;

            if (scenario.SpeakerId is not null)
            {
                sb.Append($"Speaker: {scenario.SpeakerId}");
                hasPreviousMetadata = true;
            }

            if (scenario.DeviceArea is not null)
            {
                if (hasPreviousMetadata)
                {
                    sb.Append(" | ");
                }

                sb.Append($"Device Area: {scenario.DeviceArea}");
                hasPreviousMetadata = true;
            }

            if (scenario.Location is not null)
            {
                if (hasPreviousMetadata)
                {
                    sb.Append(" | ");
                }

                sb.Append($"Location: {scenario.Location}");
            }

            sb.AppendLine("]");
        }

        sb.Append(scenario.UserPrompt);
        return sb.ToString();
    }

    // ─── Scenario-Based Evaluation ────────────────────────────────────

    /// <summary>
    /// Runs scenario-based evaluation: sets up known HA state per test,
    /// runs the agent, then validates tool call chain and final state
    /// using <see cref="ScenarioValidator"/>.
    /// </summary>
    public async Task<ModelEvalResult> EvaluateScenariosAsync(
        string modelName,
        RealAgentInstance agentInstance,
        IReadOnlyList<TestScenario> scenarios,
        IHomeAssistantClient haClient,
        IEntityLocationService? locationService = null,
        ModelParameterProfile? parameterProfile = null,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        // Scenario evaluation requires conversation tracing for tool call validation.
        // Without a tracer, the conversation list is empty and every scenario reports
        // "Expected N tool call(s) but only got 0" — a silent false-failure.
        if (agentInstance.Tracer is null && scenarios.Any(s =>
                s.ExpectedToolCalls.Count > 0 || s.RejectUnlistedToolCalls || s.ForbiddenTools.Count > 0 ||
                !string.IsNullOrWhiteSpace(s.ResponseCriteria)))
        {
            throw new InvalidOperationException(
                "Scenario evaluation requires conversation tracing (RealAgentFactory.EnableTracing = true) " +
                "to validate tool calls. Enable tracing before creating agent instances.");
        }

        var testCaseResults = new List<TestCaseResult>();
        var perfSnapshots = new List<PerformanceSnapshot>();
        MAFEvaluationHarness? harness = null;
        EvaluationOptions? options = null;
        MAFAgentAdapter? evaluableAgent = null;
        if (agentInstance.ScenarioExecutor is not null)
        {
            // Orchestrated runs only score scenarios that name the expected route.
            scenarios = scenarios
                .Where(static scenario => !string.IsNullOrWhiteSpace(scenario.ExpectedAgent))
                .ToList();
        }

        if (agentInstance.ScenarioExecutor is null)
        {
            harness = new MAFEvaluationHarness(verbose: false);
            options = new EvaluationOptions
            {
                TrackTools = true,
                TrackPerformance = true,
                ModelName = modelName
            };
            evaluableAgent = new MAFAgentAdapter(agentInstance.Agent.GetAIAgent());
        }

        for (var i = 0; i < scenarios.Count; i++)
        {
            var scenario = scenarios[i];
            onProgress?.Invoke($"[{i + 1}/{scenarios.Count}] {scenario.Id}");

            // Reset tracer for this scenario
            agentInstance.Tracer?.Reset();
            agentInstance.ResetScenarioState?.Invoke();
            if (evaluableAgent is not null)
            {
                // The adapter reuses one agent session, so without this reset each scenario
                // replays every earlier prompt and tool call to the model and the validator.
                await evaluableAgent.ResetSessionAsync(ct);
            }
            using var costScope = agentInstance.BeginCostScope();

            try
            {
                // Set up known HA state
                await ScenarioValidator.SetupInitialStateAsync(haClient, scenario, locationService);

                // Build an AgentEval TestCase from the scenario
                var promptText = BuildScenarioPrompt(scenario);
                var testCase = new TestCase
                {
                    Name = scenario.Id,
                    Input = promptText,
                    ExpectedOutputContains = scenario.ResponseMustContain.FirstOrDefault()
                };

                string actualOutput;
                PerformanceSnapshot perf;
                IReadOnlyList<ToolCallTrace>? capturedToolCalls = null;
                if (agentInstance.ScenarioExecutor is not null)
                {
                    var measured = await _perfCollector.MeasureAsync(async () =>
                        await LlmDeadline.RunAsync(
                            token => agentInstance.ScenarioExecutor(promptText, token),
                            _config.AgentTimeout,
                            _timeProvider,
                            ct,
                            $"Agent '{agentInstance.AgentName}' on model '{modelName}' exceeded the {_config.AgentTimeoutSeconds}s deadline for scenario '{scenario.Id}'."), ct);
                    actualOutput = measured.Result;
                    perf = measured.Perf;
                }
                else
                {
                    var measured = await _perfCollector.MeasureAsync(async () =>
                        await LlmDeadline.RunAsync(
                            token => harness!.RunEvaluationAsync(evaluableAgent!, testCase, options!, token),
                            _config.AgentTimeout,
                            _timeProvider,
                            ct,
                            $"Agent '{agentInstance.AgentName}' on model '{modelName}' exceeded the {_config.AgentTimeoutSeconds}s deadline for scenario '{scenario.Id}'."), ct);
                    actualOutput = measured.Result.ActualOutput ?? string.Empty;
                    perf = measured.Perf;
                    capturedToolCalls = CaptureToolCalls(measured.Result.ToolUsage);
                }

                perfSnapshots.Add(perf);

                // Get conversation turns for validation
                var conversation = agentInstance.Tracer?.Turns.ToList()
                    ?? new List<ConversationTurn>();
                capturedToolCalls ??= CaptureToolCalls(conversation);
                var cost = costScope?.Complete() ?? InferenceCostSummary.Untracked;

                // Validate against scenario expectations
                var validation = agentInstance.ScenarioExecutor is not null
                    && !RouteMatches(scenario.ExpectedAgent, agentInstance.RoutedAgentId?.Invoke())
                        ? RoutingFailure(scenario, agentInstance.RoutedAgentId?.Invoke())
                        : await ScenarioValidator.ValidateAsync(
                            scenario, conversation, haClient, agentInstance.Tracer?.AvailableToolNames);
                var passed = validation.Passed;
                double? score = validation.Score;
                var failureReason = validation.Passed ? null : validation.Summary;
                string? judgeStatus = null;
                string? judgeReason = null;

                if (!string.IsNullOrWhiteSpace(scenario.ResponseCriteria))
                {
                    if (_judgeChatClient is null)
                    {
                        judgeStatus = JudgeAvailability.NotConfigured;
                    }
                    else
                    {
                        try
                        {
                            var judgment = await LlmDeadline.RunAsync(
                                token => ScenarioResponseJudge.EvaluateAsync(
                                    _judgeChatClient, scenario.ResponseCriteria,
                                    promptText, actualOutput, token),
                                _config.JudgeTimeout, _timeProvider, ct,
                                $"Response judge exceeded the {_config.JudgeTimeoutSeconds}s deadline for scenario '{scenario.Id}'.");
                            judgeReason = judgment.Reason;
                            passed &= judgment.Passed;
                            score = validation.Score.HasValue
                                ? 100d * (validation.Successes.Count + (judgment.Passed ? 1 : 0)) /
                                  (validation.Successes.Count + validation.Issues.Count + 1)
                                : null;
                            if (!judgment.Passed)
                            {
                                failureReason = (failureReason is null ? "" : failureReason + "; ") +
                                                $"Response criteria failed: {judgment.Reason}";
                            }
                        }
                        catch (Exception exception) when (JudgeAvailability.TryClassify(exception, ct, out var status))
                        {
                            judgeStatus = status;
                        }
                    }

                    if (judgeStatus is not null)
                    {
                        passed = false;
                        score = null;
                        judgeReason = JudgeAvailability.Reason(judgeStatus);
                        failureReason = (failureReason is null ? "" : failureReason + "; ") + judgeReason;
                    }
                }

                testCaseResults.Add(new TestCaseResult
                {
                    TestCaseId = scenario.Id,
                    Passed = passed,
                    Score = score,
                    Latency = perf.TotalDuration,
                    Input = promptText,
                    AgentOutput = actualOutput,
                    ToolCalls = capturedToolCalls,
                    Routing = agentInstance.RoutingDetails?.Invoke(),
                    ConversationHistory = conversation,
                    FailureReason = failureReason,
                    JudgeStatus = judgeStatus,
                    JudgeReason = judgeReason,
                    Cost = cost
                });
            }
            catch (Exception exception)
                when (exception is HttpRequestException or RequestFailedException or ClientResultException or
                      AuthenticationFailedException or TimeoutException ||
                      exception is OperationCanceledException && !ct.IsCancellationRequested)
            {
                testCaseResults.Add(new TestCaseResult
                {
                    TestCaseId = scenario.Id,
                    Passed = false,
                    Score = null,
                    Latency = TimeSpan.Zero,
                    TimedOut = exception is OperationCanceledException or TimeoutException,
                    FailureReason = exception is OperationCanceledException or TimeoutException
                        ? "Provider request timed out."
                        : "Provider request failed.",
                    Input = scenario.UserPrompt,
                    Cost = costScope?.Complete() ?? InferenceCostSummary.Untracked
                });
            }
        }

        var perfSummary = ModelPerformanceSummary.FromSnapshots(modelName, perfSnapshots);
        var passedCount = testCaseResults.Count(r => r.Passed);
        var scores = testCaseResults
            .Where(result => result.Score.HasValue)
            .Select(result => result.Score!.Value)
            .ToList();
        var aggregateScore = scores.Count > 0 ? scores.Average() : (double?)null;
        var aggregateStatus = scores.Count switch
        {
            0 => JudgeAvailability.Unavailable,
            _ when scores.Count < testCaseResults.Count => JudgeAvailability.Partial,
            _ => null
        };
        if (testCaseResults.Any(result => result.JudgeStatus is not null))
        {
            aggregateStatus = AggregateJudgeStatus(testCaseResults, scores.Count);
        }

        return new ModelEvalResult
        {
            ModelName = modelName,
            AgentName = agentInstance.AgentName,
            ToolSelectionScore = aggregateScore,
            ToolSuccessScore = aggregateScore,
            ToolEfficiencyScore = aggregateScore,
            TaskCompletionScore = aggregateScore,
            TaskCompletionStatus = aggregateStatus,
            TaskCompletionReason = aggregateStatus is null
                ? null
                : JudgeAvailability.Reason(aggregateStatus),
            OverallScore = aggregateScore,
            OverallScoreStatus = aggregateStatus,
            OverallScoreReason = aggregateStatus is null
                ? null
                : JudgeAvailability.Reason(aggregateStatus),
            TestCaseCount = testCaseResults.Count,
            ScoredTestCaseCount = scores.Count,
            PassedCount = passedCount,
            Performance = perfSummary,
            TestCaseResults = testCaseResults,
            ParameterProfile = parameterProfile
        };
    }

    private static bool RouteMatches(string? expectedAgent, string? actualAgent) =>
        string.IsNullOrWhiteSpace(expectedAgent)
        || actualAgent?.Contains(expectedAgent, StringComparison.OrdinalIgnoreCase) is true;

    private static ScenarioValidationResult RoutingFailure(
        TestScenario scenario,
        string? actualAgent)
    {
        var issue = $"Routing failed: expected '{scenario.ExpectedAgent}' but got '{actualAgent ?? "no route"}'.";
        return new ScenarioValidationResult
        {
            ScenarioId = scenario.Id,
            Passed = false,
            Score = 0,
            Issues = [issue],
            Successes = []
        };
    }
}
