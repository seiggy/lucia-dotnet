using lucia.AgentHost.Meetings;
using lucia.Agents.Meetings;
using lucia.Tests.TestDoubles;
using Microsoft.Extensions.AI;

namespace lucia.Tests.Meetings;

public sealed class MeetingNotesGeneratorTests
{
    private static Meeting Meeting(params MeetingSegment[] segments) => new()
    {
        Id = "m1",
        MemberId = "alex",
        Title = "Renewal call",
        Account = "Contoso",
        Speakers = [new MeetingSpeaker { Id = "s1", Label = "Alex", ProfileId = "p1" }, new MeetingSpeaker { Id = "s2", Label = "Speaker 1" }],
        Segments = [.. segments],
    };

    private static Func<StubChatClient.InvocationContext, ChatResponse> Reply(string text) =>
        _ => new ChatResponse(new ChatMessage(ChatRole.Assistant, text));

    [Fact]
    public async Task Notes_AreParsedFromTheModelsReply_AndTheTranscriptIsLabelled()
    {
        using var model = new StubChatClient([Reply("""
            Here you go:
            ```json
            {"summary":"Contoso agreed to renew.","outcomes":["Renewal approved"],"nextSteps":[{"task":"Send the contract","owner":"Alex","due":"Friday"},{"task":"  "}]}
            ```
            """)]);

        var notes = await MeetingNotesGenerator.GenerateAsync(model, Meeting(
            new MeetingSegment(0, 4, "s1", "Shall we renew?"),
            new MeetingSegment(65, 70, "s2", "Yes, send the contract.")), CancellationToken.None);

        Assert.Equal("Contoso agreed to renew.", notes.Summary);
        Assert.Equal(["Renewal approved"], notes.Outcomes);
        var step = Assert.Single(notes.NextSteps);
        Assert.Equal(("Send the contract", "Alex", "Friday"), (step.Task, step.Owner, step.Due));
        var prompt = string.Join("\n", model.CapturedMessages[0].Select(m => m.Text));
        Assert.Contains("[00:00] Alex: Shall we renew?", prompt);
        Assert.Contains("[01:05] Speaker 1: Yes, send the contract.", prompt);
        Assert.Contains("Contoso", prompt);
    }

    [Fact]
    public async Task AnUnreadableReply_KeepsTheMeeting_WithAnHonestSummary()
    {
        using var model = new StubChatClient([Reply("I can't do that.")]);

        var notes = await MeetingNotesGenerator.GenerateAsync(model, Meeting(new MeetingSegment(0, 4, "s1", "Hello.")), CancellationToken.None);

        Assert.Contains("couldn't write notes", notes.Summary);
        Assert.Empty(notes.Outcomes);
    }

    [Fact]
    public async Task AnEmptyMeeting_DoesNotCallTheModel()
    {
        using var model = new StubChatClient([]);

        var notes = await MeetingNotesGenerator.GenerateAsync(model, Meeting(), CancellationToken.None);

        Assert.Equal(0, model.InvocationCount);
        Assert.Contains("Nothing was transcribed", notes.Summary);
    }
}
