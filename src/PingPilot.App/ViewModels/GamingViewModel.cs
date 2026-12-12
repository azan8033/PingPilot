using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Gaming;
using PingPilot.Gaming.Valorant;

namespace PingPilot.App.ViewModels;

public sealed class GamingViewModel : ObservableObject
{
    private readonly IGamingSessionService _gaming;
    private readonly ISettingsStore _settings;
    private readonly IValorantService _valorant;

    private string _selectedIntensity = MonitoringIntensity.Balanced.ToString();
    private bool _isActive;
    private string _livePing = "—";
    private string _liveJitter = "—";
    private string _liveLoss = "—";
    private string _statusText = "Gaming Mode is off. It measures the network path only and never touches the game.";
    private string _summaryText = "No session yet.";
    private string _spikeText = "No spikes detected.";
    private IReadOnlyList<double> _chartValues = Array.Empty<double>();

    private ValorantServerEndpoint? _selectedValorantServer;
    private string _valorantStateText = "VALORANT state not read yet.";
    private string _valorantPingText = "—";
    private bool _isValorantBusy;

    public GamingViewModel(IGamingSessionService gaming, ISettingsStore settings, IValorantService valorant)
    {
        _gaming = gaming;
        _settings = settings;
        _valorant = valorant;
        _gaming.Updated += OnGamingUpdated;

        StartCommand = new AsyncRelayCommand(StartAsync, () => !IsActive, ex => StatusText = ex.Message);
        StopCommand = new AsyncRelayCommand(StopAsync, () => IsActive, ex => StatusText = ex.Message);
        DetectValorantCommand = new AsyncRelayCommand(DetectValorantAsync, () => !IsValorantBusy, ex => ValorantStateText = ex.Message);
        MeasureValorantCommand = new AsyncRelayCommand(MeasureValorantAsync, () => !IsValorantBusy && SelectedValorantServer is not null, ex => ValorantPingText = ex.Message);

        foreach (var server in _valorant.Servers)
        {
            ValorantServers.Add(server);
        }

        _selectedValorantServer = ValorantServers.FirstOrDefault();
    }

    public ObservableCollection<string> IntensityOptions { get; } = new(Enum.GetNames<MonitoringIntensity>());

    public ObservableCollection<string> Warnings { get; } = new();

    public ObservableCollection<string> Spikes { get; } = new();

    public ObservableCollection<string> Limitations { get; } = new();

