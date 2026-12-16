using lucia.Wyoming.Vad;

namespace lucia.Tests.Meetings;

/// <summary>
/// Releases one scripted speech segment per audio chunk, and the rest on flush. Records the samples it heard.
/// </summary>
internal sealed class ScriptedVadSession(params VadSegment[] script) : IVadSession
{
    private readonly Queue<VadSegment> _script = new(script);
    private readonly Queue<VadSegment> _ready = new();

    public List<float> Heard { get; } = [];

    public bool HasSpeechSegment => _ready.Count > 0;

    public void AcceptAudioChunk(ReadOnlySpan<float> samples)
    {
        Heard.AddRange(samples.ToArray());
        if (_script.TryDequeue(out var segment))
        {
            _ready.Enqueue(segment);
        }
    }

    public VadSegment GetNextSegment() => _ready.Dequeue();

    public void Flush()
    {
        while (_script.TryDequeue(out var segment))
        {
            _ready.Enqueue(segment);
        }
    }

    public void Reset() => _ready.Clear();

    public void Dispose()
    {
    }
}
