using System.Collections.ObjectModel;
using System.Windows.Input;
using PingPilot.App.Infrastructure;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.App.ViewModels;

public sealed class NavigationItem
{
    public NavigationItem(string title, string subtitle, object viewModel)
    {
        Title = title;
        Subtitle = subtitle;
        ViewModel = viewModel;
    }

    public string Title { get; }

    public string Subtitle { get; }

    public object ViewModel { get; }
}

public sealed class ShellViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;
    private NavigationItem? _selectedPage;
    private bool _isDark;
    private string _statusText = "Ready";

    public ShellViewModel(
        ISettingsStore settings,
        DashboardViewModel dashboard,
        SmartOptimizeViewModel smartOptimize,
        DiagnosticsViewModel diagnostics,
        WifiViewModel wifi,
        DnsBenchmarkViewModel dns,
        GamingViewModel gaming,
        PerformanceHistoryViewModel performance,
        OptimizationHistoryViewModel optimizations,
        SettingsViewModel settingsPage)
    {
        _settings = settings;

        Pages = new ObservableCollection<NavigationItem>
        {
            new("Dashboard", "Connection and live latency", dashboard),
            new("Smart Optimize", "Scan, measure, fix, verify", smartOptimize),
            new("Network Diagnostics", "Full measurement pass", diagnostics),
            new("Wi-Fi Intelligence", "Wireless analysis", wifi),
            new("DNS Benchmark", "Resolver comparison", dns),
            new("Gaming Mode", "Session stability", gaming),
            new("Performance History", "Recorded measurements", performance),
            new("Optimization History", "Changes and rollback", optimizations),
            new("Settings", "Preferences and privacy", settingsPage)
        };

        _selectedPage = Pages[0];
        NavigateCommand = new RelayCommand(parameter =>
        {
            if (parameter is NavigationItem item)
            {
                SelectedPage = item;
            }
            else if (parameter is string title)
            {
                var match = Pages.FirstOrDefault(p => p.Title == title);
                if (match is not null)
                {
                    SelectedPage = match;
                }
            }
        });

        ToggleThemeCommand = new RelayCommand(async () => await ToggleThemeAsync());

        var current = _settings.Current;
        _isDark = current.Theme == AppTheme.Dark;
        StatusText = current.MonitoringEnabled ? "Monitoring enabled" : "Monitoring paused";
    }

    public ObservableCollection<NavigationItem> Pages { get; }

    public NavigationItem? SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (SetProperty(ref _selectedPage, value))
            {
                OnPropertyChanged(nameof(CurrentViewModel));
                OnPropertyChanged(nameof(CurrentTitle));
            }
        }
    }

    public object? CurrentViewModel => SelectedPage?.ViewModel;

    public string CurrentTitle => SelectedPage?.Title ?? "PingPilot";

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public bool IsDark
    {
        get => _isDark;
        private set
        {
            if (SetProperty(ref _isDark, value))
            {
                OnPropertyChanged(nameof(ThemeButtonText));
            }
        }
    }

    public string ThemeButtonText => IsDark ? "Light theme" : "Dark theme";

    public string VersionText => "Version 2.0.0";

    public ICommand NavigateCommand { get; }

    public ICommand ToggleThemeCommand { get; }

    private async Task ToggleThemeAsync()
    {
        var next = IsDark ? AppTheme.Light : AppTheme.Dark;
        IsDark = next == AppTheme.Dark;
        ThemeManager.Apply(next);
        await _settings.SaveAsync(_settings.Current with { Theme = next }, CancellationToken.None);
    }
}
