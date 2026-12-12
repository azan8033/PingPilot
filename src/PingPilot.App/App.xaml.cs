using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PingPilot.App.Infrastructure;
using PingPilot.App.ViewModels;
using PingPilot.App.Views;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Infrastructure;
using PingPilot.Storage;

namespace PingPilot.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private TrayIconService? _tray;
    private ILatencyMonitor? _monitor;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                _services?.GetService<ILogger<App>>()?.LogCritical(ex, "Unhandled application exception");
            }
        };

        try
        {
            var paths = new AppPaths();
            var services = new ServiceCollection();
            services.AddPingPilot(paths);
            RegisterViewModels(services);
            _services = services.BuildServiceProvider();

            var settingsStore = _services.GetRequiredService<ISettingsStore>();
            var settings = await settingsStore.LoadAsync(CancellationToken.None);
            ThemeManager.Apply(settings.Theme);

            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Show();

            _tray = new TrayIconService(
                showWindow: () => Dispatcher.Invoke(() => ShowMainWindow()),
                exitApplication: () => Dispatcher.Invoke(ExitApplication));

            if (settings.MonitoringEnabled)
            {
                _monitor = _services.GetRequiredService<ILatencyMonitor>();
                await _monitor.StartAsync(new MonitorOptions
                {
                    Target = settings.PrimaryTarget,
                    IntervalMs = settings.MonitoringIntervalMs,
                    PersistSamples = settings.SaveHistory,
                    SessionId = "app"
                }, CancellationToken.None);
            }

            _services.GetRequiredService<ILogger<App>>().LogInformation("PingPilot started on {OS}", Environment.OSVersion);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "PingPilot could not start.\n\n" + ex.Message +
                "\n\nThe full log is in %LOCALAPPDATA%\\PingPilot\\logs.",
                "PingPilot",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static void RegisterViewModels(IServiceCollection services)
    {
        services.AddSingleton<MainWindow>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<SmartOptimizeViewModel>();
        services.AddSingleton<DiagnosticsViewModel>();
        services.AddSingleton<WifiViewModel>();
        services.AddSingleton<DnsBenchmarkViewModel>();
        services.AddSingleton<GamingViewModel>();
        services.AddSingleton<PerformanceHistoryViewModel>();
        services.AddSingleton<OptimizationHistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
    }

    public void ShowMainWindow()
    {
        if (MainWindow is null)
        {
            return;
        }

        MainWindow.Show();
        if (MainWindow.WindowState == WindowState.Minimized)
        {
            MainWindow.WindowState = WindowState.Normal;
        }

        MainWindow.Activate();
    }

    public void ExitApplication()
    {
        PingPilot.App.MainWindow.AllowClose = true;
        Shutdown();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_tray is not null)
            {
                _tray.Dispose();
                _tray = null;
            }

            if (_monitor is not null)
            {
                await _monitor.StopAsync();
                _monitor = null;
            }

            _services?.Dispose();
            _services = null;
        }
        catch (Exception)
        {
            // Shutdown must not throw.
        }

        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _services?.GetService<ILogger<App>>()?.LogError(e.Exception, "Unhandled UI exception");
        MessageBox.Show(
            "An unexpected error occurred.\n\n" + e.Exception.Message +
            "\n\nPingPilot stays open. Details are in the log file.",
            "PingPilot",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
