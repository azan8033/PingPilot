using System.Net;
using System.Net.Http;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.Gaming.Riot;
using Xunit;

namespace PingPilot.UnitTests;

public class RiotApiParserTests
{
    private const string ContentJson = """
    {
      "type": "act",
      "version": "10.09.00.4567890",
      "characters": [ { "id": "a" }, { "id": "b" }, { "id": "c" } ],
      "maps": [ { "id": "m1" }, { "id": "m2" } ],
      "acts": [
        { "id": "old", "name": "Episode 9 Act III", "isActive": false },
        { "id": "now", "name": "Episode 10 Act I", "isActive": true }
      ]
    }
    """;

    [Fact]
    public void ContentValuesAreRead()
    {
        var info = RiotApiParser.ParseContent(ContentJson);

        Assert.Equal("10.09.00.4567890", info.PatchVersion);
        Assert.Equal("Episode 10 Act I", info.ActiveAct);
        Assert.Equal(3, info.AgentCount);
        Assert.Equal(2, info.MapCount);
    }

    [Fact]
    public void BrokenJsonGivesEmptyValues()
    {
        var info = RiotApiParser.ParseContent("{not json");

        Assert.Null(info.PatchVersion);
        Assert.Null(info.ActiveAct);
        Assert.Equal(0, info.AgentCount);
        Assert.Equal(0, info.MapCount);
    }

