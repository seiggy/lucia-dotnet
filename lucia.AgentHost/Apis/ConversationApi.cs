using System.Text.Json;
using System.Text.RegularExpressions;

using lucia.AgentHost.Auth;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Conversation.Models;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Harness;
using lucia.Agents.Auth;
using lucia.Agents.Family;
using lucia.Agents.Orchestration;
using lucia.Wyoming.CommandRouting;

using Microsoft.AspNetCore.Mvc;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Maps the /api/conversation endpoint for Home Assistant's fast-path conversation pipeline.
/// </summary>
public static partial class ConversationApi
{
    private static readonly JsonSerializerOptions SSseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Registers the POST /api/conversation endpoint.
    /// Returns JSON for command-parsed results, SSE for LLM fallback.
    /// </summary>
    public static IEndpointRouteBuilder MapConversationApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/conversation")
            .WithTags("Conversation");

        group.MapPost("/", (HttpContext httpContext, [FromBody] ConversationRequest request, [FromServices] ConversationCommandProcessor processor, [FromServices] IServiceProvider serviceProvider, CancellationToken ct) =>
            HandleConversationAsync(httpContext, request, processor, serviceProvider, isMemberApp: false, ct))
            .RequireAuthorization();
        group.MapGet("/patterns", GetCommandPatternsAsync).RequireAuthorization();

        endpoints.MapPost("/api/me/conversation", (HttpContext httpContext, [FromBody] ConversationRequest request, [FromServices] ConversationCommandProcessor processor, [FromServices] IServiceProvider serviceProvider, CancellationToken ct) =>
                HandleConversationAsync(httpContext, request, processor, serviceProvider, isMemberApp: true, ct))
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");
        endpoints.MapPost("/api/me/conversation/runs/{runId}/results", PostDeviceResultAsync)
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");
        endpoints.MapPost("/api/me/conversation/runs/{runId}/consent", PostConsentAnswerAsync)
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");
        endpoints.MapDelete("/api/me/conversation/runs/{runId}", async (string runId, HttpContext httpContext, [FromServices] DeviceRunRegistry runs, CancellationToken ct) =>
                await runs.StopAsync(runId, MemberIdOf(httpContext), ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");
        // The run's next step for the device that started it, waking it if it hibernated: what it still
        // has to do (run a call or answer a consent request), a pause, or the reply.
        endpoints.MapGet("/api/me/conversation/runs/{runId}", GetDeviceStepAsync)
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");

        return endpoints;
    }


    internal static Microsoft.Extensions.AI.ReasoningEffort? ParseReasoning(string? value) => value?.ToLowerInvariant() switch
    {
        "none" => Microsoft.Extensions.AI.ReasoningEffort.None,
        "low" => Microsoft.Extensions.AI.ReasoningEffort.Low,
        "medium" => Microsoft.Extensions.AI.ReasoningEffort.Medium,
        "high" => Microsoft.Extensions.AI.ReasoningEffort.High,
        "extra-high" or "xhigh" => Microsoft.Extensions.AI.ReasoningEffort.ExtraHigh,
        _ => null,
    };


    private static string MemberIdOf(HttpContext httpContext) => httpContext.User.FindFirst(LuciaClaims.MemberId)!.Value;

    private static async Task PostDeviceResultAsync(
        string runId,
        [FromBody] DeviceToolResultRequest result,
        HttpContext httpContext,
        [FromServices] DeviceRunRegistry runs,
        CancellationToken ct)
    {
        if (await runs.GetAsync(runId, MemberIdOf(httpContext), ct).ConfigureAwait(false) is not { } handle)
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            await httpContext.Response.WriteAsJsonAsync(new { error = "That run has ended. Ask again." }, ct).ConfigureAwait(false);
            return;
        }
        if (result.Status is not (DeviceToolResult.OkStatus or DeviceToolResult.ErrorStatus or DeviceToolResult.DeclinedStatus))
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(new { error = "Status must be ok, error, or declined." }, ct).ConfigureAwait(false);
            return;
        }
        var output = result.Output.Length > 16_000 ? result.Output[..16_000] : result.Output;
        if (!handle.Run.TryComplete(result.CallId, new DeviceToolResult(result.Status, output)))
        {
            httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
            await httpContext.Response.WriteAsJsonAsync(new { error = "That call isn't waiting for a result." }, ct).ConfigureAwait(false);
            return;
        }

