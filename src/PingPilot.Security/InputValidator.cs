using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace PingPilot.Security;

/// <summary>
/// Validates everything the user can type. Values that fail are rejected before they reach a
/// probe, a file path or a Windows command.
/// </summary>
public static partial class InputValidator
{
    public const int MaxHostLength = 253;
    public const int MaxTextLength = 2000;

    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > MaxHostLength)
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var address))
        {
            return address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6;
        }

        return HostNamePattern().IsMatch(host);
    }

    public static bool IsValidIpv4(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && IPAddress.TryParse(value, out var address)
        && address.AddressFamily == AddressFamily.InterNetwork;

    public static bool IsValidPort(int port) => port is >= 1 and <= 65535;

    public static bool IsValidInterval(int milliseconds) => milliseconds is >= 200 and <= 60000;

    public static bool IsValidSampleCount(int count) => count is >= 1 and <= 1000;

    public static bool IsValidDnsServerList(IReadOnlyList<string>? servers) =>
        servers is { Count: > 0 and <= 4 } && servers.All(IsValidIpv4);

    public static bool IsValidAdapterName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 100
        && name.IndexOfAny(new[] { '"', '\r', '\n', '\0', '|', '&', ';', '`', '$', '<', '>' }) < 0;

    public static bool IsSafeFileName(string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && fileName.Length <= 100
        && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !fileName.Contains("..", StringComparison.Ordinal);

    public static string? SanitizeFreeText(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= MaxTextLength ? trimmed : trimmed[..MaxTextLength];
    }

    [GeneratedRegex(@"^(?=.{1,253}$)([a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)*[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?$")]
    private static partial Regex HostNamePattern();
}
