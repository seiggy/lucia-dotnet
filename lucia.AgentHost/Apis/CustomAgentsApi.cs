using System.Security.Claims;
using lucia.AgentHost.Auth;
using lucia.AgentHost.CustomAgents;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using Microsoft.AspNetCore.Mvc;

namespace lucia.AgentHost.Apis;

/// <summary>
/// A member's custom agents: their own plus the family's shared ones. Only an agent's owner can
/// change or delete it. Send an agent's <c>id</c> as <c>agentId</c> on <c>POST /api/me/conversation</c>.
/// </summary>
public static class CustomAgentsApi
{
    public static IEndpointRouteBuilder MapCustomAgentsApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/me/agents")
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");

        group.MapGet("/", async (ClaimsPrincipal user, CustomAgentService agents, CancellationToken ct) =>
            Results.Ok(await agents.ListAsync(MemberId(user), ct).ConfigureAwait(false)));

        group.MapPost("/", async ([FromBody] CustomAgentRequest request, ClaimsPrincipal user, CustomAgentService agents, IFamilyMemberStore members, CancellationToken ct) =>
        {
            try
            {
                var member = await members.GetAsync(MemberId(user), ct).ConfigureAwait(false);
                return Results.Ok(await agents.CreateAsync(MemberId(user), member?.DisplayName, request, ct).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        group.MapPut("/{id}", async (string id, [FromBody] CustomAgentRequest request, ClaimsPrincipal user, CustomAgentService agents, IFamilyMemberStore members, CancellationToken ct) =>
        {
            try
            {
                var member = await members.GetAsync(MemberId(user), ct).ConfigureAwait(false);
                return await agents.UpdateAsync(MemberId(user), id, request, member?.DisplayName, ct).ConfigureAwait(false) is { } agent
                    ? Results.Ok(agent)
                    : Results.NotFound(new { error = "You can only change your own agents." });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        group.MapDelete("/{id}", async (string id, ClaimsPrincipal user, CustomAgentService agents, CancellationToken ct) =>
            await agents.DeleteAsync(MemberId(user), id, ct).ConfigureAwait(false)
                ? Results.NoContent()
                : Results.NotFound(new { error = "You can only delete your own agents." }));

        return endpoints;
    }

    private static string MemberId(ClaimsPrincipal user) => user.FindFirst(LuciaClaims.MemberId)!.Value;
}
