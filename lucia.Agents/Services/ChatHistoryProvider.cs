using System.Linq;

using lucia.Agents.Abstractions;
using lucia.Agents.Models;

namespace lucia.Agents.Services;

/// <summary>
/// Stores and retrieves recent per-user conversation turns from <see cref="IMemoryStore"/>.
/// </summary>
public sealed class ChatHistoryProvider
{
    /// <summary>
    /// Prefix used for stored chat history keys.
    /// </summary>
    public const string ChatHistoryKeyPrefix = "chat_history:";

    private static readonly TimeSpan ChatHistoryTtl = TimeSpan.FromDays(7);
    private const int MaxConversationIdLength = 128;
    private const string UserLabel = "User: ";
    private const string AssistantLabel = "Assistant: ";

    private readonly IMemoryStore _memoryStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatHistoryProvider"/> class.
    /// </summary>
    public ChatHistoryProvider(IMemoryStore memoryStore)
    {
        _memoryStore = memoryStore;
    }

    /// <summary>
    /// Appends a conversation turn for a user, tagged with its conversation when known.
    /// </summary>
    public async Task AppendTurnAsync(string userId, string userMessage, string assistantResponse, string? conversationId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        var key = $"{ChatHistoryKeyPrefix}{DateTime.UtcNow.Ticks:D19}:{Guid.NewGuid():N}";
        if (!string.IsNullOrWhiteSpace(conversationId) && conversationId.Length <= MaxConversationIdLength)
        {
            key += $":{Uri.EscapeDataString(conversationId)}";
        }
        // The user's words stay on one line so the "Assistant:" separator is unambiguous; the
        // reply keeps its line breaks so Markdown (lists, tables) survives a reload.
        var value = $"{UserLabel}{Sanitize(userMessage)}\n{AssistantLabel}{(assistantResponse ?? string.Empty).Trim().ReplaceLineEndings("\n")}";

        await _memoryStore.StoreAsync(userId, key, value, ChatHistoryTtl, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Hides a conversation from the member's session list. The marker shares the chat history
    /// key space (so it is never treated as a personal memory) and expires with the history.
    /// </summary>
    public Task ArchiveAsync(string userId, string conversationId, CancellationToken ct = default) =>
        _memoryStore.StoreAsync(userId, ArchiveKey(conversationId), "archived", ChatHistoryTtl, ct);

    public Task UnarchiveAsync(string userId, string conversationId, CancellationToken ct = default) =>
        _memoryStore.DeleteAsync(userId, ArchiveKey(conversationId), ct);

    public async Task<IReadOnlySet<string>> GetArchivedAsync(string userId, CancellationToken ct = default)
    {
        var markers = await _memoryStore.SearchAsync(userId, ArchiveKeyPrefix, 500, ct).ConfigureAwait(false);
        return markers
            .Where(entry => entry.Key.StartsWith(ArchiveKeyPrefix, StringComparison.Ordinal))
            .Select(entry => Uri.UnescapeDataString(entry.Key[ArchiveKeyPrefix.Length..]))
            .ToHashSet(StringComparer.Ordinal);
    }

    private const string ArchiveKeyPrefix = "chat_history_archive:";

    private static string ArchiveKey(string conversationId) => ArchiveKeyPrefix + Uri.EscapeDataString(conversationId);

    /// <summary>
    /// Gets up to <paramref name="limit"/> stored turns for a user in chronological order.
    /// </summary>
    public async Task<IReadOnlyList<ChatHistoryTurn>> GetTurnsAsync(string userId, int limit = 200, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || limit <= 0)
        {
            return [];
        }

        var memories = await _memoryStore.SearchAsync(userId, ChatHistoryKeyPrefix, limit, ct).ConfigureAwait(false);
        return memories
            .Where(entry => entry.Key.StartsWith(ChatHistoryKeyPrefix, StringComparison.Ordinal))
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(ToTurn)
            .ToList();
    }

    private static ChatHistoryTurn ToTurn(MemoryEntry entry)
    {
        // Key: chat_history:{ticks}:{guid}[:{escaped conversation ID}]
        var parts = entry.Key[ChatHistoryKeyPrefix.Length..].Split(':');
        var conversationId = parts.Length > 2 ? Uri.UnescapeDataString(parts[2]) : null;
        var value = entry.Value;
        var separator = value.IndexOf("\n" + AssistantLabel, StringComparison.Ordinal);
        var user = separator < 0 ? value : value[..separator].TrimEnd('\r');
        var assistant = separator < 0 ? string.Empty : value[(separator + 1 + AssistantLabel.Length)..];
        if (user.StartsWith(UserLabel, StringComparison.Ordinal))
        {
            user = user[UserLabel.Length..];
        }

        return new ChatHistoryTurn(conversationId, user, assistant, entry.CreatedAt);
    }

    /// <summary>
    /// Gets the latest turns of one conversation in chronological order, formatted like
    /// <see cref="GetRecentHistoryAsync"/>. Other conversations are left out.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetConversationHistoryAsync(string userId, string conversationId, int maxTurns = 10, CancellationToken ct = default)
    {
        var turns = await GetTurnsAsync(userId, ct: ct).ConfigureAwait(false);
        return turns
            .Where(turn => turn.ConversationId == conversationId)
            .TakeLast(maxTurns)
            .Select(turn => $"{UserLabel}{turn.UserMessage}{Environment.NewLine}{AssistantLabel}{turn.AssistantResponse}")
            .ToList();
    }

    /// <summary>
    /// Gets recent conversation turns for a user in chronological order.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetRecentHistoryAsync(string userId, int maxTurns = 10, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || maxTurns <= 0)
        {
            return [];
        }

        // Use SearchAsync with prefix query and limit to avoid loading all user memories
        var memories = await _memoryStore.SearchAsync(userId, ChatHistoryKeyPrefix, maxTurns, ct).ConfigureAwait(false);
        return memories
            .OrderByDescending(entry => entry.CreatedAt)
            .Take(maxTurns)
            .OrderBy(entry => entry.CreatedAt)
            .Select(entry => entry.Value)
            .ToList();
    }

    private static string Sanitize(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.ReplaceLineEndings(" ").Trim();
    }
}
