using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.App.ViewModels;

public sealed class WifiViewModel : ObservableObject
{
    private readonly IWifiProvider _wifi;
    private readonly IWifiAnalyzer _analyzer;
    private readonly INetworkInfoProvider _network;
    private readonly IAdapterSettingsService _adapterSettings;

    private bool _isBusy;
    private string _statusText = "Reading Wi-Fi state…";
    private string _ssid = "Unavailable";
    private string _bandText = "Unavailable";
    private string _channelText = "Unavailable";
    private string _channelWidthText = "Unavailable";
    private string _signalText = "Unavailable";
    private string _securityText = "Unavailable";
    private string _linkSpeedText = "Unavailable";
    private string _adapterText = "Unavailable";
    private string _phyText = "Unavailable";
    private string _congestionText = "Unavailable";

    public WifiViewModel(
        IWifiProvider wifi,
        IWifiAnalyzer analyzer,
        INetworkInfoProvider network,
        IAdapterSettingsService adapterSettings)
    {
        _wifi = wifi;
        _analyzer = analyzer;
        _network = network;
        _adapterSettings = adapterSettings;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(false), () => !IsBusy, ex => StatusText = ex.Message);
        ScanCommand = new AsyncRelayCommand(() => LoadAsync(true), () => !IsBusy, ex => StatusText = ex.Message);
    }

    public ObservableCollection<WifiIssue> Issues { get; } = new();

    public ObservableCollection<WifiNetworkInfo> Networks { get; } = new();

    public ObservableCollection<WifiRecommendation> Recommendations { get; } = new();

    public ObservableCollection<string> Limitations { get; } = new();

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public bool IsSupported => _wifi.IsSupported;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string Ssid
    {
        get => _ssid;
        private set => SetProperty(ref _ssid, value);
    }

    public string BandText
    {
        get => _bandText;
        private set => SetProperty(ref _bandText, value);
    }

    public string ChannelText
    {
        get => _channelText;
        private set => SetProperty(ref _channelText, value);
    }

    public string ChannelWidthText
    {
        get => _channelWidthText;
        private set => SetProperty(ref _channelWidthText, value);
    }

    public string SignalText
    {
        get => _signalText;
        private set => SetProperty(ref _signalText, value);
    }

    public string SecurityText
    {
        get => _securityText;
        private set => SetProperty(ref _securityText, value);
    }

    public string LinkSpeedText
    {
        get => _linkSpeedText;
        private set => SetProperty(ref _linkSpeedText, value);
    }

    public string AdapterText
    {
        get => _adapterText;
        private set => SetProperty(ref _adapterText, value);
    }

    public string PhyText
    {
        get => _phyText;
        private set => SetProperty(ref _phyText, value);
    }

    public string CongestionText
    {
        get => _congestionText;
        private set => SetProperty(ref _congestionText, value);
    }

    public ICommand RefreshCommand { get; }

    public ICommand ScanCommand { get; }

    public async Task LoadAsync(bool scan)
    {
        IsBusy = true;
        StatusText = scan ? "Scanning for networks…" : "Reading Wi-Fi state…";

        try
        {
            var adapters = await _network.GetAdaptersAsync(CancellationToken.None);
            var adapter = AdapterSelector.SelectActive(adapters);
            var adapterSettings = adapter is null
                ? null
                : await _adapterSettings.ReadAsync(adapter.Id, CancellationToken.None);

            var snapshot = await _wifi.GetSnapshotAsync(scan, CancellationToken.None);
            var analysis = _analyzer.Analyze(snapshot, adapter, adapterSettings);

            var connection = snapshot.Connection;
            Ssid = connection?.Ssid ?? (snapshot.IsConnected ? "Connected" : "Not connected");
            BandText = connection?.BandLabel ?? "Unavailable";
            ChannelText = connection?.Channel?.ToString() ?? "Unavailable";
            ChannelWidthText = connection?.ChannelWidthMhz is { } width ? $"{width} MHz" : "Unavailable";
            SignalText = connection is null
                ? "Unavailable"
                : $"{connection.SignalQualityPercent}%" + (connection.RssiDbm is { } rssi ? $" ({rssi} dBm)" : string.Empty);
            SecurityText = connection?.Security.ToString() ?? "Unavailable";
            PhyText = connection?.PhyType ?? "Unavailable";
            AdapterText = adapter?.DisplayName ?? "Unavailable";
            LinkSpeedText = adapter?.LinkSpeedMbps is { } mbps ? $"{mbps:0.#} Mbps" : "Unavailable";
            CongestionText = analysis.CoChannelNeighbourCount is { } co
                ? $"{co} co-channel, {analysis.OverlappingNeighbourCount ?? 0} overlapping"
                : "Unavailable";

            Issues.Clear();
            foreach (var issue in analysis.Issues)
            {
                Issues.Add(issue);
            }

            Networks.Clear();
            foreach (var network in snapshot.VisibleNetworks)
            {
                Networks.Add(network);
            }

            Recommendations.Clear();
            foreach (var recommendation in analysis.Recommendations)
            {
                Recommendations.Add(recommendation);
            }

            Limitations.Clear();
            foreach (var limitation in analysis.Limitations)
            {
                Limitations.Add(limitation);
            }

            if (snapshot.UnavailableReason is { } reason)
            {
                Limitations.Add(reason);
            }

            StatusText = snapshot.IsConnected
                ? $"Connected to {connection?.Ssid} on {connection?.BandLabel}. {snapshot.VisibleNetworks.Count} networks visible."
                : "The wireless adapter is not connected.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
