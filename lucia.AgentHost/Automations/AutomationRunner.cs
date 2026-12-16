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
    /// <summary>How long a run on a device may take, waiting on the device included.</summary>
    public static readonly TimeSpan DeviceRunLimit = TimeSpan.FromMinutes(30);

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

        // The device tools it chose are pre-approved; it can't open sites it didn't list.
        using var policy = AutomationPolicyScope.Begin(automation.Name, [.. automation.Allowed, .. automation.DeviceTools], automation.Blocked,
            device is null ? null : automation.Sites);
        var reasoning = ConversationApi.ParseReasoning(automation.Reasoning);
        using var model = automation.ModelProviderId is not null || reasoning is not null
            ? MemberModelSelection.Begin(automation.ModelProviderId, reasoning)
            : null;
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
            var result = device is null
                ? await process(request, ct).ConfigureAwait(false)
                : await RunOnDeviceAsync(automation, device, request, conversationId, ct).ConfigureAwait(false);
            text = result.Response?.Text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AutomationRun(now, "failed", $"It took longer than {DeviceRunLimit.TotalMinutes:0} minutes, so Lucia stopped it.", conversationId, policy.Refused, true);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFailed(logger, automation.Id, ex);
            return new AutomationRun(now, "failed", "The run failed. Check Lucia's logs for details.", conversationId, policy.Refused, true);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return new AutomationRun(now, "failed", "Lucia's assistant wasn't available.", conversationId, policy.Refused, true);
        }
        if (policy.Refused.Count == 0 && text.Trim().Trim('.', '*', '`', '"').Equals(NothingToReport, StringComparison.OrdinalIgnoreCase))
        {
            await history.ArchiveAsync(MemberAppRequest.HistoryUserId(automation.OwnerId), conversationId, CancellationToken.None).ConfigureAwait(false);
            return new AutomationRun(now, "quiet", "Nothing to report.", conversationId, [], false);
        }
        return new AutomationRun(now, "reported", text.Length > 280 ? text[..280] + "…" : text, conversationId, policy.Refused, true);
    }

    // Every call goes to the device as if from another device; consent is answered by the automation's permissions.
    private async Task<ProcessingResult> RunOnDeviceAsync(Automation automation, LinkedDevice device, ConversationRequest request, string conversationId, CancellationToken ct)
    {
        var chosen = automation.DeviceTools.ToHashSet(StringComparer.Ordinal);
        var tools = device.Tools.Where(t => chosen.Contains(t.Name)).ToList();
        var from = $"automation \"{automation.Name}\"";
        DeviceRun? run = null;
        run = new DeviceRun(automation.OwnerId, $"automation:{automation.Id}", tools)
        {
            Shell = tools.Any(t => t.Name == "RunShellCommand") ? device.Shell : null,
            RemoteTools = tools.ToDictionary(t => t.Name, _ => device.Id, StringComparer.Ordinal),
            Dispatch = (deviceId, call) => links!.Publish(automation.OwnerId, deviceId,
                DeviceLinkEvent.ForCall(run!.Id, call, from, conversationId) with { AllowedSites = automation.Sites }),
            ApprovesConsent = true,
        };
        var handle = runs!.Start(run, runCt => process(request, runCt));
        run.StopAfter(DeviceRunLimit);
        using var stop = ct.Register(run.Stop);
        return await handle.Processing.ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Automation {AutomationId} ran: {Status}")]
    private static partial void LogRun(ILogger logger, string automationId, string status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Automation {AutomationId} failed")]
    private static partial void LogFailed(ILogger logger, string automationId, Exception exception);
}
