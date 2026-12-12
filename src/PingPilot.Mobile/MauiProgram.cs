using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PingPilot.Core.Contracts;
using PingPilot.Gaming.Riot;
using PingPilot.Mobile.Services;
using PingPilot.Mobile.ViewModels;
using PingPilot.Mobile.Views;
using PingPilot.MobileCore;

namespace PingPilot.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddSingleton<ISecretStore, SecureStorageSecrets>();
        builder.Services.AddSingleton<ISettingsStore>(_ => new MobileSettingsStore(
            Path.Combine(FileSystem.AppDataDirectory, "settings.json"),
            new SecureStorageSecrets()));
        builder.Services.AddSingleton(_ => new RiotApiClient());
        builder.Services.AddSingleton<IRiotApiService>(sp => new RiotApiService(
            sp.GetRequiredService<ISettingsStore>(),
            sp.GetRequiredService<RiotApiClient>()));
        builder.Services.AddSingleton<TcpProbeService>();

        builder.Services.AddSingleton<ConnectionViewModel>();
        builder.Services.AddSingleton<LatencyViewModel>();
        builder.Services.AddSingleton<RiotViewModel>();

        builder.Services.AddSingleton<ConnectionPage>();
        builder.Services.AddSingleton<LatencyPage>();
        builder.Services.AddSingleton<RiotPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
