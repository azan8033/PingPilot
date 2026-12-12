using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PingPilot.MobileCore;

/// <summary>One network interface as the phone reports it. Nothing is guessed.</summary>
public sealed record MobileAdapterInfo(
    string Name,
    string Type,
    string State,
    long SpeedBitsPerSecond,
    IReadOnlyList<string> Addresses)
{
    public string SpeedText => SpeedBitsPerSecond <= 0
        ? "speed not reported"
        : $"{Math.Round(SpeedBitsPerSecond / 1_000_000.0)} Mbit/s";

    public string AddressText => Addresses.Count == 0 ? "no address" : string.Join(", ", Addresses);

    public bool IsUp => string.Equals(State, "Up", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads the interfaces of the device with the class that .NET and Android both provide.
/// A phone reports less than a Windows PC: no Wi-Fi signal value without a location permission,
/// so PingPilot does not ask for that permission and does not show a signal value.
/// </summary>
public static class MobileNetworkInfo
{
    public static IReadOnlyList<MobileAdapterInfo> Read()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(ToInfo)
                .OrderByDescending(adapter => adapter.IsUp)
                .ThenBy(adapter => adapter.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return Array.Empty<MobileAdapterInfo>();
        }
    }

    private static MobileAdapterInfo ToInfo(NetworkInterface adapter)
    {
        var addresses = new List<string>();
        try
        {
            foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
            {
                var address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork && address.AddressFamily != AddressFamily.InterNetworkV6)
                {
                    continue;
                }

                if (address.IsIPv6LinkLocal)
                {
                    continue;
                }

                var text = address.ToString();
                if (!addresses.Contains(text))
                {
                    addresses.Add(text);
                }
            }
        }
        catch (NetworkInformationException)
        {
            // The adapter changed while it was read. Show the adapter without addresses.
        }

        return new MobileAdapterInfo(
            adapter.Name,
            Describe(adapter.NetworkInterfaceType),
            adapter.OperationalStatus.ToString(),
            adapter.Speed,
            addresses);
    }

    private static string Describe(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "Ethernet",
        NetworkInterfaceType.Ppp => "Mobile data",
        NetworkInterfaceType.Tunnel => "Tunnel",
        _ => type.ToString()
    };
}
