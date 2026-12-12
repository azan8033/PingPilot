namespace PingPilot.Core.Models;

public enum WifiBand
{
    Unknown,
    Ghz24,
    Ghz5,
    Ghz6
}

public enum WifiSecurity
{
    Unknown,
    Open,
    Wep,
    Wpa,
    Wpa2,
    Wpa3,
    Enterprise
}

public sealed record WifiNetworkInfo
{
    public string Ssid { get; init; } = string.Empty;
    public string? Bssid { get; init; }
    public int SignalQualityPercent { get; init; }
    public int? RssiDbm { get; init; }
    public int? Channel { get; init; }
    public int? FrequencyMhz { get; init; }
    public int? ChannelWidthMhz { get; init; }
    public WifiBand Band { get; init; }
    public string? PhyType { get; init; }
    public WifiSecurity Security { get; init; }
    public bool IsConnected { get; init; }

    public string BandLabel => Band switch
    {
        WifiBand.Ghz24 => "2.4 GHz",
        WifiBand.Ghz5 => "5 GHz",
        WifiBand.Ghz6 => "6 GHz",
        _ => "Unavailable"
    };
}

public sealed record WifiConnectionInfo
{
    public string Ssid { get; init; } = string.Empty;
    public string? Bssid { get; init; }
    public int SignalQualityPercent { get; init; }
    public int? RssiDbm { get; init; }
    public int? Channel { get; init; }
    public int? FrequencyMhz { get; init; }
    public int? ChannelWidthMhz { get; init; }
    public WifiBand Band { get; init; }
    public string? PhyType { get; init; }
    public WifiSecurity Security { get; init; }
    public string? ProfileName { get; init; }
    public DateTimeOffset ConnectedAt { get; init; }

    public string BandLabel => Band switch
    {
        WifiBand.Ghz24 => "2.4 GHz",
        WifiBand.Ghz5 => "5 GHz",
        WifiBand.Ghz6 => "6 GHz",
        _ => "Unavailable"
    };
}

public sealed record WifiSnapshot
{
    public bool IsWirelessAvailable { get; init; }
    public bool IsConnected { get; init; }
    public WifiConnectionInfo? Connection { get; init; }
    public IReadOnlyList<WifiNetworkInfo> VisibleNetworks { get; init; } = Array.Empty<WifiNetworkInfo>();
    public DateTimeOffset CollectedAt { get; init; } = DateTimeOffset.Now;
    public string? UnavailableReason { get; init; }

    public static WifiSnapshot Unavailable(string reason) => new() { UnavailableReason = reason, CollectedAt = DateTimeOffset.Now };
}

public enum WifiIssueKind
{
    NoWirelessAdapter,
    NotConnected,
    WeakSignal,
    VeryWeakSignal,
    ChannelCongestion,
    LowLinkSpeed,
    PowerSavingEnabled,
    DriverProblem,
    BandOverload,
    ConnectedToSlowBand
}

public sealed record WifiIssue(WifiIssueKind Kind, Severity Severity, string Summary, string Evidence);

public sealed record WifiRecommendation(string Title, string Detail, RiskLevel Risk, string Evidence);

public sealed record WifiAnalysis(
    IReadOnlyList<WifiIssue> Issues,
    IReadOnlyList<WifiRecommendation> Recommendations,
    int? ConnectedChannel,
    int? CoChannelNeighbourCount,
    int? OverlappingNeighbourCount,
    IReadOnlyList<string> Limitations)
{
    public static WifiAnalysis Empty { get; } = new(Array.Empty<WifiIssue>(), Array.Empty<WifiRecommendation>(), null, null, null, Array.Empty<string>());
}

/// <summary>Signal to quality conversion used by Windows and documented in the Wi-Fi analysis.</summary>
public static class WifiSignal
{
    public static int RssiToQuality(int rssiDbm) => Math.Clamp(2 * (rssiDbm + 100), 0, 100);

    public static int? QualityToRssi(int quality) => quality <= 0 ? null : (int)Math.Round(quality / 2.0 - 100);

    public static int? ChannelFromFrequency(int frequencyMhz) => frequencyMhz switch
    {
        0 => null,
        >= 2412 and <= 2484 => (frequencyMhz == 2484) ? 14 : (frequencyMhz - 2407) / 5,
        >= 5000 and <= 5925 => (frequencyMhz - 5000) / 5,
        >= 5955 => (frequencyMhz - 5950) / 5,
        _ => null
    };

    public static WifiBand BandFromFrequency(int frequencyMhz) => frequencyMhz switch
    {
        >= 2400 and < 2500 => WifiBand.Ghz24,
        >= 4900 and < 5925 => WifiBand.Ghz5,
        >= 5925 and <= 7125 => WifiBand.Ghz6,
        _ => WifiBand.Unknown
    };
}
