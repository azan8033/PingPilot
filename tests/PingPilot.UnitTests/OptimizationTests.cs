using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Gaming;
using PingPilot.Optimization;
using PingPilot.Wifi;
using Xunit;

namespace PingPilot.UnitTests;

public class CommandPolicyTests
{
    [Fact]
    public void ReadOnlyNetshCommandsAreAllowed()
    {
        Assert.True(CommandPolicy.Validate("netsh", new[] { "interface", "ipv4", "show", "dnsservers", "name=Wi-Fi" }).Allowed);
        Assert.True(CommandPolicy.Validate("netsh", new[] { "interface", "tcp", "show", "global" }).Allowed);
        Assert.True(CommandPolicy.Validate("ipconfig", new[] { "/all" }).Allowed == false); // ipconfig arguments are not in the list
    }

    [Fact]
    public void DnsChangesAreAllowedWithValidAddresses()
    {
        var result = CommandPolicy.Validate("netsh", new[]
        {
            "interface", "ipv4", "set", "dnsservers", "name=Wi-Fi", "static", "1.1.1.1", "primary", "validate=no"
        });

        Assert.True(result.Allowed);
    }

    [Fact]
    public void DnsResetToDhcpIsAllowed()
    {
        var result = CommandPolicy.Validate("netsh", new[] { "interface", "ipv4", "set", "dnsservers", "name=Wi-Fi", "dhcp" });
        Assert.True(result.Allowed);
    }

    [Fact]
    public void InvalidAddressIsRejected()
    {
        var result = CommandPolicy.Validate("netsh", new[]
        {
            "interface", "ipv4", "set", "dnsservers", "name=Wi-Fi", "static", "999.1.1.1", "primary"
        });

        Assert.False(result.Allowed);
    }

    [Fact]
    public void DnsChangeWithoutAddressIsRejected()
    {
        var result = CommandPolicy.Validate("netsh", new[] { "interface", "ipv4", "set", "dnsservers", "name=Wi-Fi", "static" });
        Assert.False(result.Allowed);
    }

    [Theory]
    [InlineData("powershell")]
    [InlineData("cmd")]
    [InlineData("reg")]
    public void OtherExecutablesAreRejected(string executable)
    {
        Assert.False(CommandPolicy.Validate(executable, new[] { "interface", "ipv4", "show", "dnsservers" }).Allowed);
    }

    [Fact]
    public void ShellMetacharactersAreRejected()
    {
        var result = CommandPolicy.Validate("netsh", new[] { "interface", "ipv4", "show", "dnsservers", "name=Wi-Fi & calc" });
        Assert.False(result.Allowed);
    }

    [Fact]
    public void UnknownNetshVerbIsRejected()
    {
        var result = CommandPolicy.Validate("netsh", new[] { "interface", "ipv4", "set", "address", "name=Wi-Fi", "static", "1.1.1.1" });
        Assert.False(result.Allowed);
    }
}

public class BottleneckAnalyzerTests
{
    private readonly BottleneckAnalyzer _analyzer = new();

    private static BottleneckInput Input(
        bool powerSaving = false,
        int wifiQuality = 90,
        LatencyStatistics? external = null,
        BufferbloatResult? bufferbloat = null,
        DnsBenchmarkReport? dns = null) => new()
    {
        System = new SystemInventory { IsElevated = true, IsWindows = true },
        Adapter = TestData.WirelessAdapter(powerSaving),
        AdapterSettings = new AdapterSettingsSnapshot { PnpCapabilities = powerSaving ? 0 : 24, PowerSavingAllowed = powerSaving },
        Wifi = TestData.WifiSnapshot(wifiQuality),
        WifiAnalysis = new WifiAnalyzer().Analyze(TestData.WifiSnapshot(wifiQuality), TestData.WirelessAdapter(powerSaving), null),
        Gateway = TestData.Stats(2, 2, 3),
        External = external ?? TestData.Stats(20, 21, 22, 20),
        Bufferbloat = bufferbloat,
        DnsReport = dns
    };

    [Fact]
    public void HealthyConnectionReportsNoBottleneck()
    {
        var findings = _analyzer.Analyze(Input());

        Assert.Single(findings);
        Assert.Equal(BottleneckClass.None, findings[0].Class);
        Assert.Empty(_analyzer.Recommend(Input(), findings));
    }

    [Fact]
    public void PowerSavingCreatesAReversibleLowRiskChange()
    {
        var input = Input(powerSaving: true);
        var findings = _analyzer.Analyze(input);
        var recommendations = _analyzer.Recommend(input, findings);

        Assert.Contains(findings, f => f.Class == BottleneckClass.AdapterPowerManagement);
        var power = Assert.Single(recommendations, r => r.Change?.Kind == OptimizationKind.AdapterPowerManagement);
        Assert.True(power.Change!.AutoApplicable);
        Assert.Equal(RiskLevel.Low, power.Change.Risk);
        Assert.Equal((24 | 0x18).ToString(), power.Change.ProposedValue);
    }

