using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Diagnostics;

/// <summary>
/// Real bufferbloat test: idle latency, latency under a capped download, latency under a capped
/// upload, then recovery. The load is always bounded and cancels immediately.
/// </summary>
public interface ILoadTester
{
    Task<long> RunDownloadLoadAsync(string? url, double capMbps, TimeSpan duration, CancellationToken cancellationToken);

    Task<long> RunUploadLoadAsync(string? url, double capMbps, TimeSpan duration, CancellationToken cancellationToken);
}

public sealed class BufferbloatTester : IBufferbloatTester
{
    private readonly ILatencyProbeFactory _probeFactory;
    private readonly ILoadTester _loadTester;
    private readonly IClock _clock;
    private readonly ILogger<BufferbloatTester> _logger;

    public BufferbloatTester(
        ILatencyProbeFactory probeFactory,
        ILoadTester? loadTester = null,
        IClock? clock = null,
        ILogger<BufferbloatTester>? logger = null)
    {
        _probeFactory = probeFactory;
        _loadTester = loadTester ?? new HttpLoadTester();
        _clock = clock ?? SystemClock.Instance;
        _logger = logger ?? NullLogger<BufferbloatTester>.Instance;
    }

    public async Task<BufferbloatResult> RunAsync(BufferbloatOptions options, IProgress<BufferbloatProgress>? progress, CancellationToken cancellationToken)
    {
        var probe = _probeFactory.Create(options.IdleProbe);
        var limitations = new List<string>
        {
            $"The test used at most {options.DownloadCapMbps:0.#} Mbps download and {options.UploadCapMbps:0.#} Mbps upload.",
            $"Latency was measured to {options.IdleProbe.DisplayName} with {options.IdleProbe.Method}.",
            "If latency rises under load, the buffer can be in the USB adapter, the router or the ISP path. " +
            "PingPilot reports that limit and does not claim a Windows fix for it."
        };

        progress?.Report(new BufferbloatProgress("Idle", 5, "Measuring idle latency"));
        var idleSamples = await CollectAsync(probe, options.IdleSamples, options.ProbeIntervalMs, cancellationToken).ConfigureAwait(false);
        var idle = LatencyStatistics.Compute(idleSamples);

        if (!idle.HasData)
        {
            return new BufferbloatResult
            {
                Idle = idle,
                Grade = BufferbloatGrade.Unknown,
                Summary = "Idle latency could not be measured, so bufferbloat cannot be graded.",
                Limitations = limitations
            };
        }

        var downloadSamples = new List<LatencySample>();
        var uploadSamples = new List<LatencySample>();
        var loadErrors = new List<string>();

        progress?.Report(new BufferbloatProgress("Download load", 25, "Download load running"));
        downloadSamples.AddRange(await MeasureUnderLoadAsync(
            probe, options, options.DownloadCapMbps, options.DownloadUrl, true, 25, 55, progress, loadErrors, cancellationToken).ConfigureAwait(false));

        progress?.Report(new BufferbloatProgress("Upload load", 60, "Upload load running"));
        uploadSamples.AddRange(await MeasureUnderLoadAsync(
            probe, options, options.UploadCapMbps, options.UploadUrl, false, 60, 85, progress, loadErrors, cancellationToken).ConfigureAwait(false));

        progress?.Report(new BufferbloatProgress("Recovery", 90, "Checking recovery after load"));
        var recoverySamples = await CollectAsync(probe, options.RecoverySamples, options.ProbeIntervalMs, cancellationToken).ConfigureAwait(false);

        var downloadStats = LatencyStatistics.Compute(downloadSamples);
        var uploadStats = LatencyStatistics.Compute(uploadSamples);
        var recoveryStats = LatencyStatistics.Compute(recoverySamples);
        var loadedStats = LatencyStatistics.Compute(downloadSamples.Concat(uploadSamples));

        double? downloadIncrease = downloadStats.HasData ? Math.Round(downloadStats.AverageMs - idle.AverageMs, 2) : null;
        double? uploadIncrease = uploadStats.HasData ? Math.Round(uploadStats.AverageMs - idle.AverageMs, 2) : null;
        double? recoveryIncrease = recoveryStats.HasData ? Math.Round(recoveryStats.AverageMs - idle.AverageMs, 2) : null;

        var worstLoaded = new[] { downloadStats, uploadStats }.Where(s => s.HasData).OrderByDescending(s => s.AverageMs).FirstOrDefault();
        var grade = worstLoaded is null
            ? BufferbloatGrade.Unknown
            : BufferbloatGrader.Grade(idle.AverageMs, worstLoaded.AverageMs, loadedStats.LossPercent);

        var culprit = BufferbloatGrader.IdentifyCulprit(downloadIncrease, uploadIncrease);
        limitations.AddRange(loadErrors);

        var summary = BuildSummary(grade, culprit, downloadIncrease, uploadIncrease, idle.AverageMs, loadedStats, recoveryIncrease);

        progress?.Report(new BufferbloatProgress("Complete", 100, summary));

        return new BufferbloatResult
        {
            CompletedAt = DateTimeOffset.Now,
            Idle = idle,
            DownloadLoaded = downloadStats,
            UploadLoaded = uploadStats,
            Recovery = recoveryStats,
            DownloadIncreaseMs = downloadIncrease,
            UploadIncreaseMs = uploadIncrease,
            RecoveryIncreaseMs = recoveryIncrease,
            LoadedLossPercent = loadedStats.LossPercent,
            Grade = grade,
            Culprit = culprit,
            Summary = summary,
            Limitations = limitations
        };
    }

