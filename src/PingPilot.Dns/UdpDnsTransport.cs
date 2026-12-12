using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using PingPilot.Core.Models;

namespace PingPilot.Dns;

public interface IDnsTransport
{
    Task<DnsProbeOutcome> QueryAsync(string server, string domain, int timeoutMs, CancellationToken cancellationToken);
}

/// <summary>Direct UDP query to one resolver. Bypasses the Windows cache so measurements are real lookups.</summary>
public sealed class UdpDnsTransport : IDnsTransport
{
    public const int DefaultPort = 53;

    private readonly int _port;

    public UdpDnsTransport(int port = DefaultPort)
    {
        _port = port;
    }

    public async Task<DnsProbeOutcome> QueryAsync(string server, string domain, int timeoutMs, CancellationToken cancellationToken)
    {
        var timestamp = DateTimeOffset.Now;
        if (!IPAddress.TryParse(server, out var address))
        {
            return new DnsProbeOutcome(server, server, domain, null, false, "invalid resolver address", timestamp);
        }

        var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        byte[] query;
        try
        {
            query = DnsMessage.CreateQuery(id, domain);
        }
        catch (ArgumentException ex)
        {
            return new DnsProbeOutcome(server, server, domain, null, false, ex.Message, timestamp);
        }

        using var client = new UdpClient(address.AddressFamily);
        client.Connect(address, _port);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(100, timeoutMs)));
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await client.SendAsync(query, timeoutCts.Token).ConfigureAwait(false);
            var response = await client.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            stopwatch.Stop();

            if (!DnsMessage.TryParseResponse(response.Buffer, out var parsed))
            {
                return new DnsProbeOutcome(server, server, domain, null, false, "malformed response", timestamp);
            }

            if (parsed.Id != id)
            {
                return new DnsProbeOutcome(server, server, domain, null, false, "response id mismatch", timestamp);
            }

            if (!parsed.IsNoError)
            {
                return new DnsProbeOutcome(server, server, domain, null, false, $"rcode {parsed.ResponseCode}", timestamp);
            }

            if (!parsed.HasAnswers)
            {
                return new DnsProbeOutcome(server, server, domain, null, false, "no answer record", timestamp);
            }

            return new DnsProbeOutcome(server, server, domain, stopwatch.Elapsed.TotalMilliseconds, true, null, timestamp);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return new DnsProbeOutcome(server, server, domain, null, false, "timeout", timestamp);
        }
        catch (SocketException ex)
        {
            stopwatch.Stop();
            return new DnsProbeOutcome(server, server, domain, null, false, ex.SocketErrorCode.ToString(), timestamp);
        }
    }
}
