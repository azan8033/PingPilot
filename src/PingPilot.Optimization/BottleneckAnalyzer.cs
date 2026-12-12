using System.Globalization;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Optimization;

/// <summary>
/// Classifies the bottleneck from measured evidence and proposes only changes that the evidence
/// supports. Router and ISP problems are reported as outside Windows control, never as fixable.
/// </summary>
public sealed class BottleneckAnalyzer : IRecommendationEngine
{
    private const int PowerSavingMask = 0x18;

    public IReadOnlyList<BottleneckFinding> Analyze(BottleneckInput input)
    {
        var findings = new List<BottleneckFinding>();
        var adapter = input.Adapter;

        if (input.Wifi?.Connection is { } connection)
        {
            if (connection.SignalQualityPercent <= 30)
            {
                findings.Add(new BottleneckFinding(BottleneckClass.WeakSignal, Severity.High,
                    "The Wi-Fi link has a very weak signal.",
                    new[]
                    {
                        $"Signal quality {connection.SignalQualityPercent}% (RSSI {FormatRssi(connection.RssiDbm)}).",
                        $"Negotiated link speed {FormatLink(adapter)}.",
                        connection.Channel is { } channel ? $"Current channel {channel}." : "Channel unavailable."
                    },
                    0.9));
            }
            else if (connection.SignalQualityPercent <= 50)
            {
                findings.Add(new BottleneckFinding(BottleneckClass.WeakSignal, Severity.Medium,
                    "The Wi-Fi link has a weak signal.",
                    new[]
                    {
                        $"Signal quality {connection.SignalQualityPercent}% (RSSI {FormatRssi(connection.RssiDbm)}).",
                        $"Negotiated link speed {FormatLink(adapter)}."
                    },
                    0.75));
            }
        }

        if (input.WifiAnalysis is { CoChannelNeighbourCount: { } neighbours } analysis && neighbours >= 3)
        {
            findings.Add(new BottleneckFinding(BottleneckClass.WifiInterference, neighbours >= 5 ? Severity.High : Severity.Medium,
                "Other networks share the Wi-Fi channel.",
                new[]
                {
                    $"{neighbours} co-channel networks and {analysis.OverlappingNeighbourCount ?? 0} overlapping networks were visible.",
                    analysis.ConnectedChannel is { } channel ? $"Connected on channel {channel}." : "Channel unavailable."
                },
                0.7,
                IsOutsideWindows: true));
        }

        if (adapter?.PowerManagementAllowed == true)
        {
            findings.Add(new BottleneckFinding(BottleneckClass.AdapterPowerManagement, Severity.Low,
                "Windows is allowed to turn off the Wi-Fi adapter to save power.",
                new[]
                {
                    "The adapter power management setting allows device suspend.",
                    input.External.JitterMs >= 5 ? $"Measured jitter is {input.External.JitterMs:0.0} ms." : "Jitter is currently low."
                },
                0.45));
        }

        if (adapter?.DriverDate is { } driverDate && DateTime.TryParse(driverDate, out var parsed) && parsed < DateTime.UtcNow.AddYears(-3))
        {
            findings.Add(new BottleneckFinding(BottleneckClass.DriverIssue, Severity.Info,
                "The wireless driver is old.",
                new[]
                {
                    $"Driver date {parsed:yyyy-MM-dd}, version {adapter.DriverVersion ?? "unavailable"}.",
                    $"Provider {adapter.DriverProvider ?? "unavailable"}."
                },
                0.4));
        }

        if (input.External.HasData && input.External.LossPercent >= 5)
        {
            findings.Add(new BottleneckFinding(BottleneckClass.ExternalInstability, Severity.High,
                "The external path loses packets.",
                new[]
                {
                    $"{input.External.LossPercent:0.0}% loss over {input.External.Sent} probes.",
                    $"P95 {input.External.P95Ms:0.0} ms, jitter {input.External.JitterMs:0.0} ms."
                },
                0.85,
                IsOutsideWindows: true));
        }
        else if (input.External.HasData && input.External.LossPercent >= 1.5)
        {
            findings.Add(new BottleneckFinding(BottleneckClass.ExternalInstability, Severity.Medium,
                "The external path loses some packets.",
                new[] { $"{input.External.LossPercent:0.0}% loss over {input.External.Sent} probes." },
                0.65,
                IsOutsideWindows: true));
        }

        if (input.Gateway.HasData && (input.Gateway.P95Ms >= 15 || input.Gateway.JitterMs >= 8))
        {
            findings.Add(new BottleneckFinding(BottleneckClass.RouterCongestion, Severity.Medium,
                "The local gateway already shows latency spikes.",
                new[]
                {
                    $"Gateway P95 {input.Gateway.P95Ms:0.0} ms, jitter {input.Gateway.JitterMs:0.0} ms, loss {input.Gateway.LossPercent:0.0}%.",
                    "Latency that exists at the gateway is caused by the local link, the router or the ISP modem."
                },
                0.8,
                IsOutsideWindows: true));
        }

        if (input.Bufferbloat is { Grade: >= BufferbloatGrade.C } bufferbloat)
        {
            findings.Add(new BottleneckFinding(BottleneckClass.Bufferbloat, bufferbloat.Grade >= BufferbloatGrade.D ? Severity.High : Severity.Medium,
                "Bufferbloat is measurable under load.",
                new[]
                {
                    $"Idle {bufferbloat.Idle.AverageMs:0.0} ms; under load {Math.Max(bufferbloat.DownloadLoaded.AverageMs, bufferbloat.UploadLoaded.AverageMs):0.0} ms.",
                    $"Download increase {FormatIncrease(bufferbloat.DownloadIncreaseMs)}, upload increase {FormatIncrease(bufferbloat.UploadIncreaseMs)}.",
                    $"Loaded loss {bufferbloat.LoadedLossPercent:0.0}%. Grade {bufferbloat.Grade}."
                },
                0.85,
                IsOutsideWindows: bufferbloat.Culprit is BufferbloatCulprit.Upload or BufferbloatCulprit.Download));
        }

        if (input.DnsReport is { RecommendedResolver: { } recommended } dnsReport && IsDnsChangeWorthIt(dnsReport, input, out var dnsEvidence))
        {
            findings.Add(new BottleneckFinding(BottleneckClass.DnsPerformance, Severity.Low,
                "Another DNS resolver performed better in the benchmark.",
                dnsEvidence,
                0.6));
        }

        if (findings.Count == 0)
        {
            findings.Add(new BottleneckFinding(BottleneckClass.None, Severity.Info,
                "No measurable bottleneck was found.",
                new[]
                {
                    input.External.HasData ? $"External average {input.External.AverageMs:0.0} ms with {input.External.LossPercent:0.0}% loss." : "External latency was not measured.",
                    input.Bufferbloat?.HasData == true ? $"Bufferbloat grade {input.Bufferbloat.Grade}." : "Bufferbloat was not measured."
                },
                0.7));
        }

        return findings;
    }

