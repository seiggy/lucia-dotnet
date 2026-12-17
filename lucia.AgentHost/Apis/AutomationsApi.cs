using System.Security.Claims;
using lucia.AgentHost.Auth;
using lucia.AgentHost.Automations;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using Microsoft.AspNetCore.Mvc;

namespace lucia.AgentHost.Apis;

/// <summary>
/// A member's automations: scheduled agent runs with their own permissions. Automations are personal;
/// a member never sees another's. <c>GET /api/me/capabilities</c> lists what an automation can
/// pre-approve or block.
/// </summary>
public static class AutomationsApi
{
    private const int PreviewCount = 5;

    public static IEndpointRouteBuilder MapAutomationsApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/me")
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");

        group.MapGet("/automations", async (ClaimsPrincipal user, AutomationService automations, CancellationToken ct) =>
            Results.Ok(await automations.ListAsync(MemberId(user), ct).ConfigureAwait(false)));

        group.MapPost("/automations", ([FromBody] AutomationRequest request, ClaimsPrincipal user, AutomationService automations, CancellationToken ct) =>
            Validated(async () => Results.Ok(await automations.CreateAsync(MemberId(user), request, ct).ConfigureAwait(false))));

        group.MapPut("/automations/{id}", ([FromBody] AutomationRequest request, string id, ClaimsPrincipal user, AutomationService automations, CancellationToken ct) =>
            Validated(async () => await automations.UpdateAsync(MemberId(user), id, request, ct).ConfigureAwait(false) is { } automation
                ? Results.Ok(automation)
                : Results.NotFound()));

        group.MapDelete("/automations/{id}", async (string id, ClaimsPrincipal user, AutomationService automations, CancellationToken ct) =>
            await automations.DeleteAsync(MemberId(user), id, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound());

        group.MapPost("/automations/{id}/run", async (string id, ClaimsPrincipal user, AutomationService automations, [FromServices] AutomationRunner runner, CancellationToken ct) =>
        {
            if (await automations.GetAsync(MemberId(user), id, ct).ConfigureAwait(false) is not { } automation)
            {
                return Results.NotFound();
            }
            return await runner.RunAsync(automation, ct).ConfigureAwait(false) is { } run
                ? Results.Ok(run)
                : Results.Conflict(new { error = "It's already running." });
        });

        group.MapPost("/automations/preview", ([FromBody] AutomationRequest request, TimeProvider time) =>
            Validated(() => Task.FromResult(Results.Ok(new
            {
                next = AutomationService.NextOccurrences(request.Cron, request.TimeZone, time.GetUtcNow(), PreviewCount),
                days = AutomationService.PreviewDays(request.Cron, request.TimeZone, time.GetUtcNow(), 7),
            }))));

        group.MapPost("/automations/read/{conversationId}", async (string conversationId, ClaimsPrincipal user, AutomationService automations, CancellationToken ct) =>
            await automations.MarkReadAsync(MemberId(user), conversationId, ct).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound());

        group.MapGet("/capabilities", async (IAgentDefinitionRepository definitions, CancellationToken ct) =>
        {
            var agents = (await definitions.GetEnabledAgentDefinitionsAsync(ct).ConfigureAwait(false))
                .Where(a => !a.IsOrchestrator)
                .Select(a => new { id = a.Id, name = string.IsNullOrWhiteSpace(a.DisplayName) ? a.Name : a.DisplayName, description = a.Description })
                .OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase);
            return Results.Ok(agents.Concat(AutomationService.ToolCapabilities.Select(t => new { id = t.Id, name = t.Name, description = t.Description })));
        });

        return endpoints;
    }

    private static async Task<IResult> Validated(Func<Task<IResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }

    private static string MemberId(ClaimsPrincipal user) => user.FindFirst(LuciaClaims.MemberId)!.Value;
}
