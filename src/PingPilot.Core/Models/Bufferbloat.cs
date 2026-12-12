namespace PingPilot.Core.Models;

public enum BufferbloatGrade
{
    Unknown,
    A,
    B,
    C,
    D,
    F
}

public enum BufferbloatCulprit
{
    None,
    Upload,
    Download,
    Both
}

public sealed record BufferbloatOptions
{
    public double DownloadCapMbps { get; init; } = 20;
    public double UploadCapMbps { get; init; } = 5;
    public int IdleSamples { get; init; } = 8;
    public int LoadSeconds { get; init; } = 12;
    public int RecoverySamples { get; init; } = 8;
    public int ProbeIntervalMs { get; init; } = 250;
    public int SampleTimeoutMs { get; init; } = 2000;
    public ProbeTarget IdleProbe { get; init; } = new("1.1.1.1", MeasurementMethod.Icmp, null, "Public probe");
    public string? DownloadUrl { get; init; }
    public string? UploadUrl { get; init; }

    public static BufferbloatOptions Default { get; } = new();
}

public sealed record BufferbloatProgress(string Phase, double Percent, string Message);

public sealed record BufferbloatResult
{
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;
    public LatencyStatistics Idle { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics DownloadLoaded { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics UploadLoaded { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics Recovery { get; init; } = LatencyStatistics.Empty;
    public double? DownloadIncreaseMs { get; init; }
    public double? UploadIncreaseMs { get; init; }
    public double? RecoveryIncreaseMs { get; init; }
    public double LoadedLossPercent { get; init; }
    public BufferbloatGrade Grade { get; init; }
    public BufferbloatCulprit Culprit { get; init; }
    public string Summary { get; init; } = string.Empty;
    public IReadOnlyList<string> Limitations { get; init; } = Array.Empty<string>();

    public bool HasData => Idle.HasData;

    public static BufferbloatResult NotRun(string reason) => new()
    {
        Grade = BufferbloatGrade.Unknown,
        Summary = reason,
        Limitations = new[] { reason }
    };
}

/// <summary>
/// Bufferbloat grading. A stable 50 ms line is better than an unstable 30 ms line, so loss and
/// latency increase under load decide the grade, not the absolute latency.
/// </summary>
public static class BufferbloatGrader
{
    public const string MethodNote =
        "Idle latency is measured first. Then PingPilot sends a capped download and upload load and " +
        "measures latency at the same time. The grade compares loaded latency with idle latency.";

    public static BufferbloatGrade Grade(double idleAverageMs, double loadedAverageMs, double loadedLossPercent)
    {
        if (loadedLossPercent >= 10)
        {
            return BufferbloatGrade.F;
        }

        var increase = Math.Max(0, loadedAverageMs - idleAverageMs);

        if (loadedLossPercent >= 5)
        {
            return BufferbloatGrade.F;
        }

        if (increase < 30 && loadedLossPercent < 1)
        {
            return BufferbloatGrade.A;
        }

        if (increase < 60 && loadedLossPercent < 2)
        {
            return BufferbloatGrade.B;
        }

        if (increase < 120 && loadedLossPercent < 3)
        {
            return BufferbloatGrade.C;
        }

        if (increase < 250 && loadedLossPercent < 5)
        {
            return BufferbloatGrade.D;
        }

        return BufferbloatGrade.F;
    }

    public static BufferbloatCulprit IdentifyCulprit(double? downloadIncreaseMs, double? uploadIncreaseMs, double significantMs = 30)
    {
        var download = downloadIncreaseMs is { } d && d >= significantMs;
        var upload = uploadIncreaseMs is { } u && u >= significantMs;

        return (download, upload) switch
        {
            (true, true) => BufferbloatCulprit.Both,
            (true, false) => BufferbloatCulprit.Download,
            (false, true) => BufferbloatCulprit.Upload,
            _ => BufferbloatCulprit.None
        };
    }

    public static string Describe(BufferbloatGrade grade) => grade switch
    {
        BufferbloatGrade.A => "Good: latency barely rises under load.",
        BufferbloatGrade.B => "Acceptable: latency rises a little under load.",
        BufferbloatGrade.C => "Noticeable buffering under load.",
        BufferbloatGrade.D => "Poor: heavy latency rise under load.",
        BufferbloatGrade.F => "Bad: latency or packet loss makes the link unusable under load.",
        _ => "Not measured."
    };
}
