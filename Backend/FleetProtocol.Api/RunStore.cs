using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace FleetProtocol.Api;

internal sealed class RunStore(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Migrations = ["001-runs.sql", "002-campaigns.sql"];

    internal async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT pg_advisory_xact_lock(381230097427021323);
            CREATE TABLE IF NOT EXISTS fleet_schema_migrations (version integer PRIMARY KEY);
            """,
            connection,
            transaction
        );
        await command.ExecuteNonQueryAsync(cancellationToken);

        command.CommandText = "SELECT coalesce(max(version), 0) FROM fleet_schema_migrations";
        int version = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        if (version > Migrations.Length)
            throw new InvalidOperationException("The database schema is newer than this server.");

        for (int i = version; i < Migrations.Length; i++)
        {
            using var stream = typeof(RunStore).Assembly.GetManifestResourceStream(
                "FleetProtocol.Api." + Migrations[i]
            ) ?? throw new InvalidOperationException("Missing database migration " + Migrations[i]);
            using var reader = new StreamReader(stream);
            command.CommandText = await reader.ReadToEndAsync(cancellationToken);
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = "INSERT INTO fleet_schema_migrations (version) VALUES (@version)";
            command.Parameters.Clear();
            command.Parameters.AddWithValue("version", i + 1);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    internal async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT coalesce(max(version), 0) = @version
                AND to_regclass('fleet_runs') IS NOT NULL
                AND to_regclass('fleet_campaigns') IS NOT NULL
                AND to_regclass('fleet_campaign_orders') IS NOT NULL
            FROM fleet_schema_migrations
            """
        );
        command.Parameters.AddWithValue("version", Migrations.Length);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    internal Task<RunSummary?> FindRequestAsync(
        Guid requestId,
        CancellationToken cancellationToken
    ) =>
        ReadAsync<RunSummary>(
            "SELECT result FROM fleet_runs WHERE request_id = @key",
            requestId,
            cancellationToken
        );

    internal Task<RunSummary?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        ReadAsync<RunSummary>(
            "SELECT result FROM fleet_runs WHERE id = @key",
            id,
            cancellationToken
        );

    internal Task<string?> FindReplayAsync(Guid id, CancellationToken cancellationToken) =>
        ReadJsonAsync("SELECT replay FROM fleet_runs WHERE id = @key", id, cancellationToken);

    internal async Task<bool> TrySaveAsync(RecordedRun run, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO fleet_runs (id, request_id, scenario_id, scenario_version, replay_version, simulation_build, result, replay)
            VALUES (@id, @request_id, @scenario_id, @scenario_version, @replay_version, @build, @result, @replay)
            ON CONFLICT (request_id) DO NOTHING
            """
        );
        var summary = run.Summary;
        command.Parameters.AddWithValue("id", summary.Id);
        command.Parameters.AddWithValue("request_id", summary.RequestId);
        command.Parameters.AddWithValue("scenario_id", summary.ScenarioId);
        command.Parameters.AddWithValue("scenario_version", summary.ScenarioVersion);
        command.Parameters.AddWithValue("replay_version", summary.ReplayVersion);
        command.Parameters.AddWithValue("build", summary.SimulationBuild);
        command.Parameters.AddWithValue(
            "result",
            NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(summary, Json)
        );
        command.Parameters.AddWithValue(
            "replay",
            NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(run.Replay, Json)
        );
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private async Task<T?> ReadAsync<T>(string sql, Guid key, CancellationToken cancellationToken)
        where T : class =>
        await ReadJsonAsync(sql, key, cancellationToken) is { } json
            ? JsonSerializer.Deserialize<T>(json, Json)
            : null;

    private async Task<string?> ReadJsonAsync(
        string sql,
        Guid key,
        CancellationToken cancellationToken
    )
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("key", key);
        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }
}
