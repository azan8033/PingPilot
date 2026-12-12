using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Wifi;

/// <summary>
/// Turns measured wireless state into findings. Every finding names its evidence. The analyzer
/// never recommends 5 GHz just because it exists: a weak 5 GHz link is worse than a stable 2.4 GHz link.
/// </summary>
public sealed class WifiAnalyzer : IWifiAnalyzer
{
    public WifiAnalysis Analyze(WifiSnapshot snapshot, NetworkAdapterInfo? adapter, AdapterSettingsSnapshot? settings)
    {
        var issues = new List<WifiIssue>();
        var recommendations = new List<WifiRecommendation>();
        var limitations = new List<string>();

        if (!snapshot.IsWirelessAvailable)
        {
            issues.Add(new WifiIssue(WifiIssueKind.NoWirelessAdapter, Severity.Info,
                "No wireless interface is available.",
                snapshot.UnavailableReason ?? "Windows did not report a WLAN interface."));
            return new WifiAnalysis(issues, recommendations, null, null, null,
                new[] { "Wireless diagnostics need a WLAN adapter and a running WLAN AutoConfig service." });
        }

        var connection = snapshot.Connection;
        if (connection is null)
        {
            issues.Add(new WifiIssue(WifiIssueKind.NotConnected, Severity.High,
                "The wireless adapter is not connected to a network.",
                "Windows reports the interface as disconnected."));
            recommendations.Add(new WifiRecommendation(
                "Join a network",
                "Connect to a network with a strong signal before you run diagnostics.",
                RiskLevel.None,
                "No active association."));
            return new WifiAnalysis(issues, recommendations, null, null, null, limitations);
        }

        var quality = connection.SignalQualityPercent;

        if (quality <= 30)
        {
            issues.Add(new WifiIssue(WifiIssueKind.VeryWeakSignal, Severity.High,
                "The Wi-Fi signal is very weak.",
                $"Signal quality {quality}% ({FormatRssi(connection.RssiDbm)}). Weak signal causes retries, jitter and packet loss."));
            recommendations.Add(new WifiRecommendation(
                "Move closer or reduce obstructions",
                "Place the PC and the USB adapter in line of sight of the router. Keep the adapter away from the metal case, " +
                "monitors and USB 3.0 ports. A powered USB extension cable can move the antenna to a better position.",
                RiskLevel.None,
                $"Measured signal quality {quality}%."));
        }
        else if (quality <= 50)
        {
            issues.Add(new WifiIssue(WifiIssueKind.WeakSignal, Severity.Medium,
                "The Wi-Fi signal is weak.",
                $"Signal quality {quality}% ({FormatRssi(connection.RssiDbm)}). Expect retries under load."));
            recommendations.Add(new WifiRecommendation(
                "Improve adapter placement",
                "Try another USB port, preferably a rear USB 2.0 port with a short extension cable, and keep the adapter " +
                "clear of the case and other radio sources.",
                RiskLevel.Low,
                $"Measured signal quality {quality}%."));
        }

        if (adapter?.LinkSpeedMbps is { } linkMbps && linkMbps > 0 && linkMbps < 54)
        {
            issues.Add(new WifiIssue(WifiIssueKind.LowLinkSpeed, Severity.Medium,
                "The negotiated Wi-Fi link speed is low.",
                $"Windows reports {linkMbps:0.#} Mbps for {adapter.DisplayName}."));
            recommendations.Add(new WifiRecommendation(
                "Check the adapter link rate",
                "A low link rate with a decent signal usually means an old adapter, a 2.4 GHz-only connection or a driver " +
                "setting limit. Compare the link rate on both bands before you change adapter settings.",
                RiskLevel.Low,
                $"Negotiated link speed {linkMbps:0.#} Mbps."));
        }

        var powerSavingAllowed = adapter?.PowerManagementAllowed ?? settings?.PowerSavingAllowed;
        if (powerSavingAllowed == true)
        {
            issues.Add(new WifiIssue(WifiIssueKind.PowerSavingEnabled, Severity.Low,
                "Windows may turn off the Wi-Fi adapter to save power.",
                "The adapter power management setting allows Windows to suspend the device."));
            recommendations.Add(new WifiRecommendation(
                "Review adapter power management",
                "If disconnects or latency spikes appear after idle periods, disable power saving for this adapter. " +
                "Smart Optimize only proposes this when it sees evidence.",
                RiskLevel.Low,
                "Adapter power saving is enabled."));
        }

        if (adapter?.DriverDate is { } driverDateText && TryParseDriverDate(driverDateText, out var driverDate) && driverDate < DateTime.UtcNow.AddYears(-3))
        {
            issues.Add(new WifiIssue(WifiIssueKind.DriverProblem, Severity.Low,
                "The wireless driver is old.",
                $"Driver date {driverDate:yyyy-MM-dd}, provider {adapter.DriverProvider ?? "unavailable"}, version {adapter.DriverVersion ?? "unavailable"}."));
            recommendations.Add(new WifiRecommendation(
                "Check for an official driver update",
                "Get the driver from the adapter vendor or the PC vendor. PingPilot does not install third-party or " +
                "unofficial drivers.",
                RiskLevel.Medium,
                $"Driver date {driverDate:yyyy-MM-dd}."));
        }

        int? coChannel = null;
        int? overlapping = null;
        if (connection.Channel is { } currentChannel)
        {
            var neighbours = snapshot.VisibleNetworks.Where(n => !n.IsConnected && n.Channel is not null).ToList();
            coChannel = neighbours.Count(n => n.Channel == currentChannel);
            overlapping = connection.Band == WifiBand.Ghz24
                ? neighbours.Count(n => Math.Abs(n.Channel!.Value - currentChannel) <= 4)
                : coChannel;

            if (coChannel >= 4)
            {
                issues.Add(new WifiIssue(WifiIssueKind.ChannelCongestion, Severity.High,
                    "The Wi-Fi channel is heavily congested.",
                    $"{coChannel} other networks use channel {currentChannel} and {overlapping} overlap it."));
            }
            else if (coChannel >= 2 || (overlapping >= 5))
            {
                issues.Add(new WifiIssue(WifiIssueKind.ChannelCongestion, Severity.Medium,
                    "The Wi-Fi channel is busy.",
                    $"{coChannel} other networks share channel {currentChannel}; {overlapping} overlap it."));
            }

            if (coChannel >= 2)
            {
                recommendations.Add(new WifiRecommendation(
                    "Reduce channel contention",
                    "Channel congestion is caused by neighbours. Move the router to a less used channel in the router " +
                    "settings if you control the router. PingPilot cannot change router settings without administrator access " +
                    "to the router, which it never asks for.",
                    RiskLevel.None,
                    $"{coChannel} co-channel networks measured on channel {currentChannel}."));
            }
        }
        else
        {
            limitations.Add("Windows did not report the current channel, so channel congestion was not evaluated.");
        }

        if (connection.Band == WifiBand.Ghz24 && quality < 60)
        {
            var strong5 = snapshot.VisibleNetworks
                .Where(n => n.Band == WifiBand.Ghz5 && n.SignalQualityPercent >= 70)
                .OrderByDescending(n => n.SignalQualityPercent)
                .FirstOrDefault();

            if (strong5 is not null)
            {
                issues.Add(new WifiIssue(WifiIssueKind.ConnectedToSlowBand, Severity.Low,
                    "A stronger 5 GHz network is visible while this PC uses 2.4 GHz.",
                    $"Connected at {quality}% on 2.4 GHz; {strong5.Ssid} was seen at {strong5.SignalQualityPercent}% on 5 GHz."));
                recommendations.Add(new WifiRecommendation(
                    "Test the 5 GHz band",
                    "5 GHz is not automatically better. Test it only if the 5 GHz signal stays strong at the PC position. " +
                    "If it is weak, 2.4 GHz remains the better choice.",
                    RiskLevel.Low,
                    $"5 GHz network {strong5.Ssid} at {strong5.SignalQualityPercent}%."));
            }
        }

        if (connection.ChannelWidthMhz is null)
        {
            limitations.Add("The adapter did not report the channel width. It is shown as unavailable.");
        }

        limitations.Add("Visible networks come from the Windows scan cache. PingPilot does not capture wireless frames.");

        return new WifiAnalysis(issues, recommendations, connection.Channel, coChannel, overlapping, limitations);
    }

    private static string FormatRssi(int? rssi) => rssi is { } value ? $"{value} dBm" : "RSSI unavailable";

    private static bool TryParseDriverDate(string text, out DateTime date)
    {
        date = default;
        if (text.Contains('-') && DateTime.TryParse(text, out date))
        {
            return true;
        }

        return false;
    }
}