    [Fact]
    public void ExternalLossIsReportedAsOutsideWindows()
    {
        var findings = _analyzer.Analyze(Input(external: TestData.WithLoss(20, 1)));

        var loss = Assert.Single(findings, f => f.Class == BottleneckClass.ExternalInstability);
        Assert.True(loss.IsOutsideWindows);
        Assert.Equal(Severity.Medium, loss.Severity);
    }

    [Fact]
    public void BufferbloatProducesAdviceWithoutAnAutomaticChange()
    {
        var bufferbloat = new BufferbloatResult
        {
            Idle = TestData.Stats(20, 20, 21),
            DownloadLoaded = TestData.Stats(300, 320, 310),
            UploadLoaded = TestData.Stats(60, 61, 62),
            DownloadIncreaseMs = 290,
            UploadIncreaseMs = 40,
            Grade = BufferbloatGrade.F,
            Culprit = BufferbloatCulprit.Download,
            LoadedLossPercent = 0.5
        };

        var input = Input(bufferbloat: bufferbloat);
        var findings = _analyzer.Analyze(input);
        var recommendations = _analyzer.Recommend(input, findings);

        Assert.Contains(findings, f => f.Class == BottleneckClass.Bufferbloat);
        var advice = Assert.Single(recommendations, r => r.Id == "bufferbloat-advice");
        Assert.Null(advice.Change);
        Assert.Contains("router", advice.ExpectedBenefit, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BetterDnsCreatesAChangeWhenTheGainIsReal()
    {
        var dns = new DnsBenchmarkReport
        {
            StartedAt = DateTimeOffset.Now.AddSeconds(-4),
            CompletedAt = DateTimeOffset.Now,
            Results = new[]
            {
                new DnsResolverResult
                {
                    Name = "Cloudflare", Servers = new[] { "1.1.1.1" }, Queries = 8, Successful = 8,
                    MedianMs = 10, ReliabilityPercent = 100, Score = 10, Rank = 1
                },
                new DnsResolverResult
                {
                    Name = "Current Windows DNS (ISP)", Servers = new[] { "203.0.113.53" }, Queries = 8, Successful = 8,
                    MedianMs = 45, ReliabilityPercent = 100, Score = 45, Rank = 2
                }
            },
            RecommendedResolver = "Cloudflare"
        };

        var input = Input(dns: dns);
        var findings = _analyzer.Analyze(input);
        var recommendations = _analyzer.Recommend(input, findings);

        Assert.Contains(findings, f => f.Class == BottleneckClass.DnsPerformance);
        var change = Assert.Single(recommendations, r => r.Change?.Kind == OptimizationKind.DnsServers);
        Assert.Equal("1.1.1.1", change.Change!.ProposedValue);
        Assert.True(change.Change.AutoApplicable);
    }
}

public class SmartOptimizeServiceTests
{
    private static SmartOptimizeService Build(
        FakeNetworkInfoProvider network,
        FakeDiagnostics diagnostics,
        FakeAdapterSettings adapterSettings,
        FakeChangeApplier applier,
        InMemoryJournal journal,
        out FakeWifiProvider wifi)
    {
        wifi = new FakeWifiProvider { Snapshot = TestData.WifiSnapshot(90) };

        return new SmartOptimizeService(
            network,
            wifi,
            new WifiAnalyzer(),
            diagnostics,
            new FakeDnsBenchmark(),
            adapterSettings,
            new BottleneckAnalyzer(),
            applier,
            journal);
    }

    [Fact]
    public async Task HealthyConnectionNeedsNoChange()
    {
        var network = new FakeNetworkInfoProvider();
        var diagnostics = new FakeDiagnostics();
        var settings = new FakeAdapterSettings { Snapshot = new AdapterSettingsSnapshot { PowerSavingAllowed = false, PnpCapabilities = 24 } };
        var applier = new FakeChangeApplier();
        var journal = new InMemoryJournal();
        var service = Build(network, diagnostics, settings, applier, journal, out _);

        var report = await service.RunAsync(new SmartOptimizeRequest
        {
            ApplyChanges = true,
            IncludeBufferbloat = false,
            IncludeWifiScan = false
        }, null, CancellationToken.None);

        Assert.Empty(applier.Applied);
        Assert.Equal(OptimizationOutcome.NoChangeNeeded, report.Outcome);
        Assert.Contains("No measurable bottleneck", report.Verdict);
        Assert.False(report.MeasuredImprovement);
        Assert.Equal(0, diagnostics.MeasureCalls);
    }

    [Fact]
    public async Task WeakWifiEnablesPowerSavingChangeAndVerifiesIt()
    {
        var network = new FakeNetworkInfoProvider { Adapters = new[] { TestData.WirelessAdapter(powerSaving: true) } };
        var diagnostics = new FakeDiagnostics();
        var settings = new FakeAdapterSettings();
        var applier = new FakeChangeApplier();
        var journal = new InMemoryJournal();

        var wifi = new FakeWifiProvider { Snapshot = TestData.WifiSnapshot(30) };
        var service = new SmartOptimizeService(
            network, wifi, new WifiAnalyzer(), diagnostics, new FakeDnsBenchmark(), settings,
            new BottleneckAnalyzer(), applier, journal);

        var report = await service.RunAsync(new SmartOptimizeRequest
        {
            ApplyChanges = true,
            IncludeBufferbloat = false,
            IncludeWifiScan = false
        }, null, CancellationToken.None);

        Assert.Single(applier.Applied);
        Assert.Equal(OptimizationOutcome.Applied, report.Outcome);
        Assert.True(report.MeasuredImprovement);
        Assert.Equal(1, diagnostics.MeasureCalls);
        Assert.Contains(report.Changes, c => c.Outcome == ChangeOutcome.Applied && c.Verified);
        Assert.NotEmpty(journal.Records);
        Assert.Contains("not VALORANT in-game ping", report.Verdict);
    }

    [Fact]
    public async Task MissingAdministratorRightsSkipsTheChange()
    {
        var network = new FakeNetworkInfoProvider
        {
            Adapters = new[] { TestData.WirelessAdapter(powerSaving: true) },
            Inventory = new SystemInventory { IsElevated = false, IsWindows = true }
        };

        var wifi = new FakeWifiProvider { Snapshot = TestData.WifiSnapshot(30) };
        var applier = new FakeChangeApplier();
        var service = new SmartOptimizeService(
            network, wifi, new WifiAnalyzer(), new FakeDiagnostics(), new FakeDnsBenchmark(),
            new FakeAdapterSettings(), new BottleneckAnalyzer(), applier, new InMemoryJournal());

        var report = await service.RunAsync(new SmartOptimizeRequest { ApplyChanges = true, IncludeBufferbloat = false }, null, CancellationToken.None);

        Assert.Empty(applier.Applied);
        Assert.Contains(report.Changes, c => c.Outcome == ChangeOutcome.Skipped);
        Assert.Equal(OptimizationOutcome.NoChangeNeeded, report.Outcome);
    }

    [Fact]
    public async Task RollbackRestoresTheRecordedValue()
    {
        var network = new FakeNetworkInfoProvider { Adapters = new[] { TestData.WirelessAdapter(powerSaving: true) } };
        var wifi = new FakeWifiProvider { Snapshot = TestData.WifiSnapshot(30) };
        var applier = new FakeChangeApplier();
        var journal = new InMemoryJournal();
        var service = new SmartOptimizeService(
            network, wifi, new WifiAnalyzer(), new FakeDiagnostics(), new FakeDnsBenchmark(),
            new FakeAdapterSettings(), new BottleneckAnalyzer(), applier, journal);

        var report = await service.RunAsync(new SmartOptimizeRequest { ApplyChanges = true, IncludeBufferbloat = false }, null, CancellationToken.None);
        var result = await service.RollbackAsync(report.RunId, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotEmpty(result.Steps);
        Assert.All(journal.Records, r => Assert.True(r.RolledBack));
    }

    [Fact]
    public async Task NoAdapterProducesAFailedReport()
    {
        var network = new FakeNetworkInfoProvider { Adapters = Array.Empty<NetworkAdapterInfo>() };
        var service = Build(network, new FakeDiagnostics(), new FakeAdapterSettings(), new FakeChangeApplier(), new InMemoryJournal(), out _);

        var report = await service.RunAsync(new SmartOptimizeRequest(), null, CancellationToken.None);

        Assert.Equal(OptimizationOutcome.Failed, report.Outcome);
        Assert.Contains("No connected network adapter", report.Verdict);
    }
}

public class GamingSessionTests
{
    [Fact]
    public async Task SpikesAreDetectedAndScored()
    {
        var monitor = new FakeMonitor();
        var service = new GamingSessionService(monitor);

        await service.StartAsync(new GamingModeOptions { SpikeThresholdMs = 60 }, CancellationToken.None);
        Assert.True(service.IsActive);

        monitor.Publish(20, 21, 22, 20, 21, 22, 21, 150);

        var summary = await service.StopAsync();

        Assert.NotNull(summary);
        Assert.False(service.IsActive);
        Assert.Single(summary!.Spikes);
        Assert.InRange(summary.StabilityScore, 0, 100);
        Assert.Contains(summary.Limitations, l => l.Contains("Vanguard", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LossAddsAWarning()
    {
        var monitor = new FakeMonitor();
        var service = new GamingSessionService(monitor);
        await service.StartAsync(new GamingModeOptions(), CancellationToken.None);

        monitor.Publish(20, 21, 22, 20, 21);
        var summary = await service.StopAsync();

        Assert.NotNull(summary);
        Assert.False(string.IsNullOrWhiteSpace(summary!.Verdict));
    }

    [Fact]
    public void SafetyBoundariesAreExplicit()
    {
        Assert.Contains(VanguardSafetyBoundaries.ProhibitedOperations, p => p.Contains("injection", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(VanguardSafetyBoundaries.ProhibitedOperations, p => p.Contains("memory", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(VanguardSafetyBoundaries.AllowedOperations, p => p.Contains("ICMP", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("not interact", VanguardSafetyBoundaries.Statement, StringComparison.OrdinalIgnoreCase);
    }
}
