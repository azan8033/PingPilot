using System.Text;
using PingPilot.Core.Models;
using PingPilot.Dns;
using PingPilot.Wifi;
using Xunit;

namespace PingPilot.UnitTests;

public class DnsMessageTests
{
    [Fact]
    public void QueryEncodesHeaderAndLabels()
    {
        var query = DnsMessage.CreateQuery(0xBEEF, "www.example.com");

        Assert.Equal(0xBE, query[0]);
        Assert.Equal(0xEF, query[1]);
        Assert.Equal(0x01, query[2]); // recursion desired
        Assert.Equal(0x00, query[3]);
        Assert.Equal(0x00, query[4]);
        Assert.Equal(0x01, query[5]); // one question

        Assert.Equal(3, query[12]);
        Assert.Equal("www", Encoding.ASCII.GetString(query, 13, 3));
        Assert.Equal(7, query[16]);
        Assert.Equal("example", Encoding.ASCII.GetString(query, 17, 7));
        Assert.Equal(3, query[24]);
        Assert.Equal("com", Encoding.ASCII.GetString(query, 25, 3));
        Assert.Equal(0, query[28]);
        Assert.Equal(new byte[] { 0x00, 0x01, 0x00, 0x01 }, query[29..33]);
        Assert.Equal(33, query.Length);
    }

    [Fact]
    public void QueryRejectsInvalidNames()
    {
        Assert.Throws<ArgumentException>(() => DnsMessage.CreateQuery(1, "bad name.com"));
        Assert.Throws<ArgumentException>(() => DnsMessage.CreateQuery(1, string.Empty));
        Assert.Throws<ArgumentException>(() => DnsMessage.CreateQuery(1, new string('a', 64) + ".com"));
        Assert.Throws<ArgumentException>(() => DnsMessage.CreateQuery(1, "host!.com"));
    }

    [Fact]
    public void ResponseParsesHeader()
    {
        var response = new byte[12];
        response[0] = 0x12;
        response[1] = 0x34;
        response[2] = 0x81; // response, recursion available
        response[3] = 0x80; // no error
        response[6] = 0x00;
        response[7] = 0x02; // two answers

        Assert.True(DnsMessage.TryParseResponse(response, out var parsed));
        Assert.Equal(0x1234, parsed.Id);
        Assert.True(parsed.IsResponse);
        Assert.True(parsed.HasAnswers);
        Assert.Equal(2, parsed.AnswerCount);
    }

    [Fact]
    public void NxDomainIsNotSuccess()
    {
        var response = new byte[12];
        response[2] = 0x81;
        response[3] = 0x83; // rcode 3

        Assert.True(DnsMessage.TryParseResponse(response, out var parsed));
        Assert.False(parsed.IsNoError);
        Assert.False(parsed.HasAnswers);
        Assert.Equal(3, parsed.ResponseCode);
    }

    [Fact]
    public void ShortMessageIsRejected()
    {
        Assert.False(DnsMessage.TryParseResponse(new byte[4], out _));
    }
}

public class DnsBenchmarkTests
{
    private sealed class FakeTransport : IDnsTransport
    {
        public Dictionary<string, double?> LatencyByServer { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<DnsProbeOutcome> QueryAsync(string server, string domain, int timeoutMs, CancellationToken cancellationToken)
        {
            if (LatencyByServer.TryGetValue(server, out var latency) && latency is { } value)
            {
                return Task.FromResult(new DnsProbeOutcome(server, server, domain, value, true, null, DateTimeOffset.Now));
            }

            return Task.FromResult(new DnsProbeOutcome(server, server, domain, null, false, "timeout", DateTimeOffset.Now));
        }
    }

    private static IReadOnlyList<DnsResolverDefinition> Resolvers() => new[]
    {
        new DnsResolverDefinition("Fast", new[] { "10.0.0.1" }),
        new DnsResolverDefinition("Slow", new[] { "10.0.0.2" }),
        new DnsResolverDefinition("Dead", new[] { "10.0.0.3" })
    };

