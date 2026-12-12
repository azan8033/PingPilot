namespace PingPilot.Core.Models;

public enum AppTheme
{
    Light,
    Dark
}

/// <summary>User settings. Stored locally only. Saved with DPAPI protection when available.</summary>
public sealed record AppSettings
{
    public AppTheme Theme { get; init; } = AppTheme.Light;
    public bool MonitoringEnabled { get; init; } = true;
    public int MonitoringIntervalMs { get; init; } = 2000;
    public bool MinimizeToTray { get; init; } = true;
    public bool ShowTrayNotifications { get; init; } = true;
    public bool SaveHistory { get; init; } = true;
    public bool StartDiagnosticsOnLaunch { get; init; }
    public IReadOnlyList<ProbeTarget> ExternalTargets { get; init; } = DefaultTargets;
    public IReadOnlyList<string> CustomDnsServers { get; init; } = Array.Empty<string>();
    public BufferbloatOptions Bufferbloat { get; init; } = BufferbloatOptions.Default;
    public int HistoryRetentionDays { get; init; } = 30;
    public bool AllowAdministratorOperations { get; init; } = true;

    /// <summary>
    /// Optional Riot API key, used only to read Riot's public VALORANT content and status.
    /// The settings file is protected with DPAPI for the current Windows user.
    /// </summary>
    public string RiotApiKey { get; init; } = string.Empty;

    /// <summary>Regional host code for the Riot API: na, eu, ap or kr.</summary>
    public string RiotRegionCode { get; init; } = "na";

    public static IReadOnlyList<ProbeTarget> DefaultTargets { get; } = new[]
    {
        new ProbeTarget("1.1.1.1", MeasurementMethod.Icmp, null, "Cloudflare 1.1.1.1"),
        new ProbeTarget("8.8.8.8", MeasurementMethod.Icmp, null, "Google 8.8.8.8"),
        new ProbeTarget("104.160.141.3", MeasurementMethod.Tcp, 443, "Riot EU endpoint (TCP 443)")
    };

    public static AppSettings Default { get; } = new();

    public ProbeTarget PrimaryTarget => ExternalTargets.Count > 0 ? ExternalTargets[0] : new ProbeTarget("1.1.1.1");
}

public sealed record MonitorOptions
{
    public ProbeTarget Target { get; init; } = new("1.1.1.1", MeasurementMethod.Icmp, null, "Cloudflare 1.1.1.1");
    public int IntervalMs { get; init; } = 2000;
    public int SampleTimeoutMs { get; init; } = 1500;
    public int WindowSize { get; init; } = 120;
    public bool AlsoProbeGateway { get; init; } = true;
    public bool PersistSamples { get; init; } = true;
    public string? SessionId { get; init; }

    public static MonitorOptions Default { get; } = new();
}

public sealed record OptimizationProgress(string Phase, double Percent, string Message);

public sealed record SmartOptimizeRequest
{
    public bool ApplyChanges { get; init; } = true;
    public bool IncludeBufferbloat { get; init; } = true;
    public bool IncludeWifiScan { get; init; } = true;
    public DiagnosticOptions Diagnostics { get; init; } = new();
    public BufferbloatOptions Bufferbloat { get; init; } = BufferbloatOptions.Default;
    public int VerificationSamples { get; init; } = 20;
}
