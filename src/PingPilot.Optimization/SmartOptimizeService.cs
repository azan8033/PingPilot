using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Dns;

namespace PingPilot.Optimization;

/// <summary>
/// Smart Optimize: scan, baseline, analyze, recommend, apply approved changes, verify and report.
/// It never invents an improvement. When the measurements do not justify a change it says so.
/// </summary>
public sealed class SmartOptimizeService : ISmartOptimizeService
{
    private readonly INetworkInfoProvider _network;
    private readonly IWifiProvider _wifi;
    private readonly IWifiAnalyzer _wifiAnalyzer;
    private readonly INetworkDiagnosticsService _diagnostics;
    private readonly IDnsBenchmarkService _dnsBenchmark;
    private readonly IAdapterSettingsService _adapterSettings;
    private readonly IRecommendationEngine _engine;
    private readonly IChangeApplier _applier;
    private readonly IChangeJournal _journal;
    private readonly IHistoryRepository? _history;
    private readonly ILogger<SmartOptimizeService> _logger;

    public SmartOptimizeService(
        INetworkInfoProvider network,
        IWifiProvider wifi,
        IWifiAnalyzer wifiAnalyzer,
        INetworkDiagnosticsService diagnostics,
        IDnsBenchmarkService dnsBenchmark,
        IAdapterSettingsService adapterSettings,
        IRecommendationEngine engine,
        IChangeApplier applier,
        IChangeJournal journal,
        IHistoryRepository? history = null,
        ILogger<SmartOptimizeService>? logger = null)
    {
        _network = network;
        _wifi = wifi;
        _wifiAnalyzer = wifiAnalyzer;
        _diagnostics = diagnostics;
        _dnsBenchmark = dnsBenchmark;
        _adapterSettings = adapterSettings;
        _engine = engine;
        _applier = applier;
        _journal = journal;
        _history = history;
        _logger = logger ?? NullLogger<SmartOptimizeService>.Instance;
    }

