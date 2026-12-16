using lucia.Wyoming.Diarization;

namespace lucia.Tests.Meetings;

/// <summary>Returns the voice keyed by a segment's first sample.</summary>
internal sealed class MarkerVoiceEngine(IReadOnlyDictionary<float, float[]> voices) : IDiarizationEngine
{
    public bool IsReady => true;

    public SpeakerEmbedding ExtractEmbedding(ReadOnlySpan<float> audioSamples, int sampleRate) =>
        new() { Vector = voices[audioSamples[0]] };

    public SpeakerIdentification? IdentifySpeaker(SpeakerEmbedding embedding, IReadOnlyList<SpeakerProfile> enrolledProfiles, float threshold = 0.7f) =>
        throw new NotSupportedException();
}
