using PingPilot.Core;
using PingPilot.Core.Models;
using PingPilot.Diagnostics;
using Xunit;

namespace PingPilot.UnitTests;

public class LatencyStatisticsTests
{
    [Fact]
    public void ComputeCalculatesAverageMedianAndPercentiles()
    {
        var stats = TestData.Stats(10, 20, 30, 40, 50, 60, 70, 80, 90, 100);

        Assert.Equal(10, stats.Sent);
        Assert.Equal(10, stats.Received);
        Assert.Equal(55, stats.AverageMs);
        Assert.Equal(55, stats.MedianMs);
        Assert.Equal(100, stats.MaximumMs);
        Assert.Equal(10, stats.MinimumMs);
        Assert.Equal(100, stats.P95Ms);
        Assert.Equal(0, stats.LossPercent);
    }

    [Fact]
    public void ComputeCountsLossAndOutages()
    {
        var samples = new List<LatencySample>
        {
            LatencySample.Ok(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, 20),
            LatencySample.Failed(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, "timeout"),
            LatencySample.Failed(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, "timeout"),
            LatencySample.Failed(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, "timeout"),
            LatencySample.Ok(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, 22),
            LatencySample.Failed(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, "timeout")
        };

        var stats = LatencyStatistics.Compute(samples);

        Assert.Equal(6, stats.Sent);
        Assert.Equal(2, stats.Received);
        Assert.Equal(66.67, stats.LossPercent);
        Assert.Equal(1, stats.OutageCount);
    }

    [Fact]
    public void ComputeReturnsEmptyWhenNothingSucceeded()
    {
        var samples = new[]
        {
            LatencySample.Failed(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, "timeout"),
            LatencySample.Failed(DateTimeOffset.Now, "t", MeasurementMethod.Icmp, "timeout")
        };

        var stats = LatencyStatistics.Compute(samples);

        Assert.False(stats.HasData);
        Assert.Equal(100, stats.LossPercent);
    }

    [Fact]
    public void JitterUsesConsecutiveDifferences()
    {
        var stats = TestData.Stats(20, 30, 20, 30);

        Assert.Equal(25, stats.AverageMs);
        Assert.Equal(10, stats.JitterMs);
    }

    [Fact]
    public void EmptyInputIsSafe()
    {
        var stats = LatencyStatistics.Compute(Array.Empty<LatencySample>());

        Assert.False(stats.HasData);
        Assert.Equal(0, stats.AverageMs);
        Assert.Equal(LatencyStatistics.Empty, stats);
    }
}

public class BufferbloatGraderTests
{
    [Theory]
    [InlineData(20, 30, 0, BufferbloatGrade.A)]
    [InlineData(20, 70, 0, BufferbloatGrade.B)]
    [InlineData(20, 130, 0, BufferbloatGrade.C)]
    [InlineData(20, 200, 0, BufferbloatGrade.D)]
    [InlineData(20, 400, 0, BufferbloatGrade.F)]
    [InlineData(20, 25, 6, BufferbloatGrade.F)]
    public void GradeFollowsIncreaseAndLoss(double idle, double loaded, double loss, BufferbloatGrade expected)
    {
        Assert.Equal(expected, BufferbloatGrader.Grade(idle, loaded, loss));
    }

    [Fact]
    public void CulpritDetectsBothDirections()
    {
        Assert.Equal(BufferbloatCulprit.Upload, BufferbloatGrader.IdentifyCulprit(10, 90));
        Assert.Equal(BufferbloatCulprit.Download, BufferbloatGrader.IdentifyCulprit(90, 10));
        Assert.Equal(BufferbloatCulprit.Both, BufferbloatGrader.IdentifyCulprit(90, 90));
        Assert.Equal(BufferbloatCulprit.None, BufferbloatGrader.IdentifyCulprit(5, 5));
        Assert.Equal(BufferbloatCulprit.None, BufferbloatGrader.IdentifyCulprit(null, null));
    }

    [Fact]
    public void GradesHaveDescriptions()
    {
        foreach (var grade in Enum.GetValues<BufferbloatGrade>())
        {
            Assert.False(string.IsNullOrWhiteSpace(BufferbloatGrader.Describe(grade)));
        }
    }
}

