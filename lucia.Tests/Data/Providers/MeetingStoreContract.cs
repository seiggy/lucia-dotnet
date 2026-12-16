using lucia.Agents.Abstractions;
using lucia.Agents.Meetings;

namespace lucia.Tests.Data.Providers;

public abstract class MeetingStoreContract
{
    protected abstract Task<StoreScope<IMeetingStore>> CreateAsync();

    private static Meeting Meeting(string id, string member, string title, string? account, DateTime started, string said) => new()
    {
        Id = id,
        MemberId = member,
        Title = title,
        Account = account,
        StartedAt = started,
        Status = MeetingStatus.Completed,
        Speakers = [new MeetingSpeaker { Id = "s1", Label = "Speaker 1" }],
        Segments = [new MeetingSegment(0, 3.5, "s1", said)],
        Notes = new MeetingNotes("Agreed on a 50% discount.", ["Discount approved"], [new MeetingNextStep("Send the contract", "Alex", "Friday")]),
    };

    [Fact]
    public async Task Meetings_AreSearchableAndPrivateToTheirMember()
    {
        await using var scope = await CreateAsync();
        var store = scope.Store;
        var day = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);
        await store.SaveAsync(Meeting("m1", "alex", "Renewal call", "Contoso", day, "Let's talk 100% about pricing_tiers."));
        await store.SaveAsync(Meeting("m2", "alex", "Standup", "Fabrikam", day.AddDays(1), "Nothing blocked."));
        await store.SaveAsync(Meeting("m3", "sam", "Contoso secrets", "Contoso", day, "Private."));

        Assert.Equal(["m2", "m1"], (await store.ListAsync("alex", null, null, 10)).Select(m => m.Id));
        Assert.Equal(["m1"], (await store.ListAsync("alex", null, "contoso", 10)).Select(m => m.Id));
        Assert.Equal(["m1"], (await store.ListAsync("alex", "PRICING_TIERS", null, 10)).Select(m => m.Id));
        Assert.Equal(["m1"], (await store.ListAsync("alex", "100%", null, 10)).Select(m => m.Id));
        Assert.Empty(await store.ListAsync("alex", "100_", null, 10));
        Assert.Equal(["m1", "m2"], (await store.ListAsync("alex", "send the contract", null, 10)).Select(m => m.Id).Order());
        Assert.Null(await store.GetAsync("alex", "m3"));

        var loaded = (await store.GetAsync("alex", "m1"))!;
        Assert.Equal("Send the contract", Assert.Single(loaded.Notes!.NextSteps).Task);
        Assert.Equal(3.5, Assert.Single(loaded.Segments).End);

        loaded.Title = "Contoso renewal";
        await store.SaveAsync(loaded);
        Assert.Equal("Contoso renewal", (await store.GetAsync("alex", "m1"))!.Title);

        Assert.False(await store.DeleteAsync("sam", "m1"));
        Assert.True(await store.DeleteAsync("alex", "m1"));
        Assert.Null(await store.GetAsync("alex", "m1"));
    }

    [Fact]
    public async Task AnotherMember_CannotOverwriteAMeeting()
    {
        await using var scope = await CreateAsync();
        var store = scope.Store;
        var day = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);
        await store.SaveAsync(Meeting("m1", "alex", "Renewal call", "Contoso", day, "Hello."));

        await store.SaveAsync(Meeting("m1", "sam", "Hijacked", null, day, "Mine now."));

        Assert.Equal("Renewal call", (await store.GetAsync("alex", "m1"))!.Title);
        Assert.Null(await store.GetAsync("sam", "m1"));
    }
}
