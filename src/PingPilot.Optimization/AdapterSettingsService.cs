using System.Globalization;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Networking.Windows;

namespace PingPilot.Optimization;

/// <summary>
/// Reads driver and advanced properties from the network class registry key and can change the
/// documented PnPCapabilities power saving bits. Administrator rights are checked, and every write
/// is read back before it is reported as successful.
/// </summary>
public sealed class AdapterSettingsService : IAdapterSettingsService
{
    private readonly ILogger<AdapterSettingsService> _logger;

    public AdapterSettingsService(ILogger<AdapterSettingsService>? logger = null)
    {
        _logger = logger ?? NullLogger<AdapterSettingsService>.Instance;
    }

    public Task<AdapterSettingsSnapshot> ReadAsync(string adapterId, CancellationToken cancellationToken) =>
        Task.Run(() => Read(adapterId), cancellationToken);

    public Task<ChangeResult> SetPowerSavingAllowedAsync(string adapterId, bool allowPowerSaving, CancellationToken cancellationToken) =>
        Task.Run(() => SetPowerSavingAllowed(adapterId, allowPowerSaving), cancellationToken);

    public AdapterSettingsSnapshot Read(string adapterId)
    {
        var info = Find(adapterId);
        if (info is null)
        {
            return new AdapterSettingsSnapshot { AdapterId = adapterId };
        }

        return new AdapterSettingsSnapshot
        {
            AdapterId = adapterId,
            RegistryKeyPath = info.KeyPath,
            DriverDescription = info.DriverDescription,
            DriverProvider = info.DriverProvider,
            DriverVersion = info.DriverVersion,
            DriverDate = info.DriverDate,
            PnpCapabilities = info.PnpCapabilities,
            PowerSavingAllowed = info.PnpCapabilities is { } pnp ? (pnp & AdapterRegistry.DisablePowerSavingMask) == 0 : null,
            AdvancedProperties = info.AdvancedProperties
                .Select(pair => new AdapterAdvancedProperty(pair.Key, pair.Value))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    public ChangeResult SetPowerSavingAllowed(string adapterId, bool allowPowerSaving)
    {
        if (!OperatingSystem.IsWindows())
        {
            return ChangeResult.Fail("Network adapter settings are only available on Windows.");
        }

        if (!SystemInventoryProvider.IsElevated())
        {
            return ChangeResult.Fail("Administrator rights are required to change adapter power management.");
        }

        var info = Find(adapterId);
        if (info is null || string.IsNullOrEmpty(info.KeyPath))
        {
            return ChangeResult.Fail("The adapter registry key was not found.");
        }

        var current = info.PnpCapabilities ?? 0;
        var updated = allowPowerSaving
            ? current & ~AdapterRegistry.DisablePowerSavingMask
            : current | AdapterRegistry.DisablePowerSavingMask;

        if (current == updated && info.PnpCapabilitiesPresent)
        {
            return ChangeResult.Ok("The value already had the requested state.");
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(info.KeyPath, writable: true);
            if (key is null)
            {
                return ChangeResult.Fail("The adapter registry key could not be opened for writing.");
            }

            key.SetValue("PnPCapabilities", updated, RegistryValueKind.DWord);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return ChangeResult.Fail($"The registry value could not be written: {ex.Message}");
        }

        var after = Find(adapterId);
        var verified = after?.PnpCapabilities == updated;
        return verified
            ? ChangeResult.Ok($"PnPCapabilities verified as {updated.ToString(CultureInfo.InvariantCulture)}.")
            : ChangeResult.Fail("The new PnPCapabilities value could not be verified by reading it back.");
    }

    public static IReadOnlyList<string> DescribeAdvancedProperties(AdapterSettingsSnapshot snapshot) =>
        snapshot.AdvancedProperties.Select(p => $"{p.Name} = {p.Value}").ToList();

    private AdapterRegistry.AdapterRegistryInfo? Find(string adapterId)
    {
        try
        {
            var all = AdapterRegistry.ReadAll();
            if (Guid.TryParse(adapterId, out var guid))
            {
                var byGuid = all.FirstOrDefault(a => a.InterfaceGuid == guid);
                if (byGuid is not null)
                {
                    return byGuid;
                }
            }

            return all.FirstOrDefault(a => string.Equals(a.NetCfgInstanceId, adapterId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read the adapter registry");
            return null;
        }
    }
}
