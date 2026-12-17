using System.Text.Json;
using lucia.Agents.Abstractions;

namespace lucia.AgentHost.DeviceTools;

/// <summary>Hibernated device runs, kept in the member document store until they finish.</summary>
public sealed class HibernatedRunStore(IMemberDocumentStore store)
{
    private const string Collection = "hibernated-runs";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task SaveAsync(HibernatedRun run, CancellationToken ct = default) =>
        store.SaveAsync(new MemberDocument(Collection, run.RunId, run.Recipe.MemberId, false, run.At, JsonSerializer.Serialize(run, Json)), ct);

    /// <summary>The member's hibernated run; null when there's none or it's someone else's.</summary>
    public async Task<HibernatedRun?> GetAsync(string memberId, string runId, CancellationToken ct = default) =>
        await store.GetAsync(Collection, runId, ct).ConfigureAwait(false) is { } doc && doc.OwnerId == memberId
            ? JsonSerializer.Deserialize<HibernatedRun>(doc.Data, Json)
            : null;

    public async Task<IReadOnlyList<HibernatedRun>> ListAsync(string memberId, CancellationToken ct = default) =>
        [.. (await store.ListAsync(Collection, memberId, includeShared: false, ct).ConfigureAwait(false))
            .Select(doc => JsonSerializer.Deserialize<HibernatedRun>(doc.Data, Json)!)];

    public Task<bool> DeleteAsync(string memberId, string runId, CancellationToken ct = default) =>
        store.DeleteAsync(Collection, memberId, runId, ct);
}
