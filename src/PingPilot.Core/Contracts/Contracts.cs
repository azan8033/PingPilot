using PingPilot.Core.Models;

namespace PingPilot.Core.Contracts;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError, TimeSpan Duration)
{
    public bool Success => ExitCode == 0;

    public static CommandResult Fail(string error) => new(-1, string.Empty, error, TimeSpan.Zero);
}

/// <summary>Runs a documented Windows tool. No shell, no user supplied arguments, allowlist enforced.</summary>
public interface ICommandRunner
{
    Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface ILatencyProbe
{
    ProbeTarget Target { get; }

    Task<LatencySample> ProbeAsync(CancellationToken cancellationToken);
}

public interface ILatencyProbeFactory
{
    ILatencyProbe Create(ProbeTarget target);
}

public interface INetworkInfoProvider
{
    Task<SystemInventory> GetSystemInventoryAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<NetworkAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken);

    Task<NetworkAdapterInfo?> GetActiveAdapterAsync(CancellationToken cancellationToken);

    Task<string?> GetDefaultGatewayAsync(CancellationToken cancellationToken);

    Task<NetworkConfigurationSnapshot> CaptureConfigurationAsync(CancellationToken cancellationToken);
}

public interface IWifiProvider
{
    bool IsSupported { get; }

    Task<WifiSnapshot> GetSnapshotAsync(bool includeScan, CancellationToken cancellationToken);

    event EventHandler<WifiSnapshot>? SnapshotChanged;
}

public interface IWifiAnalyzer
{
    WifiAnalysis Analyze(WifiSnapshot snapshot, NetworkAdapterInfo? adapter, AdapterSettingsSnapshot? settings);
}

public interface ILatencyMonitor
{
    bool IsRunning { get; }

    LatencySnapshot Snapshot { get; }

    event EventHandler<LatencySnapshot>? Updated;

    Task StartAsync(MonitorOptions options, CancellationToken cancellationToken);

    Task StopAsync();
}

public interface IBufferbloatTester
{
    Task<BufferbloatResult> RunAsync(BufferbloatOptions options, IProgress<BufferbloatProgress>? progress, CancellationToken cancellationToken);
}

public interface IBandwidthTester
{
    Task<BandwidthResult> MeasureDownloadAsync(double capMbps, CancellationToken cancellationToken);

    Task<BandwidthResult> MeasureUploadAsync(double capMbps, CancellationToken cancellationToken);
}

public interface INetworkDiagnosticsService
{
    Task<DiagnosticReport> RunAsync(DiagnosticOptions options, IProgress<DiagnosticProgress>? progress, CancellationToken cancellationToken);

    Task<LatencyStatistics> MeasureAsync(ProbeTarget target, int sampleCount, int intervalMs, CancellationToken cancellationToken);
}

public interface IDnsBenchmarkService
{
    Task<DnsBenchmarkReport> RunAsync(DnsBenchmarkOptions options, IProgress<string>? progress, CancellationToken cancellationToken);
}

public interface IDnsConfigurator
{
    Task<IReadOnlyList<string>> GetServersAsync(string adapterName, CancellationToken cancellationToken);

    Task<ChangeResult> ApplyAsync(string adapterName, IReadOnlyList<string> servers, CancellationToken cancellationToken);

    Task<ChangeResult> RestoreAsync(string adapterName, IReadOnlyList<string> servers, CancellationToken cancellationToken);
}

public interface IAdapterSettingsService
{
    Task<AdapterSettingsSnapshot> ReadAsync(string adapterId, CancellationToken cancellationToken);

    Task<ChangeResult> SetPowerSavingAllowedAsync(string adapterId, bool allowPowerSaving, CancellationToken cancellationToken);
}

public interface IChangeJournal
{
    Task RecordAsync(ChangeRecord record, CancellationToken cancellationToken);

