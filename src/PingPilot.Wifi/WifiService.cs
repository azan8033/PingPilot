using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Wifi;

/// <summary>
/// Reads the current wireless connection, the visible network list and the BSS details from the
/// documented Native Wifi API. A scan is only requested when the caller asks for one.
/// </summary>
public sealed class WifiService : IWifiProvider
{
    private readonly ILogger<WifiService> _logger;
    private bool? _supported;

    public WifiService(ILogger<WifiService>? logger = null)
    {
        _logger = logger ?? NullLogger<WifiService>.Instance;
    }

    public bool IsSupported => _supported ??= ProbeSupport();

    public event EventHandler<WifiSnapshot>? SnapshotChanged;

    public Task<WifiSnapshot> GetSnapshotAsync(bool includeScan, CancellationToken cancellationToken) =>
        Task.Run(() => Collect(includeScan), cancellationToken);

    private bool ProbeSupport()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var result = WlanApi.WlanOpenHandle(WlanApi.ClientVersion, IntPtr.Zero, out _, out var handle);
            if (result != 0)
            {
                return false;
            }

            WlanApi.WlanCloseHandle(handle, IntPtr.Zero);
            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    private WifiSnapshot Collect(bool includeScan)
    {
        if (!OperatingSystem.IsWindows())
        {
            return WifiSnapshot.Unavailable("The Native Wifi API is only available on Windows.");
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            var openResult = WlanApi.WlanOpenHandle(WlanApi.ClientVersion, IntPtr.Zero, out _, out handle);
            if (openResult != 0)
            {
                return WifiSnapshot.Unavailable($"The wireless service is not available ({WlanApi.DescribeError(openResult)}).");
            }

            var interfaces = EnumerateInterfaces(handle);
            if (interfaces.Count == 0)
            {
                return WifiSnapshot.Unavailable("Windows reported no wireless interface.");
            }

            var wifiInterface = interfaces.FirstOrDefault(i => i.IsState == WlanApi.WlanInterfaceState.Connected);
            if (wifiInterface.InterfaceGuid == Guid.Empty)
            {
                wifiInterface = interfaces[0];
            }

            var guid = wifiInterface.InterfaceGuid;
            var bssList = ReadBssList(handle, ref guid);

            if (includeScan)
            {
                var scanResult = WlanApi.WlanScan(handle, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (scanResult == 0)
                {
                    Thread.Sleep(1500);
                    bssList = ReadBssList(handle, ref guid);
                }
                else
                {
                    _logger.LogDebug("Scan request was refused: {Error}", WlanApi.DescribeError(scanResult));
                }
            }

            var connection = ReadConnection(handle, ref guid, bssList);
            var networks = ReadAvailableNetworks(handle, ref guid, bssList, connection?.Bssid);

            var snapshot = new WifiSnapshot
            {
                IsWirelessAvailable = true,
                IsConnected = connection is not null,
                Connection = connection,
                VisibleNetworks = networks,
                CollectedAt = DateTimeOffset.Now
            };

            try
            {
                SnapshotChanged?.Invoke(this, snapshot);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "A Wi-Fi subscriber threw an exception");
            }

            return snapshot;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Wi-Fi snapshot failed");
            return WifiSnapshot.Unavailable($"Wi-Fi state could not be read: {ex.Message}");
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                WlanApi.WlanCloseHandle(handle, IntPtr.Zero);
            }
        }
    }

    private static List<WlanApi.WlanInterfaceInfo> EnumerateInterfaces(IntPtr handle)
    {
        var list = new List<WlanApi.WlanInterfaceInfo>();
        if (WlanApi.WlanEnumInterfaces(handle, IntPtr.Zero, out var pointer) != 0 || pointer == IntPtr.Zero)
        {
            return list;
        }

        try
        {
            var count = (int)Marshal.ReadInt32(pointer);
            var itemSize = Marshal.SizeOf<WlanApi.WlanInterfaceInfo>();
            var itemPointer = IntPtr.Add(pointer, 8);
            for (var i = 0; i < count && i < 16; i++)
            {
                list.Add(Marshal.PtrToStructure<WlanApi.WlanInterfaceInfo>(IntPtr.Add(itemPointer, i * itemSize)));
            }
        }
        finally
        {
            WlanApi.WlanFreeMemory(pointer);
        }

        return list;
    }

    private static IReadOnlyList<BssRecord> ReadBssList(IntPtr handle, ref Guid guid)
    {
        if (WlanApi.WlanGetNetworkBssList(handle, ref guid, IntPtr.Zero, WlanApi.Dot11BssType.Any, false, IntPtr.Zero, out var pointer) != 0
            || pointer == IntPtr.Zero)
        {
            return Array.Empty<BssRecord>();
        }

        try
        {
            return WifiBssReader.Read(pointer);
        }
        finally
        {
            WlanApi.WlanFreeMemory(pointer);
        }
    }

    private WifiConnectionInfo? ReadConnection(IntPtr handle, ref Guid guid, IReadOnlyList<BssRecord> bssList)
    {
        var result = WlanApi.WlanQueryInterface(handle, ref guid, WlanApi.WlanIntfOpcode.CurrentConnection, IntPtr.Zero, out _, out var pointer, out _);
        if (result != 0 || pointer == IntPtr.Zero)
        {
            return null;
        }

        WlanApi.WlanConnectionAttributes attributes;
        try
        {
            attributes = Marshal.PtrToStructure<WlanApi.WlanConnectionAttributes>(pointer);
        }
        finally
        {
            WlanApi.WlanFreeMemory(pointer);
        }

        if (attributes.IsState != WlanApi.WlanInterfaceState.Connected)
        {
            return null;
        }

        var ssid = ReadSsid(attributes.AssociationAttributes.Dot11Ssid);
        if (string.IsNullOrEmpty(ssid))
        {
            return null;
        }

        var bssid = attributes.AssociationAttributes.Dot11Bssid is { Length: 6 }
            ? string.Join(':', attributes.AssociationAttributes.Dot11Bssid.Select(b => b.ToString("X2")))
            : null;

        var bss = bssList.FirstOrDefault(b => b.Ssid == ssid && b.Bssid == bssid)
                  ?? bssList.Where(b => b.Ssid == ssid).OrderByDescending(b => b.Rssi).FirstOrDefault();

        var channel = ReadUInt32(handle, ref guid, WlanApi.WlanIntfOpcode.ChannelNumber) is { } ch ? (int)ch : bss?.Channel;
        var rssi = ReadInt32(handle, ref guid, WlanApi.WlanIntfOpcode.Rssi) ?? bss?.Rssi;
        var frequency = bss?.CenterFrequencyKhz is > 0 ? (int)(bss.CenterFrequencyKhz / 1000) : FrequencyFromChannel(channel);

        return new WifiConnectionInfo
        {
            Ssid = ssid,
            Bssid = bssid,
            SignalQualityPercent = (int)Math.Clamp(attributes.AssociationAttributes.WlanSignalQuality, 0, 100),
            RssiDbm = rssi,
            Channel = channel,
            FrequencyMhz = frequency,
            ChannelWidthMhz = bss?.ChannelWidthMhz,
            Band = frequency is { } f ? WifiSignal.BandFromFrequency(f) : WifiBand.Unknown,
            PhyType = MapPhy(attributes.AssociationAttributes.Dot11PhyType),
            Security = MapSecurity(attributes.SecurityAttributes.Dot11AuthAlgorithm),
            ProfileName = attributes.ProfileName,
            ConnectedAt = DateTimeOffset.Now
        };
    }

    private static IReadOnlyList<WifiNetworkInfo> ReadAvailableNetworks(IntPtr handle, ref Guid guid, IReadOnlyList<BssRecord> bssList, string? connectedBssid)
    {
        var networks = new List<WifiNetworkInfo>();
        var result = WlanApi.WlanGetAvailableNetworkList(handle, ref guid, WlanApi.WlanAvailableNetworkIncludeAllAdhocProfiles, IntPtr.Zero, out var pointer);
        if (result != 0 || pointer == IntPtr.Zero)
        {
            return networks;
        }

        try
        {
            var count = Marshal.ReadInt32(pointer);
            var itemSize = Marshal.SizeOf<WlanApi.WlanAvailableNetwork>();
            var itemPointer = IntPtr.Add(pointer, 8);

            for (var i = 0; i < count && i < 128; i++)
            {
                var network = Marshal.PtrToStructure<WlanApi.WlanAvailableNetwork>(IntPtr.Add(itemPointer, i * itemSize));
                var ssid = ReadSsid(network.Dot11Ssid);
                if (string.IsNullOrEmpty(ssid))
                {
                    ssid = "(hidden network)";
                }

                var bss = bssList.Where(b => b.Ssid == ssid).OrderByDescending(b => b.Rssi).FirstOrDefault();
                var isConnected = connectedBssid is not null && bss?.Bssid == connectedBssid;
                var frequency = bss?.CenterFrequencyKhz is > 0 ? (int)(bss.CenterFrequencyKhz / 1000) : (int?)null;
                var channel = bss?.Channel;

                networks.Add(new WifiNetworkInfo
                {
                    Ssid = ssid,
                    Bssid = bss?.Bssid,
                    SignalQualityPercent = (int)Math.Clamp(network.WlanSignalQuality, 0, 100),
                    RssiDbm = bss?.Rssi ?? WifiSignal.QualityToRssi((int)network.WlanSignalQuality),
                    Channel = channel,
                    FrequencyMhz = frequency,
                    ChannelWidthMhz = bss?.ChannelWidthMhz,
                    Band = frequency is { } f ? WifiSignal.BandFromFrequency(f) : WifiBand.Unknown,
                    PhyType = bss?.PhyType ?? MapPhy(network.Dot11PhyTypes is { Length: > 0 } types ? types[0] : 0),
                    Security = MapSecurity(network.Dot11DefaultAuthAlgorithm),
                    IsConnected = isConnected
                });
            }
        }
        finally
        {
            WlanApi.WlanFreeMemory(pointer);
        }

        return networks.OrderByDescending(n => n.SignalQualityPercent).ToList();
    }

    private static uint? ReadUInt32(IntPtr handle, ref Guid guid, WlanApi.WlanIntfOpcode opcode)
    {
        if (WlanApi.WlanQueryInterface(handle, ref guid, opcode, IntPtr.Zero, out var size, out var pointer, out _) != 0
            || pointer == IntPtr.Zero || size < 4)
        {
            return null;
        }

        try
        {
            return (uint)Marshal.ReadInt32(pointer);
        }
        finally
        {
            WlanApi.WlanFreeMemory(pointer);
        }
    }

    private static int? ReadInt32(IntPtr handle, ref Guid guid, WlanApi.WlanIntfOpcode opcode)
    {
        if (WlanApi.WlanQueryInterface(handle, ref guid, opcode, IntPtr.Zero, out var size, out var pointer, out _) != 0
            || pointer == IntPtr.Zero || size < 4)
        {
            return null;
        }

        try
        {
            return Marshal.ReadInt32(pointer);
        }
        finally
        {
            WlanApi.WlanFreeMemory(pointer);
        }
    }

    private static string ReadSsid(WlanApi.Dot11Ssid ssid)
    {
        var length = (int)Math.Min(ssid.SsidLength, 32u);
        return length > 0 && ssid.Ssid is not null ? Encoding.UTF8.GetString(ssid.Ssid, 0, length) : string.Empty;
    }

    private static int? FrequencyFromChannel(int? channel) => channel switch
    {
        null => null,
        >= 1 and <= 14 => channel == 14 ? 2484 : 2407 + (channel.Value * 5),
        >= 32 and <= 177 => 5000 + (channel.Value * 5),
        _ => null
    };

    private static string MapPhy(uint phyType) => phyType switch
    {
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n (Wi-Fi 4)",
        8 => "802.11ac (Wi-Fi 5)",
        9 => "802.11ad",
        10 => "802.11ax (Wi-Fi 6)",
        11 => "802.11be (Wi-Fi 7)",
        0 => "Unavailable",
        _ => $"PHY {phyType}"
    };

    private static WifiSecurity MapSecurity(uint authAlgorithm) => authAlgorithm switch
    {
        1 => WifiSecurity.Open,
        2 => WifiSecurity.Wep,
        3 or 4 or 5 => WifiSecurity.Wpa,
        6 or 7 => WifiSecurity.Wpa2,
        8 or 9 or 10 => WifiSecurity.Wpa3,
        11 or 12 => WifiSecurity.Enterprise,
        _ => WifiSecurity.Unknown
    };
}
