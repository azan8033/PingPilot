using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Gaming.Valorant;

/// <summary>
/// VALORANT support without touching VALORANT: the game's own log file is read, and
/// Riot's published server addresses are measured with plain ICMP echo.
/// No injection, no memory access, no hooks, no kernel component, no game file change.
/// </summary>
public sealed class ValorantService : IValorantService
{
    private const int MinSamples = 5;
    private const int MaxSamples = 50;
    private const int ProbeTimeoutMs = 1500;

    private readonly ILatencyProbeFactory _probeFactory;
    private readonly ValorantLogReader _logReader;
    private readonly IClock _clock;
    private readonly ILogger<ValorantService> _logger;

    public ValorantService(
        ILatencyProbeFactory probeFactory,
        ValorantLogReader? logReader = null,
        IClock? clock = null,
        ILogger<ValorantService>? logger = null)
    {
        _probeFactory = probeFactory;
        _logReader = logReader ?? new ValorantLogReader();
        _clock = clock ?? SystemClock.Instance;
        _logger = logger ?? NullLogger<ValorantService>.Instance;
    }

    public IReadOnlyList<ValorantServerEndpoint> Servers => ValorantServerCatalog.All;

    public Task<ValorantLogStatus> ReadLogAsync(CancellationToken cancellationToken) =>
        _logReader.ReadAsync(cancellationToken);

    public async Task<ValorantPingReport> MeasureAsync(
        ValorantServerEndpoint endpoint,
        int sampleCount,
        int intervalMs,
        CancellationToken cancellationToken)
    {
        var count = Math.Clamp(sampleCount, MinSamples, MaxSamples);
        var interval = Math.Clamp(intervalMs, 100, 2000);
        var target = endpoint.ToProbeTarget();
        var probe = _probeFactory.Create(target);
        var samples = new List<LatencySample>(count);

        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            samples.Add(await ProbeOnceAsync(probe, cancellationToken).ConfigureAwait(false));

            if (i < count - 1)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(interval), cancellationToken).ConfigureAwait(false);
            }
        }

        var statistics = LatencyStatistics.Compute(samples);
        var notes = new List<string>
        {
            $"Measured {endpoint.Host} with ICMP echo, {count} probes."
        };

        if (statistics.HasData)
        {
            notes.Add("This is the time to Riot's published server address. The in-game ping counter also includes game server time, so the two numbers differ.");
        }
        else
        {
            notes.Add("No reply. Riot's edge may ignore ICMP from your network, or a firewall blocks it. The value stays unavailable; PingPilot does not invent a number.");
        }

        notes.Add("VALORANT and Vanguard are not touched. Nothing is read from the game process or its memory.");

        _logger.LogInformation("VALORANT probe to {Host}: average {Average} ms, received {Received} of {Sent}",
            endpoint.Host, statistics.AverageMs, statistics.Received, statistics.Sent);

        return new ValorantPingReport
        {
            Endpoint = endpoint,
            Statistics = statistics,
            Notes = notes
        };
    }

    private static async Task<LatencySample> ProbeOnceAsync(ILatencyProbe probe, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(ProbeTimeoutMs);

        try
        {
            return await probe.ProbeAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, probe.Target.DisplayName, probe.Target.Method, "timeout");
        }
    }
}
