using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.App.ViewModels;

public sealed class PerformanceHistoryViewModel : ObservableObject
{
    private readonly IHistoryRepository _history;
    private bool _isBusy;
    private string _selectedRange = "24 hours";
    private string _summaryText = "Load the history to see recorded measurements.";
    private IReadOnlyList<double> _chartValues = Array.Empty<double>();

    public PerformanceHistoryViewModel(IHistoryRepository history)
    {
        _history = history;
        LoadCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy, ex => SummaryText = ex.Message);
        _ = LoadAsync();
    }

    public ObservableCollection<string> RangeOptions { get; } = new() { "1 hour", "6 hours", "24 hours", "7 days", "30 days" };

    public ObservableCollection<HistoryRow> Points { get; } = new();

    public string SelectedRange
    {
        get => _selectedRange;
        set => SetProperty(ref _selectedRange, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public IReadOnlyList<double> ChartValues
    {
        get => _chartValues;
        private set => SetProperty(ref _chartValues, value);
    }

    public ICommand LoadCommand { get; }

    private async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var hours = SelectedRange switch
            {
                "1 hour" => 1,
                "6 hours" => 6,
                "7 days" => 24 * 7,
                "30 days" => 24 * 30,
                _ => 24
            };

            var from = DateTimeOffset.Now.AddHours(-hours);
            var points = await _history.GetLatencyHistoryAsync(from, DateTimeOffset.Now, CancellationToken.None);

            Points.Clear();
            foreach (var point in points.OrderByDescending(p => p.Timestamp).Take(500))
            {
                Points.Add(new HistoryRow(
                    point.Timestamp.ToLocalTime().ToString("MM-dd HH:mm"),
                    point.AverageMs.ToString("0.0"),
                    point.P95Ms.ToString("0.0"),
                    point.JitterMs.ToString("0.0"),
                    point.LossPercent.ToString("0.0"),
                    point.Samples.ToString()));
            }

            var ordered = points.OrderBy(p => p.Timestamp).ToList();
            ChartValues = ordered.Select(p => p.AverageMs).ToList();

            SummaryText = points.Count == 0
                ? "No samples in this range yet. Keep monitoring on to build history."
                : $"{points.Count} five minute buckets, {points.Sum(p => p.Samples)} samples. " +
                  $"Average of averages {points.Average(p => p.AverageMs):0.0} ms, " +
                  $"worst loss {points.Max(p => p.LossPercent):0.0}%.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record HistoryRow(string Time, string Average, string P95, string Jitter, string Loss, string Samples);

public sealed class OptimizationHistoryViewModel : ObservableObject
{
    private readonly IHistoryRepository _history;
    private readonly IChangeJournal _journal;
    private readonly ISmartOptimizeService _optimizer;
    private bool _isBusy;
    private string _statusText = "Load the history to see applied changes.";

    public OptimizationHistoryViewModel(IHistoryRepository history, IChangeJournal journal, ISmartOptimizeService optimizer)
    {
        _history = history;
        _journal = journal;
        _optimizer = optimizer;

        LoadCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy, ex => StatusText = ex.Message);
        RollbackLastCommand = new AsyncRelayCommand(RollbackLastAsync, () => !IsBusy, ex => StatusText = ex.Message);
        _ = LoadAsync();
    }

    public ObservableCollection<OptimizationRunRow> Runs { get; } = new();

    public ObservableCollection<JournalRow> Changes { get; } = new();

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public ICommand LoadCommand { get; }

    public ICommand RollbackLastCommand { get; }

    private async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var runs = await _history.GetOptimizationRunsAsync(20, CancellationToken.None);
            var changes = await _journal.GetRecentAsync(100, CancellationToken.None);

            Runs.Clear();
            foreach (var run in runs)
            {
                Runs.Add(new OptimizationRunRow(
                    run.StartedAt.ToLocalTime().ToString("MM-dd HH:mm"),
                    run.Outcome.ToString(),
                    run.Summary,
                    run.Changes.Count.ToString()));
            }

            Changes.Clear();
            foreach (var change in changes.OrderByDescending(c => c.Timestamp).Take(100))
            {
                Changes.Add(new JournalRow(
                    change.Timestamp.ToLocalTime().ToString("MM-dd HH:mm:ss"),
                    change.Kind.ToString(),
                    change.Target,
                    $"{change.OriginalValue} → {change.NewValue}",
                    change.Outcome + (change.RolledBack ? " (rolled back)" : string.Empty),
                    change.VerificationDetail ?? change.Message ?? string.Empty));
            }

            StatusText = $"{runs.Count} optimization runs and {changes.Count} journal entries loaded from the local database.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RollbackLastAsync()
    {
        IsBusy = true;
        try
        {
            var result = await _optimizer.RollbackLastAsync(CancellationToken.None);
            StatusText = result.Success
                ? "Rollback verified. " + string.Join(" ", result.Steps)
                : "Rollback failed: " + (result.Failure ?? "unknown reason");
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record OptimizationRunRow(string Started, string Outcome, string Summary, string ChangeCount);

public sealed record JournalRow(string Time, string Kind, string Target, string Values, string Outcome, string Detail);
