using System.Security.Claims;
using lucia.AgentHost.Auth;
using lucia.AgentHost.Conversation.Models;
using lucia.AgentHost.DeviceTools;
using lucia.Agents.Auth;
using lucia.Agents.Harness;
using Microsoft.AspNetCore.Mvc;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Links a member's open apps. Each device registers what it offers and keeps asking for events:
/// calls for its tools from a run another device started, the member's answers to its consent
/// requests, and chats that changed elsewhere. Only the member's own devices see each other.
/// </summary>
public static class DeviceLinkApi
{
    private static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    public static IEndpointRouteBuilder MapDeviceLinkApi(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/me/devices")
            .RequireAuthorization(LuciaAuthorization.MemberPolicy)
            .WithTags("Family Member");

        group.MapGet("/", (ClaimsPrincipal user, DeviceLinkRegistry links, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(links.List(MemberId(user)).Select(device => new
            {
                id = device.Id,
                name = device.Name,
                platform = device.Platform,
                shell = device.Shell,
                online = links.IsOnline(device),
                lastSeenAt = device.LastSeen,
                tools = device.Tools.Select(tool => tool.Name),
            }));
        });

        group.MapPut("/{deviceId}", (string deviceId, [FromBody] DeviceRegistrationRequest registration, ClaimsPrincipal user, DeviceLinkRegistry links, DeviceRunRegistry runs, ILoggerFactory logs) =>
        {
            if (deviceId.Length > 128 || string.IsNullOrWhiteSpace(registration.Name) || !DeviceToolRules.AreValid(registration.Tools))
            {
                return Results.BadRequest(new { error = $"Name the device. {DeviceToolRules.Problem}" });
            }
            var memberId = MemberId(user);
            links.Register(memberId, deviceId, registration.Name.Trim()[..Math.Min(registration.Name.Trim().Length, 80)],
                registration.Platform ?? "unknown", registration.Shell, registration.Tools);
            // Runs paused on this device pick up again now that it's here.
            _ = runs.DeviceOnlineAsync(memberId, deviceId).ContinueWith(
                t => logs.CreateLogger(typeof(DeviceLinkApi)).LogWarning(t.Exception, "Couldn't resume runs for device {DeviceId}", deviceId),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return Results.NoContent();
        });

        group.MapGet("/{deviceId}/events", async (string deviceId, int? wait, ClaimsPrincipal user, DeviceLinkRegistry links, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var waitFor = wait is { } seconds ? TimeSpan.FromSeconds(Math.Clamp(seconds, 0, (int)MaxWait.TotalSeconds)) : DefaultWait;
            var events = await links.WaitAsync(MemberId(user), deviceId, waitFor, http.RequestAborted).ConfigureAwait(false);
            // Not registered (or the server restarted): the device registers again and retries.
            return events is null ? Results.NotFound(new { error = "Register this device first." }) : Results.Ok(events);
        });

        group.MapPost("/{deviceId}/runs/{runId}/results", async (string deviceId, string runId, [FromBody] DeviceToolResultRequest result, ClaimsPrincipal user, DeviceRunRegistry runs, CancellationToken ct) =>
        {
            if (await runs.GetAsync(runId, MemberId(user), ct).ConfigureAwait(false) is not { } handle)
            {
                return Results.NotFound(new { error = "That run has ended." });
            }
            if (result.Status is not (DeviceToolResult.OkStatus or DeviceToolResult.ErrorStatus or DeviceToolResult.DeclinedStatus))
            {
                return Results.BadRequest(new { error = "Status must be ok, error, or declined." });
            }
            var output = result.Output.Length > 16_000 ? result.Output[..16_000] : result.Output;
            return handle.Run.TryComplete(result.CallId, deviceId, new DeviceToolResult(result.Status, output))
                ? Results.NoContent()
                : Results.Conflict(new { error = "That call isn't waiting for this device." });
        });

        group.MapPost("/{deviceId}/runs/{runId}/consent", async (string deviceId, string runId, [FromBody] DeviceConsentRequest consent, ClaimsPrincipal user, DeviceRunRegistry runs, DeviceLinkRegistry links, CancellationToken ct) =>
        {
            if (await runs.GetAsync(runId, MemberId(user), ct).ConfigureAwait(false) is not { } handle)
            {
                return Results.NotFound(new { error = "That run has ended." });
            }
            // An automation's calls were decided by its permissions; there's nobody to ask.
            if (handle.Run.ApprovesConsent)
            {
                if (!handle.Run.IsWaitingOn(consent.CallId, deviceId))
                {
                    return Results.Conflict(new { error = "That call isn't waiting for this device." });
                }
                links.Publish(handle.Run.MemberId, deviceId, DeviceLinkEvent.ForConsent(handle.Run.Id, consent.CallId, allow: true));
                return Results.NoContent();
            }
            var action = consent.Action.Length > 2_000 ? consent.Action[..2_000] : consent.Action;
            return handle.Run.RequestConsent(consent.CallId, deviceId, action)
                ? Results.NoContent()
                : Results.Conflict(new { error = "That call isn't waiting for this device, or already asked." });
        });

        return endpoints;
    }

    private static string MemberId(ClaimsPrincipal user) => user.FindFirst(LuciaClaims.MemberId)!.Value;
}
