using System.Net;
using System.Text.RegularExpressions;

namespace PingPilot.Optimization;

/// <summary>
/// Allowlist for external tools. PingPilot only runs netsh and ipconfig, only with argument lists
/// it built itself. No shell, no user text, no redirection.
/// </summary>
public static partial class CommandPolicy
{
    public static readonly IReadOnlySet<string> AllowedExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "netsh", "netsh.exe", "ipconfig", "ipconfig.exe"
    };

    private static readonly string[] AllowedVerbPrefixes =
    {
        "interface ipv4 show",
        "interface ipv6 show",
        "interface tcp show",
        "interface wlan show",
        "wlan show",
        "interface ipv4 set dnsservers",
        "interface ipv4 add dnsservers",
        "interface ipv4 set interface",
        "interface ipv6 set dnsservers",
        "interface ipv6 add dnsservers"
    };

    public const string NetshPath = @"C:\Windows\System32\netsh.exe";
    public const string IpConfigPath = @"C:\Windows\System32\ipconfig.exe";

    public static string? ResolveExecutable(string executable)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var fileName = Path.GetFileName(executable);
        if (!AllowedExecutables.Contains(fileName))
        {
            return null;
        }

        var path = Path.Combine(Environment.SystemDirectory, fileName);
        return File.Exists(path) ? path : null;
    }

    public sealed record ValidationResult(bool Allowed, string? Reason)
    {
        public static ValidationResult Ok { get; } = new(true, null);
        public static ValidationResult Deny(string reason) => new(false, reason);
    }

    public static ValidationResult Validate(string executable, IReadOnlyList<string> arguments)
    {
        if (!AllowedExecutables.Contains(Path.GetFileName(executable)))
        {
            return ValidationResult.Deny("The executable is not on the allowlist.");
        }

        if (arguments.Count is 0 or > 12)
        {
            return ValidationResult.Deny("The argument count is not valid.");
        }

        foreach (var argument in arguments)
        {
            if (string.IsNullOrWhiteSpace(argument) || argument.Length > 128)
            {
                return ValidationResult.Deny("An argument is empty or too long.");
            }

            if (argument.IndexOfAny(new[] { '\r', '\n', '\0', '|', '&', '>', '<', ';', '`', '$' }) >= 0)
            {
                return ValidationResult.Deny("An argument contains a forbidden character.");
            }
        }

        var command = string.Join(' ', arguments).ToLowerInvariant();
        if (!AllowedVerbPrefixes.Any(prefix => command.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return ValidationResult.Deny("The command is not in the allowed read or DNS set.");
        }

        if (command.Contains("name=", StringComparison.Ordinal))
        {
            var nameArgument = arguments.FirstOrDefault(a => a.StartsWith("name=", StringComparison.OrdinalIgnoreCase));
            if (nameArgument is not null)
            {
                var value = nameArgument[5..].Trim('"');
                if (value.Length is 0 or > 100)
                {
                    return ValidationResult.Deny("The interface name is not valid.");
                }
            }
        }

        var looksLikeWrite = command.Contains("set ", StringComparison.Ordinal) || command.Contains("add ", StringComparison.Ordinal);
        if (looksLikeWrite)
        {
            var ipArguments = arguments.Where(a => IpAddressPattern().IsMatch(a)).ToList();
            foreach (var ip in ipArguments)
            {
                if (!IPAddress.TryParse(ip, out _))
                {
                    return ValidationResult.Deny("An address argument is not a valid IP address.");
                }
            }

            if (command.Contains("dnsservers", StringComparison.Ordinal) && ipArguments.Count == 0 && !command.EndsWith("dhcp", StringComparison.Ordinal))
            {
                return ValidationResult.Deny("A DNS change needs at least one valid IP address.");
            }
        }

        return ValidationResult.Ok;
    }

    [GeneratedRegex(@"^\d{1,3}(\.\d{1,3}){3}$")]
    private static partial Regex IpAddressPattern();
}
