using System.Text.Json;
using System.Text.Json.Serialization;
using lucia.Agents.Abstractions;
using lucia.Agents.Meetings;
using Microsoft.Extensions.DependencyInjection;

namespace lucia.Data.Sqlite;

/// <summary>
/// SQLite-backed meetings. One JSON row per meeting plus a lowercase search column.
/// </summary>
public sealed class SqliteMeetingStore(
    [FromKeyedServices(SqliteDbNames.Config)] SqliteConnectionFactory connectionFactory) : IMeetingStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task SaveAsync(Meeting meeting, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(meeting);
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO meetings (id, member_id, started_at, account, search_text, data)
            VALUES (@id, @memberId, @startedAt, @account, @searchText, @data)
            ON CONFLICT(id) DO UPDATE SET
                started_at = excluded.started_at,
                account = excluded.account,
                search_text = excluded.search_text,
                data = excluded.data
            WHERE meetings.member_id = excluded.member_id;
            """;
        cmd.Parameters.AddWithValue("@id", meeting.Id);
        cmd.Parameters.AddWithValue("@memberId", meeting.MemberId);
        cmd.Parameters.AddWithValue("@startedAt", meeting.StartedAt.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("@account", (object?)meeting.Account?.Trim().ToLowerInvariant() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@searchText", MeetingSearchText.For(meeting));
        cmd.Parameters.AddWithValue("@data", JsonSerializer.Serialize(meeting, JsonOptions));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Meeting?> GetAsync(string memberId, string meetingId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT data FROM meetings WHERE id = @id AND member_id = @memberId;";
        cmd.Parameters.AddWithValue("@id", meetingId);
        cmd.Parameters.AddWithValue("@memberId", memberId);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string json
            ? JsonSerializer.Deserialize<Meeting>(json, JsonOptions)
            : null;
    }

    public async Task<IReadOnlyList<Meeting>> ListAsync(
        string memberId,
        string? query,
        string? account,
        int limit,
        CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT data FROM meetings
            WHERE member_id = @memberId
              AND (@account IS NULL OR account = @account)
              AND (@query IS NULL OR search_text LIKE @query ESCAPE '\')
            ORDER BY started_at DESC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("@memberId", memberId);
        cmd.Parameters.AddWithValue("@account", string.IsNullOrWhiteSpace(account) ? DBNull.Value : account.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@query", string.IsNullOrWhiteSpace(query) ? DBNull.Value : MeetingSearchText.LikePattern(query));
        cmd.Parameters.AddWithValue("@limit", limit);

        var meetings = new List<Meeting>();
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (JsonSerializer.Deserialize<Meeting>(reader.GetString(0), JsonOptions) is { } meeting)
            {
                meetings.Add(meeting);
            }
        }
        return meetings;
    }

    public async Task<bool> DeleteAsync(string memberId, string meetingId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM meetings WHERE id = @id AND member_id = @memberId;";
        cmd.Parameters.AddWithValue("@id", meetingId);
        cmd.Parameters.AddWithValue("@memberId", memberId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }
}
