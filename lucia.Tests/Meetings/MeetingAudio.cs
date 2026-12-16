using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using lucia.Wyoming.Vad;

namespace lucia.Tests.Meetings;

/// <summary>Scripted speech segments and WebSocket helpers for meeting tests.</summary>
internal static class MeetingAudio
{
    /// <summary>A segment whose first sample is a marker the fake STT and voice engines key on.</summary>
    public static VadSegment Segment(double start, double seconds, float marker) => new()
    {
        StartTime = TimeSpan.FromSeconds(start),
        EndTime = TimeSpan.FromSeconds(start + seconds),
        SampleRate = 16000,
        Samples = [marker, .. new float[(int)(seconds * 16000) - 1]],
    };

    public static Task SendTextAsync(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    public static async Task<JsonElement> ReceiveAsync(WebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, timeout.Token);
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);
        return JsonDocument.Parse(message.ToArray()).RootElement.Clone();
    }
}
