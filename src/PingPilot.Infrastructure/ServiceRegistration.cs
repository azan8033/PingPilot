using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Diagnostics;
using PingPilot.Dns;
using PingPilot.Gaming;
using PingPilot.Gaming.Riot;
using PingPilot.Gaming.Valorant;
using PingPilot.Networking;
using PingPilot.Networking.Probes;
using PingPilot.Optimization;
using PingPilot.Storage;
using PingPilot.Wifi;

namespace PingPilot.Infrastructure;

/// <summary>
/// Single composition root. The UI receives interfaces only, so networking and optimization code
/// never runs inside a view model directly.
/// </summary>
public static class ServiceRegistration
{
    public static IServiceCollection AddPingPilot(this IServiceCollection services, AppPaths paths, LogLevel minimumLevel = LogLevel.Information)
    {
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(minimumLevel);
            builder.AddProvider(new FileLoggerProvider(paths.LogsDirectory, minimumLevel));
        });

        services.AddSingleton(paths);
        services.AddSingleton(_ =>
        {
            var database = new SqliteDatabase(paths.DatabasePath);
            database.Initialize();
            return database;
        });

        services.AddSingleton<IHistoryRepository, SqliteHistoryRepository>();
        services.AddSingleton<IChangeJournal, SqliteChangeJournal>();
        services.AddSingleton<ISettingsStore, JsonSettingsStore>();
        services.AddSingleton<IClock>(SystemClock.Instance);
        services.AddSingleton<ICommandRunner, ProcessCommandRunner>();

        services.AddSingleton<INetworkInfoProvider>(sp =>
            new NetworkInfoProvider(sp.GetRequiredService<ICommandRunner>()));
        services.AddSingleton<ILatencyProbeFactory>(_ => new LatencyProbeFactory());
        services.AddSingleton<IWifiProvider, WifiService>();
        services.AddSingleton<IWifiAnalyzer, WifiAnalyzer>();
        services.AddSingleton<ILatencyMonitor, LatencyMonitor>();
        services.AddSingleton<IBufferbloatTester, BufferbloatTester>();
        services.AddSingleton<IBandwidthTester, BandwidthTester>();
        services.AddSingleton<INetworkDiagnosticsService, NetworkDiagnosticsService>();

        services.AddSingleton<IDnsTransport>(_ => new UdpDnsTransport());
        services.AddSingleton<IDnsBenchmarkService, DnsBenchmarkService>();
        services.AddSingleton<IDnsConfigurator, WindowsDnsConfigurator>();
        services.AddSingleton<IAdapterSettingsService, AdapterSettingsService>();

        services.AddSingleton<IRecommendationEngine, BottleneckAnalyzer>();
        services.AddSingleton<IChangeApplier, WindowsChangeApplier>();
        services.AddSingleton<ISmartOptimizeService, SmartOptimizeService>();
        services.AddSingleton<IGamingSessionService, GamingSessionService>();
        services.AddSingleton<ValorantLogReader>();
        services.AddSingleton<IValorantService, ValorantService>();
        services.AddSingleton(_ => new RiotApiClient());
        services.AddSingleton<IRiotApiService, RiotApiService>();

        return services;
    }
}
