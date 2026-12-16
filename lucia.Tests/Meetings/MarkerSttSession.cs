using lucia.Wyoming.Stt;

namespace lucia.Tests.Meetings;

/// <summary>Transcribes a segment as the text keyed by its first sample.</summary>
internal sealed class MarkerSttSession(IReadOnlyDictionary<float, string> texts) : ISttSession
{
    private float? _marker;

    public bool IsEndOfUtterance => true;

    public void AcceptAudioChunk(ReadOnlySpan<float> samples, int sampleRate) => _marker ??= samples[0];

    public SttResult GetPartialResult() => new();

    public Task<SttResult> GetFinalResultAsync() => Task.FromResult(new SttResult { Text = texts[_marker!.Value] });

    public void Dispose()
    {
    }
}
