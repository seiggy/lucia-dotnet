using FakeItEasy;
using lucia.AgentHost.Meetings;
using lucia.Agents.Meetings;
using lucia.Wyoming.Diarization;
using lucia.Wyoming.Stt;
using lucia.Wyoming.Vad;

namespace lucia.Tests.Meetings;

public sealed class MeetingSessionTests
{
    private static readonly Dictionary<float, (string Text, float[] Voice)> Speech = new()
    {
        [0.1f] = ("Shall we renew?", [1, 0]),
        [0.2f] = ("Yes.", [1, 0]),
        [0.3f] = ("   ", [0, 1]),
        [0.4f] = ("I'll send the contract.", [0, 1]),
    };

    private static MarkerSttEngine Stt() => new(Speech.ToDictionary(p => p.Key, p => p.Value.Text));

    private static MarkerVoiceEngine Voices() => new(Speech.ToDictionary(p => p.Key, p => p.Value.Voice));

    [Fact]
    public async Task Speech_IsTranscribedAndLabelled_AsItArrives()
    {
        var vad = new ScriptedVadSession(
            MeetingAudio.Segment(0, 2, 0.1f),
            MeetingAudio.Segment(2.5, 0.5, 0.2f),
            MeetingAudio.Segment(4, 2, 0.3f),
            MeetingAudio.Segment(65, 3, 0.4f));
        var meeting = new Meeting { Id = "m1", MemberId = "alex", Title = "Renewal" };
        using var session = new MeetingSession(meeting, vad, Stt(), Voices(), new MeetingSpeakerClusterer([], 0.8f));

        // Two PCM16 samples: half scale positive and full scale negative.
        var first = await session.AcceptAsync(new byte[] { 0x00, 0x40, 0x00, 0x80 }, CancellationToken.None);
        var second = await session.AcceptAsync(new byte[] { 0, 0 }, CancellationToken.None);
        var silent = await session.AcceptAsync(new byte[] { 0, 0 }, CancellationToken.None);
        var last = await session.FlushAsync(CancellationToken.None);

        Assert.Equal([0.5f, -1f, 0f, 0f], vad.Heard);
        Assert.Equal("Shall we renew?", Assert.Single(first).Text);
        Assert.Equal(first[0].SpeakerId, Assert.Single(second).SpeakerId);
        Assert.Empty(silent);
        var reply = Assert.Single(last);
        Assert.Equal((65d, 68d), (reply.Start, reply.End));
        Assert.NotEqual(first[0].SpeakerId, reply.SpeakerId);
        Assert.Equal(3, meeting.Segments.Count);
        Assert.Equal(["Speaker 1", "Speaker 2"], meeting.Speakers.Select(s => s.Label));
    }
}
