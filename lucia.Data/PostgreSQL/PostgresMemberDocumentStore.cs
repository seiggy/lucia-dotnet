using lucia.Agents.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace lucia.Data.PostgreSQL;

/// <summary>PostgreSQL-backed member documents: one JSONB row per item, keyed by collection and id.</summary>
public sealed class PostgresMemberDocumentStore(
    [FromKeyedServices(PostgresDbNames.Config)] PostgresConnectionFactory connectionFactory) : IMemberDocumentStore
{
    public async Task SaveAsync(MemberDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO public.member_documents (collection, id, owner_id, shared, updated_at, data)
            VALUES (@collection, @id, @owner, @shared, @updatedAt, @data)
            ON CONFLICT (collection, id) DO UPDATE SET
                shared = EXCLUDED.shared,
                updated_at = EXCLUDED.updated_at,
                data = EXCLUDED.data
            WHERE public.member_documents.owner_id = EXCLUDED.owner_id;
            """;
        cmd.Parameters.AddWithValue("collection", document.Collection);
        cmd.Parameters.AddWithValue("id", document.Id);
        cmd.Parameters.AddWithValue("owner", document.OwnerId);
        cmd.Parameters.AddWithValue("shared", document.Shared);
        cmd.Parameters.AddWithValue("updatedAt", document.UpdatedAt.ToUniversalTime());
        cmd.Parameters.Add(new NpgsqlParameter("data", NpgsqlDbType.Jsonb) { Value = document.Data });
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<MemberDocument?> GetAsync(string collection, string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT collection, id, owner_id, shared, updated_at, data::text FROM public.member_documents WHERE collection = @collection AND id = @id;";
        cmd.Parameters.AddWithValue("collection", collection);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<MemberDocument>> ListAsync(string collection, string? ownerId, bool includeShared, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT collection, id, owner_id, shared, updated_at, data::text FROM public.member_documents
            WHERE collection = @collection AND (@owner::text IS NULL OR owner_id = @owner OR (@includeShared AND shared))
            ORDER BY updated_at DESC;
            """;
        cmd.Parameters.AddWithValue("collection", collection);
        cmd.Parameters.Add(new NpgsqlParameter("owner", NpgsqlDbType.Text) { Value = (object?)ownerId ?? DBNull.Value });
        cmd.Parameters.AddWithValue("includeShared", includeShared);
        var documents = new List<MemberDocument>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            documents.Add(Read(reader));
        }
        return documents;
    }

    public async Task<bool> DeleteAsync(string collection, string ownerId, string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await connectionFactory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM public.member_documents WHERE collection = @collection AND id = @id AND owner_id = @owner;";
        cmd.Parameters.AddWithValue("collection", collection);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("owner", ownerId);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    private static MemberDocument Read(NpgsqlDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3),
        new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)), reader.GetString(5));
}
