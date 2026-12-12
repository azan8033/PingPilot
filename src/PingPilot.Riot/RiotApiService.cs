using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Gaming.Riot;

/// <summary>
/// Reads Riot's official VALORANT API with the user's own key. This is the same public API
/// that tracker sites use. PingPilot asks for content (patch, act, agents, maps) and platform
/// status only: no player name, no PUUID, no match history and no account data.
/// </summary>
public sealed class RiotApiService : IRiotApiService, IDisposable
{
    private readonly ISettingsStore _settings;
    private readonly RiotApiClient _client;
    private readonly ILogger<RiotApiService> _logger;

    public RiotApiService(ISettingsStore settings, RiotApiClient? client = null, ILogger<RiotApiService>? logger = null)
    {
        _settings = settings;
        _client = client ?? new RiotApiClient();
        _logger = logger ?? NullLogger<RiotApiService>.Instance;
    }

    public IReadOnlyList<RiotApiRegion> Regions => RiotRegionCatalog.All;

    public bool HasKey => !string.IsNullOrWhiteSpace(_settings.Current.RiotApiKey);

    public string? KeyHint
    {
        get
        {
            var key = _settings.Current.RiotApiKey;
            if (string.IsNullOrWhiteSpace(key))
            {
                return null;
            }

            return key.Length <= 4 ? "saved" : $"saved, ends with {key[^4..]}";
        }
    }

    /// <summary>Minimum length of a Riot key. Both development and production keys are longer.</summary>
    public const int MinKeyLength = 20;

    public static bool LooksLikeRiotKey(string? key) =>
        !string.IsNullOrWhiteSpace(key)
        && key.StartsWith("RGAPI-", StringComparison.OrdinalIgnoreCase)
        && key.Length >= MinKeyLength
        && key.Length <= 128
        && key.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');

    public async Task SetKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        var key = apiKey?.Trim() ?? string.Empty;
        if (!LooksLikeRiotKey(key))
        {
            throw new ArgumentException("A Riot API key starts with RGAPI- and is at least 20 characters long.", nameof(apiKey));
        }

        await _settings.SaveAsync(_settings.Current with { RiotApiKey = key }, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Riot API key saved locally");
    }

    public async Task ClearKeyAsync(CancellationToken cancellationToken)
    {
        await _settings.SaveAsync(_settings.Current with { RiotApiKey = string.Empty }, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Riot API key removed");
    }

    public async Task<RiotApiSnapshot> LoadAsync(RiotApiRegion region, CancellationToken cancellationToken)
    {
        region ??= RiotRegionCatalog.All[0];
        var key = _settings.Current.RiotApiKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            return new RiotApiSnapshot
            {
                Region = region,
                Notes = new[]
                {
                    "No Riot API key is saved. Make a free key on developer.riotgames.com with your Riot account, then paste it here.",
                    "PingPilot calls Riot only with your key and only on this PC."
                }
            };
        }

        var notes = new List<string>();
        var contentResponse = await _client
            .GetAsync(region.BaseUrl + RiotApiEndpoints.ContentPath, key, cancellationToken)
            .ConfigureAwait(false);

        if (!contentResponse.IsSuccess)
        {
            notes.Add(RiotApiClient.Describe(contentResponse.StatusCode, contentResponse.TransportError));
            return new RiotApiSnapshot { Region = region, Notes = notes };
        }

        var content = RiotApiParser.ParseContent(contentResponse.Body);

        // Status is a second call. A failure here does not hide the content values.
        var incidents = new List<string>();
        var statusResponse = await _client
            .GetAsync(region.BaseUrl + RiotApiEndpoints.PlatformStatusPath, key, cancellationToken)
            .ConfigureAwait(false);

        if (statusResponse.IsSuccess)
        {
            incidents.AddRange(RiotApiParser.ParseStatus(statusResponse.Body));
        }
        else
        {
            notes.Add("Platform status: " + RiotApiClient.Describe(statusResponse.StatusCode, statusResponse.TransportError));
        }

        if (incidents.Count == 0 && statusResponse.IsSuccess)
        {
            incidents.Add("No incident reported by Riot for this region.");
        }

        notes.Add("Values come from Riot's official API, the same public API that tracker sites use. Nothing is estimated.");
        notes.Add("PingPilot asks for content and platform status only. It does not request your Riot ID, PUUID, match history or any account data.");

        _logger.LogInformation(
            "Riot API content for {Region}: patch {Patch}, act {Act}, {Agents} agents, {Maps} maps",
            region.Code, content.PatchVersion, content.ActiveAct, content.AgentCount, content.MapCount);

        return new RiotApiSnapshot
        {
            Region = region,
            Success = true,
            PatchVersion = content.PatchVersion,
            ActiveAct = content.ActiveAct,
            AgentCount = content.AgentCount,
            MapCount = content.MapCount,
            Incidents = incidents,
            Notes = notes
        };
    }

    public void Dispose() => _client.Dispose();
}
