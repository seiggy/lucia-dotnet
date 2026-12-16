using lucia.Agents.Meetings;

namespace lucia.Agents.Abstractions;

/// <summary>
/// Meetings, always read and written for their owning member.
/// </summary>
public interface IMeetingStore
{
    /// <summary>Creates or replaces the meeting.</summary>
    Task SaveAsync(Meeting meeting, CancellationToken cancellationToken = default);

    Task<Meeting?> GetAsync(string memberId, string meetingId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The member's meetings, newest first. <paramref name="query"/> matches title, account, notes,
    /// and transcript (case-insensitive text); <paramref name="account"/> matches the account exactly,
    /// ignoring case.
    /// </summary>
    Task<IReadOnlyList<Meeting>> ListAsync(
        string memberId,
        string? query,
        string? account,
        int limit,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string memberId, string meetingId, CancellationToken cancellationToken = default);
}
