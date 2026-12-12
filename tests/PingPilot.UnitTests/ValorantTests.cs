using PingPilot.Core.Models;
using PingPilot.Gaming.Valorant;
using Xunit;

namespace PingPilot.UnitTests;

public class ValorantLogParserTests
{
    [Fact]
    public void RegionComesFromRegionUrl()
    {
        var scan = ValorantLogParser.Parse(new[] { "[GET https://eu.api.riotgames.com/regions/na/players/abc] done" });

        Assert.Equal("na", scan.Region);
    }

    [Fact]
    public void RegionAndShardComeFromGlzUrl()
    {
        var scan = ValorantLogParser.Parse(new[] { "[GET https://glz-ap-1.ap.a.pvp.net/core-game/v1/matches/123]" });

        Assert.Equal("ap", scan.Region);
        Assert.Equal("ap", scan.Shard);
    }

    [Fact]
    public void MatchStateAndIdAreRead()
    {
        var scan = ValorantLogParser.Parse(new[]
        {
            "[2026.01.01-10.00.00:000][  0]LogShooterGameState: Reconcile called with the current state: InGame",
            "[2026.01.01-10.00.00:001][  0]LogShooterGameState: MatchId: 5f0c2b0c-1111-4a4a-9d9d-000000000001"
        });

        Assert.Equal("InGame", scan.MatchState);
        Assert.Equal("5f0c2b0c-1111-4a4a-9d9d-000000000001", scan.MatchId);
        Assert.Equal(2, scan.Evidence.Count);
    }

    [Fact]
    public void MapAndAgentAreRead()
    {
        var scan = ValorantLogParser.Parse(new[]
        {
            "[2026.01.01-10.00.00:000][  1]LogShooterGameState: Map Name: Bonsai|PersistenceLevel",
            "[2026.01.01-10.00.00:000][  2]LogShooterGameState: Current character: Default__Clay_PC_C"
        });

        Assert.Equal("Bonsai", scan.Map);
        Assert.Equal("Clay", scan.Agent);
    }

    [Fact]
    public void LastMatchingLineWins()
    {
        var scan = ValorantLogParser.Parse(new[]
        {
            "Reconcile called with the current state: MainMenu",
            "Reconcile called with the current state: InGame"
        });

        Assert.Equal("InGame", scan.MatchState);
    }

    [Fact]
    public void UnknownLinesProduceNoValues()
    {
        var scan = ValorantLogParser.Parse(new[] { "LogRiotClient: nothing useful here", string.Empty });

        Assert.Null(scan.Region);
        Assert.Null(scan.MatchState);
        Assert.Null(scan.MatchId);
        Assert.Empty(scan.Evidence);
    }

    [Fact]
    public void EvidenceIsBounded()
    {
        var lines = Enumerable.Range(0, 20).Select(i => $"Reconcile called with the current state: State{i}").ToArray();

        var scan = ValorantLogParser.Parse(lines);

        Assert.Equal(ValorantLogParser.MaxEvidence, scan.Evidence.Count);
    }
}

public class ValorantServerCatalogTests
{
    [Theory]
    [InlineData("43.229.65.1")]
    [InlineData("151.106.248.1")]
    [InlineData("103.219.128.1")]
    [InlineData("162.249.72.1")]
    [InlineData("192.207.0.1")]
    [InlineData("151.106.249.1")]
    [InlineData("45.7.37.1")]
    public void RiotDocumentedAddressIsInTheCatalog(string host)
    {
        Assert.Contains(ValorantServerCatalog.All, s => s.Host == host);
    }

    [Fact]
    public void EveryAddressIsAValidIpv4Address()
    {
        Assert.All(ValorantServerCatalog.All, s => Assert.True(System.Net.IPAddress.TryParse(s.Host, out _)));
    }

    [Fact]
    public void ForRegionReturnsTheRegionAddresses()
    {
        var ap = ValorantServerCatalog.ForRegion("ap");
        var na = ValorantServerCatalog.ForRegion("NA");

        Assert.Contains(ap, s => s.Host == "43.229.65.1");
        Assert.Contains(ap, s => s.Host == "151.106.248.1");
        Assert.Contains(na, s => s.Host == "192.207.0.1");
        Assert.DoesNotContain(na, s => s.Host == "43.229.65.1");
    }

