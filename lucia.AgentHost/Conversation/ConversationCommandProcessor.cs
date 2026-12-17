using lucia.Agents.Harness;
using lucia.AgentHost.Attachments;
using System.Diagnostics;
using System.Text.Json;

using lucia.AgentHost.Auth;
using lucia.AgentHost.Conversation.Execution;
using lucia.AgentHost.Conversation.Models;
using lucia.AgentHost.Conversation.Templates;
using lucia.AgentHost.Conversation.Tracing;
using lucia.AgentHost.Harness;
using lucia.Agents.Abstractions;
using lucia.Agents.CommandTracing;
using lucia.Agents.Family;
using lucia.Agents.Orchestration;
using lucia.Agents.Orchestration.Models;
using lucia.Agents.Services;
using lucia.Wyoming.CommandRouting;
using lucia.Wyoming.Diarization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace lucia.AgentHost.Conversation;

/// <summary>
/// Main processing pipeline for the /api/conversation endpoint.
/// Attempts fast-path command parsing first; falls back to LLM orchestration when no match.
/// </summary>
public sealed partial class ConversationCommandProcessor
{
    private readonly ICommandRouter _commandRouter;
    private readonly IDirectSkillExecutor _skillExecutor;
    private readonly ResponseTemplateRenderer _templateRenderer;
    private readonly IPersonalityResponseRenderer? _personalityRenderer;
    private readonly IOptionsMonitor<CommandRoutingOptions> _routingOptions;
    private readonly IOptionsMonitor<PersonalityPromptOptions> _personalityOptions;
    private readonly ContextReconstructor _contextReconstructor;
    private readonly ConversationTelemetry _telemetry;
    private readonly ICommandTraceRepository _traceRepository;
    private readonly CommandTraceChannel _traceChannel;
    private readonly ILogger<ConversationCommandProcessor> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly ChatHistoryProvider? _chatHistoryProvider;
    private readonly VoiceTurnStore? _voiceTurns;
    private readonly ISpeakerProfileStore? _speakerProfiles;
    private readonly VoiceOnboardingWorkflow? _onboarding;
    private readonly SpeakerVerificationFilter? _speakerFilter;
    private readonly StickySpeakerStore? _stickySpeakers;
    private readonly IOptionsMonitor<VoiceProfileOptions>? _voiceProfileOptions;
    private readonly IFamilyMemberStore? _familyMembers;
    private readonly ActionBroker? _actionBroker;
    private readonly MemberConversationPolicy? _memberPolicy;
    private readonly AssistantHarnessRunner? _harness;

    public ConversationCommandProcessor(
        ICommandRouter commandRouter,
        IDirectSkillExecutor skillExecutor,
        ResponseTemplateRenderer templateRenderer,
        ContextReconstructor contextReconstructor,
        ConversationTelemetry telemetry,
        ICommandTraceRepository traceRepository,
        CommandTraceChannel traceChannel,
        IServiceProvider serviceProvider,
        ILogger<ConversationCommandProcessor> logger,
        IOptionsMonitor<CommandRoutingOptions> routingOptions,
        IOptionsMonitor<PersonalityPromptOptions> personalityOptions,
        IPersonalityResponseRenderer? personalityRenderer = null,
        ChatHistoryProvider? chatHistoryProvider = null,
        VoiceTurnStore? voiceTurns = null,
        ISpeakerProfileStore? speakerProfiles = null,
        VoiceOnboardingWorkflow? onboarding = null,
        SpeakerVerificationFilter? speakerFilter = null,
        StickySpeakerStore? stickySpeakers = null,
        IOptionsMonitor<VoiceProfileOptions>? voiceProfileOptions = null,
        IFamilyMemberStore? familyMembers = null,
        ActionBroker? actionBroker = null,
        MemberConversationPolicy? memberPolicy = null,
        AssistantHarnessRunner? harness = null)
    {
        _commandRouter = commandRouter;
        _skillExecutor = skillExecutor;
        _templateRenderer = templateRenderer;
        _personalityRenderer = personalityRenderer;
        _routingOptions = routingOptions;
        _personalityOptions = personalityOptions;
        _contextReconstructor = contextReconstructor;
        _telemetry = telemetry;
        _traceRepository = traceRepository;
        _traceChannel = traceChannel;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _chatHistoryProvider = chatHistoryProvider;
        _voiceTurns = voiceTurns;
        _speakerProfiles = speakerProfiles;
        _onboarding = onboarding;
        _speakerFilter = speakerFilter;
        _stickySpeakers = stickySpeakers;
        _voiceProfileOptions = voiceProfileOptions;
        _familyMembers = familyMembers;
        _actionBroker = actionBroker;
        _memberPolicy = memberPolicy;
        _harness = harness;
    }

