using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.App.ViewModels;

public sealed class SmartOptimizeViewModel : ObservableObject
{
    private readonly ISmartOptimizeService _optimizer;
    private readonly INetworkInfoProvider _network;
    private readonly ISettingsStore _settings;

    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private double _progressPercent;
    private string _phaseText = "Ready";
    private string _verdict = "Press Smart Optimize to scan, measure and analyze this connection.";
    private string _baselineText = "Not measured";
    private string _afterText = "Not measured";
    private string _outcomeText = string.Empty;
    private bool _rollbackRecommended;
    private bool _isElevated;
    private bool _canRollback;

    public SmartOptimizeViewModel(
        ISmartOptimizeService optimizer,
        INetworkInfoProvider network,
        ISettingsStore settings)
    {
        _optimizer = optimizer;
        _network = network;
        _settings = settings;

        RunCommand = new AsyncRelayCommand(RunAsync, () => !IsRunning, ex => Verdict = ex.Message);
        CancelCommand = new RelayCommand(Cancel, () => IsRunning);
        RollbackCommand = new AsyncRelayCommand(RollbackAsync, () => CanRollback && !IsRunning, ex => Verdict = ex.Message);

        _ = LoadElevationAsync();
    }

    public ObservableCollection<BottleneckFinding> Findings { get; } = new();

    public ObservableCollection<RecommendationRow> Recommendations { get; } = new();

    public ObservableCollection<ChangeRow> Changes { get; } = new();

    public ObservableCollection<string> Limitations { get; } = new();

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(IsIdle));
            }
        }
    }

    public bool IsIdle => !IsRunning;

    public double ProgressPercent
    {
        get => _progressPercent;
        private set => SetProperty(ref _progressPercent, value);
    }

    public string PhaseText
    {
        get => _phaseText;
        private set => SetProperty(ref _phaseText, value);
    }

    public string Verdict
    {
        get => _verdict;
        private set => SetProperty(ref _verdict, value);
    }

    public string BaselineText
    {
        get => _baselineText;
        private set => SetProperty(ref _baselineText, value);
    }

    public string AfterText
    {
        get => _afterText;
        private set => SetProperty(ref _afterText, value);
    }

    public string OutcomeText
    {
        get => _outcomeText;
        private set => SetProperty(ref _outcomeText, value);
    }

    public bool RollbackRecommended
    {
        get => _rollbackRecommended;
        private set => SetProperty(ref _rollbackRecommended, value);
    }

    public bool IsElevated
    {
        get => _isElevated;
        private set
        {
            if (SetProperty(ref _isElevated, value))
            {
                OnPropertyChanged(nameof(ElevationText));
            }
        }
    }

    public string ElevationText => IsElevated
        ? "Administrator rights available: safe changes can be applied."
        : "Running as a standard user: scan and measurement work, but Windows changes are skipped.";

    public bool CanRollback
    {
        get => _canRollback;
        private set => SetProperty(ref _canRollback, value);
    }

    public ICommand RunCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand RollbackCommand { get; }

    private async Task LoadElevationAsync()
    {
        try
        {
            var inventory = await _network.GetSystemInventoryAsync(CancellationToken.None);
            IsElevated = inventory.IsElevated;
        }
        catch (Exception)
        {
            IsElevated = false;
        }
    }

    private async Task RunAsync()
    {
        Findings.Clear();
        Recommendations.Clear();
        Changes.Clear();
        Limitations.Clear();
        OutcomeText = string.Empty;
        BaselineText = "Measuring…";
        AfterText = "Pending";
        Verdict = "Running the seven Smart Optimize phases.";
        RollbackRecommended = false;

        _cts = new CancellationTokenSource();
        IsRunning = true;

        var progress = new Progress<OptimizationProgress>(p =>
        {
            ProgressPercent = p.Percent;
            PhaseText = $"{p.Phase}: {p.Message}";
        });

        try
        {
            var settings = _settings.Current;
            var report = await _optimizer.RunAsync(new SmartOptimizeRequest
            {
                ApplyChanges = settings.AllowAdministratorOperations,
                IncludeBufferbloat = true,
                IncludeWifiScan = true,
                Diagnostics = new DiagnosticOptions
                {
                    ExternalTarget = settings.PrimaryTarget,
                    ExternalSampleCount = 20,
                    IncludeBufferbloat = true,
                    Bufferbloat = settings.Bufferbloat
                },
                Bufferbloat = settings.Bufferbloat
            }, progress, _cts.Token);

            BaselineText = FormatStats(report.BaselineLatency);
            AfterText = report.AfterLatency.HasData ? FormatStats(report.AfterLatency) : "No change was applied, so no second measurement was taken.";
            Verdict = report.Verdict;
            OutcomeText = report.Outcome.ToString();
            RollbackRecommended = report.RollbackRecommended;
            CanRollback = report.Changes.Any(c => c.Outcome == ChangeOutcome.Applied && !c.RolledBack);

            foreach (var finding in report.Findings)
            {
                Findings.Add(finding);
            }

            foreach (var recommendation in report.Recommendations)
            {
                Recommendations.Add(new RecommendationRow(
                    recommendation.Title,
                    recommendation.ExpectedBenefit,
                    recommendation.Risk.ToString(),
                    recommendation.Change is null ? "Guidance only" : $"{recommendation.Change.SettingName}: {recommendation.Change.CurrentValue} → {recommendation.Change.ProposedValue}"));
            }

            foreach (var change in report.Changes)
            {
                Changes.Add(new ChangeRow(
                    change.Kind.ToString(),
                    change.Target,
                    $"{change.OriginalValue} → {change.NewValue}",
                    change.Outcome.ToString(),
                    change.Message ?? change.VerificationDetail ?? string.Empty));
            }

            foreach (var limitation in report.Limitations)
            {
                Limitations.Add(limitation);
            }

            ProgressPercent = 100;
            PhaseText = "Report ready";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task RollbackAsync()
    {
        var result = await _optimizer.RollbackLastAsync(CancellationToken.None);
        Verdict = result.Success
            ? "Rollback complete. " + string.Join(" ", result.Steps)
            : "Rollback failed: " + (result.Failure ?? "unknown reason");
        CanRollback = false;
        PhaseText = "Rollback finished";
    }

    private void Cancel()
    {
        _cts?.Cancel();
        PhaseText = "Cancelling…";
    }

    private static string FormatStats(LatencyStatistics stats) => stats.HasData
        ? $"{stats.AverageMs:0.0} ms avg · {stats.JitterMs:0.0} ms jitter · {stats.LossPercent:0.0}% loss · {stats.Sent} probes"
        : "Unavailable";
}

public sealed record RecommendationRow(string Title, string Benefit, string Risk, string Change);

public sealed record ChangeRow(string Kind, string Target, string Values, string Outcome, string Detail);