    private async Task<IReadOnlyList<LatencySample>> MeasureUnderLoadAsync(
        ILatencyProbe probe,
        BufferbloatOptions options,
        double capMbps,
        string? url,
        bool download,
        double startPercent,
        double endPercent,
        IProgress<BufferbloatProgress>? progress,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        var duration = TimeSpan.FromSeconds(Math.Max(2, options.LoadSeconds));
        var samples = new List<LatencySample>();

        Task<long> loadTask = download
            ? _loadTester.RunDownloadLoadAsync(url, capMbps, duration, cancellationToken)
            : _loadTester.RunUploadLoadAsync(url, capMbps, duration, cancellationToken);

        try
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < duration && !cancellationToken.IsCancellationRequested)
            {
                samples.Add(await ProbeAsync(probe, options.SampleTimeoutMs, cancellationToken).ConfigureAwait(false));
                var fraction = Math.Clamp(stopwatch.Elapsed.TotalSeconds / duration.TotalSeconds, 0, 1);
                progress?.Report(new BufferbloatProgress(
                    download ? "Download load" : "Upload load",
                    startPercent + ((endPercent - startPercent) * fraction),
                    $"Measured {samples.Count} samples under {(download ? "download" : "upload")} load"));
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(Math.Max(50, options.ProbeIntervalMs)), cancellationToken).ConfigureAwait(false);
            }

            await loadTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The {Direction} load generator failed", download ? "download" : "upload");
            errors.Add($"The {(download ? "download" : "upload")} load could not run: {ex.Message}. " +
                       "The result for this direction is limited.");
        }
        finally
        {
            if (!loadTask.IsCompleted)
            {
                try
                {
                    await loadTask.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Load errors are already reported above.
                }
            }
        }

        return samples;
    }

    private async Task<IReadOnlyList<LatencySample>> CollectAsync(ILatencyProbe probe, int count, int intervalMs, CancellationToken cancellationToken)
    {
        var samples = new List<LatencySample>(Math.Max(1, count));
        for (var i = 0; i < Math.Max(1, count); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            samples.Add(await ProbeAsync(probe, 2000, cancellationToken).ConfigureAwait(false));
            if (i < count - 1)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(Math.Max(50, intervalMs)), cancellationToken).ConfigureAwait(false);
            }
        }

        return samples;
    }

    private static async Task<LatencySample> ProbeAsync(ILatencyProbe probe, int timeoutMs, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(300, timeoutMs)));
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

    private static string BuildSummary(
        BufferbloatGrade grade,
        BufferbloatCulprit culprit,
        double? downloadIncrease,
        double? uploadIncrease,
        double idleAverage,
        LatencyStatistics loaded,
        double? recoveryIncrease)
    {
        var parts = new List<string>
        {
            $"Idle average {idleAverage:0.0} ms.",
            $"Under load the average was {loaded.AverageMs:0.0} ms with {loaded.LossPercent:0.0}% loss."
        };

        if (downloadIncrease is { } d && d >= 5)
        {
            parts.Add($"Download load added {d:0.0} ms.");
        }

        if (uploadIncrease is { } u && u >= 5)
        {
            parts.Add($"Upload load added {u:0.0} ms.");
        }

        if (recoveryIncrease is { } r && r > 20)
        {
            parts.Add($"Latency stayed {r:0.0} ms above idle after the load stopped.");
        }

        parts.Add(culprit switch
        {
            BufferbloatCulprit.Upload => "The upload direction is the main buffer.",
            BufferbloatCulprit.Download => "The download direction is the main buffer.",
            BufferbloatCulprit.Both => "Both directions buffer under load.",
            _ => "No direction-specific buffering was detected."
        });

        parts.Add(BufferbloatGrader.Describe(grade));
        return string.Join(" ", parts);
    }
}

/// <summary>Short capped throughput test. Reports the method and endpoint with every number.</summary>
public sealed class BandwidthTester : IBandwidthTester
{
    private readonly HttpLoadTester _loadTester;

    public BandwidthTester(HttpLoadTester? loadTester = null)
    {
        _loadTester = loadTester ?? new HttpLoadTester();
    }

    public Task<BandwidthResult> MeasureDownloadAsync(double capMbps, CancellationToken cancellationToken) =>
        _loadTester.MeasureDownloadAsync(null, Math.Max(1, capMbps), cancellationToken);

    public Task<BandwidthResult> MeasureUploadAsync(double capMbps, CancellationToken cancellationToken) =>
        _loadTester.MeasureUploadAsync(null, Math.Max(1, capMbps), cancellationToken);
}
