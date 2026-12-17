using lucia.AgentHost.Conversation.Models;
using lucia.Agents.Harness;
using Microsoft.Extensions.AI;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// Everything needed to build a device run again: the request, the device and tools it uses, and
/// the member's model choice. Saved with a hibernated run, so the run can be rebuilt later exactly
/// as it started. <see cref="AutomationId"/> marks an automation's run.
/// </summary>
public sealed record DeviceRunRecipe
{
    public required string MemberId { get; init; }

    /// <summary>The device the member asked from, or <c>automation:{id}</c> for an automation.</summary>
    public required string DeviceId { get; init; }

    /// <summary>The request as the member sent it; it runs again as that member.</summary>
    public required ConversationRequest Request { get; init; }

    /// <summary>How other devices name where a call came from.</summary>
    public required string From { get; init; }

    public string? ConversationId { get; init; }

    public IReadOnlyList<DeviceToolDeclaration> Tools { get; init; } = [];

    public IReadOnlyDictionary<string, string> RemoteTools { get; init; } = new Dictionary<string, string>();

    public string? Shell { get; init; }

    public bool ApprovesConsent { get; init; }

    /// <summary>For an automation's calls: the only sites the device's browser may be on.</summary>
    public IReadOnlyList<string>? AllowedSites { get; init; }

    public string? ModelProviderId { get; init; }

    public string? Reasoning { get; init; }

    public string? AutomationId { get; init; }

    /// <summary>Time the run has spent working so far, not counting time hibernated.</summary>
    public TimeSpan Active { get; init; }

    /// <summary>Builds the run: a new one, or the hibernated one with its id, parked call and messages.</summary>
    public DeviceRun Create(DeviceLinkRegistry links, ConversationPages? pages, TimeSpan hibernateAfter, string? runId = null, DeviceToolCall? resuming = null, IReadOnlyList<ChatMessage>? saved = null)
    {
        DeviceRun? run = null;
        run = new DeviceRun(MemberId, DeviceId, Tools)
        {
            Id = runId ?? Guid.NewGuid().ToString("N"),
            Shell = Shell,
            RemoteTools = RemoteTools,
            ApprovesConsent = ApprovesConsent,
            HibernateAfter = hibernateAfter,
            IsDeviceOnline = id => links.Find(MemberId, id) is { } device && links.IsOnline(device),
            Dispatch = (deviceId, call) => links.Publish(MemberId, deviceId,
                DeviceLinkEvent.ForCall(run!.Id, call, From, ConversationId) with { AllowedSites = AllowedSites }),
            PageOpened = pages is null ? null : (chat, url) => pages.Remember(MemberId, chat, url),
            Resuming = resuming,
            SavedMessages = saved,
        };
        if (resuming is not null)
        {
            run.Restore(resuming);
        }
        return run;
    }
}
