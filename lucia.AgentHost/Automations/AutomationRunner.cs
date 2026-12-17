using System.Collections.Concurrent;
using lucia.AgentHost.Apis;
using lucia.AgentHost.Conversation;
using lucia.AgentHost.Conversation.Models;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Harness;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using lucia.Agents.Services;

namespace lucia.AgentHost.Automations;

/// <summary>
/// Runs an automation as its owner through the normal conversation pipeline, so the member's family
/// rules, custom agent, memory and chat history all apply, under the automation's own permissions.
/// A run with nothing to report is archived; one that reports or was refused something stays unread.
/// A run on a device gets only the tools the automation chose there, and its browser only the chosen sites.
/// </summary>
public sealed partial class AutomationRunner(
    Func<ConversationRequest, CancellationToken, Task<ProcessingResult>> process,
    AutomationService automations,
    IFamilyMemberStore members,
    ChatHistoryProvider history,
    TimeProvider time,
    ILogger<AutomationRunner> logger,
    DeviceRunRegistry? runs = null,
    DeviceLinkRegistry? links = null)
{
    public const string NothingToReport = "NOTHING_TO_REPORT";
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.Ordinal);

    /// <summary>Runs the automation now. Null when it's already running.</summary>
    public async Task<AutomationRun?> RunAsync(Automation automation, CancellationToken ct = default)
    {
        if (!_running.TryAdd(automation.Id, 0))
        {
            return null;
        }
        try
        {
            var run = await ExecuteAsync(automation, ct).ConfigureAwait(false);
            await automations.RecordRunAsync(automation, run, CancellationToken.None).ConfigureAwait(false);
            LogRun(logger, automation.Id, run.Status);
            return run;
        }
        finally
        {
            _running.TryRemove(automation.Id, out _);
        }
    }

    private async Task<AutomationRun> ExecuteAsync(Automation automation, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var member = await members.GetAsync(automation.OwnerId, ct).ConfigureAwait(false);
        if (member is null || !member.IsActive || member.AccessExpiresAt <= now.UtcDateTime)
        {
            return new AutomationRun(now, "failed", "Its owner can't use Lucia right now.", null, [], true);
        }

        var conversationId = Guid.NewGuid().ToString("N");
        LinkedDevice? device = null;
        if (automation.DeviceId is { } deviceId)
        {
            device = links?.Find(automation.OwnerId, deviceId);
            if (device is null || runs is null || !links!.IsOnline(device))
            {
                return new AutomationRun(now, "failed", $"{device?.Name ?? "Its device"} isn't online. Open Lucia on it, then run it again.", null, [], true);
            }
        }

        using var policy = Policy(automation, device is not null);
        using var model = Model(automation);
        // Its own time limit, when it has one; a run on a device stops with it.
        using var limit = automation.TimeoutMinutes is { } minutes ? new CancellationTokenSource(TimeSpan.FromMinutes(minutes), time) : new CancellationTokenSource();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        string? text;
        try
        {
            var request = MemberAppRequest.ForMember(new ConversationRequest
            {
                Text = $"This is a scheduled run of my automation \"{automation.Name}\". I'm not watching, so don't ask me anything; do what you can.\n\n"
                    + $"{automation.Prompt}\n\nIf nothing needs my attention, reply with exactly {NothingToReport} and nothing else.",
                Context = new ConversationContext { ConversationId = conversationId },
                AgentId = automation.AgentId,
            }, automation.OwnerId);
            if (device is null)
            {
                text = (await process(request, stopping.Token).ConfigureAwait(false)).Response?.Text;
            }
            else
            {
                var (result, run) = await RunOnDeviceAsync(automation, device, request, conversationId, stopping.Token).ConfigureAwait(false);
                if (run.Hibernated is not null)
                {
                    return new AutomationRun(now, "waiting", $"Waiting for {device.Name} to come back online. It carries on from there.",
                        conversationId, policy.Refused, false);
                }
                text = result.Response?.Text;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AutomationRun(now, "failed", $"It took longer than {automation.TimeoutMinutes} minutes, so Lucia stopped it.", conversationId, policy.Refused, true);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFailed(logger, automation.Id, ex);
            return new AutomationRun(now, "failed", "The run failed. Check Lucia's logs for details.", conversationId, policy.Refused, true);
        }

        return await ConcludeAsync(automation, now, conversationId, text, policy.Refused).ConfigureAwait(false);
    }

    /// <summary>
    /// Carries on a hibernated run of the automation, under its permissions and whatever is left of its
    /// time limit, and records how it ended. A run that hibernates again stays recorded as waiting.
    /// </summary>
    public async Task<ProcessingResult> ResumeAsync(string automationId, DeviceRunRecipe recipe, DeviceRun run,
        Func<CancellationToken, Task<ProcessingResult>> resume, CancellationToken ct)
    {
        var automation = await automations.GetAsync(recipe.MemberId, automationId, ct).ConfigureAwait(false);
        var conversationId = recipe.ConversationId;
        if (automation is null)
        {
            return ProcessingResult.LlmCompleted(ConversationResponse.FromLlm("This automation was deleted.", conversationId));
        }
        var now = time.GetUtcNow();
        using var policy = Policy(automation, device: true);
        using var model = Model(automation);
        var left = automation.TimeoutMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) - recipe.Active : Timeout.InfiniteTimeSpan;
        using var limit = new CancellationTokenSource(left > TimeSpan.Zero || left == Timeout.InfiniteTimeSpan ? left : TimeSpan.Zero, time);
        using var stop = limit.Token.Register(run.Stop);
        ProcessingResult? result = null;
        AutomationRun? ended = null;
        try
        {
            result = await resume(ct).ConfigureAwait(false);
            if (run.Hibernated is not null)
            {
                return result;
            }
            ended = await ConcludeAsync(automation, now, conversationId, result.Response?.Text, policy.Refused).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            ended = new AutomationRun(now, "failed", $"It took longer than {automation.TimeoutMinutes} minutes, so Lucia stopped it.", conversationId, policy.Refused, true);
            return ProcessingResult.LlmCompleted(ConversationResponse.FromLlm(ended.Summary, conversationId));
        }
        catch (OperationCanceledException)
        {
            ended = new AutomationRun(now, "failed", "It was stopped before it finished.", conversationId, policy.Refused, true);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(logger, automation.Id, ex);
            ended = new AutomationRun(now, "failed", "The run failed. Check Lucia's logs for details.", conversationId, policy.Refused, true);
            return ProcessingResult.LlmCompleted(ConversationResponse.FromLlm(ended.Summary, conversationId));
        }
        finally
        {
            if (ended is not null)
            {
                await automations.RecordRunAsync(automation, ended, CancellationToken.None).ConfigureAwait(false);
                LogRun(logger, automation.Id, ended.Status);
            }
        }
    }

    // The device tools it chose are pre-approved; it can't open sites it didn't list.
    private static AutomationPolicyScope Policy(Automation automation, bool device) =>
        AutomationPolicyScope.Begin(automation.Name, [.. automation.Allowed, .. automation.DeviceTools], automation.Blocked, device ? automation.Sites : null);

    private static MemberModelSelection? Model(Automation automation)
    {
        var reasoning = ConversationApi.ParseReasoning(automation.Reasoning);
        return automation.ModelProviderId is not null || reasoning is not null ? MemberModelSelection.Begin(automation.ModelProviderId, reasoning) : null;
    }

    private async Task<AutomationRun> ConcludeAsync(Automation automation, DateTimeOffset now, string? conversationId, string? text, IReadOnlyList<string> refused)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new AutomationRun(now, "failed", "Lucia's assistant wasn't available.", conversationId, refused, true);
        }
        if (refused.Count == 0 && text.Trim().Trim('.', '*', '`', '"').Equals(NothingToReport, StringComparison.OrdinalIgnoreCase))
        {
            if (conversationId is not null)
            {
                await history.ArchiveAsync(MemberAppRequest.HistoryUserId(automation.OwnerId), conversationId, CancellationToken.None).ConfigureAwait(false);
            }
            return new AutomationRun(now, "quiet", "Nothing to report.", conversationId, [], false);
        }
        return new AutomationRun(now, "reported", text.Length > 280 ? text[..280] + "…" : text, conversationId, refused, true);
    }

    // Every call goes to the device as if from another device; consent is answered by the automation's permissions.
    private async Task<(ProcessingResult Result, DeviceRun Run)> RunOnDeviceAsync(Automation automation, LinkedDevice device, ConversationRequest request, string conversationId, CancellationToken ct)
    {
        var chosen = automation.DeviceTools.ToHashSet(StringComparer.Ordinal);
        var tools = device.Tools.Where(t => chosen.Contains(t.Name)).ToList();
        var recipe = new DeviceRunRecipe
        {
            MemberId = automation.OwnerId,
            DeviceId = $"automation:{automation.Id}",
            Request = request,
            From = $"automation \"{automation.Name}\"",
            ConversationId = conversationId,
            Tools = tools,
            RemoteTools = tools.ToDictionary(t => t.Name, _ => device.Id, StringComparer.Ordinal),
            Shell = tools.Any(t => t.Name == "RunShellCommand") ? device.Shell : null,
            ApprovesConsent = true,
            AllowedSites = automation.Sites,
            ModelProviderId = automation.ModelProviderId,
            Reasoning = automation.Reasoning,
            AutomationId = automation.Id,
        };
        var run = recipe.Create(links!, pages: null, runs!.HibernateAfter);
        var handle = runs!.Start(run, runCt => process(request, runCt), recipe);
        using var stop = ct.Register(run.Stop);
        return (await handle.Processing.ConfigureAwait(false), run);
    }
    [LoggerMessage(Level = LogLevel.Information, Message = "Automation {AutomationId} ran: {Status}")]
    private static partial void LogRun(ILogger logger, string automationId, string status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Automation {AutomationId} failed")]
    private static partial void LogFailed(ILogger logger, string automationId, Exception exception);
}
