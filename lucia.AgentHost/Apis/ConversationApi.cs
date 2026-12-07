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
        endpoints.MapDelete("/api/me/conversation/runs/{runId}", (string runId, HttpContext httpContext, [FromServices] DeviceRunRegistry runs) =>
            {
                if (runs.Get(runId, MemberIdOf(httpContext)) is not { } handle)
                {
                    return Results.NotFound();
                }
                runs.Stop(handle);
                return Results.NoContent();
            })
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");

        return endpoints;
    }

    private const int MaxDeviceTools = 32;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex DeviceToolName();

    private static string MemberIdOf(HttpContext httpContext) => httpContext.User.FindFirst(LuciaClaims.MemberId)!.Value;

    private static async Task PostDeviceResultAsync(
        string runId,
        [FromBody] DeviceToolResultRequest result,
        HttpContext httpContext,
        [FromServices] DeviceRunRegistry runs,
        CancellationToken ct)
    {
        if (runs.Get(runId, MemberIdOf(httpContext)) is not { } handle)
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

    private static async Task WriteDeviceStepAsync(HttpContext httpContext, DeviceRunRegistry runs, DeviceRunHandle handle, CancellationToken ct)
    {
        var step = await runs.NextStepAsync(handle, ct).ConfigureAwait(false);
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
        using var modelChoice = isMemberApp && request.ModelProviderId is { Length: > 0 } chosen
            ? MemberModelSelection.Begin(chosen)
            : null;
        if (isMemberApp && memberId is not null && request.Device is { Tools.Count: > 0 } device)
        {
            if (device.Tools.Count > MaxDeviceTools || device.Tools.Any(tool => !DeviceToolName().IsMatch(tool.Name)))
            {
                httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                await httpContext.Response.WriteAsJsonAsync(
                    new { error = $"Send at most {MaxDeviceTools} device tools, named with letters, digits, and underscores." }, ct).ConfigureAwait(false);
                return;
            }

            var runs = serviceProvider.GetRequiredService<DeviceRunRegistry>();
            var memberRequest = MemberAppRequest.ForMember(request, memberId);
            var handle = runs.Start(
                new DeviceRun(memberId, device.Id, device.Tools),
                runCt => processor.ProcessAsync(memberRequest, runCt));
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


