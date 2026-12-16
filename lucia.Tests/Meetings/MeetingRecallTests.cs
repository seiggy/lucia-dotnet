using FakeItEasy;
using lucia.Agents.Abstractions;
using lucia.Agents.Meetings;

namespace lucia.Tests.Meetings;

public sealed class MeetingRecallTests
{
    [Fact]
    public async Task Search_OnlyReadsTheBoundMembersMeetings_AndIncludesTheirNotes()
    {
        var store = A.Fake<IMeetingStore>();
        A.CallTo(() => store.ListAsync("alex", "contract", null, A<int>._, A<CancellationToken>._)).Returns(
        [
            new Meeting
            {
                Id = "m1",
                MemberId = "alex",
                Title = "Renewal call",
                Account = "Contoso",
                Speakers = [new MeetingSpeaker { Id = "s1", Label = "Jordan" }],
                Notes = new MeetingNotes("Contoso will renew.", ["Renewal agreed"], [new MeetingNextStep("Send the contract", "Jordan", null)]),
            },
        ]);

        var text = await new MeetingRecall(store, "alex").SearchAsync("contract");

        Assert.Contains("Renewal call", text);
        Assert.Contains("Account: Contoso", text);
        Assert.Contains("Next step: Send the contract (owner: Jordan)", text);
        A.CallTo(() => store.ListAsync(A<string>.That.Not.IsEqualTo("alex"), A<string?>._, A<string?>._, A<int>._, A<CancellationToken>._)).MustNotHaveHappened();
    }
}
