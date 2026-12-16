using System.Globalization;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace lucia.Data.Sqlite;

/// <summary>
/// Creates SQLite tables on startup across all three databases and tracks schema versions.
/// Runs migrations on luciaconfig, luciatraces, and luciatasks databases independently.
/// </summary>
public sealed class SqliteMigrationRunner : IHostedService
{
    private const int ConfigSchemaVersion = 6;
    private const int TracesSchemaVersion = 2;
    private const int TasksSchemaVersion = 2;

    private readonly SqliteConnectionFactory _configFactory;
    private readonly SqliteConnectionFactory _tracesFactory;
    private readonly SqliteConnectionFactory _tasksFactory;
    private readonly ILogger<SqliteMigrationRunner> _logger;
    private readonly string? _legacyPath;

    public SqliteMigrationRunner(
        [FromKeyedServices(SqliteDbNames.Config)] SqliteConnectionFactory configFactory,
        [FromKeyedServices(SqliteDbNames.Traces)] SqliteConnectionFactory tracesFactory,
        [FromKeyedServices(SqliteDbNames.Tasks)] SqliteConnectionFactory tasksFactory,
        ILogger<SqliteMigrationRunner> logger,
        string? legacyPath = null)
    {
        _configFactory = configFactory;
        _tracesFactory = tracesFactory;
        _tasksFactory = tasksFactory;
        _logger = logger;
        _legacyPath = legacyPath;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        MigrateDatabase(
            _configFactory,
            "config",
            ConfigSchemaVersion,
            ApplyConfigV1,
            ApplyConfigV2,
            ApplyConfigV3,
            ApplyConfigV4,
            ApplyConfigV5,
            ApplyConfigV6);
        MigrateDatabase(_tracesFactory, "traces", TracesSchemaVersion, ApplyTracesV1, ApplyTracesV2);
        MigrateDatabase(_tasksFactory, "tasks", TasksSchemaVersion, ApplyTasksV1, ApplyTasksV2);
        if (_legacyPath is not null)
        {
            SqliteDbNames.ArchiveLegacyDatabase(_legacyPath);
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static void EnsureCurrentTables(
        SqliteConnection connection,
        string databaseName)
    {
        switch (databaseName)
        {
            case SqliteDbNames.Config:
                ApplyConfigV1(connection);
                ApplyConfigV2(connection);
                ApplyConfigV3(connection);
                ApplyConfigV4(connection);
                ApplyConfigV5(connection);
                ApplyConfigV6(connection);
                break;
            case SqliteDbNames.Traces:
                ApplyTracesV1(connection);
                break;
            case SqliteDbNames.Tasks:
                ApplyTasksV1(connection);
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(databaseName),
                    databaseName,
                    "Unknown SQLite database name.");
        }
    }

    private void MigrateDatabase(
        SqliteConnectionFactory factory,
        string dbLabel,
        int targetVersion,
        params ReadOnlySpan<Action<SqliteConnection>> migrations)
    {
        using var connection = factory.CreateConnection();
        using var transaction = connection.BeginTransaction();

        try
        {
            EnsureSchemaVersionTable(connection);
            var currentVersion = GetSchemaVersion(connection);

            if (currentVersion < targetVersion)
            {
                _logger.LogInformation("Running SQLite [{DbLabel}] migrations from version {Current} to {Target}...",
                    dbLabel, currentVersion, targetVersion);

                for (var v = currentVersion; v < targetVersion && v < migrations.Length; v++)
                {
                    migrations[v](connection);
                }

                SetSchemaVersion(connection, targetVersion);
                transaction.Commit();
                _logger.LogInformation("SQLite [{DbLabel}] schema migrated to version {Version}.", dbLabel, targetVersion);
            }
            else
            {
                transaction.Commit();
                _logger.LogDebug("SQLite [{DbLabel}] schema is up to date at version {Version}.", dbLabel, currentVersion);
            }
        }
        catch (Exception ex)
        {
            transaction.Rollback();
            _logger.LogError(ex, "SQLite [{DbLabel}] migration failed.", dbLabel);
            throw;
        }
    }

    private static void EnsureSchemaVersionTable(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_version (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                version INTEGER NOT NULL,
                applied_at TEXT NOT NULL DEFAULT (datetime('now'))
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private static int GetSchemaVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT version FROM schema_version WHERE id = 1;";
        var result = cmd.ExecuteScalar();
        return result is long v ? (int)v : 0;
    }

    private static void SetSchemaVersion(SqliteConnection connection, int version)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO schema_version (id, version) VALUES (1, @version)
            ON CONFLICT(id) DO UPDATE SET version = @version, applied_at = datetime('now');
            """;
        cmd.Parameters.AddWithValue("@version", version);
        cmd.ExecuteNonQuery();
    }

    // ── luciaconfig database migrations ──────────────────────────────────────

    private static void ApplyConfigV1(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS configuration (
                key TEXT PRIMARY KEY,
                value TEXT,
                section TEXT,
                updated_at TEXT NOT NULL DEFAULT (datetime('now')),
                updated_by TEXT NOT NULL DEFAULT 'system',
                is_sensitive INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS api_keys (
                id TEXT PRIMARY KEY,
                key_hash TEXT NOT NULL UNIQUE,
                key_prefix TEXT NOT NULL,
                name TEXT NOT NULL,
                created_at TEXT NOT NULL DEFAULT (datetime('now')),
                last_used_at TEXT,
                expires_at TEXT,
                is_revoked INTEGER NOT NULL DEFAULT 0,
                revoked_at TEXT,
                scopes TEXT NOT NULL DEFAULT '["*"]'
            );
            CREATE INDEX IF NOT EXISTS idx_api_keys_hash ON api_keys(key_hash);
            CREATE INDEX IF NOT EXISTS idx_api_keys_revoked ON api_keys(is_revoked);
            CREATE TABLE IF NOT EXISTS model_providers (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL UNIQUE,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS agent_definitions (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL UNIQUE,
                enabled INTEGER NOT NULL DEFAULT 1,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS mcp_tool_servers (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL UNIQUE,
                enabled INTEGER NOT NULL DEFAULT 1,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS response_templates (
                id TEXT PRIMARY KEY,
                skill_id TEXT NOT NULL,
                action TEXT NOT NULL,
                data TEXT NOT NULL,
                UNIQUE(skill_id, action)
            );

            CREATE TABLE IF NOT EXISTS presence_sensor_mappings (
                id TEXT PRIMARY KEY,
                area_id TEXT,
                is_user_override INTEGER NOT NULL DEFAULT 0,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_presence_area ON presence_sensor_mappings(area_id);

            CREATE TABLE IF NOT EXISTS presence_config (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS plugin_repositories (
                id TEXT PRIMARY KEY,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS installed_plugins (
                id TEXT PRIMARY KEY,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS voice_transcripts (
                id TEXT PRIMARY KEY,
                session_id TEXT,
                timestamp TEXT NOT NULL,
                speaker_id TEXT,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_transcripts_session ON voice_transcripts(session_id);
            CREATE INDEX IF NOT EXISTS idx_transcripts_time ON voice_transcripts(timestamp DESC);
            CREATE INDEX IF NOT EXISTS idx_transcripts_speaker ON voice_transcripts(speaker_id);

            CREATE TABLE IF NOT EXISTS speaker_profiles (
                id TEXT PRIMARY KEY,
                is_provisional INTEGER NOT NULL DEFAULT 1,
                last_seen_at TEXT,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_profiles_provisional ON speaker_profiles(is_provisional, last_seen_at);

            CREATE TABLE IF NOT EXISTS model_preferences (
                id TEXT PRIMARY KEY,
                data TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private static void ApplyConfigV2(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS user_memories (
                user_id TEXT NOT NULL,
                key TEXT NOT NULL,
                value TEXT NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT,
                PRIMARY KEY(user_id, key)
            );
            CREATE INDEX IF NOT EXISTS idx_user_memories_user_id ON user_memories(user_id);
            CREATE INDEX IF NOT EXISTS idx_user_memories_expires_at ON user_memories(expires_at);
            """;
        cmd.ExecuteNonQuery();
    }

    internal static void ApplyConfigV3(SqliteConnection connection)
    {
        // Privileges cannot be inferred safely from legacy user-assigned labels.
    }

    internal static void ApplyConfigV4(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS family_members (
                id TEXT PRIMARY KEY,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS member_identities (
                kind TEXT NOT NULL,
                issuer TEXT NOT NULL,
                subject TEXT NOT NULL,
                member_id TEXT NOT NULL,
                data TEXT NOT NULL,
                PRIMARY KEY(kind, issuer, subject)
            );
            CREATE INDEX IF NOT EXISTS idx_member_identities_member_id ON member_identities(member_id);

            CREATE TABLE IF NOT EXISTS device_pairings (
                id TEXT PRIMARY KEY,
                member_id TEXT NOT NULL,
                code_hash TEXT NOT NULL UNIQUE,
                expires_at TEXT NOT NULL,
                redeemed_at TEXT,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_device_pairings_member_id ON device_pairings(member_id);

            CREATE TABLE IF NOT EXISTS llm_usage (
                id TEXT PRIMARY KEY,
                member_id TEXT NOT NULL,
                timestamp TEXT NOT NULL,
                cost TEXT NOT NULL,
                input_tokens INTEGER NOT NULL,
                output_tokens INTEGER NOT NULL,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_llm_usage_member_timestamp ON llm_usage(member_id, timestamp DESC);

            CREATE TABLE IF NOT EXISTS action_records (
                id TEXT PRIMARY KEY,
                requester_id TEXT NOT NULL,
                status TEXT NOT NULL,
                created_at TEXT NOT NULL,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_action_records_status_created_at ON action_records(status, created_at);
            CREATE INDEX IF NOT EXISTS idx_action_records_requester_created_at ON action_records(requester_id, created_at DESC);
            """;
        cmd.ExecuteNonQuery();
    }

    internal static void ApplyConfigV5(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS meetings (
                id TEXT PRIMARY KEY,
                member_id TEXT NOT NULL,
                started_at TEXT NOT NULL,
                account TEXT,
                search_text TEXT NOT NULL,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_meetings_member_started ON meetings(member_id, started_at DESC);
            """;
        cmd.ExecuteNonQuery();
    }

    // ── luciatraces database migrations ──────────────────────────────────────

    // Members' saved items: custom agents and automations.
    private static void ApplyConfigV6(SqliteConnection connection)
    {
        ExecSql(connection, """
            CREATE TABLE IF NOT EXISTS member_documents (
                collection TEXT NOT NULL,
                id TEXT NOT NULL,
                owner_id TEXT NOT NULL,
                shared INTEGER NOT NULL DEFAULT 0,
                updated_at TEXT NOT NULL,
                data TEXT NOT NULL,
                PRIMARY KEY (collection, id)
            );
            CREATE INDEX IF NOT EXISTS idx_member_documents_owner ON member_documents(collection, owner_id);
            """);
    }
    private static void ApplyTracesV1(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS conversation_traces (
                id TEXT PRIMARY KEY,
                session_id TEXT,
                timestamp TEXT NOT NULL,
                user_input TEXT,
                label_status TEXT,
                is_errored INTEGER NOT NULL DEFAULT 0,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_traces_timestamp ON conversation_traces(timestamp DESC);
            CREATE INDEX IF NOT EXISTS idx_traces_session ON conversation_traces(session_id);
            CREATE INDEX IF NOT EXISTS idx_traces_label ON conversation_traces(label_status);

            CREATE TABLE IF NOT EXISTS dataset_exports (
                id TEXT PRIMARY KEY,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS command_traces (
                id TEXT PRIMARY KEY,
                timestamp TEXT NOT NULL,
                clean_text TEXT NOT NULL,
                outcome TEXT NOT NULL,
                skill_id TEXT,
                confidence REAL NOT NULL DEFAULT 0,
                total_duration_ms REAL NOT NULL DEFAULT 0,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_command_traces_timestamp ON command_traces(timestamp DESC);
            CREATE INDEX IF NOT EXISTS idx_command_traces_outcome ON command_traces(outcome);
            CREATE INDEX IF NOT EXISTS idx_command_traces_skill ON command_traces(skill_id);
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Normalizes all existing <c>command_traces.timestamp</c> values to canonical UTC
    /// (<c>+00:00</c> suffix) so that lexicographic range filter comparisons against
    /// <see cref="DateTimeOffset"/>-formatted bounds are always correct.
    /// Processes rows in bounded keyset-paged batches to keep memory use bounded.
    /// </summary>
    internal static void ApplyTracesV2(SqliteConnection connection) =>
        NormalizeTimestampsInBatches(connection, "command_traces", "timestamp");

    // ── luciatasks database migrations ───────────────────────────────────────

    private static void ApplyTasksV1(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS scheduled_tasks (
                id TEXT PRIMARY KEY,
                status TEXT NOT NULL,
                fire_at TEXT,
                task_type TEXT,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_scheduled_status ON scheduled_tasks(status, fire_at);

            CREATE TABLE IF NOT EXISTS alarm_clocks (
                id TEXT PRIMARY KEY,
                is_enabled INTEGER NOT NULL DEFAULT 1,
                next_fire_at TEXT,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_alarms_enabled ON alarm_clocks(is_enabled, next_fire_at);

            CREATE TABLE IF NOT EXISTS alarm_sounds (
                id TEXT PRIMARY KEY,
                is_default INTEGER NOT NULL DEFAULT 0,
                data TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS archived_tasks (
                id TEXT PRIMARY KEY,
                archived_at TEXT NOT NULL DEFAULT (datetime('now')),
                final_state TEXT,
                data TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_archived_at ON archived_tasks(archived_at DESC);
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Normalizes all existing <c>scheduled_tasks.fire_at</c> values to canonical UTC
    /// (<c>+00:00</c> suffix) so that lexicographic <c>fire_at &lt; @cutoff</c> comparisons
    /// against <see cref="DateTimeOffset"/>-formatted bounds are always correct.
    /// Processes rows in bounded keyset-paged batches to keep memory use bounded.
    /// </summary>
    internal static void ApplyTasksV2(SqliteConnection connection) =>
        NormalizeTimestampsInBatches(connection, "scheduled_tasks", "fire_at");

    /// <summary>
    /// Iterates <paramref name="table"/> in keyset-paged batches of 500 rows (by <c>rowid</c>),
    /// parsing each <paramref name="column"/> value as a <see cref="DateTimeOffset"/> and
    /// rewriting non-canonical entries to the UTC <c>+00:00</c> format produced by
    /// <c>DateTimeOffset.ToString("O")</c>.  Rows that are already canonical are skipped to
    /// avoid unnecessary writes.  Each batch is wrapped in a SQLite SAVEPOINT (works whether
    /// or not an outer transaction exists) and reuses a single prepared UPDATE statement to
    /// avoid per-row compilation and autocommit overhead.
    /// </summary>
    private static void NormalizeTimestampsInBatches(
        SqliteConnection connection,
        string table,
        string column)
    {
        const int batchSize = 500;
        long lastRowId = 0;

        while (true)
        {
            var batch = new List<(long RowId, string Id, string Raw)>(batchSize);

            using (var selectCmd = connection.CreateCommand())
            {
                selectCmd.CommandText = $"""
                    SELECT rowid, id, {column} FROM {table}
                    WHERE rowid > @lastRowId AND {column} IS NOT NULL
                    ORDER BY rowid
                    LIMIT @batchSize;
                    """;
                selectCmd.Parameters.AddWithValue("@lastRowId", lastRowId);
                selectCmd.Parameters.AddWithValue("@batchSize", batchSize);

                using var reader = selectCmd.ExecuteReader();
                while (reader.Read())
                {
                    batch.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
                }
            }

            if (batch.Count == 0)
                break;

            // One SAVEPOINT per batch: atomic whether or not an outer transaction exists.
            // The UPDATE command is prepared once per batch so SQLite compiles the statement
            // a single time instead of once per row.
            ExecSql(connection, "SAVEPOINT normalize_batch;");
            try
            {
                using var updateCmd = connection.CreateCommand();
                updateCmd.CommandText = $"UPDATE {table} SET {column} = @val WHERE id = @id;";
                var valParam = updateCmd.Parameters.Add("@val", SqliteType.Text);
                var idParam = updateCmd.Parameters.Add("@id", SqliteType.Text);
                updateCmd.Prepare();

                foreach (var (rowId, id, raw) in batch)
                {
                    lastRowId = rowId;

                    if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
                        continue;

                    var normalized = dto.ToUniversalTime().ToString("O");
                    if (string.Equals(normalized, raw, StringComparison.Ordinal))
                        continue; // already canonical — skip unnecessary write

                    valParam.Value = normalized;
                    idParam.Value = id;
                    updateCmd.ExecuteNonQuery();
                }

                ExecSql(connection, "RELEASE SAVEPOINT normalize_batch;");
            }
            catch
            {
                ExecSql(connection, "ROLLBACK TO SAVEPOINT normalize_batch;");
                ExecSql(connection, "RELEASE SAVEPOINT normalize_batch;");
                throw;
            }

            if (batch.Count < batchSize)
                break;
        }
    }

    private static void ExecSql(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
