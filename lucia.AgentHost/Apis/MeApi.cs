using System.Security.Claims;
using System.Text.Json;
using lucia.AgentHost.Auth;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Family;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Configuration;
using lucia.Agents.Configuration.UserConfiguration;
using lucia.Agents.Family;
using lucia.Agents.Models;
using lucia.Agents.Services;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Endpoints for the signed-in family member's own apps: profile, guardian approvals, the
/// member's own requests, usage, app conversation sessions, and personal memories ("knowledge").
/// Conversation is mapped by <see cref="ConversationApi"/>.
/// </summary>
public static class MeApi
{
    public static WebApplication MapMeApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/me")
            .WithTags("Family Member")
            .RequireAuthorization(LuciaAuthorization.MemberPolicy);

        group.MapGet("/", GetAsync);
        group.MapGet("/approvals", ListApprovalsAsync);
        group.MapPost("/approvals/{actionId}/approve", (string actionId, ClaimsPrincipal user, ActionBroker broker, IFamilyMemberStore members, HttpContext http) =>
            DecideAsync(actionId, approve: true, user, broker, members, http));
        group.MapPost("/approvals/{actionId}/deny", (string actionId, ClaimsPrincipal user, ActionBroker broker, IFamilyMemberStore members, HttpContext http) =>
            DecideAsync(actionId, approve: false, user, broker, members, http));
        group.MapGet("/requests", ListRequestsAsync);
        group.MapGet("/usage", GetUsageAsync);
        group.MapGet("/sessions", ListSessionsAsync);
        group.MapGet("/sessions/{conversationId}", GetSessionAsync);
        group.MapGet("/sessions/{conversationId}/context", GetSessionContextAsync);
        group.MapPost("/sessions/{conversationId}/archive", (string conversationId, ClaimsPrincipal user, ChatHistoryProvider history, HttpContext http) =>
            SetArchivedAsync(conversationId, archived: true, user, history, http));
        group.MapDelete("/sessions/{conversationId}/archive", (string conversationId, ClaimsPrincipal user, ChatHistoryProvider history, HttpContext http) =>
            SetArchivedAsync(conversationId, archived: false, user, history, http));
        group.MapGet("/knowledge", ListKnowledgeAsync);
        group.MapDelete("/knowledge/{profileId}/{key}", ForgetAsync);
        group.MapGet("/models", ListModelsAsync);

