using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Storage;

/// <summary>Owns the database file, schema and connection settings.</summary>
public sealed class SqliteDatabase
{
    private readonly string _connectionString;

    public SqliteDatabase(string databasePath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 3000; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    public void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS measurements (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Timestamp TEXT NOT NULL,
                Target TEXT NOT NULL,
                Method TEXT NOT NULL,
                RttMs REAL NULL,
                Success INTEGER NOT NULL,
                SessionId TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_measurements_timestamp ON measurements(Timestamp);

            CREATE TABLE IF NOT EXISTS change_journal (
                Id TEXT PRIMARY KEY,
                RunId TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                Kind TEXT NOT NULL,
                Target TEXT NOT NULL,
                SettingName TEXT NOT NULL,
                OriginalValue TEXT NOT NULL,
                NewValue TEXT NOT NULL,
                Reason TEXT NOT NULL,
                RollbackMethod TEXT NOT NULL,
                Outcome TEXT NOT NULL,
                Verified INTEGER NOT NULL,
                RolledBack INTEGER NOT NULL,
                Message TEXT NULL,
                VerificationDetail TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_journal_run ON change_journal(RunId);

            CREATE TABLE IF NOT EXISTS optimization_runs (
                Id TEXT PRIMARY KEY,
                StartedAt TEXT NOT NULL,
                CompletedAt TEXT NULL,
                Outcome TEXT NOT NULL,
                Summary TEXT NOT NULL,
                Json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS dns_reports (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                CreatedAt TEXT NOT NULL,
                Recommended TEXT NULL,
                Json TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS diagnostics (
                Id TEXT PRIMARY KEY,
                CreatedAt TEXT NOT NULL,
                Json TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }
}

internal static class StorageJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };
}

public sealed class SqliteHistoryRepository : IHistoryRepository
{
    private readonly SqliteDatabase _database;

    public SqliteHistoryRepository(SqliteDatabase database)
    {
        _database = database;
        _database.Initialize();
    }

    public Task AddSamplesAsync(IEnumerable<MeasurementRecord> samples, CancellationToken cancellationToken)
    {
        var list = samples as IReadOnlyList<MeasurementRecord> ?? samples.ToList();
        if (list.Count == 0)
        {
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            using var connection = _database.Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO measurements (Timestamp, Target, Method, RttMs, Success, SessionId)
                VALUES ($timestamp, $target, $method, $rtt, $success, $session);
                """;

            var timestamp = command.Parameters.Add("$timestamp", SqliteType.Text);
            var target = command.Parameters.Add("$target", SqliteType.Text);
            var method = command.Parameters.Add("$method", SqliteType.Text);
            var rtt = command.Parameters.Add("$rtt", SqliteType.Real);
            var success = command.Parameters.Add("$success", SqliteType.Integer);
            var session = command.Parameters.Add("$session", SqliteType.Text);

            foreach (var sample in list)
            {
                timestamp.Value = sample.Timestamp.ToString("O", CultureInfo.InvariantCulture);
                target.Value = sample.Target;
                method.Value = sample.Method;
                rtt.Value = sample.RoundTripMs is { } value ? value : DBNull.Value;
                success.Value = sample.Success ? 1 : 0;
                session.Value = sample.SessionId is { } id ? id : DBNull.Value;
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<LatencyHistoryPoint>> GetLatencyHistoryAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<LatencyHistoryPoint>>(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT Timestamp, RttMs, Success FROM measurements
                WHERE Timestamp >= $from AND Timestamp <= $to
                ORDER BY Timestamp ASC
                LIMIT 50000;
                """;
            command.Parameters.AddWithValue("$from", from.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$to", to.ToString("O", CultureInfo.InvariantCulture));

            var buckets = new SortedDictionary<DateTimeOffset, List<(double? Rtt, bool Success)>>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!DateTimeOffset.TryParse(reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp))
                {
                    continue;
                }

                var bucket = new DateTimeOffset(timestamp.Year, timestamp.Month, timestamp.Day, timestamp.Hour,
                    timestamp.Minute - (timestamp.Minute % 5), 0, timestamp.Offset);

                if (!buckets.TryGetValue(bucket, out var list))
                {
                    list = new List<(double?, bool)>();
                    buckets[bucket] = list;
                }

                list.Add((reader.IsDBNull(1) ? null : reader.GetDouble(1), reader.GetInt32(2) != 0));
            }

            var points = new List<LatencyHistoryPoint>(buckets.Count);
            foreach (var (bucket, samples) in buckets)
            {
                var successful = samples.Where(s => s.Success && s.Rtt is not null).Select(s => s.Rtt!.Value).OrderBy(v => v).ToList();
                var stats = LatencyStatistics.Compute(samples.Select(s => s.Success && s.Rtt is { } rtt
                    ? LatencySample.Ok(bucket, "history", MeasurementMethod.Icmp, rtt)
                    : LatencySample.Failed(bucket, "history", MeasurementMethod.Icmp, "lost")));

                points.Add(new LatencyHistoryPoint(
                    bucket,
                    stats.AverageMs,
                    successful.Count > 0 ? Math.Round(LatencyStatistics.Percentile(successful, 95), 2) : 0,
                    stats.JitterMs,
                    stats.LossPercent,
                    samples.Count));
            }

            return points;
        }, cancellationToken);

    public Task SaveOptimizationRunAsync(OptimizationRun run, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO optimization_runs (Id, StartedAt, CompletedAt, Outcome, Summary, Json)
                VALUES ($id, $started, $completed, $outcome, $summary, $json)
                ON CONFLICT(Id) DO UPDATE SET CompletedAt = excluded.CompletedAt, Outcome = excluded.Outcome,
                    Summary = excluded.Summary, Json = excluded.Json;
                """;
            command.Parameters.AddWithValue("$id", run.Id.ToString());
            command.Parameters.AddWithValue("$started", run.StartedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$completed", run.CompletedAt?.ToString("O", CultureInfo.InvariantCulture) ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$outcome", run.Outcome.ToString());
            command.Parameters.AddWithValue("$summary", run.Summary);
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(run, StorageJson.Options));
            command.ExecuteNonQuery();
        }, cancellationToken);

    public Task<IReadOnlyList<OptimizationRun>> GetOptimizationRunsAsync(int limit, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<OptimizationRun>>(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Json FROM optimization_runs ORDER BY StartedAt DESC LIMIT $limit;";
            command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

            var runs = new List<OptimizationRun>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var json = reader.GetString(0);
                var run = JsonSerializer.Deserialize<OptimizationRun>(json, StorageJson.Options);
                if (run is not null)
                {
                    runs.Add(run);
                }
            }

            return runs;
        }, cancellationToken);

    public Task SaveDnsReportAsync(DnsBenchmarkReport report, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO dns_reports (CreatedAt, Recommended, Json) VALUES ($created, $recommended, $json);";
            command.Parameters.AddWithValue("$created", report.CompletedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$recommended", report.RecommendedResolver ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(report, StorageJson.Options));
            command.ExecuteNonQuery();
        }, cancellationToken);

    public Task<IReadOnlyList<DnsBenchmarkReport>> GetDnsReportsAsync(int limit, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<DnsBenchmarkReport>>(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Json FROM dns_reports ORDER BY CreatedAt DESC LIMIT $limit;";
            command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));

            var reports = new List<DnsBenchmarkReport>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var report = JsonSerializer.Deserialize<DnsBenchmarkReport>(reader.GetString(0), StorageJson.Options);
                if (report is not null)
                {
                    reports.Add(report);
                }
            }

            return reports;
        }, cancellationToken);

    public Task SaveDiagnosticAsync(DiagnosticReport report, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO diagnostics (Id, CreatedAt, Json) VALUES ($id, $created, $json)
                ON CONFLICT(Id) DO UPDATE SET Json = excluded.Json;
                """;
            command.Parameters.AddWithValue("$id", report.Id.ToString());
            command.Parameters.AddWithValue("$created", report.CompletedAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(report, StorageJson.Options));
            command.ExecuteNonQuery();
        }, cancellationToken);

    public Task<IReadOnlyList<DiagnosticReport>> GetDiagnosticsAsync(int limit, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<DiagnosticReport>>(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Json FROM diagnostics ORDER BY CreatedAt DESC LIMIT $limit;";
            command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));

            var reports = new List<DiagnosticReport>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var report = JsonSerializer.Deserialize<DiagnosticReport>(reader.GetString(0), StorageJson.Options);
                if (report is not null)
                {
                    reports.Add(report);
                }
            }

