using System.Text.Json;
using lucia.AgentHost.Apis;
using lucia.AgentHost.Automations;
using lucia.AgentHost.Conversation;
using lucia.Agents.Family;
using Microsoft.Extensions.AI;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// Rebuilds hibernated runs for <see cref="DeviceRunRegistry"/> and tells a device when a run it
/// started needs it again. A chat run goes back through the conversation pipeline with the member's
/// model choice; an automation's run resumes under the automation's permissions and time limit.
/// </summary>
public sealed class DeviceRunWaker
{
    private readonly IServiceProvider _services;
    private readonly DeviceRunRegistry _runs;
    private readonly DeviceLinkRegistry _links;
    private readonly ConversationPages _pages;

    public DeviceRunWaker(IServiceProvider services, DeviceRunRegistry runs, DeviceLinkRegistry links, ConversationPages pages)
    {
        _services = services;
        _runs = runs;
        _links = links;
        _pages = pages;
        runs.Waker = Wake;
        runs.Notify = (memberId, deviceId, runId, conversationId) => links.Publish(memberId, deviceId, DeviceLinkEvent.ForRun(runId, conversationId));
    }

    public DeviceRunHandle Wake(HibernatedRun saved)
    {
        var recipe = saved.Recipe;
        var messages = saved.Messages.Deserialize<List<ChatMessage>>(AIJsonUtilities.DefaultOptions) ?? [];
        var run = recipe.Create(_links, recipe.AutomationId is null ? _pages : null, _runs.HibernateAfter, saved.RunId, saved.Call.ToCall(), messages);
        var request = MemberAppRequest.ForMember(recipe.Request, recipe.MemberId);
        var processor = _services.GetRequiredService<ConversationCommandProcessor>();

        if (recipe.AutomationId is { } automationId)
        {
            var automations = _services.GetRequiredService<AutomationRunner>();
            return _runs.Start(run, ct => automations.ResumeAsync(automationId, recipe, run, resumeCt => processor.ProcessAsync(request, resumeCt), ct), recipe);
        }

        return _runs.Start(run, async ct =>
        {
            using var model = recipe.ModelProviderId is not null || recipe.Reasoning is not null
                ? MemberModelSelection.Begin(recipe.ModelProviderId, ConversationApi.ParseReasoning(recipe.Reasoning))
                : null;
            var processed = await processor.ProcessAsync(request, ct).ConfigureAwait(false);
            if (run.Hibernated is null && processed.ConversationId is { } conversationId)
            {
                // Nobody may be waiting on this reply, so every device, the one that asked included, refreshes the chat.
                _links.SetHome(recipe.MemberId, conversationId, recipe.RemoteTools.Values.FirstOrDefault() ?? recipe.DeviceId);
                _links.PublishSession(recipe.MemberId, conversationId, exceptDeviceId: null);
            }
            return processed;
        }, recipe);
    }
}
