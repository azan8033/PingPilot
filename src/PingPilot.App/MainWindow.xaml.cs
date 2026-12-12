using System.ComponentModel;
using System.Windows;
using PingPilot.App.ViewModels;
using PingPilot.Core.Contracts;

namespace PingPilot.App;

public partial class MainWindow : Window
{
    private readonly ISettingsStore _settings;

    public MainWindow(ShellViewModel shell, ISettingsStore settings)
    {
        InitializeComponent();
        _settings = settings;
        DataContext = shell;
    }

    /// <summary>Set by the tray Exit item so a real exit is not turned into a hide.</summary>
    public static bool AllowClose { get; set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose && _settings.Current.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }
}
