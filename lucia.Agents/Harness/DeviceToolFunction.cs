using System.Text.Json;
using lucia.Agents.Family;
using Microsoft.Extensions.AI;

namespace lucia.Agents.Harness;

/// <summary>
/// A tool that runs on the member's device. The broker decides under agent ID
/// <see cref="RolePresets.DeviceAgentId"/> before anything is sent, state-changing calls are
/// recorded, and the call then waits for the device's result.
/// </summary>
public sealed class DeviceToolFunction(DeviceToolDeclaration declaration) : AIFunction
{
    private readonly IReadOnlyDictionary<string, object?> _properties = new Dictionary<string, object?>
    {
        // The coordinator's broker middleware skips this; the function authorizes itself as the device agent.
        [ActionBrokerAgentBuilderExtensions.DelegatedAgentProperty] = RolePresets.DeviceAgentId,
    };

    /// <summary>The member app's browser tool; the pages it opens are remembered per chat.</summary>
    public const string OpenWebPageTool = "OpenWebPage";

    public override string Name => declaration.Name;

    public override string Description => declaration.Description;

    public override JsonElement JsonSchema => declaration.InputSchema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => _properties;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        if (DeviceRunScope.Current is not { } run || MemberActionScope.Current is not { } scope)
        {
            return "That device isn't connected right now.";
        }

        if (HostCodeExecution.IsHostCodeTool(Name) && !HostCodeExecution.IsAllowed(scope.Member))
        {
            return HostCodeExecution.RefusalMessage;
        }

        if (AutomationPolicyScope.Current is { } automation && arguments.TryGetValue("url", out var url) && url?.ToString() is { } address
            && automation.SiteRefusal(address) is { } siteRefusal)
        {
            return siteRefusal;
        }

        var outcome = await scope.Broker
            .AuthorizeToolAsync(scope.Member, RolePresets.DeviceAgentId, Name, arguments, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Kind != BrokerOutcomeKind.Proceed)
        {
            return outcome.Message;
        }

        var record = outcome.Record ?? (RolePresets.IsReadOnly(Name)
            ? null
            : await scope.Broker.BeginAuditedActionAsync(scope.Member, RolePresets.DeviceAgentId, Name, arguments, cancellationToken).ConfigureAwait(false));

        var result = await run
            .RequestAsync(Name, JsonSerializer.SerializeToElement(new Dictionary<string, object?>(arguments), AIJsonUtilities.DefaultOptions), cancellationToken)
            .ConfigureAwait(false);

        if (result.Status == DeviceToolResult.HibernatedStatus && run.Hibernated is { } parked)
        {
            // Stop the agent here; the host saves the run and finishes this call when it resumes.
            parked.RecordId = record?.Id;
            if (FunctionInvokingChatClient.CurrentContext is { } context)
            {
                parked.ModelCallId = context.CallContent.CallId;
                context.Terminate = true;
            }
            return result.Output;
        }

        return await FinishAsync(run, scope, Name, record, arguments.TryGetValue("url", out var opened) ? opened?.ToString() : null, result).ConfigureAwait(false);
    }

    /// <summary>
    /// Records the call's result on its audit record, remembers a page it opened, and says what
    /// happened in words for the model. Used when the call returns and when a hibernated run resumes.
    /// </summary>
    public static async Task<string> FinishAsync(DeviceRun run, MemberActionScope scope, string name, ActionRecord? record, string? url, DeviceToolResult result)
    {
        if (record is not null)
        {
            await scope.Broker.CompleteAsync(record, result.Succeeded, $"{result.Status}: {result.Output}", CancellationToken.None).ConfigureAwait(false);
        }

        if (result.Status == DeviceToolResult.OkStatus && name == OpenWebPageTool && scope.ConversationId is { } conversationId && url is { Length: > 0 } page)
        {
            run.PageOpened?.Invoke(conversationId, page);
        }

        return result.Status switch
        {
            DeviceToolResult.OkStatus => result.Output,
            DeviceToolResult.DeclinedStatus => $"{scope.Member.DisplayName} declined this on their device. Don't try another way to do it.",
            _ => $"The device couldn't do it: {result.Output}",
        };
    }
}