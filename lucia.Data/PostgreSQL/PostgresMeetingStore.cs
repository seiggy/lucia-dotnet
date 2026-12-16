using System.Text.Json;
using System.Text.Json.Serialization;
using lucia.Agents.Abstractions;
using lucia.Agents.Meetings;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace lucia.Data.PostgreSQL;

/// <summary>
/// PostgreSQL-backed meetings. One JSONB row per meeting plus a lowercase search column.
/// </summary>
public sealed class PostgresMeetingStore(
    [FromKeyedServices(PostgresDbNames.Config)] PostgresConnectionFactory connectionFactory) : IMeetingStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task SaveAsync(Meeting meeting, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(meeting);
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO public.meetings (id, member_id, started_at, account, search_text, data)
            VALUES (@id, @memberId, @startedAt, @account, @searchText, @data)
            ON CONFLICT (id) DO UPDATE SET
                started_at = EXCLUDED.started_at,
                account = EXCLUDED.account,
                search_text = EXCLUDED.search_text,
                data = EXCLUDED.data
            WHERE public.meetings.member_id = EXCLUDED.member_id;
            """;
        cmd.Parameters.AddWithValue("id", meeting.Id);
        cmd.Parameters.AddWithValue("memberId", meeting.MemberId);
        cmd.Parameters.AddWithValue("startedAt", meeting.StartedAt.ToUniversalTime());
        cmd.Parameters.Add(new NpgsqlParameter("account", NpgsqlDbType.Text) { Value = (object?)meeting.Account?.Trim().ToLowerInvariant() ?? DBNull.Value });
        cmd.Parameters.AddWithValue("searchText", MeetingSearchText.For(meeting));
        cmd.Parameters.Add(new NpgsqlParameter("data", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(meeting, JsonOptions) });
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Meeting?> GetAsync(string memberId, string meetingId, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT data::text FROM public.meetings WHERE id = @id AND member_id = @memberId;";
        cmd.Parameters.AddWithValue("id", meetingId);
        cmd.Parameters.AddWithValue("memberId", memberId);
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
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT data::text FROM public.meetings
            WHERE member_id = @memberId
              AND (@account::text IS NULL OR account = @account)
              AND (@query::text IS NULL OR search_text LIKE @query ESCAPE '\')
            ORDER BY started_at DESC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("memberId", memberId);
        cmd.Parameters.Add(new NpgsqlParameter("account", NpgsqlDbType.Text) { Value = string.IsNullOrWhiteSpace(account) ? DBNull.Value : account.Trim().ToLowerInvariant() });
        cmd.Parameters.Add(new NpgsqlParameter("query", NpgsqlDbType.Text) { Value = string.IsNullOrWhiteSpace(query) ? DBNull.Value : MeetingSearchText.LikePattern(query) });
        cmd.Parameters.AddWithValue("limit", limit);

        var meetings = new List<Meeting>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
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
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM public.meetings WHERE id = @id AND member_id = @memberId;";
        cmd.Parameters.AddWithValue("id", meetingId);
        cmd.Parameters.AddWithValue("memberId", memberId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }
}
