using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Dns;

/// <summary>
/// Benchmarks DNS resolvers with repeated lookups of several domains. A resolver is never chosen
/// from one measurement: every result carries the query count and the reliability.
/// </summary>
public sealed class DnsBenchmarkService : IDnsBenchmarkService
{
    private readonly IDnsTransport _transport;
    private readonly ILogger<DnsBenchmarkService> _logger;

    public DnsBenchmarkService(IDnsTransport? transport = null, ILogger<DnsBenchmarkService>? logger = null)
    {
        _transport = transport ?? new UdpDnsTransport();
        _logger = logger ?? NullLogger<DnsBenchmarkService>.Instance;
    }

    public async Task<DnsBenchmarkReport> RunAsync(DnsBenchmarkOptions options, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.Now;
        var resolvers = (options.Resolvers ?? DnsDefaults.PublicResolvers)
            .Where(r => r.Servers.Count > 0)
            .ToList();
        var domains = options.Domains.Count > 0 ? options.Domains : DnsDefaults.TestDomains;
        var rounds = Math.Clamp(options.Rounds, 1, 10);

        var outcomes = new Dictionary<string, List<DnsProbeOutcome>>(StringComparer.OrdinalIgnoreCase);
        foreach (var resolver in resolvers)
        {
            outcomes[resolver.Name] = new List<DnsProbeOutcome>();
        }

        for (var round = 1; round <= rounds; round++)
        {
            foreach (var domain in domains)
            {
                foreach (var resolver in resolvers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report($"Round {round}/{rounds}: {domain} via {resolver.Name}");

                    var outcome = await QueryResolverAsync(resolver, domain, options.TimeoutMs, cancellationToken).ConfigureAwait(false);
                    outcomes[resolver.Name].Add(outcome);
                }
            }
        }

        var results = new List<DnsResolverResult>();
        foreach (var resolver in resolvers)
        {
            results.Add(BuildResult(resolver, outcomes[resolver.Name]));
        }

        var ranked = results
            .OrderByDescending(r => r.HasData)
            .ThenBy(r => r.Score)
            .ToList();

        for (var i = 0; i < ranked.Count; i++)
        {
            ranked[i] = ranked[i] with { Rank = ranked[i].HasData ? i + 1 : 0 };
        }

        var (recommended, explanation) = Recommend(ranked, domains.Count * rounds);

        var report = new DnsBenchmarkReport
        {
            StartedAt = startedAt,
            CompletedAt = DateTimeOffset.Now,
            Domains = domains,
            Results = ranked,
            RecommendedResolver = recommended,
            Explanation = explanation
        };

        _logger.LogInformation("DNS benchmark finished: {Count} resolvers, recommendation {Recommended}", ranked.Count, recommended ?? "none");
        return report;
    }

    private async Task<DnsProbeOutcome> QueryResolverAsync(DnsResolverDefinition resolver, string domain, int timeoutMs, CancellationToken cancellationToken)
    {
        DnsProbeOutcome? last = null;
        foreach (var server in resolver.Servers)
        {
            var outcome = await _transport.QueryAsync(server, domain, timeoutMs, cancellationToken).ConfigureAwait(false);
            outcome = outcome with { ResolverName = resolver.Name };
            if (outcome.Success)
            {
                return outcome;
            }

            last = outcome;
        }

        return last ?? new DnsProbeOutcome(resolver.Name, string.Empty, domain, null, false, "no server configured", DateTimeOffset.Now);
    }

    public static DnsResolverResult BuildResult(DnsResolverDefinition resolver, IReadOnlyList<DnsProbeOutcome> outcomes)
    {
        var successful = outcomes.Where(o => o.Success && o.ElapsedMs is not null).Select(o => o.ElapsedMs!.Value).OrderBy(v => v).ToList();
        var timeouts = outcomes.Count(o => o.TimedOut);
        var failed = outcomes.Count(o => !o.Success) - timeouts;
        var reliability = outcomes.Count == 0 ? 0 : successful.Count * 100.0 / outcomes.Count;

        var notes = new List<string>();
        if (outcomes.Count > 0 && successful.Count == 0)
        {
            notes.Add("No query succeeded. This resolver is not usable from this network.");
        }
        else if (timeouts > 0)
        {
            notes.Add($"{timeouts} of {outcomes.Count} queries timed out.");
        }

        if (resolver.IsSystem)
        {
            notes.Add("This is the resolver your Windows adapter currently uses.");
        }

        var median = successful.Count == 0 ? 0 : Median(successful);
        var jitter = 0.0;
        if (successful.Count > 1)
        {
            var diffs = new List<double>();
            for (var i = 1; i < successful.Count; i++)
            {
                diffs.Add(Math.Abs(successful[i] - successful[i - 1]));
            }

            jitter = diffs.Average();
        }

        return new DnsResolverResult
        {
            Name = resolver.Name,
            Servers = resolver.Servers,
            Queries = outcomes.Count,
            Successful = successful.Count,
            TimedOut = timeouts,
            Failed = Math.Max(0, failed),
            AverageMs = successful.Count == 0 ? 0 : Math.Round(successful.Average(), 2),
            MedianMs = Math.Round(median, 2),
            P95Ms = successful.Count == 0 ? 0 : Math.Round(LatencyStatistics.Percentile(successful, 95), 2),
            JitterMs = Math.Round(jitter, 2),
            ReliabilityPercent = Math.Round(reliability, 2),
            Score = Score(median, reliability, jitter),
            Notes = notes
        };
    }

