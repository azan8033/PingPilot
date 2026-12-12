namespace PingPilot.Core.Models;

/// <summary>
/// One Riot server address that Riot publishes in its own VALORANT tracert guide.
/// PingPilot only measures these documented addresses. It never guesses a server address.
/// </summary>
public sealed record ValorantServerEndpoint
{
    public string Region { get; init; } = "North America";

    /// <summary>Region code as VALORANT writes it in its log (na, eu, ap, kr, latam, br).</summary>
    public string RegionCode { get; init; } = "na";

    public string Host { get; init; } = string.Empty;

    public string Note { get; init; } = string.Empty;

    public string DisplayName => string.IsNullOrEmpty(Note)
        ? $"{Region} — {Host}"
        : $"{Region}, {Note} — {Host}";

    public override string ToString() => DisplayName;

    public ProbeTarget ToProbeTarget() => new(Host, MeasurementMethod.Icmp, null, $"VALORANT {Region} {Host}");
}

/// <summary>
/// What VALORANT's own log file says about the current session. Read-only.
/// A value that the log does not contain stays null and is shown as unavailable.
/// </summary>
public sealed record ValorantLogStatus
{
    public bool LogFound { get; init; }
    public string LogPath { get; init; } = string.Empty;
    public DateTimeOffset? LogWrittenAt { get; init; }
    public string? Region { get; init; }
    public string? Shard { get; init; }
    public string? MatchState { get; init; }
    public string? MatchId { get; init; }
    public string? Map { get; init; }
    public string? Agent { get; init; }
    public IReadOnlyList<string> Evidence { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public bool InMatch => string.Equals(MatchState, "InGame", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Result of measuring one Riot server address. The method is always ICMP.</summary>
public sealed record ValorantPingReport
{
    public ValorantServerEndpoint Endpoint { get; init; } = new();
    public LatencyStatistics Statistics { get; init; } = LatencyStatistics.Empty;
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public string Summary => Statistics.HasData
        ? $"{Statistics.AverageMs:0.0} ms average · {Statistics.P95Ms:0.0} ms P95 · " +
          $"{Statistics.JitterMs:0.0} ms jitter · {Statistics.LossPercent:0.0}% loss over {Statistics.Sent} probes"
        : "Unavailable";
}
