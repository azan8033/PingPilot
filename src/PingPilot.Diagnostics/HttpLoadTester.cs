using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Diagnostics;

/// <summary>
/// Capped HTTP load generator used by the bufferbloat and bandwidth tests. Every transfer has a
/// hard byte or time limit and stops immediately on cancellation.
/// </summary>
public sealed class HttpLoadTester : ILoadTester
{
    public const string DefaultDownloadUrl = "https://speed.cloudflare.com/__down";
    public const string DefaultUploadUrl = "https://speed.cloudflare.com/__up";

    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(8)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly HttpClient _client;
    private readonly IClock _clock;
    private readonly ILogger<HttpLoadTester> _logger;

    public HttpLoadTester(HttpClient? client = null, IClock? clock = null, ILogger<HttpLoadTester>? logger = null)
    {
        _client = client ?? SharedClient;
        _clock = clock ?? SystemClock.Instance;
        _logger = logger ?? NullLogger<HttpLoadTester>.Instance;
    }

    /// <summary>Runs a capped download for the given duration and returns the received byte count.</summary>
    public async Task<long> RunDownloadLoadAsync(string? url, double capMbps, TimeSpan duration, CancellationToken cancellationToken)
    {
        var bytesPerSecond = Math.Max(64_000, capMbps * 1_000_000 / 8);
        var maxBytes = Math.Max(256_000, (long)(bytesPerSecond * duration.TotalSeconds * 1.25));
        var endpoint = $"{url ?? DefaultDownloadUrl}?bytes={maxBytes}";

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[64 * 1024];
        var stopwatch = Stopwatch.StartNew();
        long total = 0;

        while (stopwatch.Elapsed < duration && !cancellationToken.IsCancellationRequested)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
            await ThrottleAsync(total, stopwatch.Elapsed, bytesPerSecond, cancellationToken).ConfigureAwait(false);
        }

        return total;
    }

    /// <summary>Runs a capped upload for the given duration and returns the sent byte count.</summary>
    public async Task<long> RunUploadLoadAsync(string? url, double capMbps, TimeSpan duration, CancellationToken cancellationToken)
    {
        var bytesPerSecond = Math.Max(64_000, capMbps * 1_000_000 / 8);
        var totalBytes = Math.Max(128_000, (long)(bytesPerSecond * duration.TotalSeconds));
        var endpoint = url ?? DefaultUploadUrl;

        using var content = new StreamContent(new ThrottledZeroStream(totalBytes, bytesPerSecond, _clock));
        content.Headers.ContentLength = totalBytes;

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return totalBytes;
    }

    public async Task<BandwidthResult> MeasureDownloadAsync(string? url, double capMbps, CancellationToken cancellationToken)
    {
        var duration = TimeSpan.FromSeconds(8);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var bytes = await RunDownloadLoadAsync(url, capMbps, duration, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            var mbps = bytes * 8 / 1_000_000.0 / Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
            return new BandwidthResult
            {
                Success = bytes > 0,
                MegabitsPerSecond = bytes > 0 ? Math.Round(mbps, 2) : null,
                BytesTransferred = bytes,
                Duration = stopwatch.Elapsed,
                Method = "HTTP GET (capped)",
                Endpoint = url ?? DefaultDownloadUrl,
                Error = bytes > 0 ? null : "No data received."
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "Download measurement failed");
            return BandwidthResult.Fail(ex.Message, "HTTP GET (capped)");
        }
    }

    public async Task<BandwidthResult> MeasureUploadAsync(string? url, double capMbps, CancellationToken cancellationToken)
    {
        var duration = TimeSpan.FromSeconds(6);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var bytes = await RunUploadLoadAsync(url, Math.Min(capMbps, 50), duration, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            var mbps = bytes * 8 / 1_000_000.0 / Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
            return new BandwidthResult
            {
                Success = bytes > 0,
                MegabitsPerSecond = bytes > 0 ? Math.Round(mbps, 2) : null,
                BytesTransferred = bytes,
                Duration = stopwatch.Elapsed,
                Method = "HTTP POST (capped)",
                Endpoint = url ?? DefaultUploadUrl
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "Upload measurement failed");
            return BandwidthResult.Fail(ex.Message, "HTTP POST (capped)");
        }
    }

    private async Task ThrottleAsync(long bytesSent, TimeSpan elapsed, double bytesPerSecond, CancellationToken cancellationToken)
    {
        var allowed = bytesPerSecond * elapsed.TotalSeconds;
        if (bytesSent <= allowed)
        {
            return;
        }

        var delayMs = (bytesSent - allowed) / bytesPerSecond * 1000;
        if (delayMs >= 1)
        {
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Produces zero bytes at a capped rate so the upload link stays busy but never floods.</summary>
    private sealed class ThrottledZeroStream : Stream
    {
        private readonly long _totalBytes;
        private readonly double _bytesPerSecond;
        private readonly IClock _clock;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private long _written;

        public ThrottledZeroStream(long totalBytes, double bytesPerSecond, IClock clock)
        {
            _totalBytes = totalBytes;
            _bytesPerSecond = bytesPerSecond;
            _clock = clock;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _totalBytes;

        public override long Position
        {
            get => _written;
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_written >= _totalBytes)
            {
                return 0;
            }

            var allowed = _bytesPerSecond * _stopwatch.Elapsed.TotalSeconds;
            if (_written > allowed)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds((_written - allowed) / _bytesPerSecond * 1000), cancellationToken).ConfigureAwait(false);
            }

            var count = (int)Math.Min(buffer.Length, _totalBytes - _written);
            buffer.Span[..count].Clear();
            _written += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