            return reports;
        }, cancellationToken);

    public Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            using var connection = _database.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                DELETE FROM measurements WHERE Timestamp < $cutoff;
                DELETE FROM diagnostics WHERE CreatedAt < $cutoff;
                DELETE FROM dns_reports WHERE CreatedAt < $cutoff;
                DELETE FROM optimization_runs WHERE StartedAt < $cutoff;
                DELETE FROM change_journal WHERE Timestamp < $cutoff;
                """;
            command.Parameters.AddWithValue("$cutoff", olderThan.ToString("O", CultureInfo.InvariantCulture));
            return command.ExecuteNonQuery();
        }, cancellationToken);
}

/// <summary>Durable journal of every configuration change and its verification state.</summary>
public sealed class SqliteChangeJournal : IChangeJournal
{
    private readonly SqliteDatabase _database;

    public SqliteChangeJournal(SqliteDatabase database)
    {
        _database = database;
        _database.Initialize();
    }

    public Task RecordAsync(ChangeRecord record, CancellationToken cancellationToken) =>
        Task.Run(() => Write(record), cancellationToken);

    public Task UpdateAsync(ChangeRecord record, CancellationToken cancellationToken) =>
        Task.Run(() => Write(record), cancellationToken);

    public Task<IReadOnlyList<ChangeRecord>> GetRecentAsync(int count, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<ChangeRecord>>(() => Query("ORDER BY Timestamp DESC LIMIT $limit", count), cancellationToken);

    public Task<IReadOnlyList<ChangeRecord>> GetByRunAsync(Guid runId, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<ChangeRecord>>(() => Query("WHERE RunId = $runId ORDER BY Timestamp ASC", 0, runId), cancellationToken);

    private void Write(ChangeRecord record)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO change_journal (Id, RunId, Timestamp, Kind, Target, SettingName, OriginalValue, NewValue,
                Reason, RollbackMethod, Outcome, Verified, RolledBack, Message, VerificationDetail)
            VALUES ($id, $runId, $timestamp, $kind, $target, $setting, $original, $new, $reason, $rollback, $outcome,
                $verified, $rolledBack, $message, $detail)
            ON CONFLICT(Id) DO UPDATE SET Outcome = excluded.Outcome, Verified = excluded.Verified,
                RolledBack = excluded.RolledBack, Message = excluded.Message, VerificationDetail = excluded.VerificationDetail;
            """;
        command.Parameters.AddWithValue("$id", record.Id.ToString());
        command.Parameters.AddWithValue("$runId", record.RunId.ToString());
        command.Parameters.AddWithValue("$timestamp", record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$kind", record.Kind.ToString());
        command.Parameters.AddWithValue("$target", record.Target);
        command.Parameters.AddWithValue("$setting", record.SettingName);
        command.Parameters.AddWithValue("$original", record.OriginalValue);
        command.Parameters.AddWithValue("$new", record.NewValue);
        command.Parameters.AddWithValue("$reason", record.Reason);
        command.Parameters.AddWithValue("$rollback", record.RollbackMethod);
        command.Parameters.AddWithValue("$outcome", record.Outcome.ToString());
        command.Parameters.AddWithValue("$verified", record.Verified ? 1 : 0);
        command.Parameters.AddWithValue("$rolledBack", record.RolledBack ? 1 : 0);
        command.Parameters.AddWithValue("$message", record.Message ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$detail", record.VerificationDetail ?? (object)DBNull.Value);
        command.ExecuteNonQuery();
    }

    private IReadOnlyList<ChangeRecord> Query(string clause, int limit, Guid? runId = null)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT Id, RunId, Timestamp, Kind, Target, SettingName, OriginalValue, NewValue, Reason,
                   RollbackMethod, Outcome, Verified, RolledBack, Message, VerificationDetail
            FROM change_journal {clause};
            """;

        if (runId is not null)
        {
            command.Parameters.AddWithValue("$runId", runId.Value.ToString());
        }

        if (limit > 0)
        {
            command.Parameters.AddWithValue("$limit", limit);
        }

        var records = new List<ChangeRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            records.Add(new ChangeRecord
            {
                Id = Guid.TryParse(reader.GetString(0), out var id) ? id : Guid.NewGuid(),
                RunId = Guid.TryParse(reader.GetString(1), out var run) ? run : Guid.Empty,
                Timestamp = DateTimeOffset.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp) ? timestamp : DateTimeOffset.MinValue,
                Kind = Enum.TryParse<OptimizationKind>(reader.GetString(3), out var kind) ? kind : OptimizationKind.Informational,
                Target = reader.GetString(4),
                SettingName = reader.GetString(5),
                OriginalValue = reader.GetString(6),
                NewValue = reader.GetString(7),
                Reason = reader.GetString(8),
                RollbackMethod = reader.GetString(9),
                Outcome = Enum.TryParse<ChangeOutcome>(reader.GetString(10), out var outcome) ? outcome : ChangeOutcome.Skipped,
                Verified = reader.GetInt32(11) != 0,
                RolledBack = reader.GetInt32(12) != 0,
                Message = reader.IsDBNull(13) ? null : reader.GetString(13),
                VerificationDetail = reader.IsDBNull(14) ? null : reader.GetString(14)
            });
        }

        return records;
    }
}
