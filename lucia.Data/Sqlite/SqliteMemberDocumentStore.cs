using lucia.Agents.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace lucia.Data.Sqlite;

/// <summary>SQLite-backed member documents: one JSON row per item, keyed by collection and id.</summary>
public sealed class SqliteMemberDocumentStore(
    [FromKeyedServices(SqliteDbNames.Config)] SqliteConnectionFactory connectionFactory) : IMemberDocumentStore
{
    public async Task SaveAsync(MemberDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO member_documents (collection, id, owner_id, shared, updated_at, data)
            VALUES (@collection, @id, @owner, @shared, @updatedAt, @data)
            ON CONFLICT(collection, id) DO UPDATE SET
                shared = excluded.shared,
                updated_at = excluded.updated_at,
                data = excluded.data
            WHERE member_documents.owner_id = excluded.owner_id;
            """;
        cmd.Parameters.AddWithValue("@collection", document.Collection);
        cmd.Parameters.AddWithValue("@id", document.Id);
        cmd.Parameters.AddWithValue("@owner", document.OwnerId);
        cmd.Parameters.AddWithValue("@shared", document.Shared ? 1 : 0);
        cmd.Parameters.AddWithValue("@updatedAt", document.UpdatedAt.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("@data", document.Data);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<MemberDocument?> GetAsync(string collection, string id, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT collection, id, owner_id, shared, updated_at, data FROM member_documents WHERE collection = @collection AND id = @id;";
        cmd.Parameters.AddWithValue("@collection", collection);
        cmd.Parameters.AddWithValue("@id", id);
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<MemberDocument>> ListAsync(string collection, string? ownerId, bool includeShared, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT collection, id, owner_id, shared, updated_at, data FROM member_documents
            WHERE collection = @collection AND (@owner IS NULL OR owner_id = @owner OR (@includeShared = 1 AND shared = 1))
            ORDER BY updated_at DESC;
            """;
        cmd.Parameters.AddWithValue("@collection", collection);
        cmd.Parameters.AddWithValue("@owner", (object?)ownerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@includeShared", includeShared ? 1 : 0);
        var documents = new List<MemberDocument>();
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            documents.Add(Read(reader));
        }
        return documents;
    }

    public async Task<bool> DeleteAsync(string collection, string ownerId, string id, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM member_documents WHERE collection = @collection AND id = @id AND owner_id = @owner;";
        cmd.Parameters.AddWithValue("@collection", collection);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@owner", ownerId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private static MemberDocument Read(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3) == 1,
        DateTimeOffset.Parse(reader.GetString(4), System.Globalization.CultureInfo.InvariantCulture), reader.GetString(5));
}
