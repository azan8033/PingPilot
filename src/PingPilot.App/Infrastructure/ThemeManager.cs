using System.Drawing;
using System.Windows;
using PingPilot.Core.Models;
using Forms = System.Windows.Forms;

namespace PingPilot.App.Infrastructure;

/// <summary>Swaps the colour dictionary. The style dictionary stays in place.</summary>
public static class ThemeManager
{
    public static void Apply(AppTheme theme)
    {
        if (Application.Current is null)
        {
            return;
        }

        var source = new Uri(theme == AppTheme.Dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
        var dictionary = new ResourceDictionary { Source = source };
        var merged = Application.Current.Resources.MergedDictionaries;

        if (merged.Count == 0)
        {
            merged.Add(dictionary);
            return;
        }

        merged[0] = dictionary;
    }
}

/// <summary>System tray icon. Uses the standard application icon, so no extra resource is loaded.</summary>
public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;

    public TrayIconService(Action showWindow, Action exitApplication)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open PingPilot", null, (_, _) => showWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exitApplication());

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PingPilot",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => showWindow();
    }

    public void ShowBalloon(string title, string message)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, Forms.ToolTipIcon.Info);
        }
        catch (Exception)
        {
            // Notifications are optional.
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
