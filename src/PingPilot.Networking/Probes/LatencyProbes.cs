using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Networking.Probes;

/// <summary>ICMP echo. Windows allows this without elevation. Some hosts and networks block ICMP.</summary>
public sealed class IcmpProbe : ILatencyProbe
{
    private readonly TimeSpan _timeout;

    public IcmpProbe(ProbeTarget target, TimeSpan timeout)
    {
        Target = target;
        _timeout = timeout;
    }

    public ProbeTarget Target { get; }

    public async Task<LatencySample> ProbeAsync(CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_timeout);
            var reply = await ping.SendPingAsync(Target.Host, (int)_timeout.TotalMilliseconds).WaitAsync(timeoutCts.Token).ConfigureAwait(false);

            return reply.Status == IPStatus.Success
                ? LatencySample.Ok(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Icmp, reply.RoundtripTime)
                : LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Icmp, reply.Status.ToString());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Icmp, "timeout");
        }
        catch (PingException ex)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Icmp, ex.InnerException?.Message ?? ex.Message);
        }
    }
}

/// <summary>TCP handshake timing. Works where ICMP is blocked. It measures connection setup, not payload latency.</summary>
public sealed class TcpProbe : ILatencyProbe
{
    private readonly TimeSpan _timeout;

    public TcpProbe(ProbeTarget target, TimeSpan timeout)
    {
        Target = target;
        _timeout = timeout;
    }

    public ProbeTarget Target { get; }

    public async Task<LatencySample> ProbeAsync(CancellationToken cancellationToken)
    {
        var port = Target.Port ?? 443;
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await socket.ConnectAsync(new DnsEndPoint(Target.Host, port), timeoutCts.Token).ConfigureAwait(false);
            stopwatch.Stop();
            return LatencySample.Ok(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Tcp, stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Tcp, "timeout");
        }
        catch (SocketException ex)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Tcp, ex.SocketErrorCode.ToString());
        }
    }
}

/// <summary>HTTP round trip to an explicit URL. Used for "is the web path healthy" checks, never as game latency.</summary>
public sealed class HttpProbe : ILatencyProbe
{
    private readonly HttpClient _client;
    private readonly Uri _uri;
    private readonly TimeSpan _timeout;

    public HttpProbe(ProbeTarget target, HttpClient client, TimeSpan timeout)
    {
        Target = target;
        _client = client;
        _timeout = timeout;
        _uri = new Uri(target.Host.Contains("://", StringComparison.Ordinal) ? target.Host : $"https://{target.Host}");
    }

    public ProbeTarget Target { get; }

    public async Task<LatencySample> ProbeAsync(CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _uri);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            stopwatch.Stop();
            return LatencySample.Ok(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Http, stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Http, "timeout");
        }
        catch (HttpRequestException ex)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Http, ex.Message);
        }
    }
}

/// <summary>
/// Name resolution timing through the Windows resolver cache and the configured DNS servers.
/// Cached answers report near zero, so the diagnostics engine treats this as a lookup indicator only.
/// </summary>
public sealed class SystemDnsProbe : ILatencyProbe
{
    private readonly TimeSpan _timeout;
    private readonly string _host;

    public SystemDnsProbe(ProbeTarget target, TimeSpan timeout)
    {
        Target = target;
        _timeout = timeout;
        _host = target.Host;
    }

    public ProbeTarget Target { get; }

    public async Task<LatencySample> ProbeAsync(CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(_host, timeoutCts.Token).ConfigureAwait(false);
            stopwatch.Stop();
            return addresses.Length > 0
                ? LatencySample.Ok(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Dns, stopwatch.Elapsed.TotalMilliseconds)
                : LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Dns, "no address");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Dns, "timeout");
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return LatencySample.Failed(DateTimeOffset.Now, Target.DisplayName, MeasurementMethod.Dns, ex.Message);
        }
    }
}

public sealed class LatencyProbeFactory : ILatencyProbeFactory
{
    private static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly TimeSpan _timeout;

    public LatencyProbeFactory(TimeSpan? timeout = null)
    {
        _timeout = timeout ?? TimeSpan.FromMilliseconds(1500);
    }

    public ILatencyProbe Create(ProbeTarget target) => target.Method switch
    {
        MeasurementMethod.Tcp => new TcpProbe(target, _timeout),
        MeasurementMethod.Http => new HttpProbe(target, SharedHttpClient, _timeout),
        MeasurementMethod.Dns => new SystemDnsProbe(target, _timeout),
        _ => new IcmpProbe(target, _timeout)
    };
}
