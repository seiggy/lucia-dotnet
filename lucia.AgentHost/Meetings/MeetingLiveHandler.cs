using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;
using lucia.Agents.Meetings;
using lucia.Wyoming.Diarization;
using lucia.Wyoming.Stt;
using lucia.Wyoming.Vad;
using Microsoft.Extensions.Options;

namespace lucia.AgentHost.Meetings;

/// <summary>
/// Runs one live meeting over a WebSocket: a JSON "start", then binary 16 kHz mono PCM16 frames,
/// then a JSON "stop". Sends "segment" messages as speech is transcribed and "completed" with the
/// saved meeting. If the socket drops, what was captured is saved as interrupted.
/// </summary>
public sealed partial class MeetingLiveHandler(
    IMeetingStore meetings,
    IFamilyMemberStore members,
    IServiceProvider services,
    MeetingVad meetingVad,
    MeetingNotesWriter notes,
    ILogger<MeetingLiveHandler> logger)
{
    public static readonly TimeSpan MaximumLength = TimeSpan.FromHours(4);

    private const int MaxTextMessageBytes = 8 * 1024;
    private const int MaxTitleLength = 120;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task RunAsync(WebSocket socket, string memberId, CancellationToken cancellationToken)
    {
        var member = await members.GetAsync(memberId, cancellationToken).ConfigureAwait(false);
        if (member is null)
        {
            await CloseAsync(socket, WebSocketCloseStatus.PolicyViolation, "Member not found.").ConfigureAwait(false);
            return;
        }
        var vad = meetingVad.Engine;
        // Several STT engines are registered and only the configured ones load. Each speech segment is
        // transcribed whole, so the offline (hybrid) engine is preferred when it's ready.
        var stt = services.GetServices<ISttEngine>().OrderByDescending(engine => engine is HybridSttEngine).FirstOrDefault(engine => engine.IsReady);
        if (vad is not { IsReady: true } || stt is null)
        {
            await SendAsync(socket, new { type = "error", error = "Speech recognition isn't ready on this Lucia yet. Try again in a minute." }).ConfigureAwait(false);
            await CloseAsync(socket, WebSocketCloseStatus.InternalServerError, "Speech recognition unavailable.").ConfigureAwait(false);
            return;
        }

        var start = await ReceiveStartAsync(socket, cancellationToken).ConfigureAwait(false);
        if (start is null)
        {
            await CloseAsync(socket, WebSocketCloseStatus.InvalidPayloadData, "Send a start message first.").ConfigureAwait(false);
            return;
        }

        var meeting = new Meeting
        {
            Id = Guid.NewGuid().ToString("N"),
            MemberId = memberId,
            Title = start.Value.Title,
            Account = start.Value.Account,
        };
        await meetings.SaveAsync(meeting, cancellationToken).ConfigureAwait(false);

        // The live pass only transcribes. Speakers come from the device's final pass over the whole
        // recording, which tells voices apart far better than guessing segment by segment.
        using var session = new MeetingSession(meeting, vad.CreateSession(), stt, voices: null, new MeetingSpeakerClusterer([], 1f));
        await SendAsync(socket, new { type = "started", meetingId = meeting.Id }).ConfigureAwait(false);
        LogStarted(logger, meeting.Id, memberId);

        var stopped = false;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(MaximumLength);
            stopped = await StreamAsync(socket, session, limit.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
        {
            LogInterrupted(logger, exception, meeting.Id);
        }

        // Finish even if the member disconnected: keep what was captured.
        await session.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        meeting.EndedAt = DateTime.UtcNow;
        meeting.Status = stopped ? MeetingStatus.Completed : MeetingStatus.Interrupted;
        meeting.Notes = await notes.WriteAsync(member, meeting).ConfigureAwait(false);
        await meetings.SaveAsync(meeting, CancellationToken.None).ConfigureAwait(false);

        if (socket.State == WebSocketState.Open)
        {
            await SendAsync(socket, new { type = "completed", meeting }).ConfigureAwait(false);
            await CloseAsync(socket, WebSocketCloseStatus.NormalClosure, "Meeting saved.").ConfigureAwait(false);
        }
    }

    // Returns true when the member sent "stop", false when the audio simply ended.
    private async Task<bool> StreamAsync(WebSocket socket, MeetingSession session, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return false;
            }
            if (result.MessageType == WebSocketMessageType.Text)
            {
                if (result.Count <= MaxTextMessageBytes && TypeOf(buffer.AsSpan(0, result.Count)) == "stop")
                {
                    return true;
                }
                continue;
            }

            foreach (var segment in await session.AcceptAsync(buffer.AsMemory(0, result.Count), cancellationToken).ConfigureAwait(false))
            {
                var speaker = session.Meeting.Speakers.First(s => s.Id == segment.SpeakerId);
                await SendAsync(socket, new { type = "segment", segment, speaker }).ConfigureAwait(false);
            }
        }
        return false;
    }

    private static async Task<(string Title, string? Account)?> ReceiveStartAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxTextMessageBytes];
        var result = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (result.MessageType != WebSocketMessageType.Text || !result.EndOfMessage)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, result.Count));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || TypeOf(buffer.AsSpan(0, result.Count)) != "start")
            {
                return null;
            }
            var title = Clip(root, "title") ?? $"Meeting {DateTime.Now:MMM d, h:mm tt}";
            return (title, Clip(root, "account"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TypeOf(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            using var document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String
                ? type.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Clip(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString()?.Trim() is { Length: > 0 } text
            ? text.Length <= MaxTitleLength ? text : text[..MaxTitleLength]
            : null;

    private static Task SendAsync(WebSocket socket, object message) =>
        socket.SendAsync(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, Json)),
            WebSocketMessageType.Text,
            endOfMessage: true,
            CancellationToken.None);

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status, string reason)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            await socket.CloseAsync(status, reason, CancellationToken.None).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Meeting {MeetingId} started for member {MemberId}")]
    private static partial void LogStarted(ILogger logger, string meetingId, string memberId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Meeting {MeetingId} audio ended without a stop; saving what was captured")]
    private static partial void LogInterrupted(ILogger logger, Exception exception, string meetingId);

}