    [Fact]
    public void UnknownAndMissingRegionReturnTheFullList()
    {
        Assert.Equal(ValorantServerCatalog.All.Count, ValorantServerCatalog.ForRegion(null).Count);
        Assert.Equal(ValorantServerCatalog.All.Count, ValorantServerCatalog.ForRegion("unknown-code").Count);
    }

    [Fact]
    public void ProbeTargetUsesIcmp()
    {
        var target = ValorantServerCatalog.ForRegion("eu")[0].ToProbeTarget();

        Assert.Equal(MeasurementMethod.Icmp, target.Method);
        Assert.Contains("VALORANT", target.DisplayName);
    }
}

public class ValorantServiceTests
{
    [Fact]
    public async Task MeasureComputesStatisticsFromRealProbes()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => 30 };
        var service = new ValorantService(factory, null, new FakeClock(), null);

        var report = await service.MeasureAsync(ValorantServerCatalog.ForRegion("na")[0], 12, 300, CancellationToken.None);

        Assert.Equal(12, report.Statistics.Sent);
        Assert.Equal(30, report.Statistics.AverageMs);
        Assert.Contains("in-game ping", string.Join(' ', report.Notes));
        Assert.Equal(12, factory.ProbeCount);
    }

    [Fact]
    public async Task SampleCountIsClamped()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => 25 };
        var service = new ValorantService(factory, null, new FakeClock(), null);

        var report = await service.MeasureAsync(ValorantServerCatalog.ForRegion("na")[0], 1000, 10, CancellationToken.None);

        Assert.Equal(50, report.Statistics.Sent);
    }

    [Fact]
    public async Task NoReplyIsReportedAsUnavailable()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => null };
        var service = new ValorantService(factory, null, new FakeClock(), null);

        var report = await service.MeasureAsync(ValorantServerCatalog.ForRegion("na")[0], 5, 100, CancellationToken.None);

        Assert.False(report.Statistics.HasData);
        Assert.Equal("Unavailable", report.Summary);
        Assert.Contains("does not invent", string.Join(' ', report.Notes));
    }

    [Fact]
    public async Task CancellationStopsTheMeasurement()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => 20 };
        var service = new ValorantService(factory, null, new FakeClock(), null);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.MeasureAsync(ValorantServerCatalog.ForRegion("na")[0], 8, 100, cts.Token));
    }
}

public class ValorantLogReaderTests
{
    [Fact]
    public async Task ReaderParsesARealLookingLogFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pp-valorant-{Guid.NewGuid():N}.log");
        await File.WriteAllLinesAsync(path, new[]
        {
            "[2026.01.01-10.00.00:000][  0]LogShooterGameState: [GET https://glz-eu-1.eu.a.pvp.net/pregame/v1/players/abc]",
            "[2026.01.01-10.00.00:001][  0]LogShooterGameState: Reconcile called with the current state: InGame",
            "[2026.01.01-10.00.00:002][  0]LogShooterGameState: Map Name: Port|PersistenceLevel"
        });

        try
        {
            var status = await new ValorantLogReader().ReadAsync(path, CancellationToken.None);

            Assert.True(status.LogFound);
            Assert.Equal("eu", status.Region);
            Assert.Equal("eu", status.Shard);
            Assert.True(status.InMatch);
            Assert.Equal("Port", status.Map);
            Assert.NotEmpty(status.Evidence);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task MissingLogIsReportedAndNotGuessed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pp-valorant-missing-{Guid.NewGuid():N}.log");

        var status = await new ValorantLogReader().ReadAsync(path, CancellationToken.None);

        Assert.False(status.LogFound);
        Assert.Null(status.Region);
        Assert.False(status.InMatch);
        Assert.Contains(status.Notes, n => n.Contains("Start VALORANT", StringComparison.Ordinal));
    }
}
