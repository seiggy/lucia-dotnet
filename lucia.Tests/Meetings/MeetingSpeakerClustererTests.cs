using lucia.AgentHost.Meetings;
using lucia.Wyoming.Diarization;

namespace lucia.Tests.Meetings;

public sealed class MeetingSpeakerClustererTests
{
    private static SpeakerEmbedding Voice(params float[] vector) => new() { Vector = vector };

    private static SpeakerProfile Profile(string id, string name, params float[] vector) =>
        new() { Id = id, Name = name, AverageEmbedding = vector };

    [Fact]
    public void EnrolledVoices_AreNamed_AndUnknownVoicesGetNumberedSpeakers()
    {
        var clusterer = new MeetingSpeakerClusterer([Profile("p-alex", "Alex", 1, 0, 0)], threshold: 0.8f);

        var alex = clusterer.Assign(Voice(0.99f, 0.05f, 0));
        var first = clusterer.Assign(Voice(0, 1, 0));
        var second = clusterer.Assign(Voice(0, 0, 1));
        var firstAgain = clusterer.Assign(Voice(0.05f, 0.98f, 0.02f));
        var alexAgain = clusterer.Assign(Voice(0.97f, 0, 0.1f));

        Assert.Equal("Alex", alex.Label);
        Assert.Equal("p-alex", alex.ProfileId);
        Assert.Equal("Speaker 1", first.Label);
        Assert.Null(first.ProfileId);
        Assert.Equal("Speaker 2", second.Label);
        Assert.Same(first, firstAgain);
        Assert.Same(alex, alexAgain);
        Assert.Equal(3, clusterer.Speakers.Count);
    }

    [Fact]
    public void SegmentsTooShortToEmbed_KeepThePreviousSpeaker()
    {
        var clusterer = new MeetingSpeakerClusterer([], threshold: 0.8f);

        var opening = clusterer.Assign(null);
        var voice = clusterer.Assign(Voice(1, 0));
        var shortReply = clusterer.Assign(null);

        Assert.Equal("Speaker 1", opening.Label);
        Assert.Same(opening, voice);
        Assert.Same(voice, shortReply);
        Assert.Single(clusterer.Speakers);
    }

    [Fact]
    public void ProfilesWithAnotherEmbeddingSize_AreIgnored()
    {
        var clusterer = new MeetingSpeakerClusterer([Profile("old", "Old model", 1, 0, 0, 0)], threshold: 0.5f);

        Assert.Equal("Speaker 1", clusterer.Assign(Voice(1, 0, 0)).Label);
    }
}
