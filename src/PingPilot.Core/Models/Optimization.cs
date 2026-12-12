namespace PingPilot.Core.Models;

/// <summary>Which bottleneck the evidence points at. Never guessed: each class needs measured evidence.</summary>
public enum BottleneckClass
{
    None,
    WifiInterference,
    WeakSignal,
    DriverIssue,
    AdapterPowerManagement,
    DnsPerformance,
    WindowsConfiguration,
    Bufferbloat,
    RouterCongestion,
    IspRouting,
    ExternalInstability,
    Unknown
}

public sealed record BottleneckFinding(
    BottleneckClass Class,
    Severity Severity,
    string Summary,
    IReadOnlyList<string> Evidence,
    double Confidence,
    bool IsOutsideWindows = false);

public enum OptimizationKind
{
    Informational,
    AdapterPowerManagement,
    DnsServers,
    InterfaceMetric,
    TcpAutotuning,
    CongestionProvider,
    Mtu,
    DriverUpdateAdvice,
    WifiAdvice,
    RouterAdvice
}

/// <summary>A single concrete setting change with its original and proposed value.</summary>
public sealed record OptimizationChange(
    OptimizationKind Kind,
    string Target,
    string SettingName,
    string CurrentValue,
    string ProposedValue,
    string Justification,
    RiskLevel Risk,
    bool RequiresAdministrator,
    bool AutoApplicable)
{
    public bool ChangesValue => !string.Equals(CurrentValue, ProposedValue, StringComparison.OrdinalIgnoreCase);
}

public sealed record OptimizationRecommendation(
    string Id,
    BottleneckClass Problem,
    string Title,
    IReadOnlyList<string> Evidence,
    OptimizationChange? Change,
    string ExpectedBenefit,
    RiskLevel Risk,
    string RollbackPlan);

public enum ChangeOutcome
{
    Applied,
    Failed,
    Skipped,
    RolledBack,
    Verified
}

public sealed record ChangeRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid RunId { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public OptimizationKind Kind { get; init; }
    public string Target { get; init; } = string.Empty;
    public string SettingName { get; init; } = string.Empty;
    public string OriginalValue { get; init; } = string.Empty;
    public string NewValue { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string RollbackMethod { get; init; } = string.Empty;
    public ChangeOutcome Outcome { get; init; }
    public bool Verified { get; init; }
    public bool RolledBack { get; init; }
    public string? Message { get; init; }
    public string? VerificationDetail { get; init; }
}

public sealed record ChangeResult(
    bool Success,
    string? Message,
    string? VerificationDetail,
    bool Verified)
{
    public static ChangeResult Ok(string? verificationDetail = null) => new(true, null, verificationDetail, verificationDetail is not null);
    public static ChangeResult Fail(string message) => new(false, message, null, false);
}

public sealed record RollbackResult(bool Success, IReadOnlyList<string> Steps, string? Failure)
{
    public static RollbackResult NothingToDo { get; } = new(true, new[] { "No changes to roll back." }, null);
}

public sealed record AdapterPowerChangePlan(
    string AdapterId,
    string RegistryKeyPath,
    int CurrentPnpCapabilities,
    int ProposedPnpCapabilities);

public sealed record OptimizationRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; init; }
    public IReadOnlyList<OptimizationRecommendation> Recommendations { get; init; } = Array.Empty<OptimizationRecommendation>();
    public IReadOnlyList<ChangeRecord> Changes { get; init; } = Array.Empty<ChangeRecord>();
    public LatencyStatistics Baseline { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics After { get; init; } = LatencyStatistics.Empty;
    public OptimizationOutcome Outcome { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public enum OptimizationOutcome
{
    NoChangeNeeded,
    Applied,
    PartiallyApplied,
    Failed,
    RolledBack
}

/// <summary>Before and after evidence for one Smart Optimize run.</summary>
public sealed record SmartOptimizeReport
{
    public Guid RunId { get; init; } = Guid.NewGuid();
    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;
    public LatencyStatistics BaselineLatency { get; init; } = LatencyStatistics.Empty;
    public LatencyStatistics AfterLatency { get; init; } = LatencyStatistics.Empty;
    public double? BaselineBufferbloatIncreaseMs { get; init; }
    public double? AfterBufferbloatIncreaseMs { get; init; }
    public IReadOnlyList<BottleneckFinding> Findings { get; init; } = Array.Empty<BottleneckFinding>();
    public IReadOnlyList<OptimizationRecommendation> Recommendations { get; init; } = Array.Empty<OptimizationRecommendation>();
    public IReadOnlyList<ChangeRecord> Changes { get; init; } = Array.Empty<ChangeRecord>();
    public IReadOnlyList<string> Limitations { get; init; } = Array.Empty<string>();
    public OptimizationOutcome Outcome { get; init; }
    public string Verdict { get; init; } = string.Empty;
    public bool MeasuredImprovement { get; init; }
    public bool RollbackRecommended { get; init; }
}
