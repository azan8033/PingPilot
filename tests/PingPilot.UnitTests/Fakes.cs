using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Diagnostics;
using PingPilot.Dns;
using PingPilot.Optimization;

namespace PingPilot.UnitTests;

public sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class ScriptedProbe : ILatencyProbe
{
    private readonly Func<ProbeTarget, LatencySample> _produce;

    public ScriptedProbe(ProbeTarget target, Func<ProbeTarget, LatencySample> produce)
    {
        Target = target;
        _produce = produce;
    }

    public ProbeTarget Target { get; }

    public Task<LatencySample> ProbeAsync(CancellationToken cancellationToken) => Task.FromResult(_produce(Target));
}

public sealed class FakeProbeFactory : ILatencyProbeFactory
{
    public Func<ProbeTarget, double?> RttProvider { get; set; } = _ => 20;

    public int ProbeCount { get; private set; }

    public ILatencyProbe Create(ProbeTarget target) => new ScriptedProbe(target, t =>
    {
        ProbeCount++;
        var rtt = RttProvider(t);
        return rtt is { } value
            ? LatencySample.Ok(DateTimeOffset.Now, t.DisplayName, t.Method, value)
            : LatencySample.Failed(DateTimeOffset.Now, t.DisplayName, t.Method, "timeout");
    });
}

public sealed class FakeLoadTester : ILoadTester
{
    public bool DownloadRunning { get; private set; }

    public bool UploadRunning { get; private set; }

    public int Runs { get; private set; }

    public async Task<long> RunDownloadLoadAsync(string? url, double capMbps, TimeSpan duration, CancellationToken cancellationToken)
    {
        Runs++;
        DownloadRunning = true;
        try
        {
            await Task.Delay(duration, cancellationToken);
            return 1_000_000;
        }
        finally
        {
            DownloadRunning = false;
        }
    }

    public async Task<long> RunUploadLoadAsync(string? url, double capMbps, TimeSpan duration, CancellationToken cancellationToken)
    {
        Runs++;
        UploadRunning = true;
        try
        {
            await Task.Delay(duration, cancellationToken);
            return 1_000_000;
        }
        finally
        {
            UploadRunning = false;
        }
    }
}

public static class TestData
{
    public static LatencyStatistics Stats(params double[] rtts)
    {
        var samples = rtts.Select(r => LatencySample.Ok(DateTimeOffset.Now, "test", MeasurementMethod.Icmp, r)).ToList();
        return LatencyStatistics.Compute(samples);
    }

    public static LatencyStatistics WithLoss(int received, int lost, double rtt = 20)
    {
        var samples = new List<LatencySample>();
        for (var i = 0; i < received; i++)
        {
            samples.Add(LatencySample.Ok(DateTimeOffset.Now, "test", MeasurementMethod.Icmp, rtt));
        }

        for (var i = 0; i < lost; i++)
        {
            samples.Add(LatencySample.Failed(DateTimeOffset.Now, "test", MeasurementMethod.Icmp, "timeout"));
        }

        return LatencyStatistics.Compute(samples);
    }

    public static NetworkAdapterInfo WirelessAdapter(bool powerSaving = false, double signalReference = 0) => new()
    {
        Id = "00000000-0000-0000-0000-000000000001",
        Name = "Wi-Fi",
        Description = "USB Wireless Adapter",
        IsWireless = true,
        IsConnected = true,
        IsUsb = true,
        LinkSpeedBitsPerSecond = 300_000_000,
        Ipv4Address = "192.168.1.20",
        Gateway = "192.168.1.1",
        DhcpEnabled = true,
        InterfaceMetric = 35,
        Ipv4Available = true,
        Ipv6Available = true,
        DriverProvider = "Vendor",
        DriverVersion = "1.2.3.4",
        DriverDate = DateTime.UtcNow.AddYears(-1).ToString("yyyy-MM-dd"),
        PowerManagementAllowed = powerSaving,
        DnsServers = new[] { "203.0.113.53" }
    };

