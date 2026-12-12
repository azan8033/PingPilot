namespace PingPilot.Core.Models;

public sealed record BandwidthResult
{
    public bool Success { get; init; }
    public double? MegabitsPerSecond { get; init; }
    public double BytesTransferred { get; init; }
    public TimeSpan Duration { get; init; }
    public string Method { get; init; } = string.Empty;
    public string? Endpoint { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset MeasuredAt { get; init; } = DateTimeOffset.Now;

    public static BandwidthResult Fail(string error, string method) => new() { Success = false, Error = error, Method = method };
}

/// <summary>One full diagnostic pass. Every field is measured or explicitly unavailable.</summary>
public sealed record DiagnosticReport
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;
    public NetworkAdapterInfo? Adapter { get; init; }
    public SystemInventory? System { get; init; }
    public WifiSnapshot? Wifi { get; init; }
    public WifiAnalysis? WifiAnalysis { get; init; }
    public LatencyStatistics Gateway { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics External { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics DnsLookup { get; init; } = LatencyStatistics.Empty;
    public BufferbloatResult? Bufferbloat { get; init; }
    public BandwidthResult? Download { get; init; }
    public BandwidthResult? Upload { get; init; }
    public IReadOnlyList<BottleneckFinding> Findings { get; init; } = Array.Empty<BottleneckFinding>();
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public TimeSpan Duration => CompletedAt - StartedAt;
}

public sealed record DiagnosticProgress(string Phase, double Percent, string Message);

public sealed record DiagnosticOptions
{
    public ProbeTarget ExternalTarget { get; init; } = new("1.1.1.1", MeasurementMethod.Icmp, null, "Cloudflare 1.1.1.1");
    public ProbeTarget? GatewayTarget { get; init; }
    public int ExternalSampleCount { get; init; } = 20;
    public int GatewaySampleCount { get; init; } = 10;
    public int SampleIntervalMs { get; init; } = 200;
    public bool IncludeBufferbloat { get; init; } = true;
    public bool IncludeBandwidth { get; init; }
    public BufferbloatOptions Bufferbloat { get; init; } = BufferbloatOptions.Default;
}

/// <summary>Recorded sample for the performance history table.</summary>
public sealed record MeasurementRecord
{
    public long Id { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public string Target { get; init; } = string.Empty;
    public string Method { get; init; } = string.Empty;
    public double? RoundTripMs { get; init; }
    public bool Success { get; init; }
    public string? SessionId { get; init; }
}

/// <summary>One aggregated history point used by the performance history chart.</summary>
public sealed record LatencyHistoryPoint(
    DateTimeOffset Timestamp,
    double AverageMs,
    double P95Ms,
    double JitterMs,
    double LossPercent,
    int Samples);
