namespace PingPilot.Core.Models;

/// <summary>How a latency value was measured. The method is always reported with the number.</summary>
public enum MeasurementMethod
{
    Icmp,
    Tcp,
    Dns,
    Http
}

public sealed record LatencySample(
    DateTimeOffset Timestamp,
    string Target,
    MeasurementMethod Method,
    double? RoundTripMs,
    bool Success,
    string? Error = null)
{
    public static LatencySample Ok(DateTimeOffset timestamp, string target, MeasurementMethod method, double roundTripMs) =>
        new(timestamp, target, method, roundTripMs, true);

    public static LatencySample Failed(DateTimeOffset timestamp, string target, MeasurementMethod method, string error) =>
        new(timestamp, target, method, null, false, error);
}

/// <summary>Aggregated latency statistics. All values are derived from real samples, never estimated.</summary>
public sealed record LatencyStatistics
{
    public int Sent { get; init; }
    public int Received { get; init; }
    public int OutageCount { get; init; }
    public double LossPercent { get; init; }
    public double AverageMs { get; init; }
    public double MedianMs { get; init; }
    public double P95Ms { get; init; }
    public double MaximumMs { get; init; }
    public double MinimumMs { get; init; }
    public double JitterMs { get; init; }
    public double StdDevMs { get; init; }

    public bool HasData => Received > 0;

    public static LatencyStatistics Empty { get; } = new();

    /// <summary>Least squares jitter proxy is not used. Jitter is the mean absolute difference of consecutive successful RTTs.</summary>
    public static LatencyStatistics Compute(IEnumerable<LatencySample>? samples)
    {
        if (samples is null)
        {
            return Empty;
        }

        var list = samples as IReadOnlyList<LatencySample> ?? samples.ToList();
        if (list.Count == 0)
        {
            return Empty;
        }

        var values = new List<double>(list.Count);
        var consecutive = new List<double>(list.Count);
        double? previous = null;
        var failureStreak = 0;
        var outages = 0;

        foreach (var sample in list)
        {
            if (sample.Success && sample.RoundTripMs is { } rtt && rtt >= 0 && !double.IsNaN(rtt))
            {
                values.Add(rtt);
                if (previous is { } p)
                {
                    consecutive.Add(Math.Abs(rtt - p));
                }

                previous = rtt;
                failureStreak = 0;
            }
            else
            {
                failureStreak++;
                previous = null;
                if (failureStreak == 2)
                {
                    outages++;
                }
            }
        }

        if (values.Count == 0)
        {
            return new LatencyStatistics
            {
                Sent = list.Count,
                Received = 0,
                LossPercent = 100,
                OutageCount = outages
            };
        }

        var sorted = values.OrderBy(v => v).ToList();
        var average = values.Average();
        var variance = values.Count > 1 ? values.Sum(v => (v - average) * (v - average)) / (values.Count - 1) : 0;

        return new LatencyStatistics
        {
            Sent = list.Count,
            Received = values.Count,
            LossPercent = Math.Round((list.Count - values.Count) * 100.0 / list.Count, 2),
            OutageCount = outages,
            AverageMs = Math.Round(average, 2),
            MedianMs = Math.Round(Median(sorted), 2),
            P95Ms = Math.Round(Percentile(sorted, 95), 2),
            MinimumMs = Math.Round(sorted[0], 2),
            MaximumMs = Math.Round(sorted[^1], 2),
            JitterMs = Math.Round(consecutive.Count > 0 ? consecutive.Average() : 0, 2),
            StdDevMs = Math.Round(Math.Sqrt(variance), 2)
        };
    }

    public static double Percentile(IReadOnlyList<double> sortedAscending, double percentile)
    {
        if (sortedAscending.Count == 0)
        {
            return 0;
        }

        var rank = (int)Math.Ceiling(percentile / 100.0 * sortedAscending.Count);
        return sortedAscending[Math.Clamp(rank, 1, sortedAscending.Count) - 1];
    }

    private static double Median(IReadOnlyList<double> sortedAscending)
    {
        var count = sortedAscending.Count;
        if (count == 0)
        {
            return 0;
        }

        return count % 2 == 1
            ? sortedAscending[count / 2]
            : (sortedAscending[(count / 2) - 1] + sortedAscending[count / 2]) / 2.0;
    }
}

/// <summary>A bounded window of samples plus the statistics computed from them.</summary>
public sealed record LatencySnapshot(
    IReadOnlyList<LatencySample> Samples,
    LatencyStatistics Statistics,
    DateTimeOffset From,
    DateTimeOffset To)
{
    public static LatencySnapshot Empty { get; } = new(Array.Empty<LatencySample>(), LatencyStatistics.Empty, DateTimeOffset.MinValue, DateTimeOffset.MinValue);
}

/// <summary>What a probe points at. Port is required for TCP probes only.</summary>
public sealed record ProbeTarget(string Host, MeasurementMethod Method = MeasurementMethod.Icmp, int? Port = null, string? Label = null)
{
    public string DisplayName => Label ?? (Port is { } port ? $"{Host}:{port}" : Host);

    public override string ToString() => DisplayName;
}
