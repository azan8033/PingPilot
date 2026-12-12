using PingPilot.Core.Models;
using PingPilot.Storage;
using Xunit;

namespace PingPilot.IntegrationTests;

public sealed class TempDatabase : IDisposable
{
    public TempDatabase()
    {
        Root = Path.Combine(Path.GetTempPath(), "pingpilot-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Paths = new AppPaths(Root);
        Database = new SqliteDatabase(Paths.DatabasePath);
        Database.Initialize();
    }

    public string Root { get; }

    public AppPaths Paths { get; }

    public SqliteDatabase Database { get; }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on Windows is not a test failure.
        }
    }
}

public class SqliteHistoryTests
{
    [Fact]
    public async Task SamplesAreStoredAndAggregated()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteHistoryRepository(temp.Database);
        var start = DateTimeOffset.Now.AddMinutes(-30);

        var samples = Enumerable.Range(0, 20).Select(i => new MeasurementRecord
        {
            Timestamp = start.AddSeconds(i * 10),
            Target = "1.1.1.1",
            Method = "Icmp",
            RoundTripMs = 20 + i,
            Success = true
        }).ToList();

        await repository.AddSamplesAsync(samples, CancellationToken.None);
        var points = await repository.GetLatencyHistoryAsync(start.AddMinutes(-1), DateTimeOffset.Now, CancellationToken.None);

        Assert.NotEmpty(points);
        Assert.Equal(20, points.Sum(p => p.Samples));
        Assert.All(points, p => Assert.Equal(0, p.LossPercent));
    }

    [Fact]
    public async Task OptimizationRunsRoundTrip()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteHistoryRepository(temp.Database);
        var run = new OptimizationRun
        {
            StartedAt = DateTimeOffset.Now,
            CompletedAt = DateTimeOffset.Now,
            Outcome = OptimizationOutcome.Applied,
            Summary = "Applied one change.",
            Baseline = LatencyStatistics.Empty,
            After = LatencyStatistics.Empty,
            Changes = new[]
            {
                new ChangeRecord
                {
                    Kind = OptimizationKind.AdapterPowerManagement,
                    Target = "adapter",
                    SettingName = "PnPCapabilities",
                    OriginalValue = "0",
                    NewValue = "24",
                    Outcome = ChangeOutcome.Applied,
                    Verified = true
                }
            }
        };

        await repository.SaveOptimizationRunAsync(run, CancellationToken.None);
        var runs = await repository.GetOptimizationRunsAsync(10, CancellationToken.None);

        var stored = Assert.Single(runs);
        Assert.Equal(run.Id, stored.Id);
        Assert.Equal(OptimizationOutcome.Applied, stored.Outcome);
        Assert.Single(stored.Changes);
    }

    [Fact]
    public async Task DiagnosticsAndDnsReportsAreStored()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteHistoryRepository(temp.Database);

        await repository.SaveDiagnosticAsync(new DiagnosticReport { StartedAt = DateTimeOffset.Now, CompletedAt = DateTimeOffset.Now }, CancellationToken.None);
        await repository.SaveDnsReportAsync(new DnsBenchmarkReport
        {
            StartedAt = DateTimeOffset.Now,
            CompletedAt = DateTimeOffset.Now,
            RecommendedResolver = "Cloudflare"
        }, CancellationToken.None);

        Assert.Single(await repository.GetDiagnosticsAsync(5, CancellationToken.None));
        Assert.Single(await repository.GetDnsReportsAsync(5, CancellationToken.None));
    }

    [Fact]
    public async Task PruneRemovesOldRows()
    {
        using var temp = new TempDatabase();
        var repository = new SqliteHistoryRepository(temp.Database);
        var old = DateTimeOffset.Now.AddDays(-40);

        await repository.AddSamplesAsync(new[]
        {
            new MeasurementRecord { Timestamp = old, Target = "1.1.1.1", Method = "Icmp", RoundTripMs = 20, Success = true },
            new MeasurementRecord { Timestamp = DateTimeOffset.Now, Target = "1.1.1.1", Method = "Icmp", RoundTripMs = 20, Success = true }
        }, CancellationToken.None);

        var deleted = await repository.PruneAsync(DateTimeOffset.Now.AddDays(-30), CancellationToken.None);
        var remaining = await repository.GetLatencyHistoryAsync(DateTimeOffset.Now.AddDays(-60), DateTimeOffset.Now, CancellationToken.None);

        Assert.True(deleted > 0);
        Assert.Equal(1, remaining.Sum(p => p.Samples));
    }
}