        return app;
    }

    /// <summary>
    /// Chat models this member may pick per request. <c>isDefault</c> marks the administrator's
    /// preferred model for them, if any.
    /// </summary>
    private static async Task<IResult> ListModelsAsync(
        ClaimsPrincipal user,
        IFamilyMemberStore members,
        IModelProviderRepository providers,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var member = await members.GetAsync(MemberId(user), ct).ConfigureAwait(false);
        if (member is null)
        {
            return Results.NotFound();
        }

        var controls = member.LlmControls;
        var enabled = await providers.GetEnabledProvidersAsync(ct).ConfigureAwait(false);
        return Results.Ok(enabled
            .Where(p => p.Purpose == ModelPurpose.Chat
                && p.ProviderType != ProviderType.GitHubCopilot
                && MemberModelPolicy.IsAllowed(controls, p.Id))
            .Select(p => new
            {
                id = p.Id,
                name = p.Name,
                model = p.ModelName,
                isDefault = string.Equals(p.Id, controls.PreferredProviderId, StringComparison.Ordinal),
                contextWindowTokens = p.ContextWindowTokens,
                maxOutputTokens = p.MaxOutputTokens,
                supportsReasoning = p.SupportsReasoning,
                supportsVision = p.SupportsVision,
            }));
    }

    private const int MaxHistoryTurns = 200;
    private const int MaxTitleLength = 80;

    private static async Task<IResult> ListSessionsAsync(
        ClaimsPrincipal user,
        bool? archived,
        ChatHistoryProvider history,
        lucia.AgentHost.DeviceTools.DeviceLinkRegistry links,
        lucia.AgentHost.CustomAgents.CustomAgentService agents,
        lucia.AgentHost.Automations.AutomationService automations,
        lucia.AgentHost.DeviceTools.ConversationPages pages,
        HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        var memberId = MemberId(user);
        var userId = MemberAppRequest.HistoryUserId(memberId);
        var turns = await history.GetTurnsAsync(userId, MaxHistoryTurns, httpContext.RequestAborted).ConfigureAwait(false);
        var archivedIds = await history.GetArchivedAsync(userId, httpContext.RequestAborted).ConfigureAwait(false);
        var agentIds = await agents.AgentsByConversationAsync(memberId, httpContext.RequestAborted).ConfigureAwait(false);
        var automationRuns = await automations.RunsByConversationAsync(memberId, httpContext.RequestAborted).ConfigureAwait(false);
        var pageUrls = await pages.ByConversationAsync(memberId, httpContext.RequestAborted).ConfigureAwait(false);
        var wantArchived = archived == true;
        var sessions = turns
            .Where(turn => turn.ConversationId is not null && archivedIds.Contains(turn.ConversationId) == wantArchived)
            .GroupBy(turn => turn.ConversationId!)
            .Select(group => new
            {
                conversationId = group.Key,
                title = Truncate(group.First().UserMessage, MaxTitleLength),
                startedAt = group.First().CreatedAt,
                lastActiveAt = group.Last().CreatedAt,
                turnCount = group.Count(),
                // The device this chat's tools run on, while the server remembers it.
                deviceId = links.HomeOf(memberId, group.Key),
                agentId = agentIds.GetValueOrDefault(group.Key),
                // The page the chat last opened in the app's browser, so any device can reopen it.
                pageUrl = pageUrls.GetValueOrDefault(group.Key),
                automationId = automationRuns.TryGetValue(group.Key, out var run) ? run.AutomationId : null,
                unread = automationRuns.TryGetValue(group.Key, out var unreadRun) && unreadRun.Unread,
            })
            .OrderByDescending(session => session.lastActiveAt);
        return Results.Ok(sessions);
    }

    private static async Task<IResult> GetSessionAsync(
        string conversationId,
        ClaimsPrincipal user,
        ChatHistoryProvider history,
        HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        var turns = await history
            .GetTurnsAsync(MemberAppRequest.HistoryUserId(MemberId(user)), MaxHistoryTurns, httpContext.RequestAborted)
            .ConfigureAwait(false);
        var session = turns
            .Where(turn => turn.ConversationId == conversationId)
            .Select(turn => new { turn.UserMessage, turn.AssistantResponse, turn.CreatedAt })
            .ToList();
        return session.Count == 0 ? Results.NotFound() : Results.Ok(session);
    }

    private static async Task<IResult> SetArchivedAsync(
        string conversationId,
        bool archived,
        ClaimsPrincipal user,
        ChatHistoryProvider history,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var userId = MemberAppRequest.HistoryUserId(MemberId(user));
        var turns = await history.GetTurnsAsync(userId, MaxHistoryTurns, ct).ConfigureAwait(false);
        if (!turns.Any(turn => turn.ConversationId == conversationId))
        {
            return Results.NotFound();
        }

        await (archived
            ? history.ArchiveAsync(userId, conversationId, ct)
            : history.UnarchiveAsync(userId, conversationId, ct)).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListKnowledgeAsync(
        ClaimsPrincipal user,
        string? query,
        IFamilyMemberStore members,
        IMemoryStore memory,
        HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        if (query?.Length > 200)
        {
            return Results.BadRequest(new { error = "Search must be at most 200 characters." });
        }

        var ct = httpContext.RequestAborted;
        var entries = new List<object>();
        foreach (var profileId in await SpeakerProfilesAsync(MemberId(user), members, ct).ConfigureAwait(false))
        {
            var memories = await memory.SearchPersonalAsync(profileId, query, MaxHistoryTurns, ct).ConfigureAwait(false);
            entries.AddRange(memories.Select(entry => new { profileId, entry.Key, entry.Value, entry.CreatedAt, entry.ExpiresAt }));
        }
        return Results.Ok(entries);
    }

    private static async Task<IResult> ForgetAsync(
        string profileId,
        string key,
        ClaimsPrincipal user,
        IFamilyMemberStore members,
        IMemoryStore memory,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var profiles = await SpeakerProfilesAsync(MemberId(user), members, ct).ConfigureAwait(false);
        if (!profiles.Contains(profileId, StringComparer.Ordinal)
            || MemoryKeys.IsChatHistory(key)
            || await memory.RetrieveAsync(profileId, key, ct).ConfigureAwait(false) is null)
        {
            return Results.NotFound();
        }

        await memory.DeleteAsync(profileId, key, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IReadOnlyList<string>> SpeakerProfilesAsync(string memberId, IFamilyMemberStore members, CancellationToken ct)
    {
        var identities = await members.ListIdentitiesAsync(memberId, ct).ConfigureAwait(false);
        return identities
            .Where(link => link.Kind == MemberIdentityKind.SpeakerProfile)
            .Select(link => link.Subject)
            // App chats without a linked voice keep their own memories; see MemberMemory.
            .Append(MemberAppRequest.HistoryUserId(memberId))
            .ToList();
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength - 1), "…");

    private static string MemberId(ClaimsPrincipal user) => user.FindFirstValue(LuciaClaims.MemberId)!;

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal user,
        IFamilyMemberStore members,
        HttpContext httpContext)
    {
        var member = await members.GetAsync(MemberId(user), httpContext.RequestAborted).ConfigureAwait(false);
        if (member is null)
        {
            return Results.NotFound();
        }

        return Results.Ok(new
        {
            id = member.Id,
            displayName = member.DisplayName,
            role = member.Role,
            guardianIds = member.GuardianIds,
            codeExecution = new
            {
                hostAllowed = HostCodeExecution.IsAllowed(member),
                sandboxAllowedDomains = member.SandboxAllowedDomains,
                serverSandbox = httpContext.RequestServices.GetService<lucia.AgentHost.CodeExecution.ServerCodeSandbox>()?.IsAvailable ?? false,
            },
        });
    }

    private static async Task<IResult> ListApprovalsAsync(
        ClaimsPrincipal user,
        IActionRecordStore actions,
        IFamilyMemberStore members,
        TimeProvider timeProvider,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var pending = await actions.ListAwaitingDecisionAsync(MemberId(user), ct).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var views = new List<object>(pending.Count);
        foreach (var record in pending.Where(record => record.ExpiresAt > now))
        {
            views.Add(await ToViewAsync(record, members, ct).ConfigureAwait(false));
        }
        return Results.Ok(views);
    }

    private static async Task<IResult> DecideAsync(
        string actionId,
        bool approve,
        ClaimsPrincipal user,
        ActionBroker broker,
        IFamilyMemberStore members,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var result = await broker.DecideAsync(actionId, MemberId(user), approve, ct).ConfigureAwait(false);
        return result.Status switch
        {
            ApprovalDecisionStatus.Decided => Results.Ok(await ToViewAsync(result.Record!, members, ct).ConfigureAwait(false)),
            ApprovalDecisionStatus.Expired => Results.Conflict(new { error = "This request has expired." }),
            ApprovalDecisionStatus.AlreadyDecided => Results.Conflict(new { error = "This request has already been decided." }),
            _ => Results.NotFound(),
        };
    }

    private static async Task<IResult> ListRequestsAsync(
        ClaimsPrincipal user,
        int? limit,
        IActionRecordStore actions,
        IFamilyMemberStore members,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var records = await actions
            .ListForRequesterAsync(MemberId(user), Math.Clamp(limit ?? 25, 1, 100), ct)
            .ConfigureAwait(false);
        var views = new List<object>(records.Count);
        foreach (var record in records)
        {
            views.Add(await ToViewAsync(record, members, ct).ConfigureAwait(false));
        }
        return Results.Ok(views);
    }

    private static async Task<IResult> GetUsageAsync(
        ClaimsPrincipal user,
        int? limit,
        FamilyMemberService family,
        IFamilyMemberStore members,
        ILlmUsageStore usageStore,
        ChatHistoryProvider history,
        IModelProviderRepository providers,
        TimeProvider timeProvider,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var memberId = MemberId(user);
        var member = await members.GetAsync(memberId, ct).ConfigureAwait(false);
        var usage = await family.GetUsageAsync(memberId, limit ?? 25, ct).ConfigureAwait(false);
        if (member is null || usage.Value is null)
        {
            return Results.NotFound();
        }

        return Results.Ok(new
        {
            today = usage.Value.Today,
            month = usage.Value.Month,
            dailyBudgetUsd = member.LlmControls.DailyBudgetUsd,
            monthlyBudgetUsd = member.LlmControls.MonthlyBudgetUsd,
            recent = usage.Value.Recent,
            breakdown = MemberUsageBreakdown.Build(
                await usageStore.ListSinceAsync(memberId, UsagePeriods.StartOfMonthUtc(timeProvider), cancellationToken: ct).ConfigureAwait(false),
                await ChatTitlesAsync(history, memberId, ct).ConfigureAwait(false),
                (await providers.GetEnabledProvidersAsync(ct).ConfigureAwait(false)).ToDictionary(p => p.Id, p => p.Name)),
        });
    }

    private static async Task<Dictionary<string, string>> ChatTitlesAsync(ChatHistoryProvider history, string memberId, CancellationToken ct) =>
        (await history.GetTurnsAsync(MemberAppRequest.HistoryUserId(memberId), MaxHistoryTurns, ct).ConfigureAwait(false))
            .Where(turn => turn.ConversationId is not null)
            .GroupBy(turn => turn.ConversationId!)
            .ToDictionary(group => group.Key, group => Truncate(group.First().UserMessage, MaxTitleLength));

    /// <summary>How full a chat's context is: the latest model call's tokens against that model's window.</summary>
    private static async Task<IResult> GetSessionContextAsync(
        string conversationId,
        ClaimsPrincipal user,
        ILlmUsageStore usageStore,
        IModelProviderRepository providers,
        HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        httpContext.Response.Headers.CacheControl = "no-store";
        var latest = (await usageStore.ListRecentAsync(MemberId(user), 500, ct).ConfigureAwait(false))
            .FirstOrDefault(record => record.ConversationId == conversationId);
        if (latest is null)
        {
            return Results.Ok(new { usedTokens = 0L, windowTokens = (int?)null, model = (string?)null });
        }
        var provider = (await providers.GetEnabledProvidersAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == latest.ProviderId);
        return Results.Ok(new
        {
            usedTokens = latest.InputTokens + latest.OutputTokens,
            windowTokens = provider?.ContextWindowTokens,
            model = provider?.Name ?? latest.Model,
        });
    }

    private static async Task<object> ToViewAsync(ActionRecord record, IFamilyMemberStore members, CancellationToken ct)
    {
        var requester = await members.GetAsync(record.RequesterId, ct).ConfigureAwait(false);
        using var arguments = JsonDocument.Parse(record.ArgumentsJson);
        return new
        {
            id = record.Id,
            requester = new { id = record.RequesterId, displayName = requester?.DisplayName },
            capabilityId = record.CapabilityId,
            agentId = record.AgentId,
            arguments = arguments.RootElement.Clone(),
            summary = record.Summary,
            status = record.Status,
            createdAt = record.CreatedAt,
            expiresAt = record.ExpiresAt,
            decidedBy = record.DecidedBy,
            decidedAt = record.DecidedAt,
        };
    }
}
