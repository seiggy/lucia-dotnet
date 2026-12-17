using System.ComponentModel;
using System.Globalization;
using System.Text;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using Microsoft.Extensions.AI;

namespace lucia.AgentHost.Automations;

/// <summary>
/// Lets the assistant set up, list and remove the member's automations when they ask. The member
/// is fixed when the tools are built, never chosen by the model, and an automation's own run never
/// gets these tools, so an automation can't create more of itself.
/// </summary>
public sealed class AutomationTools
{
    private readonly AutomationService _automations;
    private readonly IAgentDefinitionRepository? _definitions;
    private readonly DeviceLinkRegistry? _links;
    private readonly string _memberId;
    private readonly string _timeZone;

    private AutomationTools(AutomationService automations, IAgentDefinitionRepository? definitions, DeviceLinkRegistry? links, string memberId, string timeZone)
    {
        _automations = automations;
        _definitions = definitions;
        _links = links;
        _memberId = memberId;
        _timeZone = timeZone;
    }

    /// <summary>The tools for the member this request runs for; null outside a member's request or inside an automation run.</summary>
    public static AutomationTools? ForCurrentMember(AutomationService automations, IAgentDefinitionRepository? definitions, DeviceLinkRegistry? links) =>
        MemberActionScope.Current is { } scope && AutomationPolicyScope.Current is null
            ? new AutomationTools(automations, definitions, links, scope.Member.Id, scope.TimeZone is { } zone && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _) ? zone : LocalZone())
            : null;

    public IReadOnlyList<AITool> AsTools() =>
    [
        AIFunctionFactory.Create(ListAsync, "ListAutomations"),
        AIFunctionFactory.Create(CreateAsync, "CreateAutomation"),
        AIFunctionFactory.Create(DeleteAsync, "DeleteAutomation"),
    ];

    [Description("Lists the user's automations (scheduled runs), plus the agent ids and devices an automation can be allowed to use.")]
    public async Task<string> ListAsync(CancellationToken cancellationToken = default)
    {
        var text = new StringBuilder();
        var automations = await _automations.ListAsync(_memberId, cancellationToken).ConfigureAwait(false);
        text.AppendLine(automations.Count == 0 ? "No automations yet." : "Automations:");
        foreach (var a in automations)
        {
            text.Append("- ").Append(a.Name).Append(" (id ").Append(a.Id).Append("): cron \"").Append(a.Cron).Append("\" in ").Append(a.TimeZone)
                .Append(a.Enabled ? string.Empty : ", paused")
                .Append(a.NextRunAt is { } next ? $", next {next.ToString("u", CultureInfo.InvariantCulture)}" : string.Empty)
                .Append(". Does: ").AppendLine(a.Prompt);
        }
        if (_definitions is not null)
        {
            var agents = (await _definitions.GetEnabledAgentDefinitionsAsync(cancellationToken).ConfigureAwait(false)).Where(d => !d.IsOrchestrator);
            text.Append("Agent ids it can allow or block: ").AppendLine(string.Join(", ", agents.Select(d => d.Id)));
        }
        text.Append("Tool names it can allow or block: ").AppendLine(string.Join(", ", AutomationService.ToolCapabilities.Select(t => $"{t.Id} ({t.Name.ToLowerInvariant()})")));
        foreach (var device in _links?.List(_memberId) ?? [])
        {
            text.Append("Device ").Append(device.Name).Append(" (id ").Append(device.Id).Append(_links!.IsOnline(device) ? ", online" : ", offline")
                .Append(") tools: ").AppendLine(string.Join(", ", device.Tools.Select(t => t.Name)));
        }
        return text.ToString();
    }

    [Description("Creates an automation: Lucia runs the prompt as the user on a schedule and tells them only when something needs them. "
        + "Use it only when the user asks for something scheduled or recurring. Without being allowed, it can only look: pass in allowed the agent ids "
        + "the user wants it to change things with, and nothing more. Afterwards, tell the user the schedule and what it may do; they can change it under Automations.")]
    public async Task<string> CreateAsync(
        [Description("A short name, up to 60 characters.")] string name,
        [Description("What Lucia should do on each run, written as the user's request.")] string prompt,
        [Description("Five-field cron: minute hour day-of-month month day-of-week (0 is Sunday). For example \"0 7 * * 1-5\" is 7:00 on weekdays.")] string cron,
        [Description("Agent ids or tool names that may change things, from ListAutomations, such as memory_remember to let it save memories. Leave empty to only look.")] string[]? allowed = null,
        [Description("Agent ids or tool names it must never use.")] string[]? blocked = null,
        [Description("A linked device id from ListAutomations, when the run needs that device's tools.")] string? deviceId = null,
        [Description("The device's tool names it may use, from ListAutomations.")] string[]? deviceTools = null,
        [Description("Websites the device's browser may open, such as example.com.")] string[]? sites = null,
        [Description("Minutes a run may work before it is stopped: 15, 30, 60, 120 or 240. Leave empty for the default of 30; pass 0 for no limit.")] int? timeoutMinutes = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var automation = await _automations.CreateAsync(_memberId, new AutomationRequest
            {
                Name = name,
                Prompt = prompt,
                Cron = cron,
                TimeZone = _timeZone,
                Allowed = allowed ?? [],
                Blocked = blocked ?? [],
                DeviceId = deviceId,
                DeviceTools = deviceTools ?? [],
                Sites = sites ?? [],
                TimeoutMinutes = timeoutMinutes switch { null => AutomationService.DefaultTimeoutMinutes, 0 => null, var m => m },
            }, cancellationToken).ConfigureAwait(false);
            return $"Created \"{automation.Name}\" (id {automation.Id}). It first runs {automation.NextRunAt?.ToString("u", CultureInfo.InvariantCulture)} ({automation.TimeZone} schedule). "
                + (automation.Allowed.Count + automation.DeviceTools.Count == 0 ? "It can only look." : $"It may use: {string.Join(", ", [.. automation.Allowed, .. automation.DeviceTools])}.");
        }
        catch (ArgumentException ex)
        {
            return $"Not created: {ex.Message}";
        }
    }

    [Description("Deletes one of the user's automations by id, from ListAutomations. Only when the user asks.")]
    public async Task<string> DeleteAsync([Description("The automation's id.")] string id, CancellationToken cancellationToken = default) =>
        await _automations.DeleteAsync(_memberId, id, cancellationToken).ConfigureAwait(false)
            ? "Deleted."
            : "No automation of theirs has that id.";

    private static string LocalZone() =>
        TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id
        : TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana
        : "UTC";
}