    [Fact]
    public void StatusIncidentsAreRead()
    {
        const string json = """
        {
          "id": "na",
          "maintenance": { "maintenance_status": "scheduled" },
          "incidents": [
            {
              "incident_severity": "warning",
              "titles": [ { "locale": "en_US", "content": "Queue delays in ranked" } ]
            }
          ]
        }
        """;

        var lines = RiotApiParser.ParseStatus(json);

        Assert.Contains(lines, line => line.Contains("scheduled", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(lines, line => line.Contains("Queue delays in ranked", StringComparison.Ordinal));
    }

    [Fact]
    public void StatusWithoutIncidentsGivesNoLines()
    {
        Assert.Empty(RiotApiParser.ParseStatus("""{"id":"na","incidents":[]}"""));
        Assert.Empty(RiotApiParser.ParseStatus(string.Empty));
    }
}

public class RiotRegionCatalogTests
{
    [Fact]
    public void FourRiotRegionalHostsExist()
    {
        Assert.Equal(4, RiotRegionCatalog.All.Count);
        Assert.All(RiotRegionCatalog.All, region => Assert.StartsWith("https://", region.BaseUrl));
        Assert.All(RiotRegionCatalog.All, region => Assert.EndsWith("api.riotgames.com", region.BaseUrl));
    }

    [Fact]
    public void UnknownCodeFallsBackToTheFirstRegion()
    {
        Assert.Equal("na", RiotRegionCatalog.ForCode("xx").Code);
        Assert.Equal("eu", RiotRegionCatalog.ForCode("EU").Code);
    }
}

public class RiotApiServiceTests
{
    [Theory]
    [InlineData("RGAPI-12345678-1234-1234-1234-123456789012", true)]
    [InlineData("rgapi-12345678-1234-1234-1234-123456789012", true)]
    [InlineData("not-a-key", false)]
    [InlineData("RGAPI-short", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void KeyFormatIsChecked(string? key, bool expected)
    {
        Assert.Equal(expected, RiotApiService.LooksLikeRiotKey(key));
    }

    [Fact]
    public async Task MissingKeySendsNoRequestAndSaysWhereToGetOne()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "{}");
        using var client = new RiotApiClient(new HttpClient(handler));
        var service = new RiotApiService(new FakeSettingsStore(), client);

        var snapshot = await service.LoadAsync(RiotRegionCatalog.ForCode("na"), CancellationToken.None);

        Assert.False(snapshot.Success);
        Assert.Equal("Unavailable", snapshot.Summary);
        Assert.Empty(handler.Requests);
        Assert.Contains(snapshot.Notes, note => note.Contains("developer.riotgames.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ContentAndStatusAreReadWithTwoRequestsOnly()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, ContentJson);
        using var client = new RiotApiClient(new HttpClient(handler));
        var store = new FakeSettingsStore();
        store.Current = store.Current with { RiotApiKey = "RGAPI-12345678-1234-1234-1234-123456789012" };
        var service = new RiotApiService(store, client);

        var snapshot = await service.LoadAsync(RiotRegionCatalog.ForCode("eu"), CancellationToken.None);

        Assert.True(snapshot.Success);
        Assert.Equal("10.09.00.4567890", snapshot.PatchVersion);
        Assert.Equal("Episode 10 Act I", snapshot.ActiveAct);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, url => Assert.StartsWith("https://eu.api.riotgames.com/val/", url));
        Assert.All(handler.Requests, url =>
            Assert.True(url.Contains("/val/content/v1/contents", StringComparison.Ordinal)
                        || url.Contains("/val/status/v1/platform-data", StringComparison.Ordinal)));
        Assert.Contains(snapshot.Notes, note => note.Contains("official API", StringComparison.Ordinal));
        Assert.Contains(snapshot.Notes, note => note.Contains("PUUID", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RejectedKeyIsExplainedAndNotHidden()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized, """{"status":{"message":"Forbidden"}}""");
        using var client = new RiotApiClient(new HttpClient(handler));
        var store = new FakeSettingsStore();
        store.Current = store.Current with { RiotApiKey = "RGAPI-12345678-1234-1234-1234-123456789012" };
        var service = new RiotApiService(store, client);

        var snapshot = await service.LoadAsync(RiotRegionCatalog.ForCode("na"), CancellationToken.None);

        Assert.False(snapshot.Success);
        Assert.Null(snapshot.PatchVersion);
        Assert.Contains(snapshot.Notes, note => note.Contains("24 hours", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RateLimitIsReported()
    {
        var handler = new RecordingHandler(HttpStatusCode.TooManyRequests, "{}");
        using var client = new RiotApiClient(new HttpClient(handler));
        var store = new FakeSettingsStore();
        store.Current = store.Current with { RiotApiKey = "RGAPI-12345678-1234-1234-1234-123456789012" };
        var service = new RiotApiService(store, client);

        var snapshot = await service.LoadAsync(RiotRegionCatalog.ForCode("ap"), CancellationToken.None);

        Assert.False(snapshot.Success);
        Assert.Contains(snapshot.Notes, note => note.Contains("rate limited", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task KeyIsSavedAndRemoved()
    {
        var store = new FakeSettingsStore();
        var service = new RiotApiService(store, new RiotApiClient(new HttpClient(new RecordingHandler(HttpStatusCode.OK, "{}"))));

        await service.SetKeyAsync("RGAPI-12345678-1234-1234-1234-123456789012", CancellationToken.None);

        Assert.True(service.HasKey);
        Assert.Contains("9012", service.KeyHint ?? string.Empty);

        await service.ClearKeyAsync(CancellationToken.None);

        Assert.False(service.HasKey);
        Assert.Equal(string.Empty, store.Current.RiotApiKey);
    }

    [Fact]
    public async Task BadKeyIsRejectedBeforeItIsSaved()
    {
        var store = new FakeSettingsStore();
        var service = new RiotApiService(store, new RiotApiClient(new HttpClient(new RecordingHandler(HttpStatusCode.OK, "{}"))));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SetKeyAsync("hello", CancellationToken.None));

        Assert.False(service.HasKey);
    }

    private const string ContentJson = RiotApiParserTestsContent.Json;

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public RecordingHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        public List<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri?.ToString() ?? string.Empty);
            Assert.Equal("RGAPI-12345678-1234-1234-1234-123456789012", request.Headers.TryGetValues("X-Riot-Token", out var values) ? values.First() : null);

            return Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body)
            });
        }
    }
}

internal static class RiotApiParserTestsContent
{
    public const string Json = """
    {
      "type": "act",
      "version": "10.09.00.4567890",
      "characters": [ { "id": "a" }, { "id": "b" }, { "id": "c" } ],
      "maps": [ { "id": "m1" }, { "id": "m2" } ],
      "acts": [
        { "id": "old", "name": "Episode 9 Act III", "isActive": false },
        { "id": "now", "name": "Episode 10 Act I", "isActive": true }
      ]
    }
    """;
}

internal sealed class FakeSettingsStore : ISettingsStore
{
    public AppSettings Current { get; set; } = AppSettings.Default;

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Current);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Current = settings;
        return Task.CompletedTask;
    }
}
