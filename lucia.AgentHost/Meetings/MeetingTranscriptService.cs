using lucia.Agents.Abstractions;
using lucia.Agents.Meetings;
using lucia.Wyoming.Diarization;
using Microsoft.Extensions.Options;

namespace lucia.AgentHost.Meetings;

/// <summary>
/// Applies a device's final pass to a saved meeting: the diarized transcript replaces the live
/// one, each speaker's voice sample is compared with enrolled household voices (each voice names
/// at most one speaker, the closest), the rest become "Speaker 1", "Speaker 2", in order of first
/// speech, and the notes are rewritten from the new transcript.
/// </summary>
public sealed class MeetingTranscriptService(
    IMeetingStore meetings,
    IFamilyMemberStore members,
    ISpeakerProfileStore profiles,
    IOptionsMonitor<DiarizationOptions> diarization,
    MeetingNotesWriter notes,
    IServiceProvider services)
{
    public const int MaxSegments = 20_000;
    public const int MaxSpeakers = 16;
    private const int MaxTextLength = 4000;
    private const int SampleRate = 16000;
    private const int MaxSampleBytes = SampleRate * 2 * 30;
    private const int MinSampleBytes = SampleRate * 2 / 2;

    /// <returns>The updated meeting, null when it isn't the member's, or an error to show.</returns>
    public async Task<(Meeting? Meeting, string? Error)> ApplyAsync(string memberId, string meetingId, MeetingFinalTranscript transcript, CancellationToken cancellationToken)
    {
        if (await meetings.GetAsync(memberId, meetingId, cancellationToken).ConfigureAwait(false) is not { } meeting
            || await members.GetAsync(memberId, cancellationToken).ConfigureAwait(false) is not { } member)
        {
            return (null, null);
        }
        if (Validate(transcript) is { } error)
        {
            return (meeting, error);
        }

        var order = transcript.Segments.OrderBy(s => s.Start).Select(s => s.SpeakerId).Distinct(StringComparer.Ordinal).ToList();
        var named = await RecognizeAsync(transcript.Speakers, cancellationToken).ConfigureAwait(false);
        var unnamed = 0;
        meeting.Speakers = [.. order.Select(id => named.TryGetValue(id, out var profile)
            ? new MeetingSpeaker { Id = id, Label = profile.Name, ProfileId = profile.Id }
            : new MeetingSpeaker { Id = id, Label = $"Speaker {++unnamed}" })];
        meeting.Segments = [.. transcript.Segments
            .Where(s => !string.IsNullOrWhiteSpace(s.Text))
            .OrderBy(s => s.Start)
            .Select(s => new MeetingSegment(s.Start, s.End, s.SpeakerId, s.Text.Trim()))];
        meeting.Transcription = transcript.Engine;
        meeting.Notes = await notes.WriteAsync(member, meeting).ConfigureAwait(false);
        await meetings.SaveAsync(meeting, cancellationToken).ConfigureAwait(false);
        return (meeting, null);
    }

    private static string? Validate(MeetingFinalTranscript transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript.Engine) || transcript.Engine.Length > 64)
        {
            return "Name the engine that produced the transcript.";
        }
        if (transcript.Segments is null || transcript.Segments.Count > MaxSegments
            || transcript.Segments.Any(s => s.End < s.Start || s.Start < 0 || string.IsNullOrEmpty(s.SpeakerId) || s.SpeakerId.Length > 64 || (s.Text?.Length ?? 0) > MaxTextLength))
        {
            return $"Send at most {MaxSegments} segments, each with a speaker and start before end.";
        }
        var speakerIds = transcript.Segments.Select(s => s.SpeakerId).Distinct(StringComparer.Ordinal).Count();
        if (speakerIds > MaxSpeakers || (transcript.Speakers?.Count ?? 0) > MaxSpeakers)
        {
            return $"A meeting can have at most {MaxSpeakers} speakers.";
        }
        return null;
    }

    private async Task<Dictionary<string, SpeakerProfile>> RecognizeAsync(IReadOnlyList<MeetingFinalSpeaker>? speakers, CancellationToken cancellationToken)
    {
        var named = new Dictionary<string, SpeakerProfile>(StringComparer.Ordinal);
        if (services.GetService<IDiarizationEngine>() is not { IsReady: true } voices || speakers is null)
        {
            return named;
        }

        var household = (await profiles.GetEnrolledProfilesAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => !p.IsProvisional && p.AverageEmbedding.Length > 0)
            .ToList();
        var threshold = diarization.CurrentValue.SpeakerThreshold;
        var candidates = new List<(string SpeakerId, SpeakerProfile Profile, float Similarity)>();
        foreach (var speaker in speakers)
        {
            if (Decode(speaker.VoiceSample) is not { } samples)
            {
                continue;
            }
            var embedding = voices.ExtractEmbedding(samples, SampleRate);
            foreach (var profile in household.Where(p => p.AverageEmbedding.Length == embedding.Vector.Length))
            {
                var similarity = embedding.CosineSimilarity(new SpeakerEmbedding { Vector = profile.AverageEmbedding });
                if (similarity >= threshold)
                {
                    candidates.Add((speaker.Id, profile, similarity));
                }
            }
        }

        // Closest pairs first, so one voice names one speaker.
        foreach (var (speakerId, profile, _) in candidates.OrderByDescending(c => c.Similarity))
        {
            if (!named.ContainsKey(speakerId) && named.Values.All(p => p.Id != profile.Id))
            {
                named[speakerId] = profile;
            }
        }
        return named;
    }

    private static float[]? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64) || base64.Length > (MaxSampleBytes + 2) / 3 * 4)
        {
            return null;
        }
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
        if (bytes.Length < MinSampleBytes)
        {
            return null;
        }
        var samples = new float[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        }
        return samples;
    }
}
