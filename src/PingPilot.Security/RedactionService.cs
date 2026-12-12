using System.Text.RegularExpressions;

namespace PingPilot.Security;

/// <summary>
/// Removes private identifiers from text before it is exported or copied. PingPilot never sends
/// diagnostics automatically; this service protects manual exports.
/// </summary>
public static partial class RedactionService
{
    public const string MacPlaceholder = "<mac-address>";
    public const string PrivateIpPlaceholder = "<private-ip>";
    public const string PublicIpPlaceholder = "<public-ip>";
    public const string HostNamePlaceholder = "<computer-name>";

    public static string RedactText(string? input, string? computerName = null)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var text = MacPattern().Replace(input, MacPlaceholder);
        text = Ipv4Pattern().Replace(text, match => IsPrivate(match.Value) ? PrivateIpPlaceholder : PublicIpPlaceholder);
        text = Ipv6Pattern().Replace(text, PrivateIpPlaceholder);

        if (!string.IsNullOrWhiteSpace(computerName) && computerName.Length >= 3)
        {
            text = text.Replace(computerName, HostNamePlaceholder, StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    public static string RedactMac(string? mac) => string.IsNullOrWhiteSpace(mac) ? string.Empty : MacPlaceholder;

    public static string RedactIp(string? ip) =>
        string.IsNullOrWhiteSpace(ip) ? string.Empty : IsPrivate(ip) ? PrivateIpPlaceholder : PublicIpPlaceholder;

    public static bool IsPrivate(string ip)
    {
        if (!System.Net.IPAddress.TryParse(ip, out var address))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || bytes[0] == 0xfd || bytes[0] == 0xfc;
        }

        if (bytes.Length != 4)
        {
            return false;
        }

        return bytes[0] == 10
               || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
               || (bytes[0] == 192 && bytes[1] == 168)
               || (bytes[0] == 169 && bytes[1] == 254)
               || bytes[0] == 127;
    }

    [GeneratedRegex(@"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b")]
    private static partial Regex MacPattern();

    [GeneratedRegex(@"\b\d{1,3}(\.\d{1,3}){3}\b")]
    private static partial Regex Ipv4Pattern();

    [GeneratedRegex(@"\b[0-9A-Fa-f]{0,4}(:[0-9A-Fa-f]{0,4}){2,7}\b")]
    private static partial Regex Ipv6Pattern();
}
