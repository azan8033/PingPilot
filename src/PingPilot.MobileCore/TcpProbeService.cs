using System.Diagnostics;
using System.Net.Sockets;
using PingPilot.Core.Models;

namespace PingPilot.MobileCore;

/// <summary>A host that is measured with a TCP connect. The port is part of the result.</summary>
public sealed record MobileProbeTarget(string DisplayName, string Host, int Port)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Targets for the mobile app. Three public anycast addresses and Riot's own developer API host.
/// A TCP connect is used because a normal phone app is not allowed to send ICMP echo requests.
/// </summary>
public static class MobileProbeCatalog
{
    public static IReadOnlyList<MobileProbeTarget> All { get; } = new[]
    {
        new MobileProbeTarget("Cloudflare 1.1.1.1", "1.1.1.1", 443),
        new MobileProbeTarget("Google 8.8.8.8", "8.8.8.8", 443),
        new MobileProbeTarget("Quad9 9.9.9.9", "9.9.9.9", 443),
        new MobileProbeTarget("Riot developer API", "developer.riotgames.com", 443)
    };
}

/// <summary>
/// Measures the time a TCP connection needs. The number is the real time from the first
/// SYN packet to the completed handshake on this device, and it includes the phone's radio.
/// </summary>
public sealed class TcpProbeService
{
    private readonly Func<string, int, CancellationToken, Task>? _connect;

    /// <param name="connect">Test hook. The app uses the real TCP stack.</param>
    public TcpProbeService(Func<string, int, CancellationToken, Task>? connect = null)
    {
        _connect = connect;
    }

    public async Task<LatencySnapshot> MeasureAsync(
        MobileProbeTarget target,
        int samples,
        int timeoutMs,
        int intervalMs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        samples = Math.Clamp(samples, 1, 60);
        timeoutMs = Math.Clamp(timeoutMs, 250, 10_000);
        intervalMs = Math.Clamp(intervalMs, 0, 2_000);

        var startedAt = DateTimeOffset.Now;
        var list = new List<LatencySample>(samples);

        for (var i = 0; i < samples; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            list.Add(await MeasureOnceAsync(target, timeoutMs, cancellationToken).ConfigureAwait(false));

            if (i < samples - 1 && intervalMs > 0)
            {
                await Task.Delay(intervalMs, cancellationToken).ConfigureAwait(false);
            }
        }

        return new LatencySnapshot(list, LatencyStatistics.Compute(list), startedAt, DateTimeOffset.Now);
    }

    private async Task<LatencySample> MeasureOnceAsync(MobileProbeTarget target, int timeoutMs, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);

            if (_connect is not null)
            {
                await _connect(target.Host, target.Port, timeout.Token).ConfigureAwait(false);
            }
            else
            {
                using var client = new TcpClient();
                await client.ConnectAsync(target.Host, target.Port, timeout.Token).ConfigureAwait(false);
            }

            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            return LatencySample.Ok(DateTimeOffset.Now, target.DisplayName, MeasurementMethod.Tcp, Math.Round(elapsed, 2));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return LatencySample.Failed(DateTimeOffset.Now, target.DisplayName, MeasurementMethod.Tcp, "timeout");
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, target.DisplayName, MeasurementMethod.Tcp, ex.Message);
        }
    }

    /// <summary>Time the device resolver needs for one name. This is not a DNS server benchmark.</summary>
    public static async Task<DnsLookupResult> ResolveAsync(string host, int timeoutMs, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Math.Clamp(timeoutMs, 250, 10_000));

            var addresses = await System.Net.Dns.GetHostAddressesAsync(host, timeout.Token).ConfigureAwait(false);
            var elapsed = Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 2);
            return new DnsLookupResult(host, elapsed, addresses.Select(a => a.ToString()).ToList(), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new DnsLookupResult(host, null, Array.Empty<string>(), "timeout");
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return new DnsLookupResult(host, null, Array.Empty<string>(), ex.Message);
        }
    }
}

public sealed record DnsLookupResult(string Host, double? ElapsedMs, IReadOnlyList<string> Addresses, string? Error)
{
    public bool Success => ElapsedMs is not null;

    public string Summary => Success
        ? $"{Host}: {ElapsedMs:0.0} ms, {Addresses.Count} address(es)"
        : $"{Host}: no answer ({Error})";
}
