using lucia.Agents.Meetings;
using lucia.Wyoming.Diarization;

namespace lucia.AgentHost.Meetings;

/// <summary>
/// Labels each speech segment with a speaker during a live meeting. A voice that matches a
/// household profile takes that person's name; any other voice joins the closest unnamed speaker
/// above the threshold or becomes a new numbered one. Not thread-safe: one per meeting.
/// </summary>
public sealed class MeetingSpeakerClusterer(IReadOnlyList<SpeakerProfile> enrolledProfiles, float threshold)
{
    private readonly List<MeetingSpeaker> _speakers = [];
    private readonly Dictionary<MeetingSpeaker, (float[] Sum, int Count)> _centroids = [];
    private MeetingSpeaker? _previous;
    private int _unnamed;

    public IReadOnlyList<MeetingSpeaker> Speakers => _speakers;

    /// <param name="embedding">Null when the segment was too short to embed; it keeps the previous speaker.</param>
    public MeetingSpeaker Assign(SpeakerEmbedding? embedding)
    {
        if (embedding is null)
        {
            return _previous ??= NewUnnamed();
        }

        var speaker = MatchProfile(embedding) ?? MatchCluster(embedding) ?? AdoptUnembedded() ?? NewUnnamed();
        if (speaker.ProfileId is null)
        {
            Accumulate(speaker, embedding.Vector);
        }
        return _previous = speaker;
    }

    private MeetingSpeaker? MatchProfile(SpeakerEmbedding embedding)
    {
        SpeakerProfile? best = null;
        var bestSimilarity = threshold;
        foreach (var profile in enrolledProfiles)
        {
            if (profile.AverageEmbedding.Length != embedding.Vector.Length)
            {
                continue;
            }
            var similarity = embedding.CosineSimilarity(new SpeakerEmbedding { Vector = profile.AverageEmbedding });
            if (similarity >= bestSimilarity)
            {
                best = profile;
                bestSimilarity = similarity;
            }
        }
        if (best is null)
        {
            return null;
        }

        var existing = _speakers.FirstOrDefault(s => s.ProfileId == best.Id);
        if (existing is not null)
        {
            return existing;
        }
        var named = new MeetingSpeaker { Id = $"s{_speakers.Count + 1}", Label = best.Name, ProfileId = best.Id };
        _speakers.Add(named);
        return named;
    }

    private MeetingSpeaker? MatchCluster(SpeakerEmbedding embedding)
    {
        MeetingSpeaker? best = null;
        var bestSimilarity = threshold;
        foreach (var (speaker, (sum, count)) in _centroids)
        {
            if (sum.Length != embedding.Vector.Length)
            {
                continue;
            }
            var centroid = new SpeakerEmbedding { Vector = sum.Select(v => v / count).ToArray() };
            var similarity = embedding.CosineSimilarity(centroid);
            if (similarity >= bestSimilarity)
            {
                best = speaker;
                bestSimilarity = similarity;
            }
        }
        return best;
    }

    // A speaker created for short opening speech has no voice yet; the first embedding becomes theirs.
    private MeetingSpeaker? AdoptUnembedded() =>
        _speakers.FirstOrDefault(s => s.ProfileId is null && !_centroids.ContainsKey(s));

    private MeetingSpeaker NewUnnamed()
    {
        var speaker = new MeetingSpeaker { Id = $"s{_speakers.Count + 1}", Label = $"Speaker {++_unnamed}" };
        _speakers.Add(speaker);
        return speaker;
    }

    private void Accumulate(MeetingSpeaker speaker, float[] vector)
    {
        if (!_centroids.TryGetValue(speaker, out var current))
        {
            _centroids[speaker] = ((float[])vector.Clone(), 1);
            return;
        }
        for (var i = 0; i < vector.Length; i++)
        {
            current.Sum[i] += vector[i];
        }
        _centroids[speaker] = (current.Sum, current.Count + 1);
    }
}