public class ChangeJournalTests
{
    [Fact]
    public async Task JournalRecordsAndUpdates()
    {
        using var temp = new TempDatabase();
        var journal = new SqliteChangeJournal(temp.Database);
        var runId = Guid.NewGuid();

        var record = new ChangeRecord
        {
            RunId = runId,
            Kind = OptimizationKind.DnsServers,
            Target = "Wi-Fi",
            SettingName = "DNS servers",
            OriginalValue = "203.0.113.53",
            NewValue = "1.1.1.1",
            Reason = "Faster lookups",
            RollbackMethod = "Restore the old servers",
            Outcome = ChangeOutcome.Applied,
            Verified = true
        };

        await journal.RecordAsync(record, CancellationToken.None);
        await journal.UpdateAsync(record with { Outcome = ChangeOutcome.RolledBack, RolledBack = true }, CancellationToken.None);

        var byRun = await journal.GetByRunAsync(runId, CancellationToken.None);
        var recent = await journal.GetRecentAsync(10, CancellationToken.None);

        Assert.Single(byRun);
        Assert.True(byRun[0].RolledBack);
        Assert.Equal(ChangeOutcome.RolledBack, byRun[0].Outcome);
        Assert.Single(recent);
    }
}

public class SettingsStoreTests
{
    [Fact]
    public async Task SettingsSurviveARoundTrip()
    {
        using var temp = new TempDatabase();
        var store = new JsonSettingsStore(temp.Paths);

        await store.SaveAsync(AppSettings.Default with
        {
            Theme = AppTheme.Dark,
            MonitoringIntervalMs = 3000,
            CustomDnsServers = new[] { "1.1.1.1" }
        }, CancellationToken.None);

        var reloaded = await new JsonSettingsStore(temp.Paths).LoadAsync(CancellationToken.None);

        Assert.Equal(AppTheme.Dark, reloaded.Theme);
        Assert.Equal(3000, reloaded.MonitoringIntervalMs);
        Assert.Contains("1.1.1.1", reloaded.CustomDnsServers);
    }

    [Fact]
    public async Task CorruptSettingsFallBackToDefaults()
    {
        using var temp = new TempDatabase();
        await File.WriteAllTextAsync(temp.Paths.SettingsPath, "{ not json");

        var store = new JsonSettingsStore(temp.Paths);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(AppSettings.Default.Theme, loaded.Theme);
        Assert.Equal(AppSettings.Default.MonitoringIntervalMs, loaded.MonitoringIntervalMs);
    }

    [Fact]
    public void SanitizeClampsOutOfRangeValues()
    {
        var sanitized = JsonSettingsStore.Sanitize(AppSettings.Default with
        {
            MonitoringIntervalMs = 5,
            HistoryRetentionDays = 100000,
            CustomDnsServers = new[] { "not-an-ip", "1.1.1.1" },
            Bufferbloat = BufferbloatOptions.Default with { DownloadCapMbps = 5000, LoadSeconds = 1000 }
        });

        Assert.InRange(sanitized.MonitoringIntervalMs, 500, 60000);
        Assert.InRange(sanitized.HistoryRetentionDays, 1, 3650);
        Assert.Equal(new[] { "1.1.1.1" }, sanitized.CustomDnsServers);
        Assert.InRange(sanitized.Bufferbloat.DownloadCapMbps, 1, 100);
        Assert.InRange(sanitized.Bufferbloat.LoadSeconds, 3, 60);
    }

    [Fact]
    public async Task MissingFileReturnsDefaults()
    {
        using var temp = new TempDatabase();
        var loaded = await new JsonSettingsStore(temp.Paths).LoadAsync(CancellationToken.None);

        Assert.Equal(AppSettings.Default.Theme, loaded.Theme);
        Assert.NotEmpty(loaded.ExternalTargets);
    }
}
