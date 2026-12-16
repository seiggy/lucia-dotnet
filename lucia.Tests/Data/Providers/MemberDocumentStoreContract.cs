using lucia.Agents.Abstractions;

namespace lucia.Tests.Data.Providers;

public abstract class MemberDocumentStoreContract
{
    protected abstract Task<StoreScope<IMemberDocumentStore>> CreateAsync();

    private static MemberDocument Doc(string id, string owner, bool shared = false, string data = "{}", string collection = "agents") =>
        new(collection, id, owner, shared, new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero), data);

    [Fact]
    public async Task Documents_ArePrivateUnlessShared_AndOnlyTheirOwnerChangesThem()
    {
        await using var scope = await CreateAsync();
        var store = scope.Store;
        await store.SaveAsync(Doc("a1", "alex", data: """{"name":"Chef"}"""));
        await store.SaveAsync(Doc("a2", "alex", shared: true));
        await store.SaveAsync(Doc("s1", "sam"));
        await store.SaveAsync(Doc("s2", "sam", shared: true));
        await store.SaveAsync(Doc("x1", "alex", collection: "automations"));

        Assert.Equal(["a1", "a2", "s2"], (await store.ListAsync("agents", "alex", includeShared: true)).Select(d => d.Id).Order());
        Assert.Equal(["a1", "a2"], (await store.ListAsync("agents", "alex", includeShared: false)).Select(d => d.Id).Order());
        Assert.Equal(["a1", "a2", "s1", "s2"], (await store.ListAsync("agents", null, includeShared: false)).Select(d => d.Id).Order());
        Assert.Equal("""{"name":"Chef"}""", (await store.GetAsync("agents", "a1"))!.Data.Replace(" ", ""));

        // Sam can't overwrite or delete Alex's item, even by reusing its id.
        await store.SaveAsync(Doc("a1", "sam", data: """{"name":"Hijacked"}"""));
        Assert.False(await store.DeleteAsync("agents", "sam", "a1"));
        var kept = (await store.GetAsync("agents", "a1"))!;
        Assert.Equal("alex", kept.OwnerId);
        Assert.Contains("Chef", kept.Data);

        await store.SaveAsync(Doc("a1", "alex", shared: true, data: """{"name":"Chef 2"}"""));
        Assert.True((await store.GetAsync("agents", "a1"))!.Shared);
        Assert.True(await store.DeleteAsync("agents", "alex", "a1"));
        Assert.Null(await store.GetAsync("agents", "a1"));
    }
}