    public IReadOnlyList<OptimizationRecommendation> Recommend(BottleneckInput input, IReadOnlyList<BottleneckFinding> findings)
    {
        var recommendations = new List<OptimizationRecommendation>();
        var adapter = input.Adapter;
        var settings = input.AdapterSettings;

        foreach (var finding in findings)
        {
            switch (finding.Class)
            {
                case BottleneckClass.AdapterPowerManagement when adapter is not null:
                    var currentPnp = settings?.PnpCapabilities ?? 0;
                    recommendations.Add(new OptimizationRecommendation(
                        "power-management",
                        finding.Class,
                        "Disable adapter power saving for this Wi-Fi adapter",
                        finding.Evidence,
                        new OptimizationChange(
                            OptimizationKind.AdapterPowerManagement,
                            adapter.Id,
                            "PnPCapabilities",
                            currentPnp.ToString(CultureInfo.InvariantCulture),
                            (currentPnp | PowerSavingMask).ToString(CultureInfo.InvariantCulture),
                            "Windows may suspend the adapter to save power. The change clears the suspend option without touching " +
                            "other driver settings.",
                            RiskLevel.Low,
                            RequiresAdministrator: true,
                            AutoApplicable: true),
                        "Fewer latency spikes after idle periods.",
                        RiskLevel.Low,
                        "PingPilot restores the exact previous PnPCapabilities value. You can also revert it in Adapter properties."));
                    break;

                case BottleneckClass.DnsPerformance when input.DnsReport?.RecommendedResolver is { } recommendedName && adapter is not null:
                    var resolver = input.DnsReport.Results.FirstOrDefault(r => r.Name == recommendedName);
                    if (resolver is null || resolver.Servers.Count == 0)
                    {
                        break;
                    }

                    recommendations.Add(new OptimizationRecommendation(
                        "dns-change",
                        finding.Class,
                        $"Set DNS to {resolver.Name}",
                        finding.Evidence,
                        new OptimizationChange(
                            OptimizationKind.DnsServers,
                            adapter.Name,
                            "DNS servers",
                            string.Join(", ", adapter.DnsServers),
                            string.Join(", ", resolver.Servers),
                            $"Measured median {resolver.MedianMs:0.0} ms with {resolver.ReliabilityPercent:0.0}% reliability over {resolver.Queries} queries.",
                            RiskLevel.Low,
                            RequiresAdministrator: true,
                            AutoApplicable: true),
                        "Faster and more reliable name lookups.",
                        RiskLevel.Low,
                        "PingPilot restores the previous DNS servers or resets them to DHCP."));
                    break;

                case BottleneckClass.WeakSignal:
                case BottleneckClass.WifiInterference:
                case BottleneckClass.RouterCongestion:
                    if (input.WifiAnalysis is { } analysis)
                    {
                        foreach (var wifiRecommendation in analysis.Recommendations)
                        {
                            recommendations.Add(new OptimizationRecommendation(
                                $"wifi-{Math.Abs(wifiRecommendation.Title.GetHashCode(StringComparison.Ordinal)) % 100000}",
                                finding.Class,
                                wifiRecommendation.Title,
                                new[] { wifiRecommendation.Evidence },
                                null,
                                wifiRecommendation.Detail,
                                wifiRecommendation.Risk,
                                "No automatic change. Follow the guidance, then re-run the diagnostic."));
                        }
                    }
                    else
                    {
                        recommendations.Add(Informational(finding, "Review the wireless link",
                            "Improve the adapter position or select a less congested channel on the router if you control it."));
                    }

                    break;

                case BottleneckClass.Bufferbloat:
                    recommendations.Add(new OptimizationRecommendation(
                        "bufferbloat-advice",
                        finding.Class,
                        "Enable SQM or bufferbloat control on the router if available",
                        finding.Evidence,
                        null,
                        "Bufferbloat is handled where the queue forms: usually the router or the ISP modem. " +
                        "Windows cannot remove a queue that exists outside the PC.",
                        RiskLevel.None,
                        "No automatic change. Router settings are outside PingPilot."));
                    break;

                case BottleneckClass.DriverIssue:
                    recommendations.Add(new OptimizationRecommendation(
                        "driver-advice",
                        finding.Class,
                        "Check for an official driver update",
                        finding.Evidence,
                        null,
                        "Install the driver from the adapter or PC vendor. PingPilot never installs unofficial drivers.",
                        RiskLevel.Medium,
                        "Driver rollback is done in Device Manager."));
                    break;

                case BottleneckClass.ExternalInstability:
                case BottleneckClass.IspRouting:
                    recommendations.Add(new OptimizationRecommendation(
                        "external-advice",
                        finding.Class,
                        "The problem is outside Windows",
                        finding.Evidence,
                        null,
                        "Repeat the test at a different time. If it is stable, contact the ISP with the measurements. " +
                        "No Windows setting changes internet routing.",
                        RiskLevel.None,
                        "No change applied."));
                    break;

                case BottleneckClass.None:
                    break;
            }
        }

        return recommendations
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static OptimizationRecommendation Informational(BottleneckFinding finding, string title, string detail) =>
        new(
            $"info-{finding.Class}",
            finding.Class,
            title,
            finding.Evidence,
            null,
            detail,
            RiskLevel.None,
            "No automatic change. Guidance only.");

    private static bool IsDnsChangeWorthIt(DnsBenchmarkReport report, BottleneckInput input, out IReadOnlyList<string> evidence)
    {
        evidence = Array.Empty<string>();
        if (report.RecommendedResolver is null || input.Adapter is null)
        {
            return false;
        }

        var best = report.Results.FirstOrDefault(r => r.Name == report.RecommendedResolver);
        var current = report.Results.FirstOrDefault(r => r.IsSystemResolver() || SameServers(r.Servers, input.Adapter.DnsServers));
        if (best is null || !best.HasData || best.Queries < 3)
        {
            return false;
        }

        if (current is null || !current.HasData)
        {
            evidence = new[] { $"{best.Name} measured {best.MedianMs:0.0} ms median over {best.Queries} queries." };
            return true;
        }

        var faster = best.MedianMs < current.MedianMs * 0.85;
        var moreReliable = best.ReliabilityPercent > current.ReliabilityPercent + 10;
        if (!faster && !moreReliable)
        {
            return false;
        }

        evidence = new[]
        {
            $"{best.Name}: {best.MedianMs:0.0} ms median, {best.ReliabilityPercent:0.0}% reliability.",
            $"Current ({current.Name}): {current.MedianMs:0.0} ms median, {current.ReliabilityPercent:0.0}% reliability.",
            $"Measured over {best.Queries} queries."
        };
        return true;
    }

    private static bool SameServers(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count == b.Count && a.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x));

    private static string FormatRssi(int? rssi) => rssi is { } value ? $"{value} dBm" : "RSSI unavailable";

    private static string FormatLink(NetworkAdapterInfo? adapter) =>
        adapter?.LinkSpeedMbps is { } mbps ? $"{mbps:0.#} Mbps" : "unavailable";

    private static string FormatIncrease(double? increase) =>
        increase is { } value ? $"{value:0.0} ms" : "not measured";
}

internal static class DnsResolverResultExtensions
{
    public static bool IsSystemResolver(this DnsResolverResult result) =>
        result.Name.Contains("Current", StringComparison.OrdinalIgnoreCase) ||
        result.Name.Contains("ISP", StringComparison.OrdinalIgnoreCase);
}
