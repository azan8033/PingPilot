using System.Net;
using System.Net.Sockets;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;
using PingPilot.MobileCore;
using Xunit;

namespace PingPilot.UnitTests;

public sealed class TcpProbeTests
{
    [Fact]
    public async Task Measures_a_real_loopback_connection()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var acceptor = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                }
                catch
                {
                    return;
                }
            }
        });

        try
        {
            var service = new TcpProbeService();
            var target = new MobileProbeTarget("loopback", "127.0.0.1", port);

            var snapshot = await service.MeasureAsync(target, 3, 2000, 0, stop.Token);

            Assert.Equal(3, snapshot.Samples.Count);
            Assert.Equal(3, snapshot.Statistics.Received);
            Assert.Equal(0, snapshot.Statistics.LossPercent);
            Assert.True(snapshot.Statistics.AverageMs >= 0);
            Assert.All(snapshot.Samples, sample => Assert.Equal(MeasurementMethod.Tcp, sample.Method));
        }
        finally
        {
            stop.Cancel();
            listener.Stop();
            await acceptor;
        }
    }

    [Fact]
    public async Task Reports_loss_when_the_connection_is_refused()
    {
        var service = new TcpProbeService((_, _, _) =>
            throw new SocketException((int)SocketError.ConnectionRefused));

        var snapshot = await service.MeasureAsync(new MobileProbeTarget("closed", "127.0.0.1", 1), 2, 500, 0, CancellationToken.None);

        Assert.Equal(2, snapshot.Samples.Count);
        Assert.Equal(0, snapshot.Statistics.Received);
        Assert.Equal(100, snapshot.Statistics.LossPercent);
        Assert.All(snapshot.Samples, sample => Assert.False(sample.Success));
        Assert.Contains(snapshot.Samples, sample => sample.Error is { Length: > 0 });
    }

    [Fact]
    public async Task Reports_a_timeout_when_the_connection_does_not_answer()
    {
        var service = new TcpProbeService(async (_, _, token) =>
            await Task.Delay(Timeout.Infinite, token));

        var snapshot = await service.MeasureAsync(new MobileProbeTarget("slow", "192.0.2.1", 443), 1, 250, 0, CancellationToken.None);

        var sample = Assert.Single(snapshot.Samples);
        Assert.False(sample.Success);
        Assert.Equal("timeout", sample.Error);
    }

    [Fact]
    public async Task Clamps_the_sample_count_to_a_safe_range()
    {
        var calls = 0;
        var service = new TcpProbeService((_, _, _) =>
        {
            calls++;
            return Task.CompletedTask;
        });

        await service.MeasureAsync(new MobileProbeTarget("fake", "127.0.0.1", 443), 0, 500, 0, CancellationToken.None);

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Target_catalog_holds_four_real_hosts()
    {
        Assert.Equal(4, MobileProbeCatalog.All.Count);
        Assert.Contains(MobileProbeCatalog.All, target => target.Host == "1.1.1.1" && target.Port == 443);
        Assert.Contains(MobileProbeCatalog.All, target => target.Host == "developer.riotgames.com");
        Assert.All(MobileProbeCatalog.All, target => Assert.True(target.Port > 0));
    }
}

public sealed class MobileNetworkInfoTests
{
    [Fact]
    public void Read_returns_no_loopback_adapter()
    {
        var adapters = MobileNetworkInfo.Read();

        Assert.DoesNotContain(adapters, adapter => adapter.Type == "Loopback");
        Assert.All(adapters, adapter => Assert.False(string.IsNullOrWhiteSpace(adapter.Name)));
    }
}

public sealed class MobileSettingsStoreTests
{
    private sealed class MemorySecretStore : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

        public Task<string?> GetAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult(Values.TryGetValue(name, out var value) ? value : null);

        public Task SetAsync(string name, string value, CancellationToken cancellationToken)
        {
            Values[name] = value;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string name, CancellationToken cancellationToken)
        {
            Values.Remove(name);
            return Task.CompletedTask;
        }
    }

    private const string Key = "RGAPI-12345678-abcd-efgh-ijkl-1234567890ab";

    private static (MobileSettingsStore Store, MemorySecretStore Secrets, string Path) Create()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pingpilot-mobile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, "settings.json");
        var secrets = new MemorySecretStore();
        return (new MobileSettingsStore(path, secrets), secrets, path);
    }

    [Fact]
    public async Task Keeps_the_riot_key_out_of_the_settings_file()
    {
        var (store, secrets, path) = Create();
        try
        {
            await store.SaveAsync(AppSettings.Default with { RiotApiKey = Key, RiotRegionCode = "eu" }, CancellationToken.None);

            var text = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("RGAPI-", text);
            Assert.Contains("\"riotRegionCode\": \"eu\"", text);
            Assert.Equal(Key, secrets.Values[MobileSettingsStore.RiotKeySecretName]);

            var loaded = await store.LoadAsync(CancellationToken.None);
            Assert.Equal(Key, loaded.RiotApiKey);
            Assert.Equal("eu", loaded.RiotRegionCode);
        }
        finally
        {
            Directory.Delete(System.IO.Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public async Task Drops_an_invalid_key_and_region()
    {
        var (store, secrets, path) = Create();
        try
        {
            await store.SaveAsync(AppSettings.Default with { RiotApiKey = "not-a-key", RiotRegionCode = "xx" }, CancellationToken.None);

            Assert.False(secrets.Values.ContainsKey(MobileSettingsStore.RiotKeySecretName));
            Assert.Equal("na", store.Current.RiotRegionCode);
            Assert.Equal(string.Empty, store.Current.RiotApiKey);
            Assert.True(File.Exists(path));
        }
        finally
        {
            Directory.Delete(System.IO.Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public async Task Clear_removes_the_saved_key()
    {
        var (store, secrets, path) = Create();
        try
        {
            await store.SaveAsync(AppSettings.Default with { RiotApiKey = Key }, CancellationToken.None);
            await store.SaveAsync(store.Current with { RiotApiKey = string.Empty }, CancellationToken.None);

            Assert.False(secrets.Values.ContainsKey(MobileSettingsStore.RiotKeySecretName));
            Assert.Equal(string.Empty, store.Current.RiotApiKey);
        }
        finally
        {
            Directory.Delete(System.IO.Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void Looks_like_riot_key_matches_the_windows_check()
    {
        Assert.True(PingPilot.Gaming.Riot.RiotApiService.LooksLikeRiotKey(Key));
        Assert.False(PingPilot.Gaming.Riot.RiotApiService.LooksLikeRiotKey("RGAPI-"));
        Assert.False(PingPilot.Gaming.Riot.RiotApiService.LooksLikeRiotKey(null));
    }
}