    public static WifiSnapshot WifiSnapshot(int quality = 90, int channel = 36, WifiBand band = WifiBand.Ghz5, params WifiNetworkInfo[] neighbours)
    {
        var networks = new List<WifiNetworkInfo>
        {
            new()
            {
                Ssid = "Home",
                SignalQualityPercent = quality,
                RssiDbm = WifiSignal.QualityToRssi(quality),
                Channel = channel,
                FrequencyMhz = band == WifiBand.Ghz24 ? 2437 : 5180,
                Band = band,
                IsConnected = true
            }
        };
        networks.AddRange(neighbours);

        return new WifiSnapshot
        {
            IsWirelessAvailable = true,
            IsConnected = true,
            Connection = new WifiConnectionInfo
            {
                Ssid = "Home",
                SignalQualityPercent = quality,
                RssiDbm = WifiSignal.QualityToRssi(quality),
                Channel = channel,
                FrequencyMhz = band == WifiBand.Ghz24 ? 2437 : 5180,
                Band = band,
                Security = WifiSecurity.Wpa2
            },
            VisibleNetworks = networks
        };
    }
}

public sealed class FakeNetworkInfoProvider : INetworkInfoProvider
{
    public SystemInventory Inventory { get; set; } = new()
    {
        OsDescription = "Windows 10.0.19045",
        OsBuild = 19045,
        Architecture = "X64",
        CpuName = "Test CPU",
        CpuCores = 4,
        TotalRamBytes = 12L * 1024 * 1024 * 1024,
        IsElevated = true,
        IsWindows = true
    };

    public IReadOnlyList<NetworkAdapterInfo> Adapters { get; set; } = new[] { TestData.WirelessAdapter() };

    public Task<SystemInventory> GetSystemInventoryAsync(CancellationToken cancellationToken) => Task.FromResult(Inventory);

    public Task<IReadOnlyList<NetworkAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken) => Task.FromResult(Adapters);

    public Task<NetworkAdapterInfo?> GetActiveAdapterAsync(CancellationToken cancellationToken) => Task.FromResult(Adapters.FirstOrDefault());

    public Task<string?> GetDefaultGatewayAsync(CancellationToken cancellationToken) => Task.FromResult(Adapters.FirstOrDefault()?.Gateway);

    public Task<NetworkConfigurationSnapshot> CaptureConfigurationAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new NetworkConfigurationSnapshot { Adapters = Adapters, TcpGlobalSettings = "Receive Window Auto-Tuning Level : normal" });
}

public sealed class FakeWifiProvider : IWifiProvider
{
    public WifiSnapshot Snapshot { get; set; } = TestData.WifiSnapshot();

    public bool IsSupported { get; set; } = true;

    public event EventHandler<WifiSnapshot>? SnapshotChanged;

    public Task<WifiSnapshot> GetSnapshotAsync(bool includeScan, CancellationToken cancellationToken)
    {
        SnapshotChanged?.Invoke(this, Snapshot);
        return Task.FromResult(Snapshot);
    }
}

public sealed class FakeDiagnostics : INetworkDiagnosticsService
{
    public DiagnosticReport Baseline { get; set; } = new()
    {
        External = TestData.Stats(20, 21, 22, 20, 21),
        Gateway = TestData.Stats(2, 2, 3),
        Notes = Array.Empty<string>()
    };

    public LatencyStatistics After { get; set; } = TestData.Stats(18, 19, 18, 18, 19);

    public int MeasureCalls { get; private set; }

    public Task<DiagnosticReport> RunAsync(DiagnosticOptions options, IProgress<DiagnosticProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new DiagnosticProgress("Test", 50, "test"));
        return Task.FromResult(Baseline);
    }

    public Task<LatencyStatistics> MeasureAsync(ProbeTarget target, int sampleCount, int intervalMs, CancellationToken cancellationToken)
    {
        MeasureCalls++;
        return Task.FromResult(After);
    }
}

public sealed class FakeDnsBenchmark : IDnsBenchmarkService
{
    public DnsBenchmarkReport Report { get; set; } = new()
    {
        StartedAt = DateTimeOffset.Now.AddSeconds(-5),
        CompletedAt = DateTimeOffset.Now,
        Domains = DnsDefaults.TestDomains,
        Results = new[]
        {
            new DnsResolverResult
            {
                Name = "Current Windows DNS (ISP)",
                Servers = new[] { "203.0.113.53" },
                Queries = 8,
                Successful = 8,
                MedianMs = 25,
                AverageMs = 26,
                P95Ms = 30,
                ReliabilityPercent = 100,
                Score = 25,
                Rank = 1
            },
            new DnsResolverResult
            {
                Name = "Cloudflare",
                Servers = new[] { "1.1.1.1" },
                Queries = 8,
                Successful = 8,
                MedianMs = 26,
                AverageMs = 27,
                P95Ms = 31,
                ReliabilityPercent = 100,
                Score = 26,
                Rank = 2
            }
        },
        RecommendedResolver = "Current Windows DNS (ISP)",
        Explanation = "Keep the current resolver."
    };

