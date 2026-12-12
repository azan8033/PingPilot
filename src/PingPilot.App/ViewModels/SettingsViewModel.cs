using System.Diagnostics;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Security;
using PingPilot.Storage;

namespace PingPilot.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;
    private readonly INetworkInfoProvider _network;
    private readonly AppPaths _paths;

    private bool _isDark;
    private bool _monitoringEnabled = true;
    private int _intervalSeconds = 2;
    private bool _minimizeToTray = true;
    private bool _notifications = true;
    private bool _saveHistory = true;
    private bool _allowAdministratorOperations = true;
    private int _retentionDays = 30;
    private string _customDnsText = string.Empty;
    private string _targetsText = string.Empty;
    private string _saveStatus = string.Empty;
    private string _elevationText = string.Empty;

    public SettingsViewModel(ISettingsStore settings, INetworkInfoProvider network, AppPaths paths)
    {
        _settings = settings;
        _network = network;
        _paths = paths;

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => true, ex => SaveStatus = "Save failed: " + ex.Message);
        ResetCommand = new AsyncRelayCommand(ResetAsync, () => true, ex => SaveStatus = "Reset failed: " + ex.Message);
        OpenFolderCommand = new RelayCommand(OpenFolder);

        LoadFromSettings(_settings.Current);
        _ = LoadElevationAsync();
    }

    public string VersionText => "PingPilot 2.0.0 · Windows 10 and later · x64";

    public bool IsDark
    {
        get => _isDark;
        set => SetProperty(ref _isDark, value);
    }

    public bool MonitoringEnabled
    {
        get => _monitoringEnabled;
        set => SetProperty(ref _monitoringEnabled, value);
    }

    public int IntervalSeconds
    {
        get => _intervalSeconds;
        set => SetProperty(ref _intervalSeconds, Math.Clamp(value, 1, 60));
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set => SetProperty(ref _minimizeToTray, value);
    }

    public bool Notifications
    {
        get => _notifications;
        set => SetProperty(ref _notifications, value);
    }

    public bool SaveHistory
    {
        get => _saveHistory;
        set => SetProperty(ref _saveHistory, value);
    }

    public bool AllowAdministratorOperations
    {
        get => _allowAdministratorOperations;
        set => SetProperty(ref _allowAdministratorOperations, value);
    }

    public int RetentionDays
    {
        get => _retentionDays;
        set => SetProperty(ref _retentionDays, Math.Clamp(value, 1, 3650));
    }

    public string CustomDnsText
    {
        get => _customDnsText;
        set => SetProperty(ref _customDnsText, value);
    }

    public string TargetsText
    {
        get => _targetsText;
        set => SetProperty(ref _targetsText, value);
    }

    public string SaveStatus
    {
        get => _saveStatus;
        private set => SetProperty(ref _saveStatus, value);
    }

    public string ElevationText
    {
        get => _elevationText;
        private set => SetProperty(ref _elevationText, value);
    }

    public string DataFolder => _paths.Root;

    public IReadOnlyList<string> PrivacyStored => PrivacyStatement.StoredLocally;

    public IReadOnlyList<string> PrivacyNever => PrivacyStatement.NeverCollected;

    public string PrivacySummary => PrivacyStatement.Summary;

    public ICommand SaveCommand { get; }

    public ICommand ResetCommand { get; }

    public ICommand OpenFolderCommand { get; }

    private void LoadFromSettings(AppSettings settings)
    {
        IsDark = settings.Theme == AppTheme.Dark;
        MonitoringEnabled = settings.MonitoringEnabled;
        IntervalSeconds = Math.Max(1, settings.MonitoringIntervalMs / 1000);
        MinimizeToTray = settings.MinimizeToTray;
        Notifications = settings.ShowTrayNotifications;
        SaveHistory = settings.SaveHistory;
        AllowAdministratorOperations = settings.AllowAdministratorOperations;
        RetentionDays = settings.HistoryRetentionDays;
        CustomDnsText = string.Join(", ", settings.CustomDnsServers);

        TargetsText = string.Join(Environment.NewLine, settings.ExternalTargets.Select(t =>
            $"{t.Host}|{t.Method}|{t.Label ?? t.Host}"));
    }

    private async Task LoadElevationAsync()
    {
        try
        {
            var inventory = await _network.GetSystemInventoryAsync(CancellationToken.None);
            ElevationText = inventory.IsElevated
                ? "Running with administrator rights."
                : "Running as a standard user. Windows changes will be skipped until you restart as administrator.";
        }
        catch (Exception)
        {
            ElevationText = PrivilegeGuard.ElevationMessage;
        }
    }

    private async Task SaveAsync()
    {
        var targets = ParseTargets(TargetsText, out var targetError);
        if (targetError is not null)
        {
            SaveStatus = targetError;
            return;
        }

        var current = _settings.Current;
        var updated = current with
        {
            Theme = IsDark ? AppTheme.Dark : AppTheme.Light,
            MonitoringEnabled = MonitoringEnabled,
            MonitoringIntervalMs = IntervalSeconds * 1000,
            MinimizeToTray = MinimizeToTray,
            ShowTrayNotifications = Notifications,
            SaveHistory = SaveHistory,
            AllowAdministratorOperations = AllowAdministratorOperations,
            HistoryRetentionDays = RetentionDays,
            CustomDnsServers = CustomDnsText
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(InputValidator.IsValidIpv4)
                .Distinct()
                .Take(4)
                .ToList(),
            ExternalTargets = targets
        };

        await _settings.SaveAsync(updated, CancellationToken.None);
        ThemeManager.Apply(updated.Theme);
        LoadFromSettings(updated);
        SaveStatus = "Settings saved. Monitoring changes apply the next time monitoring starts.";
    }

    private async Task ResetAsync()
    {
        var defaults = AppSettings.Default;
        await _settings.SaveAsync(defaults, CancellationToken.None);
        ThemeManager.Apply(defaults.Theme);
        LoadFromSettings(defaults);
        SaveStatus = "Defaults restored.";
    }

    private void OpenFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", _paths.Root) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SaveStatus = "Could not open the folder: " + ex.Message;
        }
    }

    private static IReadOnlyList<ProbeTarget> ParseTargets(string text, out string? error)
    {
        error = null;
        var targets = new List<ProbeTarget>();

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length < 1 || !InputValidator.IsValidHost(parts[0]))
            {
                error = $"The target '{line}' is not a valid host name or IP address.";
                return Array.Empty<ProbeTarget>();
            }

            var method = parts.Length > 1 && Enum.TryParse<MeasurementMethod>(parts[1], true, out var parsed)
                ? parsed
                : MeasurementMethod.Icmp;

            int? port = method == MeasurementMethod.Tcp ? 443 : null;
            var label = parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null;
            targets.Add(new ProbeTarget(parts[0], method, port, label));
        }

        if (targets.Count == 0)
        {
            error = "At least one probe target is required.";
        }

        return targets.Take(8).ToList();
    }
}
