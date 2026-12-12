using System.Net.NetworkInformation;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Networking.Windows;

namespace PingPilot.Networking;

/// <summary>
/// Collects real adapter, address, gateway, DNS and route data. Values that Windows does not
/// expose are left null and shown as unavailable in the UI.
/// </summary>
public sealed class NetworkInfoProvider : INetworkInfoProvider
{
    private const uint IftWireless = 71;

    private readonly ICommandRunner? _commandRunner;

    public NetworkInfoProvider(ICommandRunner? commandRunner = null)
    {
        _commandRunner = commandRunner;
    }

    public Task<SystemInventory> GetSystemInventoryAsync(CancellationToken cancellationToken) =>
        Task.Run(SystemInventoryProvider.Collect, cancellationToken);

    public Task<IReadOnlyList<NetworkAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken) =>
        Task.Run(CollectAdapters, cancellationToken);

    public async Task<NetworkAdapterInfo?> GetActiveAdapterAsync(CancellationToken cancellationToken)
    {
        var adapters = await GetAdaptersAsync(cancellationToken).ConfigureAwait(false);
        return SelectActive(adapters);
    }

    /// <summary>Prefer a connected wireless adapter, then any connected adapter with a default gateway.</summary>
    public static NetworkAdapterInfo? SelectActive(IReadOnlyList<NetworkAdapterInfo> adapters) =>
        adapters.Where(a => a.IsConnected && a.IsWireless).OrderByDescending(a => a.LinkSpeedBitsPerSecond ?? 0).FirstOrDefault()
        ?? adapters.Where(a => a.IsConnected && !string.IsNullOrEmpty(a.Gateway)).OrderByDescending(a => a.LinkSpeedBitsPerSecond ?? 0).FirstOrDefault()
        ?? adapters.FirstOrDefault(a => a.IsConnected);

    public async Task<string?> GetDefaultGatewayAsync(CancellationToken cancellationToken)
    {
        var adapter = await GetActiveAdapterAsync(cancellationToken).ConfigureAwait(false);
        return adapter?.Gateway;
    }

    public async Task<NetworkConfigurationSnapshot> CaptureConfigurationAsync(CancellationToken cancellationToken)
    {
        var adapters = await GetAdaptersAsync(cancellationToken).ConfigureAwait(false);
        var tcp = await RunReadOnlyAsync("netsh", new[] { "interface", "tcp", "show", "global" }, cancellationToken).ConfigureAwait(false);
        var mtu = await RunReadOnlyAsync("netsh", new[] { "interface", "ipv4", "show", "subinterfaces" }, cancellationToken).ConfigureAwait(false);

        return new NetworkConfigurationSnapshot
        {
            CapturedAt = DateTimeOffset.Now,
            Adapters = adapters,
            Routes = IpHelper.GetIpv4Routes().Select(r => new RouteEntry(r.Destination, r.NextHop, r.Metric, r.IfIndex.ToString())).ToList(),
            TcpGlobalSettings = tcp,
            MtuReport = mtu,
            HostName = Environment.MachineName,
            DnsSuffix = IPGlobalProperties.GetIPGlobalProperties().DomainName
        };
    }

    private async Task<string?> RunReadOnlyAsync(string exe, string[] args, CancellationToken cancellationToken)
    {
        if (_commandRunner is null)
        {
            return null;
        }

        try
        {
            var result = await _commandRunner.RunAsync(exe, args, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            return result.Success ? result.StandardOutput : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IReadOnlyList<NetworkAdapterInfo> CollectAdapters()
    {
        var helperEntries = IpHelper.GetAdapterAddresses();
        var registryEntries = AdapterRegistry.ReadAll();
        var result = new List<NetworkAdapterInfo>();

        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            interfaces = Array.Empty<NetworkInterface>();
        }

        foreach (var nic in interfaces)
        {
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            IPInterfaceProperties properties;
            try
            {
                properties = nic.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var ipv4Index = TryGetIpv4Index(properties);
            var helper = ipv4Index is { } index ? helperEntries.FirstOrDefault(h => h.IfIndex == index) : null;

            var guidText = nic.Id;
            Guid? guid = Guid.TryParse(guidText, out var parsed) ? parsed : null;
            var registry = guid is { } g ? registryEntries.FirstOrDefault(r => r.InterfaceGuid == g) : null;

            var isWireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || helper?.IfType == IftWireless;

            var dnsServers = properties.DnsAddresses
                .Where(a => a.AddressFamily is System.Net.Sockets.AddressFamily.InterNetwork or System.Net.Sockets.AddressFamily.InterNetworkV6)
                .Select(a => a.ToString())
                .Distinct()
                .ToList();

            if (dnsServers.Count == 0 && helper is not null)
            {
                dnsServers = helper.DnsServers.Distinct().ToList();
            }

            var gateway = properties.GatewayAddresses
                .Select(g => g.Address.ToString())
                .FirstOrDefault(a => a != "0.0.0.0") ?? helper?.Gateway;

            var description = string.IsNullOrWhiteSpace(nic.Description) ? helper?.Description ?? string.Empty : nic.Description;
            var name = string.IsNullOrWhiteSpace(nic.Name) ? helper?.FriendlyName ?? description : nic.Name;
            var speed = nic.Speed > 0 ? nic.Speed : (long?)helper?.TransmitLinkSpeed;

            result.Add(new NetworkAdapterInfo
            {
                Id = string.IsNullOrWhiteSpace(nic.Id) ? helper?.AdapterName ?? string.Empty : nic.Id,
                Name = name,
                Description = description,
                MacAddress = FormatMac(nic.GetPhysicalAddress()),
                InterfaceGuid = guid,
                IsWireless = isWireless,
                IsConnected = nic.OperationalStatus == OperationalStatus.Up,
                IsUsb = DetectUsb(description, registry?.KeyPath),
                LinkSpeedBitsPerSecond = speed,
                Ipv4Address = helper?.Ipv4Address ?? FindAddress(properties, System.Net.Sockets.AddressFamily.InterNetwork),
                Ipv6Address = helper?.Ipv6Address ?? FindAddress(properties, System.Net.Sockets.AddressFamily.InterNetworkV6),
                Gateway = gateway,
                DhcpServer = helper?.DhcpServer,
                DhcpEnabled = properties.DhcpServerAddresses.Count > 0 ? true : null,
                InterfaceMetric = helper is null ? null : (int)helper.Ipv4Metric,
                Ipv4Available = properties.GetIPv4Properties() is not null,
                Ipv6Available = properties.GetIPv6Properties() is not null,
                PhysicalMedium = helper is null ? nic.NetworkInterfaceType.ToString() : MapIfType(helper.IfType),
                DriverProvider = registry?.DriverProvider,
                DriverVersion = registry?.DriverVersion,
                DriverDate = registry?.DriverDate,
                PowerManagementAllowed = registry is null
                    ? null
                    : registry.PnpCapabilities is { } pnp
                        ? (pnp & AdapterRegistry.DisablePowerSavingMask) == 0
                        : true,
                DnsServers = dnsServers
            });
        }

        return result;
    }

    private static int? TryGetIpv4Index(IPInterfaceProperties properties)
    {
        try
        {
            return properties.GetIPv4Properties()?.Index;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static string? FindAddress(IPInterfaceProperties properties, System.Net.Sockets.AddressFamily family) =>
        properties.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == family)?.Address.ToString();

    private static string? FormatMac(PhysicalAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 0 ? null : string.Join(':', bytes.Select(b => b.ToString("X2")));
    }

    /// <summary>USB detection is a naming heuristic. Windows does not expose the bus type through NetworkInterface.</summary>
    private static bool? DetectUsb(string description, string? registryKeyPath)
    {
        if (description.Contains("USB", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (registryKeyPath is not null && registryKeyPath.Contains("usb", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.IsNullOrWhiteSpace(description) ? null : false;
    }

    private static string MapIfType(uint ifType) => ifType switch
    {
        6 => "Ethernet",
        23 => "PPP",
        24 => "Loopback",
        71 => "IEEE 802.11 wireless",
        243 => "WLAN",
        _ => $"IfType {ifType}"
    };
}
