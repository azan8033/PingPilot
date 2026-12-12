using PingPilot.Core.Models;

namespace PingPilot.Gaming.Riot;

/// <summary>
/// Regional hosts of Riot's official developer API. Riot publishes exactly these routing
/// values for the VALORANT endpoints; PingPilot adds none of its own.
/// </summary>
public static class RiotRegionCatalog
{
    public static IReadOnlyList<RiotApiRegion> All { get; } = new[]
    {
        new RiotApiRegion { Code = "na", DisplayName = "North America", BaseUrl = "https://na.api.riotgames.com" },
        new RiotApiRegion { Code = "eu", DisplayName = "Europe", BaseUrl = "https://eu.api.riotgames.com" },
        new RiotApiRegion { Code = "ap", DisplayName = "Asia Pacific", BaseUrl = "https://ap.api.riotgames.com" },
        new RiotApiRegion { Code = "kr", DisplayName = "Korea", BaseUrl = "https://kr.api.riotgames.com" }
    };

    public static RiotApiRegion ForCode(string? code) =>
        All.FirstOrDefault(region => string.Equals(region.Code, code, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}
