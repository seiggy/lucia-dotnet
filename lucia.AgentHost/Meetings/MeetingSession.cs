using lucia.Agents.Meetings;
using lucia.Wyoming.Diarization;
using lucia.Wyoming.Stt;
using lucia.Wyoming.Vad;

namespace lucia.AgentHost.Meetings;

/// <summary>
/// Turns a live meeting's audio (16 kHz mono PCM16) into labelled transcript segments as speech
/// arrives. Audio is held only until its segment is transcribed. Not thread-safe: one per meeting.
/// </summary>
public sealed class MeetingSession(
    Meeting meeting,
    IVadSession vad,
    ISttEngine stt,
    IDiarizationEngine? voices,
    MeetingSpeakerClusterer speakers) : IDisposable
{
    public const int SampleRate = 16000;

    /// <summary>Shorter speech is too little to identify a voice reliably; it keeps the previous speaker.</summary>
    private static readonly TimeSpan MinimumVoiceDuration = TimeSpan.FromSeconds(1);

    private byte? _pendingByte;

    public Meeting Meeting { get; } = meeting;

    public async Task<IReadOnlyList<MeetingSegment>> AcceptAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken)
    {
        vad.AcceptAudioChunk(ToSamples(pcm.Span));
        return await DrainAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ends the audio and returns whatever speech was still pending.</summary>
    public async Task<IReadOnlyList<MeetingSegment>> FlushAsync(CancellationToken cancellationToken)
    {
        vad.Flush();
        return await DrainAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => vad.Dispose();

    private async Task<IReadOnlyList<MeetingSegment>> DrainAsync(CancellationToken cancellationToken)
    {
        var produced = new List<MeetingSegment>();
        while (vad.HasSpeechSegment)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var speech = vad.GetNextSegment();
            var text = await TranscribeAsync(speech).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var embedding = voices is { IsReady: true } && speech.EndTime - speech.StartTime >= MinimumVoiceDuration
                ? voices.ExtractEmbedding(speech.Samples, speech.SampleRate)
                : null;
            var speaker = speakers.Assign(embedding);
            var segment = new MeetingSegment(speech.StartTime.TotalSeconds, speech.EndTime.TotalSeconds, speaker.Id, text.Trim());
            Meeting.Segments.Add(segment);
            Meeting.Speakers = [.. speakers.Speakers];
            produced.Add(segment);
        }
        return produced;
    }

    private async Task<string> TranscribeAsync(VadSegment speech)
    {
        using var session = stt.CreateSession();
        session.AcceptAudioChunk(speech.Samples, speech.SampleRate);
        return (await session.GetFinalResultAsync().ConfigureAwait(false)).Text;
    }

    // PCM16 little-endian to [-1, 1]. A frame can split a sample; the odd byte waits for the next frame.
    private float[] ToSamples(ReadOnlySpan<byte> pcm)
    {
        var bytes = _pendingByte is { } carry ? [carry, .. pcm] : pcm.ToArray();
        _pendingByte = bytes.Length % 2 == 1 ? bytes[^1] : null;
        var samples = new float[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(bytes[2 * i] | (bytes[2 * i + 1] << 8)) / 32768f;
        }
        return samples;
    }
}
