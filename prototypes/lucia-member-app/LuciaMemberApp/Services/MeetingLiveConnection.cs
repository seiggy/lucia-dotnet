using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace LuciaMemberApp.Services;

/// <summary>
/// One live meeting: streams microphone audio to Lucia and hands back each message Lucia sends
/// ("segment" as speech is transcribed, "completed" with the saved meeting, or "error").
/// </summary>
public sealed class MeetingLiveConnection(ClientWebSocket socket) : IAsyncDisposable
{
    private readonly Channel<byte[]> _audio = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private Task? _sender;

    public async Task<string> StartAsync(string? title, string? account, CancellationToken ct)
    {
        await SendTextAsync(JsonSerializer.Serialize(new { type = "start", title, account }), ct);
        var started = await ReceiveAsync(ct) ?? throw new LuciaApiException("Lucia closed the meeting before it started.");
        if (started.GetProperty("type").GetString() == "error")
        {
            throw new LuciaApiException(started.GetProperty("error").GetString() ?? "Lucia couldn't start the meeting.");
        }
        _sender = Task.Run(SendAudioAsync);
        return started.GetProperty("meetingId").GetString()!;
    }

    /// <summary>Queues audio; if the network falls behind, the oldest audio is dropped rather than buffered forever.</summary>
    public void Enqueue(byte[] pcm) => _audio.Writer.TryWrite(pcm);

    public async Task StopAsync(CancellationToken ct)
    {
        _audio.Writer.TryComplete();
        if (_sender is not null)
        {
            await _sender;
        }
        await SendTextAsync("""{"type":"stop"}""", ct);
    }

    /// <summary>The next message from Lucia, or null once the socket closes.</summary>
    public async Task<JsonElement?> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);
        return JsonDocument.Parse(message.ToArray()).RootElement.Clone();
    }

    private async Task SendAudioAsync()
    {
        await foreach (var pcm in _audio.Reader.ReadAllAsync())
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }
            await socket.SendAsync(pcm, WebSocketMessageType.Binary, true, CancellationToken.None);
        }
    }

    private Task SendTextAsync(string json, CancellationToken ct) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);

    public async ValueTask DisposeAsync()
    {
        _audio.Writer.TryComplete();
        if (socket.State == WebSocketState.Open)
        {
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
            catch (WebSocketException)
            {
                // Already gone; nothing left to close.
            }
        }
        socket.Dispose();
    }
}
