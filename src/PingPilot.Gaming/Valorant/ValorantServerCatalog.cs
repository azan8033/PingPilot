using PingPilot.Core.Models;

namespace PingPilot.Gaming.Valorant;

/// <summary>
/// Server addresses taken from Riot's own VALORANT tracert guide. Riot publishes these
/// addresses so players can measure the route to Riot's network. PingPilot adds no address
/// of its own and never scans for hidden servers.
/// </summary>
public static class ValorantServerCatalog
{
    public const string SourceUrl =
        "https://support-valorant.riotgames.com/hc/en-us/articles/360047225674-How-to-Use-Tracert-to-Obtain-Network-Logs";

    public static IReadOnlyList<ValorantServerEndpoint> All { get; } = new[]
    {
        new ValorantServerEndpoint { Region = "Asia Pacific", RegionCode = "ap", Host = "43.229.65.1" },
        new ValorantServerEndpoint { Region = "Asia Pacific", RegionCode = "ap", Host = "151.106.248.1", Note = "Singapore" },
        new ValorantServerEndpoint { Region = "Korea", RegionCode = "kr", Host = "103.219.128.1" },
        new ValorantServerEndpoint { Region = "Europe", RegionCode = "eu", Host = "162.249.72.1" },
        new ValorantServerEndpoint { Region = "Europe", RegionCode = "eu", Host = "13.248.220.97", Note = "Eastern Russia" },
        new ValorantServerEndpoint { Region = "Europe", RegionCode = "eu", Host = "76.223.72.224", Note = "Eastern Russia" },
        new ValorantServerEndpoint { Region = "North America", RegionCode = "na", Host = "192.207.0.1", Note = "including Mexico" },
        new ValorantServerEndpoint { Region = "Latin America", RegionCode = "latam", Host = "151.106.249.1", Note = "Chile" },
        new ValorantServerEndpoint { Region = "Brazil", RegionCode = "br", Host = "45.7.37.1" },
        new ValorantServerEndpoint { Region = "Middle East", RegionCode = string.Empty, Host = "99.83.199.240", Note = "Bahrain" },
        new ValorantServerEndpoint { Region = "Middle East", RegionCode = string.Empty, Host = "75.2.105.73", Note = "Bahrain" },
        new ValorantServerEndpoint { Region = "India", RegionCode = string.Empty, Host = "75.2.66.166", Note = "Mumbai" },
        new ValorantServerEndpoint { Region = "India", RegionCode = string.Empty, Host = "99.83.136.104", Note = "Mumbai" }
    };

    /// <summary>Addresses for one region code as VALORANT writes it in the log. Unknown codes return the full list.</summary>
    public static IReadOnlyList<ValorantServerEndpoint> ForRegion(string? regionCode)
    {
        if (string.IsNullOrWhiteSpace(regionCode))
        {
            return All;
        }

        var code = regionCode.Trim().ToLowerInvariant();
        if (code == "pbe")
        {
            code = "na";
        }

        var matches = All.Where(server => server.RegionCode == code).ToList();
        return matches.Count > 0 ? matches : All;
    }
}
