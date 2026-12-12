using PingPilot.Mobile.Views;

namespace PingPilot.Mobile;

/// <summary>Three tabs: the connection, the measurements and Riot data.</summary>
public sealed class AppShell : Shell
{
    public AppShell(ConnectionPage connection, LatencyPage latency, RiotPage riot)
    {
        Title = "PingPilot";

        Items.Add(new TabBar
        {
            Items =
            {
                new ShellContent
                {
                    Title = "Connection",
                    Route = "connection",
                    ContentTemplate = new DataTemplate(() => connection)
                },
                new ShellContent
                {
                    Title = "Measure",
                    Route = "measure",
                    ContentTemplate = new DataTemplate(() => latency)
                },
                new ShellContent
                {
                    Title = "Riot",
                    Route = "riot",
                    ContentTemplate = new DataTemplate(() => riot)
                }
            }
        });
    }
}