public class StabilityTests
{
    [Fact]
    public void StableLinkScoresHigherThanLossyLink()
    {
        var stable = ConnectionStability.Score(TestData.Stats(50, 51, 50, 49, 50));
        var lossy = ConnectionStability.Score(TestData.WithLoss(4, 6, 50));

        Assert.True(stable > lossy);
        Assert.InRange(stable, 0, 100);
        Assert.InRange(lossy, 0, 100);
    }

    [Fact]
    public void NoDataScoresZero()
    {
        Assert.Equal(0, ConnectionStability.Score(LatencyStatistics.Empty));
        Assert.Equal("Poor connection stability", ConnectionStability.Verdict(0));
    }
}

public class BufferbloatTesterTests
{
    [Fact]
    public async Task StableLinkGetsGradeA()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => 20 };
        var tester = new BufferbloatTester(factory, new FakeLoadTester(), new FakeClock());

        var result = await tester.RunAsync(new BufferbloatOptions
        {
            IdleSamples = 3,
            RecoverySamples = 3,
            LoadSeconds = 2,
            ProbeIntervalMs = 50
        }, null, CancellationToken.None);

        Assert.True(result.HasData);
        Assert.Equal(BufferbloatGrade.A, result.Grade);
        Assert.Equal(BufferbloatCulprit.None, result.Culprit);
        Assert.NotNull(result.DownloadIncreaseMs);
        Assert.InRange(result.DownloadIncreaseMs!.Value, -1, 1);
        Assert.Contains(result.Limitations, l => l.Contains("router", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LoadedLatencySpikeIsDetectedAndBlamed()
    {
        var load = new FakeLoadTester();
        var factory = new FakeProbeFactory
        {
            RttProvider = _ => load.DownloadRunning ? 300 : load.UploadRunning ? 30 : 20
        };

        var tester = new BufferbloatTester(factory, load, new FakeClock());

        var result = await tester.RunAsync(new BufferbloatOptions
        {
            IdleSamples = 3,
            RecoverySamples = 3,
            LoadSeconds = 2,
            ProbeIntervalMs = 50
        }, null, CancellationToken.None);

        Assert.True(result.Grade is BufferbloatGrade.D or BufferbloatGrade.F);
        Assert.True(result.DownloadIncreaseMs > 100);
        Assert.Equal(BufferbloatCulprit.Download, result.Culprit);
        Assert.Contains("download", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnreachableProbeReportsUnknownGrade()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => null };
        var tester = new BufferbloatTester(factory, new FakeLoadTester(), new FakeClock());

        var result = await tester.RunAsync(new BufferbloatOptions { IdleSamples = 2, RecoverySamples = 1, LoadSeconds = 2 }, null, CancellationToken.None);

        Assert.False(result.HasData);
        Assert.Equal(BufferbloatGrade.Unknown, result.Grade);
    }

    [Fact]
    public async Task CancellationStopsTheTest()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => 20 };
        var tester = new BufferbloatTester(factory, new FakeLoadTester(), new FakeClock());
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            tester.RunAsync(new BufferbloatOptions { IdleSamples = 3, LoadSeconds = 2 }, null, cts.Token));
    }
}

public class LatencyMonitorTests
{
    [Fact]
    public async Task MonitorPublishesBoundedSamplesAndStops()
    {
        var factory = new FakeProbeFactory { RttProvider = _ => 25 };
        var monitor = new LatencyMonitor(factory, SystemClock.Instance, null);

        await monitor.StartAsync(new MonitorOptions
        {
            IntervalMs = 30,
            WindowSize = 5,
            PersistSamples = false,
            Target = new ProbeTarget("192.0.2.1", MeasurementMethod.Icmp, null, "test")
        }, CancellationToken.None);

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (monitor.Snapshot.Samples.Count < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        var snapshot = monitor.Snapshot;
        Assert.True(snapshot.Statistics.HasData);
        Assert.InRange(snapshot.Samples.Count, 3, 5);
        Assert.Equal(25, snapshot.Statistics.AverageMs);

        await monitor.StopAsync();
        Assert.False(monitor.IsRunning);
    }

    [Fact]
    public async Task StopWithoutStartIsSafe()
    {
        var monitor = new LatencyMonitor(new FakeProbeFactory());
        await monitor.StopAsync();
        Assert.False(monitor.IsRunning);
    }
}
