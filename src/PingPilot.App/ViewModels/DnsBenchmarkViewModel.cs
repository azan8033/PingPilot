using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Dns;

namespace PingPilot.App.ViewModels;

public sealed class DnsBenchmarkViewModel : ObservableObject
{
    private readonly IDnsBenchmarkService _benchmark;
    private readonly IDnsConfigurator _configurator;
    private readonly INetworkInfoProvider _network;
    private readonly ISettingsStore _settings;

    private NetworkAdapterInfo? _adapter;
    private IReadOnlyList<string> _previousServers = Array.Empty<string>();
    private bool _isBusy;
    private bool _isApplying;
    private int _rounds = 3;
    private string _statusText = "Ready";
    private string _recommendationText = "Run the benchmark to compare resolvers.";
    private string _explanationText = string.Empty;
    private string _currentServersText = "Unavailable";
    private string _applyStatus = string.Empty;
    private string? _recommendedResolver;

    public DnsBenchmarkViewModel(
        IDnsBenchmarkService benchmark,
        IDnsConfigurator configurator,
        INetworkInfoProvider network,
        ISettingsStore settings)
    {
        _benchmark = benchmark;
        _configurator = configurator;
        _network = network;
        _settings = settings;

        RunCommand = new AsyncRelayCommand(RunAsync, () => !IsBusy, ex => StatusText = ex.Message);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => !IsBusy && !IsApplying && _recommendedResolver is not null, ex => ApplyStatus = ex.Message);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync, () => !IsBusy && !IsApplying && _previousServers.Count > 0, ex => ApplyStatus = ex.Message);

        _ = LoadAdapterAsync();
    }

    public ObservableCollection<DnsRow> Results { get; } = new();

    public int Rounds
    {
        get => _rounds;
        set => SetProperty(ref _rounds, Math.Clamp(value, 1, 5));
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

    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (SetProperty(ref _isApplying, value))
            {
                (ApplyCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
                (RestoreCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string RecommendationText
    {
        get => _recommendationText;
        private set => SetProperty(ref _recommendationText, value);
    }

    public string ExplanationText
    {
        get => _explanationText;
        private set => SetProperty(ref _explanationText, value);
    }

    public string CurrentServersText
    {
        get => _currentServersText;
        private set => SetProperty(ref _currentServersText, value);
    }

    public string ApplyStatus
    {
        get => _applyStatus;
        private set => SetProperty(ref _applyStatus, value);
    }

    public string LimitationText => DnsDefaults.LimitationNote;

    public ICommand RunCommand { get; }

    public ICommand ApplyCommand { get; }

    public ICommand RestoreCommand { get; }

    private async Task LoadAdapterAsync()
    {
        try
        {
            var adapters = await _network.GetAdaptersAsync(CancellationToken.None);
            _adapter = AdapterSelector.SelectActive(adapters);
            if (_adapter is null)
            {
                CurrentServersText = "No connected adapter";
                return;
            }

            _previousServers = await _configurator.GetServersAsync(_adapter.Name, CancellationToken.None);
            CurrentServersText = _previousServers.Count > 0
                ? string.Join(", ", _previousServers)
                : "Assigned by DHCP (read back as empty)";
        }
        catch (Exception ex)
        {
            CurrentServersText = "Unavailable: " + ex.Message;
        }
    }

    private async Task RunAsync()
    {
        IsBusy = true;
        Results.Clear();
        ApplyStatus = string.Empty;

        try
        {
            await LoadAdapterAsync();
            if (_adapter is null)
            {
                StatusText = "No connected adapter, so DNS cannot be benchmarked.";
                return;
            }

            var resolvers = DnsResolverCatalog.Build(_adapter.DnsServers.Count > 0 ? _adapter.DnsServers : _previousServers, _settings.Current.CustomDnsServers);
            var progress = new Progress<string>(message => StatusText = message);

            var report = await _benchmark.RunAsync(new DnsBenchmarkOptions
            {
                Rounds = Rounds,
                Resolvers = resolvers
            }, progress, CancellationToken.None);

            foreach (var result in report.Results.OrderBy(r => r.Rank == 0 ? int.MaxValue : r.Rank))
            {
                Results.Add(new DnsRow(
                    result.Rank == 0 ? "-" : result.Rank.ToString(),
                    result.Name,
                    string.Join(", ", result.Servers),
                    result.MedianMs.ToString("0.0"),
                    result.P95Ms.ToString("0.0"),
                    result.JitterMs.ToString("0.0"),
                    $"{result.ReliabilityPercent:0.0}%",
                    result.Queries.ToString()));
            }

            _recommendedResolver = report.RecommendedResolver;
            RecommendationText = report.RecommendedResolver is null
                ? "No recommendation: not enough reliable answers."
                : $"Recommended: {report.RecommendedResolver}";
            ExplanationText = report.Explanation;
            StatusText = $"Benchmark finished in {report.Duration.TotalSeconds:0.0} s. " +
                         $"{report.Domains.Count} domains, {Rounds} rounds.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ApplyAsync()
    {
        if (_adapter is null || _recommendedResolver is null)
        {
            return;
        }

        IsApplying = true;
        try
        {
            var serverText = Results.FirstOrDefault(r => r.Name == _recommendedResolver)?.Servers;
            if (string.IsNullOrWhiteSpace(serverText))
            {
                ApplyStatus = "The recommended resolver has no server addresses.";
                return;
            }

            var servers = serverText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            _previousServers = await _configurator.GetServersAsync(_adapter.Name, CancellationToken.None);
            var result = await _configurator.ApplyAsync(_adapter.Name, servers, CancellationToken.None);
            ApplyStatus = result.Success
                ? $"DNS applied and verified: {string.Join(", ", servers)}"
                : "DNS change failed: " + result.Message;
            await LoadAdapterAsync();
        }
        finally
        {
            IsApplying = false;
        }
    }

    private async Task RestoreAsync()
    {
        if (_adapter is null)
        {
            return;
        }

        IsApplying = true;
        try
        {
            var result = await _configurator.RestoreAsync(_adapter.Name, _previousServers, CancellationToken.None);
            ApplyStatus = result.Success
                ? "Previous DNS settings restored and verified."
                : "Restore failed: " + result.Message;
            await LoadAdapterAsync();
        }
        finally
        {
            IsApplying = false;
        }
    }
}

public sealed record DnsRow(string Rank, string Name, string Servers, string MedianMs, string P95Ms, string JitterMs, string Reliability, string Queries);
