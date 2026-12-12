namespace PingPilot.Core.Models;

/// <summary>A resolver PingPilot can benchmark. Servers are IPv4 addresses.</summary>
public sealed record DnsResolverDefinition(
    string Name,
    IReadOnlyList<string> Servers,
    bool IsSystem = false,
    bool IsCustom = false)
{
    public string ServerList => string.Join(", ", Servers);
}

public sealed record DnsProbeOutcome(
    string ResolverName,
    string Server,
    string Domain,
    double? ElapsedMs,
    bool Success,
    string? Error,
    DateTimeOffset Timestamp)
{
    public bool TimedOut => !Success && Error is not null && Error.Contains("timeout", StringComparison.OrdinalIgnoreCase);
}

public sealed record DnsResolverResult
{
    public string Name { get; init; } = string.Empty;
    public IReadOnlyList<string> Servers { get; init; } = Array.Empty<string>();
    public int Queries { get; init; }
    public int Successful { get; init; }
    public int TimedOut { get; init; }
    public int Failed { get; init; }
    public double AverageMs { get; init; }
    public double MedianMs { get; init; }
    public double P95Ms { get; init; }
    public double JitterMs { get; init; }
    public double ReliabilityPercent { get; init; }
    public double Score { get; init; }
    public int Rank { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public bool HasData => Successful > 0;
}

public sealed record DnsBenchmarkOptions
{
    public IReadOnlyList<string> Domains { get; init; } = DnsDefaults.TestDomains;
    public int Rounds { get; init; } = 3;
    public int TimeoutMs { get; init; } = 1000;
    public IReadOnlyList<DnsResolverDefinition>? Resolvers { get; init; }
}

public sealed record DnsBenchmarkReport
{
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public IReadOnlyList<string> Domains { get; init; } = Array.Empty<string>();
    public IReadOnlyList<DnsResolverResult> Results { get; init; } = Array.Empty<DnsResolverResult>();
    public string? RecommendedResolver { get; init; }
    public string Explanation { get; init; } = string.Empty;
    public string LimitationNote { get; init; } = DnsDefaults.LimitationNote;

    public TimeSpan Duration => CompletedAt - StartedAt;
}

public static class DnsDefaults
{
    public const string LimitationNote =
        "DNS timing covers name resolution only. It does not change the latency of an already established " +
        "VALORANT match connection. A DNS change can shorten connection setup and fix broken lookups.";

    public static IReadOnlyList<string> TestDomains { get; } = new[]
    {
        "www.google.com",
        "www.cloudflare.com",
        "www.microsoft.com",
        "www.wikipedia.org",
        "www.riotgames.com"
    };

    public static IReadOnlyList<DnsResolverDefinition> PublicResolvers { get; } = new[]
    {
        new DnsResolverDefinition("Cloudflare", new[] { "1.1.1.1", "1.0.0.1" }),
        new DnsResolverDefinition("Google Public DNS", new[] { "8.8.8.8", "8.8.4.4" }),
        new DnsResolverDefinition("Quad9", new[] { "9.9.9.9", "149.112.112.112" })
    };
}