    [Fact]
    public async Task BenchmarkRanksFastResolverFirst()
    {
        var transport = new FakeTransport();
        transport.LatencyByServer["10.0.0.1"] = 8;
        transport.LatencyByServer["10.0.0.2"] = 60;

        var service = new DnsBenchmarkService(transport);
        var report = await service.RunAsync(new DnsBenchmarkOptions
        {
            Resolvers = Resolvers(),
            Domains = new[] { "a.example.com", "b.example.com" },
            Rounds = 2
        }, null, CancellationToken.None);

        var fast = report.Results.First(r => r.Name == "Fast");
        var dead = report.Results.First(r => r.Name == "Dead");

        Assert.Equal(4, fast.Queries);
        Assert.Equal(100, fast.ReliabilityPercent);
        Assert.Equal(1, fast.Rank);
        Assert.False(dead.HasData);
        Assert.Equal(0, dead.ReliabilityPercent);
        Assert.Equal("Fast", report.RecommendedResolver);
        Assert.Contains("DNS", report.LimitationNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScorePenalisesTimeoutsAndJitter()
    {
        var quick = DnsBenchmarkService.Score(20, 100, 0);
        var slow = DnsBenchmarkService.Score(40, 100, 0);
        var unreliable = DnsBenchmarkService.Score(20, 50, 0);

        Assert.True(quick < slow);
        Assert.True(quick < unreliable);
        Assert.Equal(double.MaxValue, DnsBenchmarkService.Score(20, 0, 0));
    }

    [Fact]
    public void BuildResultReportsNotesForTheSystemResolver()
    {
        var outcomes = new[]
        {
            new DnsProbeOutcome("Current", "203.0.113.53", "a.com", 15, true, null, DateTimeOffset.Now),
            new DnsProbeOutcome("Current", "203.0.113.53", "b.com", null, false, "timeout", DateTimeOffset.Now)
        };

        var result = DnsBenchmarkService.BuildResult(new DnsResolverDefinition("Current Windows DNS (ISP)", new[] { "203.0.113.53" }, IsSystem: true), outcomes);

        Assert.Equal(50, result.ReliabilityPercent);
        Assert.Equal(1, result.TimedOut);
        Assert.Contains(result.Notes, n => n.Contains("currently uses", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Notes, n => n.Contains("timed out", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CatalogIncludesPublicSystemAndCustomResolvers()
    {
        var catalog = DnsResolverCatalog.Build(new[] { "203.0.113.53" }, new[] { "192.0.2.10" });

        Assert.Contains(catalog, r => r.Name == "Cloudflare");
        Assert.Contains(catalog, r => r.IsSystem && r.Servers.Contains("203.0.113.53"));
        Assert.Contains(catalog, r => r.IsCustom && r.Servers.Contains("192.0.2.10"));
    }
}

public class WifiAnalyzerTests
{
    private readonly WifiAnalyzer _analyzer = new();

    [Fact]
    public void StrongConnectionHasNoIssues()
    {
        var analysis = _analyzer.Analyze(TestData.WifiSnapshot(90), TestData.WirelessAdapter(), null);

        Assert.Empty(analysis.Issues);
        Assert.Empty(analysis.Recommendations);
    }

    [Fact]
    public void MissingWirelessHardwareIsReported()
    {
        var analysis = _analyzer.Analyze(WifiSnapshot.Unavailable("no adapter"), null, null);

        Assert.Contains(analysis.Issues, i => i.Kind == WifiIssueKind.NoWirelessAdapter);
    }

    [Fact]
    public void DisconnectedWifiIsReported()
    {
        var snapshot = new WifiSnapshot { IsWirelessAvailable = true, IsConnected = false };
        var analysis = _analyzer.Analyze(snapshot, TestData.WirelessAdapter(), null);

        Assert.Contains(analysis.Issues, i => i.Kind == WifiIssueKind.NotConnected && i.Severity == Severity.High);
    }

    [Fact]
    public void WeakSignalProducesGuidance()
    {
        var analysis = _analyzer.Analyze(TestData.WifiSnapshot(25), TestData.WirelessAdapter(), null);

        Assert.Contains(analysis.Issues, i => i.Kind == WifiIssueKind.VeryWeakSignal);
        Assert.Contains(analysis.Recommendations, r => r.Title.Contains("Move closer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ChannelCongestionIsCounted()
    {
        var neighbours = Enumerable.Range(1, 5).Select(i => new WifiNetworkInfo
        {
            Ssid = $"Neighbour {i}",
            SignalQualityPercent = 60,
            Channel = 6,
            FrequencyMhz = 2437,
            Band = WifiBand.Ghz24
        }).ToArray();

        var analysis = _analyzer.Analyze(TestData.WifiSnapshot(80, 6, WifiBand.Ghz24, neighbours), TestData.WirelessAdapter(), null);

        Assert.Equal(5, analysis.CoChannelNeighbourCount);
        Assert.Equal(5, analysis.OverlappingNeighbourCount);
        Assert.Contains(analysis.Issues, i => i.Kind == WifiIssueKind.ChannelCongestion && i.Severity == Severity.High);
    }

    [Fact]
    public void FiveGhzIsOnlySuggestedWhenItIsMeasurablyStronger()
    {
        var strong5 = new WifiNetworkInfo { Ssid = "Fast5", SignalQualityPercent = 90, Channel = 36, FrequencyMhz = 5180, Band = WifiBand.Ghz5 };
        var weak5 = new WifiNetworkInfo { Ssid = "Weak5", SignalQualityPercent = 40, Channel = 44, FrequencyMhz = 5220, Band = WifiBand.Ghz5 };

        var strong = _analyzer.Analyze(TestData.WifiSnapshot(50, 1, WifiBand.Ghz24, strong5), TestData.WirelessAdapter(), null);
        var weak = _analyzer.Analyze(TestData.WifiSnapshot(50, 1, WifiBand.Ghz24, weak5), TestData.WirelessAdapter(), null);

        Assert.Contains(strong.Issues, i => i.Kind == WifiIssueKind.ConnectedToSlowBand);
        Assert.DoesNotContain(weak.Issues, i => i.Kind == WifiIssueKind.ConnectedToSlowBand);
    }

    [Fact]
    public void PowerSavingAndOldDriverAreReported()
    {
        var adapter = TestData.WirelessAdapter(powerSaving: true) with { DriverDate = "2016-01-01" };
        var analysis = _analyzer.Analyze(TestData.WifiSnapshot(90), adapter, null);

        Assert.Contains(analysis.Issues, i => i.Kind == WifiIssueKind.PowerSavingEnabled);
        Assert.Contains(analysis.Issues, i => i.Kind == WifiIssueKind.DriverProblem);
    }

    [Fact]
    public void LimitationsMentionTheScanCache()
    {
        var analysis = _analyzer.Analyze(TestData.WifiSnapshot(90), TestData.WirelessAdapter(), null);

        Assert.Contains(analysis.Limitations, l => l.Contains("scan cache", StringComparison.OrdinalIgnoreCase));
    }
}
