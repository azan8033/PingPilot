using PingPilot.Core.Models;

namespace PingPilot.Core;

/// <summary>Chooses the adapter the dashboard should show. Wireless with a gateway wins, then any up link.</summary>
public static class AdapterSelector
{
    public static NetworkAdapterInfo? SelectActive(IReadOnlyList<NetworkAdapterInfo> adapters) =>
        adapters.Where(a => a.IsConnected && a.IsWireless).OrderByDescending(a => a.LinkSpeedBitsPerSecond ?? 0).FirstOrDefault()
        ?? adapters.Where(a => a.IsConnected && !string.IsNullOrEmpty(a.Gateway)).OrderByDescending(a => a.LinkSpeedBitsPerSecond ?? 0).FirstOrDefault()
        ?? adapters.FirstOrDefault(a => a.IsConnected);

    public static IReadOnlyList<string> GatewayCandidates(NetworkAdapterInfo? adapter)
    {
        if (adapter?.Gateway is { Length: > 0 } gateway)
        {
            return new[] { gateway };
        }

        return Array.Empty<string>();
    }
}