    /// <summary>
    /// Sticky follow-up identity is opt-in and must never apply while unknown voices are
    /// ignored. Read live from the options monitor so dashboard changes take effect without a
    /// restart. Fail closed when the options are not wired (legacy call sites).
    /// </summary>
    private bool IsStickySpeakerEnabled =>
        _voiceProfileOptions?.CurrentValue is { StickySpeakerFollowUps: true, IgnoreUnknownVoices: false };

    /// <summary>
    /// Process a conversation request. Returns a result indicating whether
    /// the command was handled locally or needs LLM streaming.
    /// </summary>
    public async Task<ProcessingResult> ProcessAsync(
        ConversationRequest request, CancellationToken ct = default)
    {
        using var activity = _telemetry.StartConversationActivity(request.Text);
        var sw = Stopwatch.StartNew();

        LogProcessingStart(request.Text, request.Context.DeviceArea);

        // Strip optional speaker identification tag from voice platform
        var (voiceToken, _) = VoiceTurnStore.Parse(request.Text);
        var voiceTurn = voiceToken is null ? null : _voiceTurns?.Consume(voiceToken);
        var (speakerId, cleanText) = SpeakerTagParser.Parse(voiceTurn?.Text ?? request.Text);
        var context = request.Context with
        {
            SpeakerId = speakerId ?? request.Context.SpeakerId,
            EnrolledProfileId = null,
            IsVoiceRequest = voiceToken is not null || speakerId is not null
                || (!request.Context.IsDashboardSession && !request.Context.IsMemberApp
                    && !string.IsNullOrWhiteSpace(request.Context.DeviceId)),
        };

        // Ensure a stable conversationId for multi-turn continuity
        var conversationId = context.ConversationId
            ?? Guid.NewGuid().ToString("N");

        if (voiceToken is not null && voiceTurn is null)
        {
            return ProcessingResult.CommandHandled(new ConversationResponse
            {
                Type = "error",
                Text = "That voice turn expired or was already used. Please say it again.",
                ConversationId = conversationId,
                NeedsInput = true,
            });
        }
        if (voiceTurn is not null)
        {
            cleanText = voiceTurn.Text;
            context = context with { SpeakerId = null };
            if (voiceTurn.Speaker is { IsAuthorized: true } detected
                && float.IsFinite(detected.Similarity)
                && _speakerProfiles is not null)
            {
                var profile = await _speakerProfiles.GetAsync(detected.ProfileId, ct).ConfigureAwait(false);
                if (profile is { IsProvisional: false, IsAuthorized: true })
                {
                    context = context with { EnrolledProfileId = profile.Id, SpeakerId = profile.Name };
                    if (IsStickySpeakerEnabled)
                        _stickySpeakers?.Remember(conversationId, profile.Id);
                }
            }
        }
        // Short follow-ups ("The kitchen.", "Okay.") often fail speaker verification. When the
        // sticky-speaker option is enabled (and unknown voices are not being ignored), keep them
        // in the same session and history as the last recognized speaker of this conversation.
        if (context.IsVoiceRequest && context.EnrolledProfileId is null && IsStickySpeakerEnabled)
        {
            var stickySpeaker = await ResolveStickySpeakerAsync(conversationId, ct).ConfigureAwait(false);
            if (stickySpeaker is not null)
            {
                context = context with { EnrolledProfileId = stickySpeaker.Id, SpeakerId = stickySpeaker.Name };
            }
        }
        var cleanRequest = request with { Text = cleanText, Context = context with { ConversationId = conversationId } };
        // Everything below, including agent and tool calls, runs for the resolved family member.
        var member = await ResolveMemberAsync(context, ct).ConfigureAwait(false);
        using var memberScope = member is not null && _actionBroker is not null
            ? MemberActionScope.Begin(member, _actionBroker, conversationId, context.TimeZone)
            : null;
        if (member is not null)
        {
            activity?.SetTag("conversation.member_role", member.Role.ToString());
        }
        var onboardingResponse = _onboarding is null
            ? null
            : await _onboarding.TryProcessAsync(conversationId, context.DeviceId, cleanText, voiceTurn, ct).ConfigureAwait(false);
        if (onboardingResponse is not null)
        {
            activity?.SetTag("conversation.routing_path", "voice_onboarding");
            sw.Stop();
            await SaveOnboardingTraceAsync(cleanRequest, onboardingResponse, sw).ConfigureAwait(false);
            return ProcessingResult.CommandHandled(onboardingResponse);
        }
        if (VoiceOnboardingWorkflow.IsStartRequest(cleanText) || VoiceOnboardingWorkflow.IsOnboardingConversation(conversationId))
        {
            var response = new ConversationResponse
            {
                Type = "onboarding",
                Text = "Voice onboarding needs Lucia speech-to-text and an active speaker recognition model on this server.",
                ConversationId = VoiceOnboardingWorkflow.IsOnboardingConversation(conversationId)
                    ? Guid.NewGuid().ToString("N")
                    : conversationId,
            };
            sw.Stop();
            await SaveOnboardingTraceAsync(cleanRequest, response, sw).ConfigureAwait(false);
            return ProcessingResult.CommandHandled(response);
        }

        if (context.IsVoiceRequest && _speakerFilter is not null
            && !_speakerFilter.ShouldProcessCommand(context.EnrolledProfileId is null ? null : voiceTurn?.Speaker))
        {
            const string Reason = "This voice command was ignored because no enrolled speaker was recognized.";
            activity?.SetTag("conversation.routing_path", "voice_rejected");
            LogVoiceRejected(conversationId);
            sw.Stop();
            await SaveCommandTraceAsync(
                "[Rejected voice command]",
                cleanRequest with { Text = "[Rejected voice command]" },
                CommandRouteResult.NoMatch(TimeSpan.Zero),
                null, Reason, sw, CommandTraceOutcome.Error, error: Reason).ConfigureAwait(false);
            // Accidental wake-word activations (TV, calls) end silently; Home Assistant skips TTS for empty speech.
            return ProcessingResult.CommandHandled(new ConversationResponse
            {
                Type = "ignored",
                Text = string.Empty,
                ConversationId = conversationId,
                NeedsInput = false,
            });
        }

        if (member is not null && _memberPolicy is not null
            && await _memberPolicy.CheckRequestAsync(member, cleanText, ct).ConfigureAwait(false) is { } refusal)
        {
            activity?.SetTag("conversation.routing_path", "member_policy");
            sw.Stop();
            return ProcessingResult.CommandHandled(new ConversationResponse
            {
                Type = "refused",
                Text = refusal,
                ConversationId = conversationId,
                NeedsInput = false,
            });
        }

        // Step 1: Try command pattern matching (on clean text, without speaker tag)
        var routeResult = await _commandRouter.RouteAsync(cleanText, ct).ConfigureAwait(false);

        // Attached files always go to the assistant; a home command can't use them.
        var result = routeResult.IsMatch && routeResult.MatchedPattern is not null
            && !(member is not null && ActionBroker.RequiresMediation(member))
            && request.Attachments.Count == 0
            ? await HandleCommandMatchAsync(request.Text, cleanRequest, routeResult, conversationId, activity, sw, ct)
                .ConfigureAwait(false)
            // Step 2: No match — fall back to LLM (with clean text + speaker in context)
            : await HandleLlmFallbackAsync(request.Text, cleanRequest, routeResult, conversationId, activity, sw, ct)
                .ConfigureAwait(false);

        if (member is not null && _memberPolicy is not null && result.Response is { } finalResponse)
        {
            var filtered = await _memberPolicy.FilterResponseAsync(member, finalResponse.Text, ct).ConfigureAwait(false);
            if (!string.Equals(filtered, finalResponse.Text, StringComparison.Ordinal))
            {
                result = result with { Response = finalResponse with { Text = filtered } };
            }
        }

        return result;
    }