    Task UpdateAsync(ChangeRecord record, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChangeRecord>> GetRecentAsync(int count, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChangeRecord>> GetByRunAsync(Guid runId, CancellationToken cancellationToken);
}

public interface IHistoryRepository
{
    Task AddSamplesAsync(IEnumerable<MeasurementRecord> samples, CancellationToken cancellationToken);

    Task<IReadOnlyList<LatencyHistoryPoint>> GetLatencyHistoryAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    Task SaveOptimizationRunAsync(OptimizationRun run, CancellationToken cancellationToken);

    Task<IReadOnlyList<OptimizationRun>> GetOptimizationRunsAsync(int limit, CancellationToken cancellationToken);

    Task SaveDnsReportAsync(DnsBenchmarkReport report, CancellationToken cancellationToken);

    Task<IReadOnlyList<DnsBenchmarkReport>> GetDnsReportsAsync(int limit, CancellationToken cancellationToken);

    Task SaveDiagnosticAsync(DiagnosticReport report, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiagnosticReport>> GetDiagnosticsAsync(int limit, CancellationToken cancellationToken);

    Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);
}

public interface ISettingsStore
{
    AppSettings Current { get; }

    Task<AppSettings> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
}

public interface IGamingSessionService
{
    bool IsActive { get; }

    GamingSessionSummary? LastSummary { get; }

    event EventHandler<LatencySnapshot>? Updated;

    Task StartAsync(GamingModeOptions options, CancellationToken cancellationToken);

    Task<GamingSessionSummary?> StopAsync();
}

/// <summary>
/// VALORANT support. The game's own log file is read, and only Riot's published server
/// addresses are measured. The game process is never opened.
/// </summary>
public interface IValorantService
{
    IReadOnlyList<ValorantServerEndpoint> Servers { get; }

    Task<ValorantLogStatus> ReadLogAsync(CancellationToken cancellationToken);

    Task<ValorantPingReport> MeasureAsync(ValorantServerEndpoint endpoint, int sampleCount, int intervalMs, CancellationToken cancellationToken);
}

/// <summary>
/// Riot's official developer API, called with the user's own key. The same public API that
/// tracker sites use. Only VAL-CONTENT v1 and VAL-STATUS v1 are requested.
/// </summary>
public interface IRiotApiService
{
    IReadOnlyList<RiotApiRegion> Regions { get; }

    bool HasKey { get; }

    string? KeyHint { get; }

    Task SetKeyAsync(string apiKey, CancellationToken cancellationToken);

    Task ClearKeyAsync(CancellationToken cancellationToken);

    Task<RiotApiSnapshot> LoadAsync(RiotApiRegion region, CancellationToken cancellationToken);
}

public interface ISmartOptimizeService
{
    Task<SmartOptimizeReport> RunAsync(SmartOptimizeRequest request, IProgress<OptimizationProgress>? progress, CancellationToken cancellationToken);

    Task<RollbackResult> RollbackAsync(Guid runId, CancellationToken cancellationToken);

    Task<RollbackResult> RollbackLastAsync(CancellationToken cancellationToken);
}

public interface IRecommendationEngine
{
    IReadOnlyList<BottleneckFinding> Analyze(BottleneckInput input);

    IReadOnlyList<OptimizationRecommendation> Recommend(BottleneckInput input, IReadOnlyList<BottleneckFinding> findings);
}

/// <summary>All evidence the analyzer may use. No hidden inputs and no invented values.</summary>
public sealed record BottleneckInput
{
    public SystemInventory? System { get; init; }
    public NetworkAdapterInfo? Adapter { get; init; }
    public AdapterSettingsSnapshot? AdapterSettings { get; init; }
    public WifiSnapshot? Wifi { get; init; }
    public WifiAnalysis? WifiAnalysis { get; init; }
    public LatencyStatistics Gateway { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics External { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics DnsLookup { get; init; } = LatencyStatistics.Empty;
    public BufferbloatResult? Bufferbloat { get; init; }
    public DnsBenchmarkReport? DnsReport { get; init; }
    public IReadOnlyList<string> TcpGlobalOutput { get; init; } = Array.Empty<string>();
    public string? DefaultGateway { get; init; }
}
