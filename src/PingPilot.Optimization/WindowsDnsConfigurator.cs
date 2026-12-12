using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PingPilot.Core.Contracts;
using PingPilot.Core.Models;

namespace PingPilot.Optimization;

/// <summary>
/// Reads and changes DNS servers with netsh. Every change is verified by reading the value back.
/// The previous servers are always captured first so a rollback is possible.
/// </summary>
public sealed partial class WindowsDnsConfigurator : IDnsConfigurator
{
    private readonly ICommandRunner _runner;
    private readonly ILogger<WindowsDnsConfigurator> _logger;

    public WindowsDnsConfigurator(ICommandRunner runner, ILogger<WindowsDnsConfigurator>? logger = null)
    {
        _runner = runner;
        _logger = logger ?? NullLogger<WindowsDnsConfigurator>.Instance;
    }

    public async Task<IReadOnlyList<string>> GetServersAsync(string adapterName, CancellationToken cancellationToken)
    {
        var result = await RunAsync(new[] { "interface", "ipv4", "show", "dnsservers", NameArgument(adapterName) }, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            return Array.Empty<string>();
        }

        return ParseServers(result.StandardOutput);
    }

    public async Task<ChangeResult> ApplyAsync(string adapterName, IReadOnlyList<string> servers, CancellationToken cancellationToken)
    {
        var valid = ValidateServers(servers);
        if (valid.Count == 0)
        {
            return ChangeResult.Fail("No valid IPv4 DNS server was supplied.");
        }

        var first = valid[0];
        var setResult = await RunAsync(new[]
        {
            "interface", "ipv4", "set", "dnsservers", NameArgument(adapterName), "static", first, "primary", "validate=no"
        }, cancellationToken).ConfigureAwait(false);

        if (!setResult.Success)
        {
            return ChangeResult.Fail(setResult.StandardError.Length > 0 ? setResult.StandardError : $"netsh exited with {setResult.ExitCode}.");
        }

        for (var i = 1; i < valid.Count; i++)
        {
            var addResult = await RunAsync(new[]
            {
                "interface", "ipv4", "add", "dnsservers", NameArgument(adapterName), valid[i],
                "index=" + (i + 1).ToString(CultureInfo.InvariantCulture), "validate=no"
            }, cancellationToken).ConfigureAwait(false);

            if (!addResult.Success)
            {
                return ChangeResult.Fail($"The secondary server {valid[i]} could not be added: {addResult.StandardError}");
            }
        }

        var current = await GetServersAsync(adapterName, cancellationToken).ConfigureAwait(false);
        var verified = valid.All(current.Contains);
        return verified
            ? ChangeResult.Ok($"Verified DNS: {string.Join(", ", current)}")
            : ChangeResult.Fail($"The DNS values could not be verified. Current: {string.Join(", ", current)}");
    }

    public async Task<ChangeResult> RestoreAsync(string adapterName, IReadOnlyList<string> servers, CancellationToken cancellationToken)
    {
        if (servers.Count == 0)
        {
            var result = await RunAsync(new[] { "interface", "ipv4", "set", "dnsservers", NameArgument(adapterName), "dhcp" }, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                return ChangeResult.Fail(result.StandardError.Length > 0 ? result.StandardError : "netsh could not reset the DNS servers.");
            }

            return ChangeResult.Ok("DNS reset to DHCP.");
        }

        return await ApplyAsync(adapterName, servers, cancellationToken).ConfigureAwait(false);
    }

    public static IReadOnlyList<string> ParseServers(string output)
    {
        var servers = new List<string>();
        var capture = false;

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Contains("DNS servers configured through DHCP", StringComparison.OrdinalIgnoreCase))
            {
                capture = true;
            }
            else if (line.Contains("Statically Configured DNS Servers", StringComparison.OrdinalIgnoreCase))
            {
                capture = true;
            }
            else if (line.Contains("Configuration for interface", StringComparison.OrdinalIgnoreCase)
                     || line.Contains("Register with which suffix", StringComparison.OrdinalIgnoreCase)
                     || line.Contains("Register this connection", StringComparison.OrdinalIgnoreCase))
            {
                capture = false;
            }

            if (!capture)
            {
                continue;
            }

            var match = IpAddressPattern().Match(line);
            if (match.Success && IPAddress.TryParse(match.Value, out var address) && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                if (!servers.Contains(match.Value))
                {
                    servers.Add(match.Value);
                }
            }
        }

        return servers;
    }

    private static IReadOnlyList<string> ValidateServers(IReadOnlyList<string> servers) =>
        servers.Where(s => IPAddress.TryParse(s, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            .Select(s => s.Trim())
            .Distinct()
            .Take(4)
            .ToList();

    private static string NameArgument(string adapterName)
    {
        var safe = adapterName.Replace("\"", string.Empty, StringComparison.Ordinal);
        return safe.Contains(' ') ? $"name=\"{safe}\"" : $"name={safe}";
    }

    private async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return CommandResult.Fail("Network configuration is only available on Windows.");
        }

        try
        {
            var result = await _runner.RunAsync("netsh", arguments, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                _logger.LogWarning("netsh {Arguments} failed with {ExitCode}", string.Join(' ', arguments), result.ExitCode);
            }

            return result;
        }
        catch (Exception ex)
        {
            return CommandResult.Fail(ex.Message);
        }
    }

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}\b")]
    private static partial Regex IpAddressPattern();
}