    /// <summary>Lower is better. Timeouts and instability cost more than a small latency difference.</summary>
    public static double Score(double medianMs, double reliabilityPercent, double jitterMs)
    {
        if (reliabilityPercent <= 0)
        {
            return double.MaxValue;
        }

        return Math.Round(medianMs + ((100 - reliabilityPercent) * 2.0) + (jitterMs * 0.5), 2);
    }

    private static (string? Recommended, string Explanation) Recommend(IReadOnlyList<DnsResolverResult> ranked, int expectedQueries)
    {
        var usable = ranked.Where(r => r.HasData && r.ReliabilityPercent >= 80 && r.Successful >= Math.Max(3, expectedQueries / 3)).ToList();
        if (usable.Count == 0)
        {
            return (null, "No resolver answered enough queries to make a recommendation. Keep the current DNS settings.");
        }

        var best = usable[0];
        var system = ranked.FirstOrDefault(r => r.Name.Contains("Current", StringComparison.OrdinalIgnoreCase) || r.Name.Contains("ISP", StringComparison.OrdinalIgnoreCase));

        if (system is { HasData: true })
        {
            var faster = best.MedianMs < system.MedianMs * 0.9;
            var moreReliable = best.ReliabilityPercent > system.ReliabilityPercent + 5;

            if (!faster && !moreReliable)
            {
                return (system.Name,
                    $"The current resolver ({system.Name}) answered with a median of {system.MedianMs:0.0} ms and " +
                    $"{system.ReliabilityPercent:0.0}% reliability. No tested resolver was clearly better, so keep it.");
            }

            return (best.Name,
                $"{best.Name} measured {best.MedianMs:0.0} ms median with {best.ReliabilityPercent:0.0}% reliability over " +
                $"{best.Queries} queries. The current resolver measured {system.MedianMs:0.0} ms with " +
                $"{system.ReliabilityPercent:0.0}%. DNS affects lookups, not established game connections.");
        }

        return (best.Name,
            $"{best.Name} measured {best.MedianMs:0.0} ms median with {best.ReliabilityPercent:0.0}% reliability over " +
            $"{best.Queries} queries across {best.Servers.Count} server(s). " +
            "Compare again on another network before you change DNS.");
    }

    private static double Median(IReadOnlyList<double> sorted)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        return sorted.Count % 2 == 1
            ? sorted[sorted.Count / 2]
            : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2.0;
    }
}

public static class DnsResolverCatalog
{
    /// <summary>Builds the candidate list from real data: public resolvers, the current Windows servers and user entries.</summary>
    public static IReadOnlyList<DnsResolverDefinition> Build(
        IReadOnlyList<string> currentServers,
        IReadOnlyList<string> customServers)
    {
        var list = new List<DnsResolverDefinition>(DnsDefaults.PublicResolvers);

        var system = currentServers
            .Where(s => System.Net.IPAddress.TryParse(s, out _))
            .Where(s => !s.Contains(':'))
            .Distinct()
            .ToList();

        if (system.Count > 0)
        {
            list.Add(new DnsResolverDefinition("Current Windows DNS (ISP)", system, IsSystem: true));
        }

        var custom = customServers
            .Where(s => System.Net.IPAddress.TryParse(s, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            .Where(s => !system.Contains(s))
            .Distinct()
            .ToList();

        if (custom.Count > 0)
        {
            list.Add(new DnsResolverDefinition("Custom", custom, IsCustom: true));
        }

        return list;
    }
}
