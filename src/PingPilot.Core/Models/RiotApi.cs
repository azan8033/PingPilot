namespace PingPilot.Core.Models;

/// <summary>
/// One regional host of Riot's official developer API. These are the same public endpoints
/// that tracker sites use: Riot publishes them at developer.riotgames.com.
/// </summary>
public sealed record RiotApiRegion
{
    /// <summary>Regional routing value as Riot writes it: na, eu, ap, kr.</summary>
    public string Code { get; init; } = "na";

    public string DisplayName { get; init; } = "North America";

    public string BaseUrl { get; init; } = "https://na.api.riotgames.com";

    public override string ToString() => $"{DisplayName} ({Code})";
}

/// <summary>
/// Data from Riot's official VALORANT API: the live patch, the active act, the number of
/// agents and maps, and the platform incidents Riot reports for the region.
/// Anything Riot does not return stays empty and is shown as unavailable.
/// </summary>
public sealed record RiotApiSnapshot
{
    public RiotApiRegion Region { get; init; } = new();

    public bool Success { get; init; }

    public string? PatchVersion { get; init; }

    public string? ActiveAct { get; init; }

    public int AgentCount { get; init; }

    public int MapCount { get; init; }

    public IReadOnlyList<string> Incidents { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public string Summary
    {
        get
        {
            if (!Success)
            {
                return "Unavailable";
            }

            var parts = new List<string>();
            if (PatchVersion is { Length: > 0 })
            {
                parts.Add($"patch {PatchVersion}");
            }

            if (ActiveAct is { Length: > 0 })
            {
                parts.Add($"act {ActiveAct}");
            }

            if (AgentCount > 0)
            {
                parts.Add($"{AgentCount} agents");
            }

            if (MapCount > 0)
            {
                parts.Add($"{MapCount} maps");
            }

            return parts.Count == 0 ? "Connected, but Riot returned no content values" : string.Join(" · ", parts);
        }
    }
}

/// <summary>Endpoints of Riot's official API that this app calls. Nothing else is requested.</summary>
public static class RiotApiEndpoints
{
    public const string DocumentationUrl = "https://developer.riotgames.com/apis#val-content-v1";
    public const string KeyPageUrl = "https://developer.riotgames.com/";

    public const string ContentPath = "/val/content/v1/contents?locale=en-US";

    public const string PlatformStatusPath = "/val/status/v1/platform-data";
}
