using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Gaming;

/// <summary>
/// Gaming Mode: a network measurement session around a game. It never looks at the game process.
/// No injection, no memory access, no overlay and no kernel component.
/// </summary>
public sealed class GamingSessionService : IGamingSessionService
{
    private readonly ILatencyMonitor _monitor;
    private readonly ILogger<GamingSessionService> _logger;
    private readonly List<LatencySpike> _spikes = new();
    private readonly object _gate = new();

    private GamingModeOptions? _options;
    private DateTimeOffset _startedAt;

    public GamingSessionService(ILatencyMonitor monitor, ILogger<GamingSessionService>? logger = null)
    {
        _monitor = monitor;
        _logger = logger ?? NullLogger<GamingSessionService>.Instance;
    }

    public bool IsActive => _monitor.IsRunning;

    public GamingSessionSummary? LastSummary { get; private set; }

    public event EventHandler<LatencySnapshot>? Updated;

    public async Task StartAsync(GamingModeOptions options, CancellationToken cancellationToken)
    {
        if (IsActive)
        {
            return;
        }

        _options = options;
        _startedAt = DateTimeOffset.Now;
        lock (_gate)
        {
            _spikes.Clear();
        }

        _monitor.Updated += OnMonitorUpdated;
        await _monitor.StartAsync(new MonitorOptions
        {
            Target = options.Target,
            IntervalMs = options.IntervalMs,
            SampleTimeoutMs = 1500,
            WindowSize = options.WindowSize,
            PersistSamples = options.PersistSamples,
            SessionId = $"gaming-{_startedAt:yyyyMMddHHmmss}"
        }, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("Gaming session started for {Game} against {Target}", options.GameName, options.Target.DisplayName);
    }

    public async Task<GamingSessionSummary?> StopAsync()
    {
        if (_options is null)
        {
            return null;
        }

        _monitor.Updated -= OnMonitorUpdated;
        var snapshot = _monitor.Snapshot;
        await _monitor.StopAsync().ConfigureAwait(false);

        var options = _options;
        _options = null;
        var endedAt = DateTimeOffset.Now;
        var stats = snapshot.Statistics;
        var score = ConnectionStability.Score(stats, options.SpikeThresholdMs);

        var warnings = new List<string>();
        if (stats.LossPercent >= 1)
        {
            warnings.Add($"Packet loss reached {stats.LossPercent:0.0}%. A stable link should stay under 1%.");
        }

        if (stats.JitterMs >= 10)
        {
            warnings.Add($"Jitter reached {stats.JitterMs:0.0} ms. Spikes above 10 ms are noticeable.");
        }

        if (stats.OutageCount > 0)
        {
            warnings.Add($"{stats.OutageCount} interruption(s) of at least two consecutive lost probes.");
        }

        if (stats.HasData && stats.P95Ms > stats.MedianMs * 2)
        {
            warnings.Add("The 95th percentile is more than double the median latency.");
        }

        var summary = new GamingSessionSummary
        {
            StartedAt = _startedAt,
            EndedAt = endedAt,
            Duration = endedAt - _startedAt,
            GameName = options.GameName,
            Target = options.Target.DisplayName,
            Method = options.Target.Method,
            Statistics = stats,
            Spikes = _spikes.ToList(),
            StabilityScore = score,
            Verdict = ConnectionStability.Verdict(score),
            Warnings = warnings
        };

        LastSummary = summary;
        _logger.LogInformation("Gaming session stopped: {Verdict}, score {Score}", summary.Verdict, score);
        return summary;
    }

    private void OnMonitorUpdated(object? sender, LatencySnapshot snapshot)
    {
        if (snapshot.Samples.Count == 0)
        {
            return;
        }

        var options = _options;
        if (options is null)
        {
            return;
        }

        var latest = snapshot.Samples[^1];
        var median = snapshot.Statistics.MedianMs;

        if (latest.Success && latest.RoundTripMs is { } rtt && snapshot.Statistics.Received >= 5)
        {
            if (rtt >= options.SpikeThresholdMs && rtt >= median + (options.SpikeThresholdMs / 2))
            {
                lock (_gate)
                {
                    if (_spikes.Count < 200)
                    {
                        _spikes.Add(new LatencySpike(latest.Timestamp, rtt, median,
                            $"RTT {rtt:0} ms against a median of {median:0} ms"));
                    }
                }
            }
        }

        try
        {
            Updated?.Invoke(this, snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A gaming subscriber threw an exception");
        }
    }
}

/// <summary>Written boundaries for anti-cheat safety. The app and the tests read this list.</summary>
public static class VanguardSafetyBoundaries
{
    public static IReadOnlyList<string> ProhibitedOperations { get; } = new[]
    {
        "DLL injection or process injection",
        "Reading or writing game memory",
        "Kernel drivers, hooks or filters",
        "Input automation or macros",
        "Editing game files or Riot networking components",
        "Anti-cheat bypass or evasion",
        "Hidden processes or unauthorized overlays",
        "Packet interception drivers"
    };

    public static IReadOnlyList<string> AllowedOperations { get; } = new[]
    {
        "ICMP echo to public hosts",
        "TCP connect timing to public hosts",
        "HTTP timing to public endpoints",
        "Reading documented Windows network state",
        "Reading VALORANT's own log file (read-only)",
        "ICMP echo to Riot's published server addresses",
        "Changing DNS and adapter power settings with user approval",
        "Writing local diagnostic history"
    };

    public const string Statement =
        "PingPilot works only with documented Windows networking APIs. For VALORANT it reads the log file the game " +
        "writes for itself and pings Riot's published server addresses. It does not open the game process, does not " +
        "interact with Vanguard, cannot guarantee that no anti-cheat false positive ever occurs, and does not attempt " +
        "to evade detection.";
}