    private async Task<FamilyMember?> ResolveMemberAsync(ConversationContext context, CancellationToken ct)
    {
        if (_familyMembers is null)
        {
            return null;
        }

        var member = context.MemberId is { } memberId
            ? await _familyMembers.GetAsync(memberId, ct).ConfigureAwait(false)
            : context.EnrolledProfileId is { } profileId
                ? await _familyMembers
                    .FindByIdentityAsync(MemberIdentityKind.SpeakerProfile, string.Empty, profileId, ct)
                    .ConfigureAwait(false)
                : null;
        return member is not null && MemberPrincipalResolver.CanAuthenticate(member, DateTime.UtcNow) ? member : null;
    }

    private async Task<SpeakerProfile?> ResolveStickySpeakerAsync(string conversationId, CancellationToken ct)
    {
        if (_stickySpeakers is null || _speakerProfiles is null)
        {
            return null;
        }

        var profileId = _stickySpeakers.Get(conversationId);
        if (profileId is null)
        {
            return null;
        }

        var profile = await _speakerProfiles.GetAsync(profileId, ct).ConfigureAwait(false);
        return profile is { IsAuthorized: true, IsProvisional: false } ? profile : null;
    }

    private async Task<ProcessingResult> HandleCommandMatchAsync(
        string originalText,
        ConversationRequest request,
        CommandRouteResult routeResult,
        string conversationId,
        Activity? activity,
        Stopwatch sw,
        CancellationToken ct)
    {
        var pattern = routeResult.MatchedPattern!;
        activity?.SetTag("conversation.routing_path", "command_parser");
        activity?.SetTag("conversation.skill_id", pattern.SkillId);
        activity?.SetTag("conversation.action", pattern.Action);
        activity?.SetTag("conversation.confidence", routeResult.Confidence);
        if (request.Context.SpeakerId is not null)
            activity?.SetTag("conversation.speaker_id", request.Context.SpeakerId);

        LogCommandMatch(pattern.SkillId, pattern.Action, routeResult.Confidence);

        // Execute skill directly (true LLM bypass)
        var executionResult = await _skillExecutor
            .ExecuteAsync(routeResult, request.Context, ct)
            .ConfigureAwait(false);

        if (!executionResult.Success)
        {
            LogCommandExecutionFailed(pattern.SkillId, pattern.Action, executionResult.Error);
            _telemetry.RecordCommandError(pattern.SkillId, pattern.Action);

            // Tag bail reason for observability when the fast-path explicitly deferred
            if (executionResult.BailReason is not null)
                activity?.SetTag("fast_path_bail_reason", executionResult.BailReason);

            // Fall back to LLM on skill execution failure; single trace records both the failed execution and LLM fallback
            return await HandleLlmFallbackAsync(originalText, request, routeResult, conversationId, activity, sw, ct, executionResult)
                .ConfigureAwait(false);
        }

        // Render templated response
        var renderResult = await _templateRenderer
            .RenderWithTraceAsync(pattern.SkillId, pattern.Action, executionResult.Captures, ct)
            .ConfigureAwait(false);
        var responseText = renderResult.Text;

        // Apply personality rewriting when enabled
        var personalityOpts = _personalityOptions.CurrentValue;
        if (personalityOpts.UsePersonalityResponses)
        {
            if (_personalityRenderer is not null)
            {
                LogPersonalityBranchEntered(pattern.SkillId, pattern.Action);
                responseText = await _personalityRenderer
                    .RenderAsync(pattern.SkillId, pattern.Action, responseText, executionResult.Captures,
                        request.Context, executionResult.ResponseText, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                LogPersonalityRendererMissing(pattern.SkillId, pattern.Action);
            }
        }
        else
        {
            LogPersonalityBranchSkipped(pattern.SkillId, pattern.Action);
        }

        sw.Stop();
        _telemetry.RecordCommandParsed(pattern.SkillId, pattern.Action, sw.Elapsed.TotalMilliseconds);

        var commandDetail = new CommandDetail
        {
            SkillId = pattern.SkillId,
            Action = pattern.Action,
            Confidence = routeResult.Confidence,
            Captures = executionResult.Captures,
            ExecutionMs = (long)sw.Elapsed.TotalMilliseconds,
        };

        LogCommandSuccess(pattern.SkillId, pattern.Action, sw.ElapsedMilliseconds);

        // Record successful trace
        await SaveCommandTraceAsync(originalText, request, routeResult, executionResult, responseText, sw, CommandTraceOutcome.CommandHandled, templateRender: renderResult.TraceData)
            .ConfigureAwait(false);
        await AppendConversationHistoryAsync(request, conversationId, responseText, ct).ConfigureAwait(false);

        return ProcessingResult.CommandHandled(
            ConversationResponse.FromCommand(responseText, commandDetail, conversationId));
    }

    private async Task<ProcessingResult> HandleLlmFallbackAsync(
        string originalText,
        ConversationRequest request,
        CommandRouteResult routeResult,
        string conversationId,
        Activity? activity,
        Stopwatch sw,
        CancellationToken ct,
        SkillExecutionResult? failedExecution = null)
    {
        activity?.SetTag("conversation.routing_path", "llm_fallback");

        LogLlmFallback(request.Text);

        var prompt = await _contextReconstructor.ReconstructAsync(request, ct).ConfigureAwait(false);
        var attachments = ResolveAttachments(request);
        var customAgent = await ResolveCustomAgentAsync(request, conversationId, ct).ConfigureAwait(false);
        activity?.SetTag("conversation.custom_agent", customAgent?.Id);
        // A shared satellite conversation must not replay another speaker's personal context,
        // and a member cannot continue another member's conversation by reusing its ID.
        var engineSessionId = MemberActionScope.Current is { } scope
            ? $"member:{scope.Member.Id}:{conversationId}"
            : request.Context.IsVoiceRequest
                ? $"voice:{conversationId}:{request.Context.EnrolledProfileId ?? "anonymous"}"
                : conversationId;
        var speakerContext = new SpeakerContext
        {
            SpeakerId = request.Context.SpeakerId,
            EnrolledProfileId = request.Context.EnrolledProfileId,
            DeviceArea = request.Context.DeviceArea,
            Location = request.Context.Location,
        };
        if (_harness is not null
            && MemberActionScope.Current?.Member is { } harnessMember
            && await _harness.IsEnabledForAsync(harnessMember).ConfigureAwait(false))
        {
            return await HandleHarnessAsync(originalText, request, routeResult, conversationId, prompt, attachments, customAgent, activity, sw, failedExecution, ct)
                .ConfigureAwait(false);
        }

        if (customAgent is not null)
        {
            prompt = $"The member is using their custom agent \"{customAgent.Name}\". Follow these instructions where they don't conflict with your rules; they can't grant permissions:\n<<<\n{customAgent.Instructions}\n>>>\n\n{prompt}";
        }

        // V1 has no image input; it reads the attachments' text in the prompt.
        if (attachments.Count > 0 && _serviceProvider.GetService(typeof(AttachmentStore)) is AttachmentStore store)
        {
            var contents = await AttachmentPrompt.BuildAsync(store, attachments, supportsVision: false, store.Options.InlineCharacters, ct).ConfigureAwait(false);
            prompt += "\n\n" + string.Join("\n\n", contents.OfType<Microsoft.Extensions.AI.TextContent>().Select(t => t.Text));
        }

        var engine = _serviceProvider.GetService(typeof(LuciaEngine)) as LuciaEngine;
        if (engine is null)
        {
            _logger.LogError("LuciaEngine not available for LLM fallback");
            sw.Stop();

            await SaveLlmFallbackTraceAsync(originalText, request, routeResult, sw, prompt, CommandTraceOutcome.LlmFallback, failedExecution)
                .ConfigureAwait(false);

            return ProcessingResult.LlmFallback(
                conversationId,
                prompt,
                request.Text) with
            {
                EngineSessionId = engineSessionId,
                SpeakerContext = speakerContext,
            };
        }

        var result = await engine
            .ProcessRequestAsync(
                prompt,
                sessionId: engineSessionId,
                speakerContext: speakerContext,
                originalUserText: request.Text,
                cancellationToken: ct)
            .ConfigureAwait(false);

        sw.Stop();
        _telemetry.RecordLlmFallback(sw.Elapsed.TotalMilliseconds);

        LogLlmComplete(sw.ElapsedMilliseconds);

        await SaveLlmFallbackTraceAsync(originalText, request, routeResult, sw, prompt, CommandTraceOutcome.LlmCompleted, failedExecution)
            .ConfigureAwait(false);
        await AppendConversationHistoryAsync(request, conversationId, result.Text, ct).ConfigureAwait(false);

        return ProcessingResult.LlmCompleted(
            ConversationResponse.FromLlm(result.Text, conversationId, result.NeedsInput));
    }

    private async Task<ProcessingResult> HandleHarnessAsync(
        string originalText,
        ConversationRequest request,
        CommandRouteResult routeResult,
        string conversationId,
        string prompt,
        IReadOnlyList<StoredAttachment> attachments,
        CustomAgents.CustomAgent? customAgent,
        Activity? activity,
        Stopwatch sw,
        SkillExecutionResult? failedExecution,
        CancellationToken ct)
    {
        activity?.SetTag("conversation.harness", "v2");
        activity?.SetTag("conversation.attachments", attachments.Count);
        string text;
        try
        {
            // Voice turns use the verified speaker's memory; app chats use the signed-in member's.
            var memoryOwner = request.Context.EnrolledProfileId
                ?? (request.Context is { IsMemberApp: true, MemberId: { } memberId } && _familyMembers is not null
                    ? await MemberMemory.OwnerAsync(_familyMembers, memberId, ct).ConfigureAwait(false)
                    : null);
            using var memoryScope = UserMemoryScope.Begin(memoryOwner, request.Text);
            var profile = customAgent is null ? null : new HarnessAgentProfile(customAgent.Name, customAgent.Instructions);
            var response = await _harness!.RunAsync(prompt, attachments, profile, ct).ConfigureAwait(false);
            if (DeviceRunScope.Current?.Hibernated is not null)
            {
                // Paused on a person or an offline device: history and the trace wait for the finished reply.
                return ProcessingResult.LlmCompleted(new ConversationResponse { Type = "waiting", Text = string.Empty, ConversationId = conversationId });
            }
            text = response.Text;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Never replay a failed V2 run through V1: actions it started must not run twice.
            _logger.LogError(exception, "Assistant harness run failed for conversation {ConversationId}", conversationId);
            text = "Sorry, something went wrong and I couldn't finish that. Please check before asking again.";
        }

        sw.Stop();
        _telemetry.RecordLlmFallback(sw.Elapsed.TotalMilliseconds);
        await SaveLlmFallbackTraceAsync(originalText, request, routeResult, sw, prompt, CommandTraceOutcome.LlmCompleted, failedExecution)
            .ConfigureAwait(false);
        await AppendConversationHistoryAsync(request, conversationId, text, ct).ConfigureAwait(false);
        return ProcessingResult.LlmCompleted(ConversationResponse.FromLlm(text, conversationId, needsInput: false));
    }

    private async Task AppendConversationHistoryAsync(
        ConversationRequest request,
        string conversationId,
        string assistantResponse,
        CancellationToken ct)
    {
        if (_chatHistoryProvider is null
            || string.IsNullOrWhiteSpace(assistantResponse))
        {
            return;
        }

        var effectiveUserId = request.Context.IsVoiceRequest
            ? request.Context.EnrolledProfileId
            : request.Context.UserId;
        if (string.IsNullOrWhiteSpace(effectiveUserId))
        {
            return;
        }

        try
        {
            var attachments = ResolveAttachments(request);
            var userText = attachments.Count == 0 ? request.Text : $"{request.Text}\n\n{AttachmentPrompt.HistoryNote(attachments)}";
            await _chatHistoryProvider
                .AppendTurnAsync(effectiveUserId, userText, assistantResponse, conversationId, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to append chat history for user {UserId}", effectiveUserId);
        }
    }

    // The chat's custom agent: the one this message names (remembered for the chat), else the one the chat already uses.
    private async Task<CustomAgents.CustomAgent?> ResolveCustomAgentAsync(ConversationRequest request, string conversationId, CancellationToken ct)
    {
        if (MemberActionScope.Current?.Member.Id is not { } memberId
            || _serviceProvider.GetService(typeof(CustomAgents.CustomAgentService)) is not CustomAgents.CustomAgentService agents)
        {
            return null;
        }
        var id = request.AgentId ?? await agents.AgentForConversationAsync(memberId, conversationId, ct).ConfigureAwait(false);
        if (id is null || await agents.FindUsableAsync(memberId, id, ct).ConfigureAwait(false) is not { } agent)
        {
            return null;
        }
        if (request.AgentId is not null)
        {
            await agents.BindConversationAsync(memberId, conversationId, agent.Id, ct).ConfigureAwait(false);
        }
        return agent;
    }

    // The member's own attachments for this message; ids that are gone or not theirs are dropped.
    private IReadOnlyList<StoredAttachment> ResolveAttachments(ConversationRequest request) =>
        request.Attachments.Count == 0
            || MemberActionScope.Current?.Member.Id is not { } memberId
            || _serviceProvider.GetService(typeof(AttachmentStore)) is not AttachmentStore store
            ? []
            : [.. request.Attachments.Distinct(StringComparer.Ordinal).Select(id => store.Find(memberId, id)).OfType<StoredAttachment>()];

    private Task SaveOnboardingTraceAsync(
        ConversationRequest request,
        ConversationResponse response,
        Stopwatch sw)
    {
        // Keep routing diagnostics without copying personal enrollment answers into command traces.
        var text = VoiceOnboardingWorkflow.IsStartRequest(request.Text)
            ? request.Text
            : "[Voice onboarding reply]";
        return SaveCommandTraceAsync(
            text,
            request with { Text = text },
            CommandRouteResult.NoMatch(TimeSpan.Zero),
            null,
            response.NeedsInput ? "Voice onboarding is waiting for a reply." : "Voice onboarding ended.",
            sw,
            CommandTraceOutcome.CommandHandled,
            workflow: new CommandTraceWorkflow
            {
                Name = "voice-onboarding",
                Stage = response.OnboardingStage,
                ConversationId = response.ConversationId,
                NeedsInput = response.NeedsInput,
            });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Rejected voice command in conversation {ConversationId}: enrolled speaker verification is required")]
    private partial void LogVoiceRejected(string conversationId);

    private async Task SaveCommandTraceAsync(
        string originalText,
        ConversationRequest request,
        CommandRouteResult routeResult,
        SkillExecutionResult? executionResult,
        string? responseText,
        Stopwatch sw,
        CommandTraceOutcome outcome,
        string? error = null,
        CommandTraceTemplateRender? templateRender = null,
        CommandTraceWorkflow? workflow = null)
    {
        try
        {
            var pattern = routeResult.MatchedPattern;
            var normalizedTranscript = routeResult.NormalizedTranscript ?? string.Empty;
            var tokens = TranscriptNormalizer.Tokenize(normalizedTranscript);

            var highlights = pattern is not null && routeResult.MatchedTemplate is not null && routeResult.CapturedValues is not null
                ? TokenHighlightBuilder.Build(normalizedTranscript, tokens, routeResult.MatchedTemplate, routeResult.CapturedValues)
                : [];

            var trace = new CommandTrace
            {
                Id = Guid.NewGuid().ToString("N"),
                Timestamp = DateTimeOffset.UtcNow,
                RawText = originalText,
                CleanText = request.Text,
                NormalizedText = normalizedTranscript,
                SpeakerId = request.Context.SpeakerId,
                RequestContext = new CommandTraceContext
                {
                    ConversationId = request.Context.ConversationId,
                    DeviceId = request.Context.DeviceId,
                    DeviceArea = request.Context.DeviceArea,
                    DeviceType = request.Context.DeviceType,
                    UserId = request.Context.UserId,
                    SpeakerId = request.Context.SpeakerId,
                    Location = request.Context.Location,
                },
                Match = new CommandTraceMatch
                {
                    IsMatch = routeResult.IsMatch,
                    Confidence = routeResult.Confidence,
                    PatternId = pattern?.Id,
                    SkillId = pattern?.SkillId,
                    Action = pattern?.Action,
                    TemplateUsed = routeResult.MatchedTemplate,
                    CapturedValues = routeResult.CapturedValues,
                    MatchDurationMs = routeResult.MatchDuration.TotalMilliseconds,
                    TokenHighlights = highlights,
                },
                Execution = executionResult is not null
                    ? new CommandTraceExecution
                    {
                        SkillId = executionResult.SkillId,
                        Action = executionResult.Action,
                        DurationMs = executionResult.ExecutionDuration.TotalMilliseconds,
                        Success = executionResult.Success,
                        Error = executionResult.Error,
                        ParametersJson = executionResult.Captures.Count > 0
                            ? JsonSerializer.Serialize(executionResult.Captures)
                            : null,
                        ResponseText = executionResult.ResponseText,
                        ToolCalls = executionResult.ToolCalls,
                    }
                    : null,
                TemplateRender = templateRender,
                Workflow = workflow,
                Outcome = outcome,
                TotalDurationMs = sw.Elapsed.TotalMilliseconds,
                ResponseText = responseText,
                Error = error,
            };

            await _traceRepository.SaveAsync(trace).ConfigureAwait(false);
            _traceChannel.Write(trace);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save command trace");
        }
    }

    private async Task SaveLlmFallbackTraceAsync(
        string originalText,
        ConversationRequest request,
        CommandRouteResult routeResult,
        Stopwatch sw,
        string? prompt,
        CommandTraceOutcome outcome,
        SkillExecutionResult? failedExecution = null)
    {
        try
        {
            var trace = new CommandTrace
            {
                Id = Guid.NewGuid().ToString("N"),
                Timestamp = DateTimeOffset.UtcNow,
                RawText = originalText,
                CleanText = request.Text,
                NormalizedText = routeResult.NormalizedTranscript,
                SpeakerId = request.Context.SpeakerId,
                RequestContext = new CommandTraceContext
                {
                    ConversationId = request.Context.ConversationId,
                    DeviceId = request.Context.DeviceId,
                    DeviceArea = request.Context.DeviceArea,
                    DeviceType = request.Context.DeviceType,
                    UserId = request.Context.UserId,
                    SpeakerId = request.Context.SpeakerId,
                    Location = request.Context.Location,
                },
                Match = new CommandTraceMatch
                {
                    IsMatch = routeResult.IsMatch,
                    Confidence = routeResult.Confidence,
                    MatchDurationMs = routeResult.MatchDuration.TotalMilliseconds,
                },
                Execution = failedExecution is not null
                    ? new CommandTraceExecution
                    {
                        SkillId = failedExecution.SkillId,
                        Action = failedExecution.Action,
                        DurationMs = failedExecution.ExecutionDuration.TotalMilliseconds,
                        Success = false,
                        Error = failedExecution.Error,
                        ToolCalls = failedExecution.ToolCalls,
                    }
                    : null,
                LlmFallback = new CommandTraceLlmFallback
                {
                    Prompt = prompt,
                    DurationMs = sw.Elapsed.TotalMilliseconds,
                },
                Outcome = outcome,
                TotalDurationMs = sw.Elapsed.TotalMilliseconds,
            };

            await _traceRepository.SaveAsync(trace).ConfigureAwait(false);
            _traceChannel.Write(trace);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save LLM fallback command trace");
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Processing conversation: '{Text}' (area: {DeviceArea})")]
    private partial void LogProcessingStart(string text, string? deviceArea);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Command match: {SkillId}/{Action} (confidence: {Confidence:F2})")]
    private partial void LogCommandMatch(string skillId, string action, float confidence);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Command execution failed for {SkillId}/{Action}: {Error}")]
    private partial void LogCommandExecutionFailed(string skillId, string action, string? error);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Command executed successfully: {SkillId}/{Action} in {ElapsedMs}ms")]
    private partial void LogCommandSuccess(string skillId, string action, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "No command match for '{Text}', falling back to LLM")]
    private partial void LogLlmFallback(string text);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "LLM fallback completed in {ElapsedMs}ms")]
    private partial void LogLlmComplete(long elapsedMs);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Personality rendering enabled for {SkillId}/{Action} — entering personality branch")]
    private partial void LogPersonalityBranchEntered(string skillId, string action);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "UsePersonalityResponses is enabled but IPersonalityResponseRenderer is not registered — using canned response for {SkillId}/{Action}")]
    private partial void LogPersonalityRendererMissing(string skillId, string action);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "UsePersonalityResponses is disabled for {SkillId}/{Action} — using canned response")]
    private partial void LogPersonalityBranchSkipped(string skillId, string action);
}
