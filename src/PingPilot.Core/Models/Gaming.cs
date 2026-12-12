namespace PingPilot.Core.Models;

public enum MonitoringIntensity
{
    Low,
    Balanced,
    Aggressive
}

public sealed record GamingModeOptions
{
    public string GameName { get; init; } = "VALORANT";
    public ProbeTarget Target { get; init; } = new("1.1.1.1", MeasurementMethod.Icmp, null, "Cloudflare 1.1.1.1");
    public MonitoringIntensity Intensity { get; init; } = MonitoringIntensity.Balanced;
    public int SpikeThresholdMs { get; init; } = 60;
    public bool PersistSamples { get; init; } = true;

    public int IntervalMs => Intensity switch
    {
        MonitoringIntensity.Low => 3000,
        MonitoringIntensity.Aggressive => 500,
        _ => 1000
    };

    /// <summary>Gaming mode must stay light on CPU. Aggressive probes every 500 ms and is opt-in.</summary>
    public int WindowSize => Intensity == MonitoringIntensity.Low ? 100 : 240;
}

public sealed record LatencySpike(DateTimeOffset At, double RoundTripMs, double BaselineMedianMs, string Reason);

public sealed record GamingSessionSummary
{
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset EndedAt { get; init; }
    public TimeSpan Duration { get; init; }
    public string GameName { get; init; } = "VALORANT";
    public string Target { get; init; } = string.Empty;
    public MeasurementMethod Method { get; init; }
    public LatencyStatistics Statistics { get; init; } = LatencyStatistics.Empty;
    public IReadOnlyList<LatencySpike> Spikes { get; init; } = Array.Empty<LatencySpike>();
    public int StabilityScore { get; init; }
    public string Verdict { get; init; } = string.Empty;
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Limitations { get; init; } = new[]
    {
        "Gaming Mode measures a network path to a public probe target. It cannot read VALORANT match traffic.",
        "Riot Vanguard is not touched. PingPilot never injects, hooks, reads game memory or installs kernel components.",
        "The displayed latency is a network measurement, not the in-game ping counter."
    };
}

/// <summary>Stability scoring. Loss and jitter cost more than average latency.</summary>
public static class ConnectionStability
{
    public static int Score(LatencyStatistics stats, double spikeThresholdMs = 60)
    {
        if (!stats.HasData)
        {
            return 0;
        }

        var score = 100.0;

        score -= Math.Min(40, stats.LossPercent * 8);
        score -= Math.Min(25, stats.JitterMs * 0.8);
        score -= Math.Min(15, Math.Max(0, stats.P95Ms - Math.Max(stats.MedianMs, 1)) * 0.15);
        score -= Math.Min(10, stats.OutageCount * 2.5);
        score -= Math.Min(10, Math.Max(0, stats.MaximumMs - spikeThresholdMs) * 0.1);

        return (int)Math.Clamp(Math.Round(score), 0, 100);
    }

    public static string Verdict(int score) => score switch
    {
        >= 90 => "Excellent and stable",
        >= 75 => "Good",
        >= 60 => "Usable, with some instability",
        >= 40 => "Unstable",
        _ => "Poor connection stability"
    };
}
