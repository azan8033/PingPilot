using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Diagnostics;

/// <summary>
/// Lightweight background monitor. One probe per interval, a bounded window and one event per
/// sample. It never runs a bandwidth test and stops as soon as it is cancelled.
/// </summary>
public sealed class LatencyMonitor : ILatencyMonitor, IAsyncDisposable
{
    private readonly ILatencyProbeFactory _probeFactory;
    private readonly IClock _clock;
    private readonly IHistoryRepository? _history;
    private readonly ILogger<LatencyMonitor> _logger;
    private readonly object _gate = new();
    private readonly Queue<LatencySample> _window = new();

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private MonitorOptions _options = MonitorOptions.Default;
    private LatencySnapshot _snapshot = LatencySnapshot.Empty;

    public LatencyMonitor(
        ILatencyProbeFactory probeFactory,
        IClock? clock = null,
        IHistoryRepository? history = null,
        ILogger<LatencyMonitor>? logger = null)
    {
        _probeFactory = probeFactory;
        _clock = clock ?? SystemClock.Instance;
        _history = history;
        _logger = logger ?? NullLogger<LatencyMonitor>.Instance;
    }

    public bool IsRunning => _loopTask is { IsCompleted: false };

    public LatencySnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public event EventHandler<LatencySnapshot>? Updated;

    public Task StartAsync(MonitorOptions options, CancellationToken cancellationToken)
    {
        if (IsRunning)
        {
            return Task.CompletedTask;
        }

        _options = options;
        lock (_gate)
        {
            _window.Clear();
            _snapshot = LatencySnapshot.Empty;
        }

        _loopCts = new CancellationTokenSource();
        _loopTask = Task.Run(() => LoopAsync(_options, _loopCts.Token), CancellationToken.None);
        _logger.LogInformation("Latency monitor started for {Target} every {Interval} ms", options.Target.DisplayName, options.IntervalMs);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        var cts = _loopCts;
        var task = _loopTask;
        _loopCts = null;
        _loopTask = null;

        if (cts is null)
        {
            return;
        }

        await cts.CancelAsync().ConfigureAwait(false);
        if (task is not null)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
        }

        cts.Dispose();
        _logger.LogInformation("Latency monitor stopped");
    }

    private async Task LoopAsync(MonitorOptions options, CancellationToken cancellationToken)
    {
        var probe = _probeFactory.Create(options.Target);
        var interval = TimeSpan.FromMilliseconds(Math.Max(200, options.IntervalMs));

        while (!cancellationToken.IsCancellationRequested)
        {
            var sample = await ProbeWithTimeoutAsync(probe, options, cancellationToken).ConfigureAwait(false);
            Publish(sample, options);
            await _clock.DelayAsync(interval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<LatencySample> ProbeWithTimeoutAsync(ILatencyProbe probe, MonitorOptions options, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(200, options.SampleTimeoutMs)));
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

    private void Publish(LatencySample sample, MonitorOptions options)
    {
        LatencySnapshot snapshot;
        lock (_gate)
        {
            _window.Enqueue(sample);
            while (_window.Count > Math.Max(10, options.WindowSize))
            {
                _window.Dequeue();
            }

            var samples = _window.ToArray();
            snapshot = new LatencySnapshot(
                samples,
                LatencyStatistics.Compute(samples),
                samples[0].Timestamp,
                samples[^1].Timestamp);
            _snapshot = snapshot;
        }

        try
        {
            Updated?.Invoke(this, snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A monitor subscriber threw an exception");
        }

        if (options.PersistSamples && _history is not null)
        {
            _ = PersistAsync(sample, options);
        }
    }

    private async Task PersistAsync(LatencySample sample, MonitorOptions options)
    {
        try
        {
            await _history!.AddSamplesAsync(new[]
            {
                new MeasurementRecord
                {
                    Timestamp = sample.Timestamp,
                    Target = sample.Target,
                    Method = sample.Method.ToString(),
                    RoundTripMs = sample.RoundTripMs,
                    Success = sample.Success,
                    SessionId = options.SessionId
                }
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not persist a sample");
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
