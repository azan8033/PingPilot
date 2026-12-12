using Microsoft.Extensions.DependencyInjection;
using PingPilot.Core.Contracts;
using PingPilot.Mobile.Views;

namespace PingPilot.Mobile;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        UserAppTheme = AppTheme.Dark;

        // Load the saved settings before the first page reads them.
        _services.GetRequiredService<ISettingsStore>()
            .LoadAsync(CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new AppShell(
            _services.GetRequiredService<ConnectionPage>(),
            _services.GetRequiredService<LatencyPage>(),
            _services.GetRequiredService<RiotPage>()));
}
