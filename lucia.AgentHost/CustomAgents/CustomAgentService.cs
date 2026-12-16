using System.Text.Json;
using lucia.Agents.Abstractions;

namespace lucia.AgentHost.CustomAgents;

/// <summary>
/// Members' custom agents, kept in the member document store. A member lists and uses their
/// own agents plus the family's shared ones; only an agent's owner can change or delete it.
/// Chats remember which agent they use, so every device continues them the same way.
/// </summary>
public sealed class CustomAgentService(IMemberDocumentStore store, TimeProvider time)
{
    public const string Collection = "custom-agents";
    private const string ConversationCollection = "conversation-agents";
    public const int MaxInstructions = 8_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<CustomAgent>> ListAsync(string memberId, CancellationToken ct = default) =>
        [.. (await store.ListAsync(Collection, memberId, includeShared: true, ct).ConfigureAwait(false))
            .Select(Read).OfType<CustomAgent>().OrderBy(a => a.OwnerId != memberId).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The agent if the member owns it or it's shared with the family.</summary>
    public async Task<CustomAgent?> FindUsableAsync(string memberId, string id, CancellationToken ct = default) =>
        await store.GetAsync(Collection, id, ct).ConfigureAwait(false) is { } doc && (doc.OwnerId == memberId || doc.Shared) ? Read(doc) : null;

    public async Task<CustomAgent> CreateAsync(string memberId, string? memberName, CustomAgentRequest request, CancellationToken ct = default)
    {
        var agent = Build(Guid.NewGuid().ToString("N"), memberId, memberName, request);
        await SaveAsync(agent, ct).ConfigureAwait(false);
        return agent;
    }

    /// <summary>Changes the member's own agent; null when it isn't theirs.</summary>
    public async Task<CustomAgent?> UpdateAsync(string memberId, string id, CustomAgentRequest request, string? memberName = null, CancellationToken ct = default)
    {
        if (await store.GetAsync(Collection, id, ct).ConfigureAwait(false) is not { } existing || existing.OwnerId != memberId)
        {
            return null;
        }
        var agent = Build(id, memberId, memberName ?? Read(existing)?.OwnerName, request);
        await SaveAsync(agent, ct).ConfigureAwait(false);
        return agent;
    }

    public Task<bool> DeleteAsync(string memberId, string id, CancellationToken ct = default) =>
        store.DeleteAsync(Collection, memberId, id, ct);

    /// <summary>Records which agent a chat uses, so the member's other devices continue it with the same one.</summary>
    public Task BindConversationAsync(string memberId, string conversationId, string agentId, CancellationToken ct = default) =>
        store.SaveAsync(new MemberDocument(ConversationCollection, $"{memberId}:{conversationId}", memberId, false, time.GetUtcNow(),
            JsonSerializer.Serialize(new { agentId }, Json)), ct);

    public async Task<string?> AgentForConversationAsync(string memberId, string conversationId, CancellationToken ct = default) =>
        await store.GetAsync(ConversationCollection, $"{memberId}:{conversationId}", ct).ConfigureAwait(false) is { } doc && doc.OwnerId == memberId
            && JsonDocument.Parse(doc.Data).RootElement.TryGetProperty("agentId", out var id) ? id.GetString() : null;

    /// <summary>Each of the member's chats that uses an agent, with that agent's id.</summary>
    public async Task<IReadOnlyDictionary<string, string>> AgentsByConversationAsync(string memberId, CancellationToken ct = default)
    {
        var prefix = memberId + ":";
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var doc in await store.ListAsync(ConversationCollection, memberId, includeShared: false, ct).ConfigureAwait(false))
        {
            if (doc.Id.StartsWith(prefix, StringComparison.Ordinal) && JsonDocument.Parse(doc.Data).RootElement.TryGetProperty("agentId", out var id) && id.GetString() is { } agentId)
            {
                bindings[doc.Id[prefix.Length..]] = agentId;
            }
        }
        return bindings;
    }

    private CustomAgent Build(string id, string memberId, string? memberName, CustomAgentRequest request)
    {
        var name = request.Name.Trim();
        var instructions = request.Instructions.Trim();
        if (name.Length is 0 or > 60)
        {
            throw new ArgumentException("Give the agent a name of up to 60 characters.");
        }
        if (instructions.Length == 0 || instructions.Length > MaxInstructions)
        {
            throw new ArgumentException($"Give the agent instructions of up to {MaxInstructions:N0} characters.");
        }
        return new CustomAgent
        {
            Id = id,
            OwnerId = memberId,
            OwnerName = memberName,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim()[..Math.Min(request.Description.Trim().Length, 200)],
            Instructions = instructions,
            ModelProviderId = string.IsNullOrWhiteSpace(request.ModelProviderId) ? null : request.ModelProviderId,
            ReasoningEffort = string.IsNullOrWhiteSpace(request.ReasoningEffort) ? null : request.ReasoningEffort,
            Shared = request.Shared,
            UpdatedAt = time.GetUtcNow(),
        };
    }

    private Task SaveAsync(CustomAgent agent, CancellationToken ct) =>
        store.SaveAsync(new MemberDocument(Collection, agent.Id, agent.OwnerId, agent.Shared, agent.UpdatedAt, JsonSerializer.Serialize(agent, Json)), ct);

    private static CustomAgent? Read(MemberDocument doc)
    {
        try
        {
            return JsonSerializer.Deserialize<CustomAgent>(doc.Data, Json) is { } agent
                ? agent with { Id = doc.Id, OwnerId = doc.OwnerId, Shared = doc.Shared }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
