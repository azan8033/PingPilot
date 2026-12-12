namespace PingPilot.Gaming.Riot;

/// <summary>One HTTP answer from Riot. Status 0 means the request never reached Riot.</summary>
public sealed record RiotHttpResponse(int StatusCode, string Body, bool IsSuccess, string? TransportError = null);

/// <summary>
/// Small HTTP client for Riot's official developer API. It sends one GET with the user's own
/// API key in the X-Riot-Token header. No other host is contacted and no data is sent.
/// </summary>
public sealed class RiotApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public RiotApiClient(HttpClient? http = null)
    {
        _ownsHttpClient = http is null;
        _http = http ?? new HttpClient();
        if (_ownsHttpClient)
        {
            _http.Timeout = TimeSpan.FromSeconds(15);
        }
    }

    public async Task<RiotHttpResponse> GetAsync(string url, string apiKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("X-Riot-Token", apiKey);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new RiotHttpResponse((int)response.StatusCode, body, response.IsSuccessStatusCode);
        }
        catch (HttpRequestException ex)
        {
            return new RiotHttpResponse(0, string.Empty, false, ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new RiotHttpResponse(0, string.Empty, false, "timeout");
        }
    }

    /// <summary>A plain sentence for the HTTP status. No invented values.</summary>
    public static string Describe(int statusCode, string? transportError = null) => statusCode switch
    {
        0 when transportError == "timeout" => "Riot did not answer in time. Check the connection, then try again.",
        0 => $"Riot could not be reached: {transportError}",
        200 => "OK",
        400 => "Riot rejected the request as malformed.",
        401 => "Riot rejected the key. A development key from developer.riotgames.com expires after 24 hours; make a new one.",
        403 => "Riot refused this key for VALORANT content. Check that the key is active on your Riot account.",
        404 => "Riot has no such resource for this region.",
        429 => "Riot rate limited the request. Wait a minute, then try again.",
        >= 500 => "Riot's API returned a server error. Try again later.",
        _ => $"Riot returned HTTP {statusCode}."
    };

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }
}
