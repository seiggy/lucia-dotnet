using System.Security.Claims;
using lucia.AgentHost.Auth;
using lucia.AgentHost.Meetings;
using lucia.Agents.Abstractions;
using lucia.Agents.Auth;
using lucia.Agents.Meetings;
using Microsoft.AspNetCore.Mvc;

namespace lucia.AgentHost.Apis;

/// <summary>
/// The signed-in member's meetings: a live WebSocket to record one, and list, search, open,
/// relabel, and delete. Meetings are private to the member who recorded them.
/// </summary>
public static class MeetingsApi
{
    private const int MaxListLimit = 100;
    private const int MaxLabelLength = 120;

    public static WebApplication MapMeetingsApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/me/meetings")
            .WithTags("Family Member")
            .RequireAuthorization(LuciaAuthorization.MemberPolicy);

        group.Map("/live", LiveAsync);
        group.MapGet("/", ListAsync);
        group.MapGet("/{meetingId}", GetAsync);
        group.MapPut("/{meetingId}", UpdateAsync);
        group.MapPut("/{meetingId}/transcript", ApplyTranscriptAsync);
        group.MapDelete("/{meetingId}", DeleteAsync);
        app.Services.GetService<MeetingLiveHandler>();
        return app;
    }

    private static string MemberId(ClaimsPrincipal user) => user.FindFirstValue(LuciaClaims.MemberId)!;

    private static async Task LiveAsync(HttpContext context, ClaimsPrincipal user)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "Connect with a WebSocket." }).ConfigureAwait(false);
            return;
        }

        var handler = ActivatorUtilities.CreateInstance<MeetingLiveHandler>(context.RequestServices);
        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        await handler.RunAsync(socket, MemberId(user), context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal user,
        string? query,
        string? account,
        int? limit,
        IMeetingStore meetings,
        HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (query?.Length > 200)
        {
            return Results.BadRequest(new { error = "Search must be at most 200 characters." });
        }

        var found = await meetings
            .ListAsync(MemberId(user), query, account, Math.Clamp(limit ?? 50, 1, MaxListLimit), context.RequestAborted)
            .ConfigureAwait(false);
        return Results.Ok(found.Select(meeting => new
        {
            meeting.Id,
            meeting.Title,
            meeting.Account,
            meeting.StartedAt,
            meeting.EndedAt,
            meeting.Status,
            Speakers = meeting.Speakers.Select(s => s.Label),
            Summary = meeting.Notes?.Summary,
        }));
    }

    private static async Task<IResult> GetAsync(string meetingId, ClaimsPrincipal user, IMeetingStore meetings, HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return await meetings.GetAsync(MemberId(user), meetingId, context.RequestAborted).ConfigureAwait(false) is { } meeting
            ? Results.Ok(meeting)
            : Results.NotFound();
    }

    private static async Task<IResult> UpdateAsync(
        string meetingId,
        [FromBody] MeetingUpdateRequest request,
        ClaimsPrincipal user,
        IMeetingStore meetings,
        HttpContext context)
    {
        var ct = context.RequestAborted;
        if (await meetings.GetAsync(MemberId(user), meetingId, ct).ConfigureAwait(false) is not { } meeting)
        {
            return Results.NotFound();
        }

        if (request.Title is { } title)
        {
            var trimmed = title.Trim();
            if (trimmed.Length is 0 or > MaxLabelLength)
            {
                return Results.BadRequest(new { error = $"A title needs 1 to {MaxLabelLength} characters." });
            }
            meeting.Title = trimmed;
        }
        if (request.Account is { } account)
        {
            meeting.Account = account.Trim() is { Length: > 0 and <= MaxLabelLength } a ? a : null;
        }
        foreach (var rename in request.Speakers ?? [])
        {
            var label = rename.Label?.Trim();
            if (meeting.Speakers.FirstOrDefault(s => s.Id == rename.Id) is { } speaker && label is { Length: > 0 and <= MaxLabelLength })
            {
                speaker.Label = label;
            }
        }

        await meetings.SaveAsync(meeting, ct).ConfigureAwait(false);
        return Results.Ok(meeting);
    }

    private static async Task<IResult> ApplyTranscriptAsync(
        string meetingId,
        [FromBody] MeetingFinalTranscript transcript,
        ClaimsPrincipal user,
        MeetingTranscriptService service,
        HttpContext context)
    {
        var (meeting, error) = await service.ApplyAsync(MemberId(user), meetingId, transcript, context.RequestAborted).ConfigureAwait(false);
        return meeting is null ? Results.NotFound()
            : error is not null ? Results.BadRequest(new { error })
            : Results.Ok(meeting);
    }

    private static async Task<IResult> DeleteAsync(string meetingId, ClaimsPrincipal user, IMeetingStore meetings, HttpContext context) =>
        await meetings.DeleteAsync(MemberId(user), meetingId, context.RequestAborted).ConfigureAwait(false)
            ? Results.NoContent()
            : Results.NotFound();
}
