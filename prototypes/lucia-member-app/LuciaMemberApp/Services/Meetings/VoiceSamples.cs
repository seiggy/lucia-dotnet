namespace LuciaMemberApp.Services.Meetings;

/// <summary>
/// Picks up to 20 seconds of each speaker's longest turns from the recording as 16 kHz PCM16,
/// so Lucia can compare it with enrolled household voices. Short turns are skipped: they're
/// often interruptions with someone else's voice in them.
/// </summary>
public static class VoiceSamples
{
    private const double MaxSeconds = 20;
    private const double MinTurnSeconds = 1.5;

    public static Dictionary<string, string> From(string wavPath, IReadOnlyList<FinalSegment> segments)
    {
        var samples = new Dictionary<string, string>(StringComparer.Ordinal);
        using var file = File.OpenRead(wavPath);
        foreach (var speaker in segments.GroupBy(s => s.SpeakerId))
        {
            using var pcm = new MemoryStream();
            var collected = 0.0;
            foreach (var turn in speaker.Where(t => t.End - t.Start >= MinTurnSeconds).OrderByDescending(t => t.End - t.Start))
            {
                var seconds = Math.Min(turn.End - turn.Start, MaxSeconds - collected);
                var offset = 44 + (long)(turn.Start * MeetingRecording.SampleRate) * 2;
                var length = (int)(seconds * MeetingRecording.SampleRate) * 2;
                if (offset + length > file.Length)
                {
                    continue;
                }
                var buffer = new byte[length];
                file.Position = offset;
                file.ReadExactly(buffer);
                pcm.Write(buffer);
                collected += seconds;
                if (collected >= MaxSeconds)
                {
                    break;
                }
            }
            if (pcm.Length > 0)
            {
                samples[speaker.Key] = Convert.ToBase64String(pcm.ToArray());
            }
        }
        return samples;
    }
}