    public async Task<SmartOptimizeReport> RunAsync(SmartOptimizeRequest request, IProgress<OptimizationProgress>? progress, CancellationToken cancellationToken)
    {
        var runId = Guid.NewGuid();
        var startedAt = DateTimeOffset.Now;
        var limitations = new List<string>
        {
            "All latency values come from public probe targets. They are not VALORANT server latency.",
            "PingPilot does not change TCP autotuning, congestion control, MTU, RSS, interrupt moderation or security settings."
        };

        progress?.Report(new OptimizationProgress("Scan", 3, "Reading Windows, adapter, Wi-Fi and driver information"));
        var system = await SafeAsync(() => _network.GetSystemInventoryAsync(cancellationToken), null, limitations, "system inventory").ConfigureAwait(false);
        var adapters = await SafeAsync(() => _network.GetAdaptersAsync(cancellationToken), Array.Empty<NetworkAdapterInfo>(), limitations, "adapter list").ConfigureAwait(false);
        var adapter = AdapterSelector.SelectActive(adapters);

        if (adapter is null)
        {
            return new SmartOptimizeReport
            {
                RunId = runId,
                StartedAt = startedAt,
                CompletedAt = DateTimeOffset.Now,
                Outcome = OptimizationOutcome.Failed,
                Verdict = "No connected network adapter was found. Connect to a network and run Smart Optimize again.",
                Limitations = limitations
            };
        }

        var settings = await SafeAsync(() => _adapterSettings.ReadAsync(adapter.Id, cancellationToken), null, limitations, "adapter settings").ConfigureAwait(false);

        WifiSnapshot? wifi = null;
        WifiAnalysis? wifiAnalysis = null;
        if (_wifi.IsSupported)
        {
            wifi = await SafeAsync(() => _wifi.GetSnapshotAsync(true, cancellationToken), null, limitations, "Wi-Fi scan").ConfigureAwait(false);
            if (wifi is not null && wifi.IsConnected)
            {
                wifiAnalysis = _wifiAnalyzer.Analyze(wifi, adapter, settings);
            }
        }

        progress?.Report(new OptimizationProgress("Baseline", 20, "Measuring baseline latency, loss, jitter and bufferbloat"));
        var baselineOptions = request.Diagnostics with
        {
            IncludeBufferbloat = request.IncludeBufferbloat,
            Bufferbloat = request.Bufferbloat,
            IncludeBandwidth = false
        };

        var baseline = await _diagnostics.RunAsync(baselineOptions, null, cancellationToken).ConfigureAwait(false);
        limitations.AddRange(baseline.Notes);

        progress?.Report(new OptimizationProgress("DNS benchmark", 50, "Benchmarking DNS resolvers"));
        DnsBenchmarkReport? dnsReport = null;
        try
        {
            var resolvers = DnsResolverCatalog.Build(adapter.DnsServers, Array.Empty<string>());
            dnsReport = await _dnsBenchmark.RunAsync(new DnsBenchmarkOptions
            {
                Rounds = 2,
                Domains = DnsDefaults.TestDomains.Take(4).ToList(),
                Resolvers = resolvers
            }, null, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The DNS benchmark failed during Smart Optimize");
            limitations.Add($"The DNS benchmark could not complete: {ex.Message}");
        }

        progress?.Report(new OptimizationProgress("Analyze", 60, "Classifying the bottleneck from measured evidence"));
        var tcpGlobal = await SafeAsync(async () =>
        {
            var snapshot = await _network.CaptureConfigurationAsync(cancellationToken).ConfigureAwait(false);
            return snapshot.TcpGlobalSettings?.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList() ?? new List<string>();
        }, new List<string>(), limitations, "TCP settings read").ConfigureAwait(false);

        var input = new BottleneckInput
        {
            System = system,
            Adapter = adapter,
            AdapterSettings = settings,
            Wifi = wifi,
            WifiAnalysis = wifiAnalysis,
            Gateway = baseline.Gateway,
            External = baseline.External,
            DnsLookup = baseline.DnsLookup,
            Bufferbloat = baseline.Bufferbloat,
            DnsReport = dnsReport,
            DefaultGateway = adapter.Gateway,
            TcpGlobalOutput = tcpGlobal
        };

        var findings = _engine.Analyze(input);
        var recommendations = _engine.Recommend(input, findings);

        progress?.Report(new OptimizationProgress("Apply", 72, "Applying approved, low risk changes"));
        var records = new List<ChangeRecord>();
        if (request.ApplyChanges)
        {
            foreach (var recommendation in recommendations.Where(r => r.Change is { AutoApplicable: true }))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var change = recommendation.Change!;

                if (change.RequiresAdministrator && system is { IsElevated: false })
                {
                    var skipped = new ChangeRecord
                    {
                        RunId = runId,
                        Timestamp = DateTimeOffset.Now,
                        Kind = change.Kind,
                        Target = change.Target,
                        SettingName = change.SettingName,
                        OriginalValue = change.CurrentValue,
                        NewValue = change.ProposedValue,
                        Reason = recommendation.Title,
                        RollbackMethod = recommendation.RollbackPlan,
                        Outcome = ChangeOutcome.Skipped,
                        Message = "Administrator rights are required. Restart PingPilot as administrator to apply this change."
                    };
                    await _journal.RecordAsync(skipped, cancellationToken).ConfigureAwait(false);
                    records.Add(skipped);
                    continue;
                }

                var record = await _applier.ApplyAsync(runId, recommendation, cancellationToken).ConfigureAwait(false);
                await _journal.RecordAsync(record, cancellationToken).ConfigureAwait(false);
                records.Add(record);
                _logger.LogInformation("Smart Optimize change {Kind} on {Target}: {Outcome}", record.Kind, record.Target, record.Outcome);
            }
        }

        var appliedCount = records.Count(r => r.Outcome == ChangeOutcome.Applied);

        progress?.Report(new OptimizationProgress("Verify", 82, "Re-measuring with the same method"));
        var after = LatencyStatistics.Empty;
        BufferbloatResult? afterBufferbloat = null;

        if (appliedCount > 0)
        {
            after = await _diagnostics.MeasureAsync(baselineOptions.ExternalTarget, Math.Max(5, request.VerificationSamples), 100, cancellationToken).ConfigureAwait(false);

            if (request.IncludeBufferbloat && baseline.Bufferbloat is { HasData: true })
            {
                var afterDiagnostic = await SafeAsync(
                    () => _diagnostics.RunAsync(baselineOptions, null, cancellationToken),
                    null,
                    limitations,
                    "bufferbloat verification").ConfigureAwait(false);
                afterBufferbloat = afterDiagnostic?.Bufferbloat;
            }
        }

        var measuredImprovement = after.HasData && baseline.External.HasData
            && after.AverageMs < baseline.External.AverageMs - 0.5
            && after.LossPercent <= baseline.External.LossPercent + 1;

        var worsened = after.HasData && baseline.External.HasData
            && (after.AverageMs > baseline.External.AverageMs + 3 || after.LossPercent > baseline.External.LossPercent + 2);

        var outcome = appliedCount == 0
            ? OptimizationOutcome.NoChangeNeeded
            : records.Any(r => r.Outcome == ChangeOutcome.Failed) ? OptimizationOutcome.PartiallyApplied : OptimizationOutcome.Applied;

        var verdict = BuildVerdict(findings, recommendations, records, baseline, after, measuredImprovement, worsened, appliedCount);

        progress?.Report(new OptimizationProgress("Report", 95, "Building the before and after report"));

        var report = new SmartOptimizeReport
        {
            RunId = runId,
            StartedAt = startedAt,
            CompletedAt = DateTimeOffset.Now,
            BaselineLatency = baseline.External,
            AfterLatency = after,
            BaselineBufferbloatIncreaseMs = baseline.Bufferbloat is { } bb ? Math.Max(bb.DownloadIncreaseMs ?? 0, bb.UploadIncreaseMs ?? 0) : null,
            AfterBufferbloatIncreaseMs = afterBufferbloat is { } abb ? Math.Max(abb.DownloadIncreaseMs ?? 0, abb.UploadIncreaseMs ?? 0) : null,
            Findings = findings,
            Recommendations = recommendations,
            Changes = records,
            Limitations = limitations,
            Outcome = outcome,
            Verdict = verdict,
            MeasuredImprovement = measuredImprovement,
            RollbackRecommended = worsened
        };

        if (_history is not null)
        {
            try
            {
                await _history.SaveOptimizationRunAsync(new OptimizationRun
                {
                    Id = runId,
                    StartedAt = startedAt,
                    CompletedAt = report.CompletedAt,
                    Recommendations = recommendations,
                    Changes = records,
                    Baseline = baseline.External,
                    After = after,
                    Outcome = outcome,
                    Summary = verdict
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not save the optimization run");
            }
        }

        progress?.Report(new OptimizationProgress("Complete", 100, verdict));
        return report;
    }

    public async Task<RollbackResult> RollbackAsync(Guid runId, CancellationToken cancellationToken)
    {
        var records = (await _journal.GetByRunAsync(runId, cancellationToken).ConfigureAwait(false))
            .Where(r => r.Outcome == ChangeOutcome.Applied && !r.RolledBack)
            .ToList();

        if (records.Count == 0)
        {
            return RollbackResult.NothingToDo;
        }

        var steps = new List<string>();
        string? failure = null;

        foreach (var record in records.OrderByDescending(r => r.Timestamp))
        {
            var result = await _applier.RollbackAsync(record, cancellationToken).ConfigureAwait(false);
            steps.Add(result.Success
                ? $"Restored {record.SettingName} on {record.Target} to '{record.OriginalValue}'."
                : $"Could not restore {record.SettingName} on {record.Target}: {result.Message}");

            if (!result.Success && failure is null)
            {
                failure = result.Message;
            }

            await _journal.UpdateAsync(record with
            {
                Outcome = result.Success ? ChangeOutcome.RolledBack : record.Outcome,
                RolledBack = result.Success,
                Verified = result.Verified,
                VerificationDetail = result.VerificationDetail,
                Message = result.Success ? "Rolled back" : result.Message
            }, cancellationToken).ConfigureAwait(false);
        }

        return new RollbackResult(failure is null, steps, failure);
    }

    public async Task<RollbackResult> RollbackLastAsync(CancellationToken cancellationToken)
    {
        var recent = await _journal.GetRecentAsync(100, cancellationToken).ConfigureAwait(false);
        var last = recent.FirstOrDefault(r => r.Outcome == ChangeOutcome.Applied && !r.RolledBack);
        return last is null
            ? RollbackResult.NothingToDo
            : await RollbackAsync(last.RunId, cancellationToken).ConfigureAwait(false);
    }

    private static string BuildVerdict(
        IReadOnlyList<BottleneckFinding> findings,
        IReadOnlyList<OptimizationRecommendation> recommendations,
        IReadOnlyList<ChangeRecord> records,
        DiagnosticReport baseline,
        LatencyStatistics after,
        bool improved,
        bool worsened,
        int appliedCount)
    {
        var parts = new List<string>();

        if (baseline.External.HasData)
        {
            parts.Add($"Baseline: {baseline.External.AverageMs:0.0} ms average, {baseline.External.JitterMs:0.0} ms jitter, {baseline.External.LossPercent:0.0}% loss.");
        }
        else
        {
            parts.Add("The baseline latency could not be measured.");
        }

        if (findings.Count == 1 && findings[0].Class == BottleneckClass.None)
        {
            parts.Add("No measurable bottleneck was found, so no change was applied.");
            return string.Join(" ", parts);
        }

        if (appliedCount == 0)
        {
            parts.Add("No automatic change was justified. Follow the recommendations that need a manual decision.");
            return string.Join(" ", parts);
        }

        parts.Add($"{appliedCount} low risk change(s) were applied and verified.");

        if (after.HasData)
        {
            parts.Add($"After: {after.AverageMs:0.0} ms average, {after.JitterMs:0.0} ms jitter, {after.LossPercent:0.0}% loss.");
        }

        if (worsened)
        {
            parts.Add("The result is worse than the baseline. Roll back and test again.");
        }
        else if (improved)
        {
            parts.Add("The measurement after the change is better. Keep the change and check it again later.");
        }
        else
        {
            parts.Add("The measurement did not clearly improve. If the connection is stable, no further change is needed.");
        }

        if (recommendations.Any(r => r.Change is null))
        {
            parts.Add($"{recommendations.Count(r => r.Change is null)} recommendation(s) need a manual decision.");
        }

        parts.Add("This compares public probe targets, not VALORANT in-game ping.");
        return string.Join(" ", parts);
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