        await WriteDeviceStepAsync(httpContext, runs, handle, ct).ConfigureAwait(false);
    }

    // The member answers, on the device they're using, another device's request to run a call.
    private static async Task PostConsentAnswerAsync(
        string runId,
        [FromBody] DeviceConsentAnswer answer,
        HttpContext httpContext,
        [FromServices] DeviceRunRegistry runs,
        [FromServices] DeviceLinkRegistry links,
        CancellationToken ct)
    {
        if (await runs.GetAsync(runId, MemberIdOf(httpContext), ct).ConfigureAwait(false) is not { } handle)
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            await httpContext.Response.WriteAsJsonAsync(new { error = "That run has ended. Ask again." }, ct).ConfigureAwait(false);
            return;
        }
        if (handle.Run.AnswerConsent(answer.CallId, answer.Allow) is not { } call)
        {
            httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
            await httpContext.Response.WriteAsJsonAsync(new { error = "That call isn't waiting for an answer." }, ct).ConfigureAwait(false);
            return;
        }

        links.Publish(handle.Run.MemberId, call.DeviceId, DeviceLinkEvent.ForConsent(handle.Run.Id, call.CallId, answer.Allow));
        await WriteDeviceStepAsync(httpContext, runs, handle, ct).ConfigureAwait(false);
    }

    private static async Task GetDeviceStepAsync(string runId, HttpContext httpContext, [FromServices] DeviceRunRegistry runs, CancellationToken ct)
    {
        if (await runs.GetAsync(runId, MemberIdOf(httpContext), ct).ConfigureAwait(false) is not { } handle)
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            await httpContext.Response.WriteAsJsonAsync(new { error = "That run has ended." }, ct).ConfigureAwait(false);
            return;
        }
        await WriteDeviceStepAsync(httpContext, runs, handle, ct).ConfigureAwait(false);
    }

    private static async Task WriteDeviceStepAsync(HttpContext httpContext, DeviceRunRegistry runs, DeviceRunHandle handle, CancellationToken ct) =>
        await WriteDeviceStepAsync(httpContext, handle, await runs.NextStepAsync(handle, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    private static async Task WriteDeviceStepAsync(HttpContext httpContext, DeviceRunHandle handle, DeviceRunStep step, CancellationToken ct)
    {
        if (step.Waiting is { } waiting)
        {
            var name = httpContext.RequestServices.GetRequiredService<DeviceLinkRegistry>().Find(handle.Run.MemberId, waiting.DeviceId)?.Name ?? "your other device";
            await httpContext.Response.WriteAsJsonAsync(new
            {
                type = "waiting",
                runId = handle.Run.Id,
                conversationId = step.Result?.ConversationId ?? handle.Recipe?.ConversationId,
                text = waiting.ConsentAction is not null || waiting.DeviceId == handle.Run.DeviceId
                    ? "Paused until you answer. Lucia will carry on from here when you do."
                    : $"Paused until {name} is back online. Lucia will finish this here when it is.",
            }, ct).ConfigureAwait(false);
            return;
        }
        if (step.Prompt is { IsConsent: true } consent)
        {
            var device = httpContext.RequestServices.GetRequiredService<DeviceLinkRegistry>().Find(handle.Run.MemberId, consent.Call.DeviceId);
            await httpContext.Response.WriteAsJsonAsync(new
            {
                type = "consent",
                runId = handle.Run.Id,
                consent = new
                {
                    callId = consent.Call.CallId,
                    name = consent.Call.Name,
                    arguments = consent.Call.Arguments,
                    deviceId = consent.Call.DeviceId,
                    deviceName = device?.Name ?? consent.Call.DeviceId,
                    action = consent.ConsentAction,
                },
            }, ct).ConfigureAwait(false);
            return;
        }
        if (step.Call is { } call)
        {
            await httpContext.Response.WriteAsJsonAsync(new
            {
                type = "tool_call",
                runId = handle.Run.Id,
                toolCall = new { callId = call.CallId, name = call.Name, arguments = call.Arguments },
            }, ct).ConfigureAwait(false);
            return;
        }

        var result = step.Result!;
        await httpContext.Response.WriteAsJsonAsync(
            result.Response ?? new ConversationResponse
            {
                Type = "error",
                Text = "The assistant isn't available right now.",
                ConversationId = result.ConversationId,
            },
            ct).ConfigureAwait(false);
    }

    private static async Task HandleConversationAsync(
        HttpContext httpContext,
        ConversationRequest request,
        ConversationCommandProcessor processor,
        IServiceProvider serviceProvider,
        bool isMemberApp,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(
                new { error = "Text is required" }, ct).ConfigureAwait(false);
            return;
        }

        var memberId = httpContext.User.FindFirst(LuciaClaims.MemberId)?.Value;
        // The member's model choice flows with the request (and into a device run); the model
        // client applies it only if their controls allow that provider.
        var reasoning = isMemberApp ? ParseReasoning(request.ReasoningEffort) : null;
        using var modelChoice = isMemberApp && (request.ModelProviderId is { Length: > 0 } || reasoning is not null)
            ? MemberModelSelection.Begin(request.ModelProviderId is { Length: > 0 } chosen ? chosen : null, reasoning)
            : null;
        // Attachments must be the member's own and still kept; a bad id fails the message rather than dropping a file silently.
        if (isMemberApp && memberId is not null && request.Attachments.Count > 0
            && (serviceProvider.GetService<lucia.AgentHost.Attachments.AttachmentStore>() is not { } attachmentStore
                || request.Attachments.Count > attachmentStore.Options.MaxPerMessage
                || request.Attachments.Any(id => attachmentStore.Find(memberId, id) is null)))
        {
            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(new { error = "An attachment is missing, expired, or over the limit per message. Attach it again." }, ct).ConfigureAwait(false);
            return;
        }
        var links = serviceProvider.GetRequiredService<DeviceLinkRegistry>();
        // Another of the member's devices, chosen in the app, lends its tools to this request.
        var target = isMemberApp && memberId is not null && request.Device is { TargetDeviceId: { Length: > 0 } targetId } requester
            && targetId != requester.Id && links.Find(memberId, targetId) is { } linked && links.IsOnline(linked)
            ? linked
            : null;
        if (isMemberApp && memberId is not null && request.Device is { } device && (device.Tools.Count > 0 || target is { Tools.Count: > 0 }))
        {
            if (!DeviceToolRules.AreValid(device.Tools))
            {
                httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                await httpContext.Response.WriteAsJsonAsync(new { error = DeviceToolRules.Problem }, ct).ConfigureAwait(false);
                return;
            }

            var runs = serviceProvider.GetRequiredService<DeviceRunRegistry>();
            var memberRequest = MemberAppRequest.ForMember(request, memberId);
            var remote = target?.Tools ?? [];
            var remoteNames = remote.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
            // The chosen device wins a name both offer; the model sees which device each tool runs on.
            IReadOnlyList<DeviceToolDeclaration> offered =
            [
                .. device.Tools.Where(tool => !remoteNames.Contains(tool.Name)),
                .. remote.Select(tool => tool with { Description = $"Runs on {target!.Name} ({target.Platform}). {tool.Description}" }),
            ];
            // Tools that run code directly on a device are dropped unless an administrator allowed them.
            var member = await serviceProvider.GetRequiredService<lucia.Agents.Abstractions.IFamilyMemberStore>().GetAsync(memberId, ct).ConfigureAwait(false);
            var tools = member is not null && HostCodeExecution.IsAllowed(member)
                ? offered
                : [.. offered.Where(tool => !HostCodeExecution.IsHostCodeTool(tool.Name))];
            var shell = !tools.Any(t => t.Name == "RunShellCommand") ? null : remoteNames.Contains("RunShellCommand") ? target!.Shell : device.Shell;
            var from = device.Name ?? links.Find(memberId, device.Id)?.Name ?? device.Id;
            var recipe = new DeviceRunRecipe
            {
                MemberId = memberId,
                DeviceId = device.Id,
                Request = memberRequest,
                From = from,
                ConversationId = request.Context.ConversationId,
                Tools = tools,
                RemoteTools = remoteNames.ToDictionary(name => name, _ => target!.Id, StringComparer.Ordinal),
                Shell = shell,
                ModelProviderId = request.ModelProviderId is { Length: > 0 } chosenModel ? chosenModel : null,
                Reasoning = request.ReasoningEffort,
            };
            var run = recipe.Create(links, serviceProvider.GetRequiredService<lucia.AgentHost.DeviceTools.ConversationPages>(), runs.HibernateAfter);
            var handle = runs.Start(run, async runCt =>
            {
                var processed = await processor.ProcessAsync(memberRequest, runCt).ConfigureAwait(false);
                if (run.Hibernated is null)
                {
                    ShareSession(links, memberId, processed.ConversationId, device.Id, target?.Id ?? device.Id);
                }
                return processed;
            }, recipe);
            await WriteDeviceStepAsync(httpContext, runs, handle, ct).ConfigureAwait(false);
            return;
        }

        request = isMemberApp && memberId is not null
            ? MemberAppRequest.ForMember(request, memberId)
            : request with
            {
                Context = request.Context with
                {
                    IsDashboardSession = httpContext.User.FindFirst("auth_method")?.Value == "session",
                    MemberId = memberId,
                },
            };
        var result = await processor.ProcessAsync(request, ct).ConfigureAwait(false);
        if (isMemberApp && memberId is not null && request.Device?.Id is { } requesterId)
        {
            ShareSession(links, memberId, result.ConversationId, requesterId, requesterId);
        }

        switch (result.Kind)
        {
            case ProcessingKind.CommandHandled:
            case ProcessingKind.LlmCompleted:
                httpContext.Response.StatusCode = StatusCodes.Status200OK;
                await httpContext.Response.WriteAsJsonAsync(result.Response, ct).ConfigureAwait(false);
                break;

            case ProcessingKind.LlmFallback:
                await StreamLlmResponseAsync(
                    httpContext, result, serviceProvider, ct).ConfigureAwait(false);
                break;
        }
    }

    // The member's other devices refresh the chat, and it remembers where its tools run.
    private static void ShareSession(DeviceLinkRegistry links, string memberId, string? conversationId, string requesterId, string homeId)
    {
        if (conversationId is null)
        {
            return;
        }
        links.SetHome(memberId, conversationId, homeId);
        links.PublishSession(memberId, conversationId, exceptDeviceId: requesterId);
    }

    private static IResult GetCommandPatternsAsync(
        [FromServices] CommandPatternRegistry registry)
    {
        var patterns = registry.GetAllPatterns()
            .Select(p => new
            {
                p.SkillId,
                p.Action,
                PatternId = p.Id,
                Tokens = ExtractTokens(p.Templates),
                ExampleTemplates = p.Templates,
            })
            .ToList();

        return Results.Ok(patterns);
    }

    private static string[] ExtractTokens(IReadOnlyList<string> templates)
    {
        return templates
            .SelectMany(t => Regex.Matches(t, @"\{(\w+)(?::[^}]*)?\}"))
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static async Task StreamLlmResponseAsync(
        HttpContext httpContext,
        ProcessingResult result,
        IServiceProvider serviceProvider,
        CancellationToken ct)
    {
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = "text/event-stream";
        httpContext.Response.Headers.CacheControl = "no-cache";
        httpContext.Response.Headers.Connection = "keep-alive";

        // Send metadata event
        await WriteSseEventAsync(httpContext, "metadata", new
        {
            type = "llm",
            conversationId = result.ConversationId,
        }, ct).ConfigureAwait(false);

        // Execute LLM request
        var engine = serviceProvider.GetService<LuciaEngine>();
        if (engine is null || string.IsNullOrEmpty(result.LlmPrompt))
        {
            await WriteSseEventAsync(httpContext, "error", new
            {
                error = "LLM engine not available",
            }, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            var llmResult = await engine
                .ProcessRequestAsync(
                    result.LlmPrompt,
                    sessionId: result.EngineSessionId ?? result.ConversationId,
                    speakerContext: result.SpeakerContext,
                    originalUserText: result.OriginalUserText,
                    cancellationToken: ct)
                .ConfigureAwait(false);

            // Send the complete response as a done event
            await WriteSseEventAsync(httpContext, "done", new
            {
                text = llmResult.Text,
                conversationId = result.ConversationId,
                needsInput = llmResult.NeedsInput,
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Client disconnected; stop streaming without surfacing an error.
            return;
        }
        catch (Exception ex)
        {
            await WriteSseEventAsync(httpContext, "error", new
            {
                error = ex.Message,
            }, ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteSseEventAsync(
        HttpContext httpContext, string eventType, object data, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(data, SSseJsonOptions);
        var line = $"event: {eventType}\ndata: {json}\n\n";
        await httpContext.Response.WriteAsync(line, ct).ConfigureAwait(false);
        await httpContext.Response.Body.FlushAsync(ct).ConfigureAwait(false);
    }
}


