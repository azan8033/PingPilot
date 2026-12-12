using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Gaming;

namespace PingPilot.App.ViewModels;

public sealed class GamingViewModel : ObservableObject
{
    private readonly IGamingSessionService _gaming;
    private readonly ISettingsStore _settings;

    private string _selectedIntensity = MonitoringIntensity.Balanced.ToString();
    private bool _isActive;
    private string _livePing = "—";
    private string _liveJitter = "—";
    private string _liveLoss = "—";
    private string _statusText = "Gaming Mode is off. It measures the network path only and never touches the game.";
    private string _summaryText = "No session yet.";
    private string _spikeText = "No spikes detected.";
    private IReadOnlyList<double> _chartValues = Array.Empty<double>();

    public GamingViewModel(IGamingSessionService gaming, ISettingsStore settings)
    {
        _gaming = gaming;
        _settings = settings;
        _gaming.Updated += OnGamingUpdated;

        StartCommand = new AsyncRelayCommand(StartAsync, () => !IsActive, ex => StatusText = ex.Message);
        StopCommand = new AsyncRelayCommand(StopAsync, () => IsActive, ex => StatusText = ex.Message);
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
