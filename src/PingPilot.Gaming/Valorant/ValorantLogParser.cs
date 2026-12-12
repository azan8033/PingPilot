using System.Text.RegularExpressions;

namespace PingPilot.Gaming.Valorant;

/// <summary>A value read from the log. The last matching line wins.</summary>
public sealed class ValorantLogScan
{
    public string? Region { get; set; }

    public string? Shard { get; set; }

    public string? MatchState { get; set; }

    public string? MatchId { get; set; }

    public string? Map { get; set; }

    public string? Agent { get; set; }

    public IReadOnlyList<string> Evidence { get; set; } = Array.Empty<string>();
}

/// <summary>
/// Reads the few lines that VALORANT writes about its own session in ShooterGame.log.
/// The patterns are the documented ones (see docs/VALORANT.md and the public
/// VALORANT API documentation). This parser is pure text work: it opens no game process.
/// </summary>
public static partial class ValorantLogParser
{
    public const int MaxEvidence = 6;

    public static ValorantLogScan Parse(IEnumerable<string> lines)
    {
        var scan = new ValorantLogScan();
        var evidence = new List<string>();

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var matched = false;

            var region = RegionPattern().Match(line);
            if (region.Success)
            {
                scan.Region = region.Groups[1].Value.ToLowerInvariant();
                matched = true;
            }

            var shard = ShardPattern().Match(line);
            if (shard.Success)
            {
                scan.Region ??= shard.Groups[1].Value.ToLowerInvariant();
                scan.Shard = shard.Groups[2].Value.ToLowerInvariant();
                matched = true;
            }

            var state = StatePattern().Match(line);
            if (state.Success)
            {
                scan.MatchState = state.Groups[1].Value;
                matched = true;
            }

            var matchId = MatchIdPattern().Match(line);
            if (matchId.Success)
            {
                scan.MatchId = matchId.Groups[1].Value.ToLowerInvariant();
                matched = true;
            }

            var map = MapPattern().Match(line);
            if (map.Success)
            {
                scan.Map = map.Groups[1].Value.Trim();
                matched = true;
            }

            var agent = AgentPattern().Match(line);
            if (agent.Success)
            {
                scan.Agent = agent.Groups[1].Value;
                matched = true;
            }

            if (matched)
            {
                evidence.Add(Shorten(line));
                if (evidence.Count > MaxEvidence)
                {
                    evidence.RemoveAt(0);
                }
            }
        }

        scan.Evidence = evidence;
        return scan;
    }

    private static string Shorten(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length <= 160 ? trimmed : trimmed[..160] + "…";
    }

    [GeneratedRegex(@"[/\\]regions[/\\]([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RegionPattern();

    [GeneratedRegex(@"https://glz-([a-z0-9]+)-\d+\.([a-z0-9]+)\.a\.pvp\.net", RegexOptions.IgnoreCase)]
    private static partial Regex ShardPattern();

    [GeneratedRegex(@"Reconcile called with the current state:\s*([A-Za-z]+)")]
    private static partial Regex StatePattern();

    [GeneratedRegex(@"MatchId:\s*([0-9a-fA-F-]{36})", RegexOptions.IgnoreCase)]
    private static partial Regex MatchIdPattern();

    [GeneratedRegex(@"Map Name:\s*([^|\]\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex MapPattern();

    [GeneratedRegex(@"Current character:\s+Default__([A-Za-z0-9]+)_PC_C", RegexOptions.IgnoreCase)]
    private static partial Regex AgentPattern();
}
