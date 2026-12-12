using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.App.ViewModels;

public sealed class DiagnosticsViewModel : ObservableObject
{
    private readonly INetworkDiagnosticsService _diagnostics;
    private readonly IRecommendationEngine _engine;
    private readonly INetworkInfoProvider _network;
    private readonly IAdapterSettingsService _adapterSettings;
    private readonly ISettingsStore _settings;

    private CancellationTokenSource? _cts;
    private ProbeTarget _selectedTarget;
    private int _sampleCount = 20;
    private bool _includeBufferbloat = true;
    private bool _includeBandwidth;
    private bool _isRunning;
    private double _progressPercent;
    private string _progressText = "Ready";
    private string _gatewayText = "Not measured";
    private string _externalText = "Not measured";
    private string _dnsText = "Not measured";
    private string _bufferbloatText = "Not measured";
    private string _summaryText = "Run a diagnostic pass to collect real measurements.";
    private IReadOnlyList<double> _chartValues = Array.Empty<double>();

    public DiagnosticsViewModel(
        INetworkDiagnosticsService diagnostics,
        IRecommendationEngine engine,
        INetworkInfoProvider network,
        IAdapterSettingsService adapterSettings,
        ISettingsStore settings)
    {
        _diagnostics = diagnostics;
        _engine = engine;
        _network = network;
        _adapterSettings = adapterSettings;
        _settings = settings;
        _selectedTarget = settings.Current.PrimaryTarget;

        LoadTargets();

        RunCommand = new AsyncRelayCommand(RunAsync, () => !IsRunning, ex => SummaryText = ex.Message);
        CancelCommand = new RelayCommand(Cancel, () => IsRunning);
        QuickLatencyCommand = new AsyncRelayCommand(QuickLatencyAsync, () => !IsRunning, ex => SummaryText = ex.Message);
    }

    public ObservableCollection<ProbeTarget> Targets { get; } = new();

    public ObservableCollection<BottleneckFinding> Findings { get; } = new();

    public ObservableCollection<string> Notes { get; } = new();

    public ProbeTarget SelectedTarget
    {
        get => _selectedTarget;
        set => SetProperty(ref _selectedTarget, value);
    }

    public int SampleCount
    {
        get => _sampleCount;
        set => SetProperty(ref _sampleCount, Math.Clamp(value, 5, 200));
    }

    public bool IncludeBufferbloat
    {
        get => _includeBufferbloat;
        set => SetProperty(ref _includeBufferbloat, value);
    }

    public bool IncludeBandwidth
    {
        get => _includeBandwidth;
        set => SetProperty(ref _includeBandwidth, value);
    }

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

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    public string GatewayText
    {
        get => _gatewayText;
        private set => SetProperty(ref _gatewayText, value);
    }

    public string ExternalText
    {
        get => _externalText;
        private set => SetProperty(ref _externalText, value);
    }

    public string DnsText
    {
        get => _dnsText;
        private set => SetProperty(ref _dnsText, value);
    }

    public string BufferbloatText
    {
        get => _bufferbloatText;
        private set => SetProperty(ref _bufferbloatText, value);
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

    public ICommand RunCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand QuickLatencyCommand { get; }

    public void LoadTargets()
    {
        Targets.Clear();
        foreach (var target in _settings.Current.ExternalTargets)
        {
            Targets.Add(target);
        }

        if (Targets.Count > 0 && !Targets.Contains(SelectedTarget))
        {
            SelectedTarget = Targets[0];
        }
    }

    private async Task RunAsync()
    {
        LoadTargets();
        _cts = new CancellationTokenSource();
        IsRunning = true;
        Findings.Clear();
        Notes.Clear();
        ProgressPercent = 0;
        ProgressText = "Starting";

        var progress = new Progress<DiagnosticProgress>(p =>
        {
            ProgressPercent = p.Percent;
            ProgressText = $"{p.Phase}: {p.Message}";
        });

        try
        {
            var options = new DiagnosticOptions
            {
                ExternalTarget = SelectedTarget,
                ExternalSampleCount = SampleCount,
                GatewaySampleCount = Math.Min(SampleCount, 10),
                IncludeBufferbloat = IncludeBufferbloat,
                IncludeBandwidth = IncludeBandwidth,
                Bufferbloat = _settings.Current.Bufferbloat
            };

            var report = await _diagnostics.RunAsync(options, progress, _cts.Token);

            GatewayText = FormatStats(report.Gateway);
            ExternalText = FormatStats(report.External);
            DnsText = FormatStats(report.DnsLookup);
            BufferbloatText = report.Bufferbloat is { HasData: true } bb
                ? $"Grade {bb.Grade} · idle {bb.Idle.AverageMs:0} ms · loaded {Math.Max(bb.DownloadLoaded.AverageMs, bb.UploadLoaded.AverageMs):0} ms"
                : report.Bufferbloat?.Summary ?? "Not measured";

            if (report.Adapter is not null)
            {
                var adapterSettings = await _adapterSettings.ReadAsync(report.Adapter.Id, CancellationToken.None);
                var input = new BottleneckInput
                {
                    System = report.System,
                    Adapter = report.Adapter,
                    AdapterSettings = adapterSettings,
                    Wifi = report.Wifi,
                    WifiAnalysis = report.WifiAnalysis,
                    Gateway = report.Gateway,
                    External = report.External,
                    DnsLookup = report.DnsLookup,
                    Bufferbloat = report.Bufferbloat,
                    DefaultGateway = report.Adapter.Gateway
                };

                foreach (var finding in _engine.Analyze(input))
                {
                    Findings.Add(finding);
                }
            }

            foreach (var note in report.Notes)
            {
                Notes.Add(note);
            }

            ChartValues = report.External.HasData
                ? new[] { report.External.AverageMs, report.External.MedianMs, report.External.P95Ms, report.External.MaximumMs }
                : Array.Empty<double>();

            SummaryText = report.External.HasData
                ? $"Measurement method: {options.ExternalTarget.Method}. " +
                  $"Average {report.External.AverageMs:0.0} ms, median {report.External.MedianMs:0.0} ms, " +
                  $"P95 {report.External.P95Ms:0.0} ms, jitter {report.External.JitterMs:0.0} ms, " +
                  $"loss {report.External.LossPercent:0.0}%. This is not VALORANT server latency."
                : "No latency samples succeeded. Check the target and the method.";

            ProgressPercent = 100;
            ProgressText = "Complete";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task QuickLatencyAsync()
    {
        _cts = new CancellationTokenSource();
        IsRunning = true;
        ProgressText = "Quick latency measurement";
        try
        {
            var stats = await _diagnostics.MeasureAsync(SelectedTarget, SampleCount, 200, _cts.Token);
            ExternalText = FormatStats(stats);
            ChartValues = stats.HasData
                ? new[] { stats.MinimumMs, stats.AverageMs, stats.P95Ms, stats.MaximumMs }
                : Array.Empty<double>();
            SummaryText = stats.HasData
                ? $"Quick measurement with {SelectedTarget.Method}: average {stats.AverageMs:0.0} ms over {stats.Sent} probes."
                : "All probes failed. The host may block this method.";
            ProgressPercent = 100;
            ProgressText = "Complete";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Cancel()
    {
        _cts?.Cancel();
        ProgressText = "Cancelling…";
    }

    private static string FormatStats(LatencyStatistics stats) => stats.HasData
        ? $"{stats.AverageMs:0.0} ms avg · {stats.P95Ms:0.0} ms P95 · {stats.JitterMs:0.0} ms jitter · {stats.LossPercent:0.0}% loss"
        : "Unavailable";
}
