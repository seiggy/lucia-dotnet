using lucia.AgentHost.Attachments;
using lucia.Agents.Configuration.UserConfiguration;
using lucia.AgentHost.CodeExecution;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using lucia.Agents.Harness;
using lucia.Agents.Integration;
using lucia.Agents.Meetings;
using lucia.Agents.Orchestration;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.FeatureManagement;

namespace lucia.AgentHost.Harness;

/// <summary>
/// Runs the V2 assistant for members who opted in while the <see cref="FeatureName"/> flag is
/// on. Everyone else stays on the V1 orchestrator. A failed V2 run is reported, never replayed
/// through V1, so an action cannot run twice.
/// </summary>
public sealed class AssistantHarnessRunner(
    IFeatureManager features,
    WorkflowFactory workflows,
    IChatClientResolver clients,
    IAgentDefinitionRepository definitions,
    TracingChatClientFactory tracing,
    ILoggerFactory loggerFactory,
    IMeetingStore? meetings = null,
    ServerCodeSandbox? sandbox = null,
    IModelProviderRepository? providers = null,
    AttachmentStore? attachmentStore = null,
    lucia.AgentHost.Automations.AutomationService? automations = null,
    lucia.AgentHost.DeviceTools.DeviceLinkRegistry? links = null)
{
    public const string FeatureName = "AssistantHarness";

    public async Task<bool> IsEnabledForAsync(FamilyMember? member) =>
        member is { UseAssistantHarness: true }
        && await features.IsEnabledAsync(FeatureName).ConfigureAwait(false);

    public Task<AgentResponse> RunAsync(string prompt, CancellationToken cancellationToken) => RunAsync(prompt, [], null, cancellationToken);

    /// <summary>
    /// Runs the assistant on the reconstructed prompt plus the member's attachments: images for a
    /// model that can see them, and file text with ReadAttachment for the rest of a long file.
    /// </summary>
    public async Task<AgentResponse> RunAsync(string prompt, IReadOnlyList<StoredAttachment> attachments, HarnessAgentProfile? agentProfile, CancellationToken cancellationToken)
    {
        var capabilities = await workflows.ResolveAgentsAsync(cancellationToken).ConfigureAwait(false);
        var orchestratorModel = await OrchestratorModelAsync(cancellationToken).ConfigureAwait(false);
        var client = tracing.Wrap(
            await clients.ResolveAsync(orchestratorModel, cancellationToken).ConfigureAwait(false),
            AssistantHarnessFactory.AgentId);
        var model = await AnsweringModelAsync(orchestratorModel, cancellationToken).ConfigureAwait(false);
        var deviceTools = DeviceRunScope.Current?.Tools.Select(tool => (AITool)new DeviceToolFunction(tool)).ToList();
        // Meeting recall is bound to the member this request runs for, never chosen by the model.
        var meetingSearch = meetings is not null && MemberActionScope.Current?.Member is { } member
            ? new MeetingRecall(meetings, member.Id).AsTool()
            : null;
        // The server's sandbox stands in when the device doesn't run code in a sandbox of its own.
        var serverTools = sandbox is { IsAvailable: true } && deviceTools?.Any(t => t.Name == ServerPythonFunction.ToolName) != true
            ? new List<AITool> { new ServerPythonFunction(sandbox) }
            : null;
        if (automations is not null && lucia.AgentHost.Automations.AutomationTools.ForCurrentMember(automations, definitions, links) is { } automationTools)
        {
            (serverTools ??= []).AddRange(automationTools.AsTools());
        }
        IReadOnlyList<AIContent>? attached = null;
        if (attachments.Count > 0 && attachmentStore is not null)
        {
            attached = await AttachmentPrompt.BuildAsync(attachmentStore, attachments, model?.SupportsVision == true, attachmentStore.Options.InlineCharacters, cancellationToken)
                .ConfigureAwait(false);
            if (attachments.Any(a => a.TextLength > 0))
            {
                (serverTools ??= []).Add(new ReadAttachmentFunction(attachmentStore, attachments[0].MemberId));
            }
        }
        var agent = AssistantHarnessFactory.Create(
            client, capabilities, tracing.AIContextProviders, loggerFactory, deviceTools, meetingSearch, DeviceRunScope.Current?.Shell, serverTools,
            model?.ContextWindowTokens, model?.MaxOutputTokens, agentProfile);

        // A rebuilt run waits for the call it hibernated on, then carries on from its saved messages.
        return await HarnessContinuation.RunAsync(agent,
            attached is null ? new ChatMessage(ChatRole.User, prompt) : new ChatMessage(ChatRole.User, [new TextContent(prompt), .. attached]),
            cancellationToken).ConfigureAwait(false);
    }

    // The model that will actually answer: the member's pick or preference when allowed, else the orchestrator's.
    // Its window sizes the run's context budget.
    private async Task<ModelProvider?> AnsweringModelAsync(string? orchestratorModel, CancellationToken cancellationToken)
    {
        if (providers is null)
        {
            return null;
        }
        var id = MemberActionScope.Current is { } scope && orchestratorModel is not null
            ? MemberModelPolicy.SelectProvider(scope.Member.LlmControls, orchestratorModel, MemberModelSelection.Current) ?? orchestratorModel
            : orchestratorModel;
        return id is null ? null : await providers.GetProviderAsync(id, cancellationToken).ConfigureAwait(false);
    }

    // The same model V1 answers with, so switching a member to V2 doesn't change providers.
    private async Task<string?> OrchestratorModelAsync(CancellationToken cancellationToken) =>
        (await definitions.GetAgentDefinitionAsync("orchestrator", cancellationToken).ConfigureAwait(false))?.ModelConnectionName;
}


