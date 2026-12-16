using System.Text.Json;
using lucia.Agents.Abstractions;

namespace lucia.AgentHost.DeviceTools;

/// <summary>
/// The web page each of a member's chats last opened in the app's browser, so the chat can reopen
/// it on any of their devices. Kept in the member document store; only the member sees their own.
/// </summary>
public sealed partial class ConversationPages(IMemberDocumentStore store, TimeProvider time, ILogger<ConversationPages> logger)
{
    private const string Collection = "conversation-pages";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task RememberAsync(string memberId, string conversationId, string url, CancellationToken ct = default) =>
        store.SaveAsync(new MemberDocument(Collection, $"{memberId}:{conversationId}", memberId, false, time.GetUtcNow(),
            JsonSerializer.Serialize(new { url = url.Length > 2_000 ? url[..2_000] : url }, Json)), ct);

    /// <summary>Remembers the page without holding up the run that opened it.</summary>
    public void Remember(string memberId, string conversationId, string url) =>
        _ = RememberAsync(memberId, conversationId, url).ContinueWith(
            t => LogFailed(logger, conversationId, t.Exception!), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <summary>Each of the member's chats that opened a page, with that page's address.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ByConversationAsync(string memberId, CancellationToken ct = default)
    {
        var prefix = memberId + ":";
        var pages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var doc in await store.ListAsync(Collection, memberId, includeShared: false, ct).ConfigureAwait(false))
        {
            if (doc.Id.StartsWith(prefix, StringComparison.Ordinal) && JsonDocument.Parse(doc.Data).RootElement.TryGetProperty("url", out var url) && url.GetString() is { } address)
            {
                pages[doc.Id[prefix.Length..]] = address;
            }
        }
        return pages;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't remember the page chat {ConversationId} opened")]
    private static partial void LogFailed(ILogger logger, string conversationId, Exception exception);
}