    public string SelectedIntensity
    {
        get => _selectedIntensity;
        set => SetProperty(ref _selectedIntensity, value);
    }

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (SetProperty(ref _isActive, value))
            {
                OnPropertyChanged(nameof(IsInactive));
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public bool IsInactive => !IsActive;

    public string StateText => IsActive ? "Session running" : "Session stopped";

    public string LivePing
    {
        get => _livePing;
        private set => SetProperty(ref _livePing, value);
    }

    public string LiveJitter
    {
        get => _liveJitter;
        private set => SetProperty(ref _liveJitter, value);
    }

    public string LiveLoss
    {
        get => _liveLoss;
        private set => SetProperty(ref _liveLoss, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string SpikeText
    {
        get => _spikeText;
        private set => SetProperty(ref _spikeText, value);
    }

    public IReadOnlyList<double> ChartValues
    {
        get => _chartValues;
        private set => SetProperty(ref _chartValues, value);
    }

    public string SafetyStatement => VanguardSafetyBoundaries.Statement;

    public ObservableCollection<ValorantServerEndpoint> ValorantServers { get; } = new();

    public ObservableCollection<string> ValorantNotes { get; } = new();

    public ValorantServerEndpoint? SelectedValorantServer
    {
        get => _selectedValorantServer;
        set => SetProperty(ref _selectedValorantServer, value);
    }

    public string ValorantStateText
    {
        get => _valorantStateText;
        private set => SetProperty(ref _valorantStateText, value);
    }

    public string ValorantPingText
    {
        get => _valorantPingText;
        private set => SetProperty(ref _valorantPingText, value);
    }

    public bool IsValorantBusy
    {
        get => _isValorantBusy;
        private set => SetProperty(ref _isValorantBusy, value);
    }

    public ICommand DetectValorantCommand { get; }

    public ICommand MeasureValorantCommand { get; }

    public string TargetText => $"Probe: {_settings.Current.PrimaryTarget.DisplayName} ({_settings.Current.PrimaryTarget.Method})";

    public ICommand StartCommand { get; }

    public ICommand StopCommand { get; }

    private async Task StartAsync()
    {
        var intensity = Enum.TryParse<MonitoringIntensity>(SelectedIntensity, out var parsed)
            ? parsed
            : MonitoringIntensity.Balanced;

        var target = _settings.Current.PrimaryTarget;
        await _gaming.StartAsync(new GamingModeOptions
        {
            Target = target,
            Intensity = intensity,
            PersistSamples = _settings.Current.SaveHistory
        }, CancellationToken.None);

        IsActive = true;
        StatusText = $"Session started. Intensity {intensity}. Probe {target.DisplayName}.";
        Warnings.Clear();
        Spikes.Clear();
        SpikeText = "No spikes detected.";
    }

    private async Task StopAsync()
    {
        var summary = await _gaming.StopAsync();
        IsActive = false;

        if (summary is null)
        {
            StatusText = "Session stopped.";
            return;
        }

        SummaryText =
            $"{summary.GameName} session on {summary.Target} ({summary.Method}) for {summary.Duration.TotalMinutes:0.0} min. " +
            $"Average {summary.Statistics.AverageMs:0.0} ms, P95 {summary.Statistics.P95Ms:0.0} ms, " +
            $"jitter {summary.Statistics.JitterMs:0.0} ms, loss {summary.Statistics.LossPercent:0.0}%. " +
            $"Stability {summary.StabilityScore}/100 — {summary.Verdict}.";

        Warnings.Clear();
        foreach (var warning in summary.Warnings)
        {
            Warnings.Add(warning);
        }

        Spikes.Clear();
        foreach (var spike in summary.Spikes.Take(50))
        {
            Spikes.Add($"{spike.At:HH:mm:ss} — {spike.Reason}");
        }

        SpikeText = summary.Spikes.Count == 0 ? "No spikes detected." : $"{summary.Spikes.Count} spikes";

        Limitations.Clear();
        foreach (var limitation in summary.Limitations)
        {
            Limitations.Add(limitation);
        }

        StatusText = "Session stopped and saved to the local history.";
    }

    private async Task DetectValorantAsync()
    {
        IsValorantBusy = true;
        ValorantNotes.Clear();
        try
        {
            var status = await _valorant.ReadLogAsync(CancellationToken.None);
            ValorantStateText = DescribeValorantState(status);

            foreach (var note in status.Notes)
            {
                ValorantNotes.Add(note);
            }

            foreach (var line in status.Evidence)
            {
                ValorantNotes.Add("Log: " + line);
            }

            if (status.Region is not null)
            {
                var forRegion = ValorantServerCatalog.ForRegion(status.Region);
                var match = forRegion.FirstOrDefault();
                if (match is not null)
                {
                    SelectedValorantServer = match;
                    ValorantNotes.Add($"Riot addresses for region {status.Region.ToUpperInvariant()} are selected.");
                }
            }
        }
        finally
        {
            IsValorantBusy = false;
        }
    }

    private async Task MeasureValorantAsync()
    {
        var endpoint = SelectedValorantServer;
        if (endpoint is null)
        {
            ValorantPingText = "Choose a Riot server address first.";
            return;
        }

        IsValorantBusy = true;
        ValorantPingText = "Measuring…";
        try
        {
            var report = await _valorant.MeasureAsync(endpoint, 12, 300, CancellationToken.None);
            ValorantPingText = report.Statistics.HasData
                ? $"{endpoint.DisplayName}: {report.Summary}"
                : $"{endpoint.DisplayName}: unavailable";

            ValorantNotes.Clear();
            foreach (var note in report.Notes)
            {
                ValorantNotes.Add(note);
            }
        }
        finally
        {
            IsValorantBusy = false;
        }
    }

    private static string DescribeValorantState(ValorantLogStatus status)
    {
        if (!status.LogFound)
        {
            return status.Notes.FirstOrDefault() ?? "The VALORANT log was not found.";
        }

        var parts = new List<string>
        {
            status.Region is null ? "Region not in the log" : $"Region {status.Region.ToUpperInvariant()}",
            status.InMatch ? "in a match" : status.MatchState is null ? "match state not in the log" : $"state {status.MatchState}"
        };

        if (status.Map is { Length: > 0 })
        {
            parts.Add($"map {status.Map}");
        }

        if (status.Agent is { Length: > 0 })
        {
            parts.Add($"agent {status.Agent}");
        }

        if (status.MatchId is { Length: > 0 })
        {
            parts.Add($"match {status.MatchId}");
        }

        return string.Join(" · ", parts);
    }

    private void OnGamingUpdated(object? sender, LatencySnapshot snapshot)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        dispatcher.BeginInvoke(new Action(() =>
        {
            var stats = snapshot.Statistics;
            LivePing = stats.HasData ? $"{stats.AverageMs:0} ms" : "—";
            LiveJitter = stats.HasData ? $"{stats.JitterMs:0.0} ms" : "—";
            LiveLoss = $"{stats.LossPercent:0.0}%";
            ChartValues = snapshot.Samples
                .Where(s => s.Success && s.RoundTripMs is not null)
                .Select(s => s.RoundTripMs!.Value)
                .ToList();
        }));
    }
}
