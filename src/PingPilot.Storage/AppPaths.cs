namespace PingPilot.Storage;

/// <summary>
/// Local application data. Everything PingPilot writes lives under one folder and can be deleted
/// by removing it. No machine-wide or privileged location is used.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string? rootOverride = null)
    {
        Root = rootOverride ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PingPilot");

        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(ExportsDirectory);
    }

    public string Root { get; }

    public string DatabasePath => Path.Combine(Root, "pingpilot.db");

    public string SettingsPath => Path.Combine(Root, "settings.json");

    public string LogsDirectory => Path.Combine(Root, "logs");

    public string ExportsDirectory => Path.Combine(Root, "exports");

    public string BackupDirectory => Path.Combine(Root, "backups");
}
