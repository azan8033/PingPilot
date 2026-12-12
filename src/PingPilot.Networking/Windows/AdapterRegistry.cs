using Microsoft.Win32;

namespace PingPilot.Networking.Windows;

/// <summary>
/// Reads the network class registry key. Driver metadata and the PnPCapabilities value are
/// stored there by Windows and the driver vendor. Reading is safe without elevation.
/// Writing requires administrator rights and is always journaled by the optimization engine.
/// </summary>
public static class AdapterRegistry
{
    public const string ClassKeyPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    /// <summary>Bit 0x18 removes "Allow the computer to turn off this device to save power".</summary>
    public const int DisablePowerSavingMask = 0x18;

    public sealed record AdapterRegistryInfo
    {
        public string KeyPath { get; init; } = string.Empty;
        public Guid? InterfaceGuid { get; init; }
        public string? DriverDescription { get; init; }
        public string? DriverProvider { get; init; }
        public string? DriverVersion { get; init; }
        public string? DriverDate { get; init; }
        public string? NetCfgInstanceId { get; init; }
        public int? PnpCapabilities { get; init; }
        public bool PnpCapabilitiesPresent { get; init; }
        public IReadOnlyDictionary<string, string> AdvancedProperties { get; init; } = new Dictionary<string, string>();
    }

    public static IReadOnlyList<AdapterRegistryInfo> ReadAll()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<AdapterRegistryInfo>();
        }

        var result = new List<AdapterRegistryInfo>();
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(ClassKeyPath);
            if (classKey is null)
            {
                return result;
            }

            foreach (var subKeyName in classKey.GetSubKeyNames())
            {
                if (subKeyName.Length != 4 || !int.TryParse(subKeyName, out _))
                {
                    continue;
                }

                using var subKey = classKey.OpenSubKey(subKeyName);
                if (subKey is null)
                {
                    continue;
                }

                var netCfg = subKey.GetValue("NetCfgInstanceId") as string;
                if (string.IsNullOrWhiteSpace(netCfg))
                {
                    continue;
                }

                var pnpValue = subKey.GetValue("PnPCapabilities");
                var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var valueName in subKey.GetValueNames())
                {
                    if (valueName.StartsWith('*') || valueName.StartsWith("Driver", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("NetCfgInstanceId", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("PnPCapabilities", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("InfPath", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("InfSection", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("ComponentId", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("DeviceInstanceID", StringComparison.OrdinalIgnoreCase)
                        || valueName.Equals("MatchingDeviceId", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var value = subKey.GetValue(valueName);
                    if (value is null)
                    {
                        continue;
                    }

                    properties[valueName] = value.ToString() ?? string.Empty;
                }

                result.Add(new AdapterRegistryInfo
                {
                    KeyPath = $@"{ClassKeyPath}\{subKeyName}",
                    InterfaceGuid = Guid.TryParse(netCfg, out var guid) ? guid : null,
                    DriverDescription = subKey.GetValue("DriverDesc") as string,
                    DriverProvider = subKey.GetValue("ProviderName") as string,
                    DriverVersion = subKey.GetValue("DriverVersion") as string,
                    DriverDate = subKey.GetValue("DriverDate") as string,
                    NetCfgInstanceId = netCfg,
                    PnpCapabilities = pnpValue is int number ? number : TryConvert(pnpValue),
                    PnpCapabilitiesPresent = pnpValue is not null,
                    AdvancedProperties = properties
                });
            }
        }
        catch (Exception)
        {
            // Registry access can fail on restricted systems. The caller shows "unavailable".
            return result;
        }

        return result;
    }

    public static AdapterRegistryInfo? FindByGuid(Guid interfaceGuid) =>
        ReadAll().FirstOrDefault(a => a.InterfaceGuid == interfaceGuid);

    private static int? TryConvert(object? value)
    {
        try
        {
            return value is null ? null : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