    public Task<DnsBenchmarkReport> RunAsync(DnsBenchmarkOptions options, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        progress?.Report("test");
        return Task.FromResult(Report);
    }
}

public sealed class FakeAdapterSettings : IAdapterSettingsService
{
    public AdapterSettingsSnapshot Snapshot { get; set; } = new()
    {
        AdapterId = "00000000-0000-0000-0000-000000000001",
        RegistryKeyPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}\0001",
        DriverDescription = "USB Wireless Adapter",
        PnpCapabilities = 0,
        PowerSavingAllowed = true
    };

    public bool PowerSavingAllowed { get; private set; } = true;

    public Task<AdapterSettingsSnapshot> ReadAsync(string adapterId, CancellationToken cancellationToken) => Task.FromResult(Snapshot);

    public Task<ChangeResult> SetPowerSavingAllowedAsync(string adapterId, bool allowPowerSaving, CancellationToken cancellationToken)
    {
        PowerSavingAllowed = allowPowerSaving;
        return Task.FromResult(ChangeResult.Ok("verified"));
    }
}

public sealed class FakeChangeApplier : IChangeApplier
{
    public List<OptimizationRecommendation> Applied { get; } = new();

    public bool FailNext { get; set; }

    public Task<ChangeRecord> ApplyAsync(Guid runId, OptimizationRecommendation recommendation, CancellationToken cancellationToken)
    {
        Applied.Add(recommendation);
        return Task.FromResult(new ChangeRecord
        {
            RunId = runId,
            Kind = recommendation.Change?.Kind ?? OptimizationKind.Informational,
            Target = recommendation.Change?.Target ?? string.Empty,
            SettingName = recommendation.Change?.SettingName ?? string.Empty,
            OriginalValue = recommendation.Change?.CurrentValue ?? string.Empty,
            NewValue = recommendation.Change?.ProposedValue ?? string.Empty,
            Reason = recommendation.Title,
            RollbackMethod = recommendation.RollbackPlan,
            Outcome = FailNext ? ChangeOutcome.Failed : ChangeOutcome.Applied,
            Verified = !FailNext
        });
    }

    public Task<ChangeResult> RollbackAsync(ChangeRecord record, CancellationToken cancellationToken) =>
        Task.FromResult(ChangeResult.Ok("rolled back"));
}

public sealed class InMemoryJournal : IChangeJournal
{
    public List<ChangeRecord> Records { get; } = new();

    public Task RecordAsync(ChangeRecord record, CancellationToken cancellationToken)
    {
        Records.RemoveAll(r => r.Id == record.Id);
        Records.Add(record);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(ChangeRecord record, CancellationToken cancellationToken)
    {
        Records.RemoveAll(r => r.Id == record.Id);
        Records.Add(record);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ChangeRecord>> GetRecentAsync(int count, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChangeRecord>>(Records.OrderByDescending(r => r.Timestamp).Take(count).ToList());

    public Task<IReadOnlyList<ChangeRecord>> GetByRunAsync(Guid runId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChangeRecord>>(Records.Where(r => r.RunId == runId).ToList());
}

public sealed class FakeMonitor : ILatencyMonitor
{
    public bool IsRunning { get; private set; }

    public LatencySnapshot Snapshot { get; private set; } = LatencySnapshot.Empty;

    public event EventHandler<LatencySnapshot>? Updated;

    public Task StartAsync(MonitorOptions options, CancellationToken cancellationToken)
    {
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        IsRunning = false;
        return Task.CompletedTask;
    }

    public void Publish(params double[] rtts)
    {
        var samples = rtts.Select(r => LatencySample.Ok(DateTimeOffset.Now, "probe", MeasurementMethod.Icmp, r)).ToList();
        Snapshot = new LatencySnapshot(samples, LatencyStatistics.Compute(samples), DateTimeOffset.Now, DateTimeOffset.Now);
        Updated?.Invoke(this, Snapshot);
    }
}
