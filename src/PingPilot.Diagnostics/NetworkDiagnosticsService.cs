using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Diagnostics;

/// <summary>
/// Runs one complete diagnostic pass: inventory, Wi-Fi snapshot, gateway latency, external
/// latency, DNS lookup timing and an optional capped bufferbloat test.
/// </summary>
public sealed class NetworkDiagnosticsService : INetworkDiagnosticsService
{
    private readonly INetworkInfoProvider _networkProvider;
    private readonly ILatencyProbeFactory _probeFactory;
    private readonly IBufferbloatTester _bufferbloatTester;
    private readonly IBandwidthTester _bandwidthTester;
    private readonly IWifiProvider? _wifiProvider;
    private readonly IWifiAnalyzer? _wifiAnalyzer;
    private readonly IClock _clock;
    private readonly IHistoryRepository? _history;
    private readonly ILogger<NetworkDiagnosticsService> _logger;

    public NetworkDiagnosticsService(
        INetworkInfoProvider networkProvider,
        ILatencyProbeFactory probeFactory,
        IBufferbloatTester bufferbloatTester,
        IBandwidthTester bandwidthTester,
        IWifiProvider? wifiProvider = null,
        IWifiAnalyzer? wifiAnalyzer = null,
        IClock? clock = null,
        IHistoryRepository? history = null,
        ILogger<NetworkDiagnosticsService>? logger = null)
    {
        _networkProvider = networkProvider;
        _probeFactory = probeFactory;
        _bufferbloatTester = bufferbloatTester;
        _bandwidthTester = bandwidthTester;
        _wifiProvider = wifiProvider;
        _wifiAnalyzer = wifiAnalyzer;
        _clock = clock ?? SystemClock.Instance;
        _history = history;
        _logger = logger ?? NullLogger<NetworkDiagnosticsService>.Instance;
    }

    public async Task<DiagnosticReport> RunAsync(DiagnosticOptions options, IProgress<DiagnosticProgress>? progress, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.Now;
        var notes = new List<string>();

        progress?.Report(new DiagnosticProgress("Inventory", 5, "Reading Windows network configuration"));
        var system = await SafeAsync(() => _networkProvider.GetSystemInventoryAsync(cancellationToken), null, notes, "system inventory").ConfigureAwait(false);
        var adapters = await SafeAsync(() => _networkProvider.GetAdaptersAsync(cancellationToken), Array.Empty<NetworkAdapterInfo>(), notes, "adapter list").ConfigureAwait(false);
        var adapter = AdapterSelector.SelectActive(adapters);

        if (adapter is null)
        {
            notes.Add("No connected network adapter was found. Close the diagnostic and check the connection.");
        }

        progress?.Report(new DiagnosticProgress("Wi-Fi", 12, "Reading Wi-Fi state"));
        WifiSnapshot? wifi = null;
        WifiAnalysis? wifiAnalysis = null;
        if (_wifiProvider is { IsSupported: true })
        {
            wifi = await SafeAsync(() => _wifiProvider.GetSnapshotAsync(true, cancellationToken), null, notes, "Wi-Fi state").ConfigureAwait(false);
            if (wifi is not null && _wifiAnalyzer is not null)
            {
                wifiAnalysis = _wifiAnalyzer.Analyze(wifi, adapter, null);
            }
        }
        else
        {
            notes.Add("The Wi-Fi service is not available on this system or adapter.");
        }

        progress?.Report(new DiagnosticProgress("Gateway", 25, "Measuring gateway latency"));
        var gatewayStats = LatencyStatistics.Empty;
        if (adapter?.Gateway is { Length: > 0 } gateway)
        {
            var gatewayTarget = new ProbeTarget(gateway, MeasurementMethod.Icmp, null, "Gateway");
            gatewayStats = await MeasureAsync(gatewayTarget, Math.Max(3, options.GatewaySampleCount), options.SampleIntervalMs, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            notes.Add("No default gateway was detected, so gateway latency was not measured.");
        }

        progress?.Report(new DiagnosticProgress("External", 40, $"Measuring {options.ExternalTarget.DisplayName}"));
        var externalStats = await MeasureAsync(options.ExternalTarget, Math.Max(5, options.ExternalSampleCount), options.SampleIntervalMs, cancellationToken).ConfigureAwait(false);

        progress?.Report(new DiagnosticProgress("DNS lookup", 55, "Measuring name resolution"));
        var dnsTarget = new ProbeTarget("www.riotgames.com", MeasurementMethod.Dns, null, "DNS lookup");
        var dnsStats = await MeasureAsync(dnsTarget, 3, 100, cancellationToken).ConfigureAwait(false);

        BandwidthResult? download = null;
        BandwidthResult? upload = null;
        if (options.IncludeBandwidth)
        {
            progress?.Report(new DiagnosticProgress("Download", 62, "Measuring download speed"));
            download = await SafeAsync(() => _bandwidthTester.MeasureDownloadAsync(50, cancellationToken), null, notes, "download test").ConfigureAwait(false);
            progress?.Report(new DiagnosticProgress("Upload", 68, "Measuring upload speed"));
            upload = await SafeAsync(() => _bandwidthTester.MeasureUploadAsync(20, cancellationToken), null, notes, "upload test").ConfigureAwait(false);
        }

        BufferbloatResult? bufferbloat = null;
        if (options.IncludeBufferbloat)
        {
            progress?.Report(new DiagnosticProgress("Bufferbloat", 72, "Running the bufferbloat test"));
            bufferbloat = await SafeAsync(
                () => _bufferbloatTester.RunAsync(options.Bufferbloat, null, cancellationToken),
                null,
                notes,
                "bufferbloat test").ConfigureAwait(false);
        }

        if (externalStats.Received == 0)
        {
            notes.Add($"All {options.ExternalTarget.Method} probes to {options.ExternalTarget.Host} failed. " +
                      "The host may block this method, or the internet path is down. Try another target or the TCP method.");
        }

        var report = new DiagnosticReport
        {
            StartedAt = startedAt,
            CompletedAt = DateTimeOffset.Now,
            Adapter = adapter,
            System = system,
            Wifi = wifi,
            WifiAnalysis = wifiAnalysis,
            Gateway = gatewayStats,
            External = externalStats,
            DnsLookup = dnsStats,
            Bufferbloat = bufferbloat,
            Download = download,
            Upload = upload,
            Notes = notes
        };

        if (_history is not null)
        {
            try
            {
                await _history.SaveDiagnosticAsync(report, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not save the diagnostic report");
            }
        }

        progress?.Report(new DiagnosticProgress("Complete", 100, "Diagnostic complete"));
        return report;
    }

    public async Task<LatencyStatistics> MeasureAsync(ProbeTarget target, int sampleCount, int intervalMs, CancellationToken cancellationToken)
    {
        var probe = _probeFactory.Create(target);
        var samples = new List<LatencySample>(Math.Max(1, sampleCount));

        for (var i = 0; i < Math.Max(1, sampleCount); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            samples.Add(await ProbeOnceAsync(probe, cancellationToken).ConfigureAwait(false));
            if (i < sampleCount - 1)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(Math.Max(20, intervalMs)), cancellationToken).ConfigureAwait(false);
            }
        }

        return LatencyStatistics.Compute(samples);
    }

    private static async Task<LatencySample> ProbeOnceAsync(ILatencyProbe probe, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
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

    private async Task<T> SafeAsync<T>(Func<Task<T>> action, T fallback, List<string> notes, string label)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The {Label} step failed", label);
            notes.Add($"The {label} step failed: {ex.Message}");
            return fallback;
        }
    }
}
