using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.App.ViewModels;

/// <summary>
/// Dashboard. Every value shown here comes from the monitor, the adapter inventory or the Wi-Fi
/// service. Missing values are displayed as "Unavailable".
/// </summary>
public sealed class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly INetworkInfoProvider _network;
    private readonly IWifiProvider _wifi;
    private readonly ILatencyMonitor _monitor;
    private readonly ISettingsStore _settings;
    private readonly IWifiAnalyzer _wifiAnalyzer;
    private readonly IHistoryRepository _history;

    private NetworkAdapterInfo? _adapter;
    private WifiSnapshot? _wifiSnapshot;
    private string _connectionTitle = "Reading connection…";
    private string _adapterName = "Unavailable";
    private string _adapterDescription = string.Empty;
    private string _bandText = "Unavailable";
    private string _signalText = "Unavailable";
    private string _linkSpeedText = "Unavailable";
    private string _gatewayText = "Unavailable";
    private string _externalText = "Unavailable";
    private string _jitterText = "Unavailable";
    private string _lossText = "Unavailable";
    private string _bufferbloatText = "Not measured";
    private string _lastOptimizationText = "No optimization run yet";
    private string _sourceText = "No measurement yet";
    private string _statusMessage = "Monitoring starts automatically when the app opens.";
    private bool _isBusy;
    private bool _isMonitoring;
    private IReadOnlyList<double> _chartValues = Array.Empty<double>();

    public DashboardViewModel(
        INetworkInfoProvider network,
        IWifiProvider wifi,
        ILatencyMonitor monitor,
        ISettingsStore settings,
        IWifiAnalyzer wifiAnalyzer,
        IHistoryRepository history)
    {
        _network = network;
        _wifi = wifi;
        _monitor = monitor;
        _settings = settings;
        _wifiAnalyzer = wifiAnalyzer;
        _history = history;

        _monitor.Updated += OnMonitorUpdated;
        IsMonitoring = _monitor.IsRunning;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy, ex => StatusMessage = ex.Message);
        ToggleMonitoringCommand = new AsyncRelayCommand(ToggleMonitoringAsync, () => !IsBusy, ex => StatusMessage = ex.Message);

        _ = RefreshAsync();
    }

    public ObservableCollection<string> Recommendations { get; } = new();

    public string ConnectionTitle
    {
        get => _connectionTitle;
        private set => SetProperty(ref _connectionTitle, value);
    }

    public string AdapterName
    {
        get => _adapterName;
        private set => SetProperty(ref _adapterName, value);
    }

    public string AdapterDescription
    {
        get => _adapterDescription;
        private set => SetProperty(ref _adapterDescription, value);
    }

    public string BandText
    {
        get => _bandText;
        private set => SetProperty(ref _bandText, value);
    }

    public string SignalText
    {
        get => _signalText;
        private set => SetProperty(ref _signalText, value);
    }

    public string LinkSpeedText
    {
        get => _linkSpeedText;
        private set => SetProperty(ref _linkSpeedText, value);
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

    public string JitterText
    {
        get => _jitterText;
        private set => SetProperty(ref _jitterText, value);
    }

    public string LossText
    {
        get => _lossText;
        private set => SetProperty(ref _lossText, value);
    }

    public string BufferbloatText
    {
        get => _bufferbloatText;
        private set => SetProperty(ref _bufferbloatText, value);
    }

    public string LastOptimizationText
    {
        get => _lastOptimizationText;
        private set => SetProperty(ref _lastOptimizationText, value);
    }

    public string SourceText
    {
        get => _sourceText;
        private set => SetProperty(ref _sourceText, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public bool IsMonitoring
    {
        get => _isMonitoring;
        private set
        {
            if (SetProperty(ref _isMonitoring, value))
            {
                OnPropertyChanged(nameof(MonitoringButtonText));
            }
        }
    }

    public string MonitoringButtonText => IsMonitoring ? "Pause monitoring" : "Start monitoring";

    public IReadOnlyList<double> ChartValues
    {
        get => _chartValues;
        private set => SetProperty(ref _chartValues, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand ToggleMonitoringCommand { get; }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var adapters = await _network.GetAdaptersAsync(CancellationToken.None);
            _adapter = AdapterSelector.SelectActive(adapters);

            if (_wifi.IsSupported)
            {
                _wifiSnapshot = await _wifi.GetSnapshotAsync(false, CancellationToken.None);
            }

            ApplyAdapter();
            ApplyWifi();
            await LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = "Could not read the connection: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadHistoryAsync()
    {
        try
        {
            var runs = await _history.GetOptimizationRunsAsync(1, CancellationToken.None);
            LastOptimizationText = runs.Count > 0
                ? $"{runs[0].StartedAt.ToLocalTime():yyyy-MM-dd HH:mm} · {runs[0].Outcome}"
                : "No optimization run yet";

            var diagnostics = await _history.GetDiagnosticsAsync(5, CancellationToken.None);
            var latest = diagnostics.FirstOrDefault(d => d.Bufferbloat is { HasData: true });
            BufferbloatText = latest?.Bufferbloat is { HasData: true } bufferbloat
                ? $"Grade {bufferbloat.Grade}"
                : "Not measured";
        }
        catch (Exception)
        {
            // History is optional for the dashboard.
        }
    }

    private void ApplyAdapter()
    {
        if (_adapter is null)
        {
            ConnectionTitle = "No connected adapter";
            AdapterName = "Unavailable";
            AdapterDescription = string.Empty;
            BandText = "Unavailable";
            SignalText = "Unavailable";
            LinkSpeedText = "Unavailable";
            GatewayText = "Unavailable";
            return;
        }

        ConnectionTitle = _adapter.IsConnected ? "Connected" : "Disconnected";
        AdapterName = _adapter.DisplayName;
        AdapterDescription = _adapter.Description;
        LinkSpeedText = _adapter.LinkSpeedMbps is { } mbps ? $"{mbps:0.#} Mbps" : "Unavailable";
        GatewayText = string.IsNullOrEmpty(_adapter.Gateway) ? "Unavailable" : _adapter.Gateway;

        var target = _settings.Current.PrimaryTarget;
        SourceText = $"Latency source: {target.DisplayName} ({target.Method})";

        var values = _monitor.Snapshot.Samples
            .Where(s => s.Success && s.RoundTripMs is not null)
            .Select(s => s.RoundTripMs!.Value)
            .ToList();
        ChartValues = values;
    }

    private void ApplyWifi()
    {
        Recommendations.Clear();
        if (_wifiSnapshot is not null)
        {
            var analysis = _wifiAnalyzer.Analyze(_wifiSnapshot, _adapter, null);
            foreach (var recommendation in analysis.Recommendations.Take(4))
            {
                Recommendations.Add(recommendation.Title);
            }

            foreach (var issue in analysis.Issues.Where(i => i.Severity >= Severity.Medium).Take(3))
            {
                Recommendations.Add(issue.Summary);
            }

            if (_wifiSnapshot.IsConnected)
            {
                BufferbloatText = BufferbloatText == "Not measured" ? "Run Smart Optimize to measure" : BufferbloatText;
            }
        }

        var connection = _wifiSnapshot?.Connection;
        if (connection is null)
        {
            BandText = _adapter?.IsWireless == true ? "Not connected" : "Not a wireless adapter";
            SignalText = "Unavailable";
            return;
        }

        BandText = connection.BandLabel;
        SignalText = $"{connection.SignalQualityPercent}%" +
                     (connection.RssiDbm is { } rssi ? $" ({rssi} dBm)" : string.Empty);
    }

    private void OnMonitorUpdated(object? sender, LatencySnapshot snapshot)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        dispatcher.BeginInvoke(new Action(() =>
        {
            var stats = snapshot.Statistics;
            ExternalText = stats.HasData ? $"{stats.AverageMs:0} ms" : "Unavailable";
            JitterText = stats.HasData ? $"{stats.JitterMs:0.0} ms" : "Unavailable";
            LossText = $"{stats.LossPercent:0.0}%";

            var target = _settings.Current.PrimaryTarget;
            SourceText = $"Latency source: {target.DisplayName} ({target.Method}) · {snapshot.Samples.Count} samples";

            ChartValues = snapshot.Samples
                .Where(s => s.Success && s.RoundTripMs is not null)
                .Select(s => s.RoundTripMs!.Value)
                .ToList();

            IsMonitoring = _monitor.IsRunning;
        }));
    }

    private async Task ToggleMonitoringAsync()
    {
        if (_monitor.IsRunning)
        {
            await _monitor.StopAsync();
            IsMonitoring = false;
            StatusMessage = "Monitoring paused.";
        }
        else
        {
            await _monitor.StartAsync(new MonitorOptions
            {
                Target = _settings.Current.PrimaryTarget,
                IntervalMs = _settings.Current.MonitoringIntervalMs,
                PersistSamples = _settings.Current.SaveHistory,
                SessionId = "app"
            }, CancellationToken.None);
            IsMonitoring = true;
            StatusMessage = "Monitoring started.";
        }
    }

    public void Dispose() => _monitor.Updated -= OnMonitorUpdated;
}
