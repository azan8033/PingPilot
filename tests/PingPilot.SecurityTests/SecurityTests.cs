using System.Reflection;
using PingPilot.Gaming;
using PingPilot.Security;
using Xunit;

namespace PingPilot.SecurityTests;

public class InputValidatorTests
{
    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("www.example.com")]
    [InlineData("speed.cloudflare.com")]
    public void ValidHostsPass(string host) => Assert.True(InputValidator.IsValidHost(host));

    [Theory]
    [InlineData("")]
    [InlineData("bad host")]
    [InlineData("host;rm")]
    [InlineData("http://example.com")]
    [InlineData("-example.com")]
    [InlineData("a..b")]
    public void InvalidHostsFail(string host) => Assert.False(InputValidator.IsValidHost(host));

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(443, true)]
    [InlineData(65535, true)]
    [InlineData(65536, false)]
    public void PortRangeIsChecked(int port, bool expected) => Assert.Equal(expected, InputValidator.IsValidPort(port));

    [Theory]
    [InlineData(100, false)]
    [InlineData(200, true)]
    [InlineData(2000, true)]
    [InlineData(60000, true)]
    [InlineData(60001, false)]
    public void IntervalRangeIsChecked(int interval, bool expected) => Assert.Equal(expected, InputValidator.IsValidInterval(interval));

    [Fact]
    public void DnsServerListIsValidated()
    {
        Assert.True(InputValidator.IsValidDnsServerList(new[] { "1.1.1.1", "1.0.0.1" }));
        Assert.False(InputValidator.IsValidDnsServerList(new[] { "not-an-ip" }));
        Assert.False(InputValidator.IsValidDnsServerList(Array.Empty<string>()));
        Assert.False(InputValidator.IsValidDnsServerList(new[] { "1.1.1.1", "1.1.1.2", "1.1.1.3", "1.1.1.4", "1.1.1.5" }));
    }

    [Fact]
    public void AdapterNamesRejectControlCharacters()
    {
        Assert.True(InputValidator.IsValidAdapterName("Wi-Fi"));
        Assert.False(InputValidator.IsValidAdapterName("Wi-Fi\" & calc"));
        Assert.False(InputValidator.IsValidAdapterName(null));
    }

    [Fact]
    public void FileNamesRejectTraversal()
    {
        Assert.True(InputValidator.IsSafeFileName("report-2026.json"));
        Assert.False(InputValidator.IsSafeFileName("../secret.txt"));
        Assert.False(InputValidator.IsSafeFileName(null));
    }

    [Fact]
    public void FreeTextIsTruncated()
    {
        var longText = new string('a', 5000);
        Assert.Equal(InputValidator.MaxTextLength, InputValidator.SanitizeFreeText(longText)!.Length);
    }
}

public class RedactionTests
{
    [Fact]
    public void MacAddressesAreRemoved()
    {
        var text = RedactionService.RedactText("Adapter AA:BB:CC:DD:EE:FF connected");
        Assert.DoesNotContain("AA:BB:CC", text);
        Assert.Contains(RedactionService.MacPlaceholder, text);
    }

    [Fact]
    public void PrivateAndPublicAddressesAreHandledDifferently()
    {
        var text = RedactionService.RedactText("Gateway 192.168.1.1 and public 203.0.113.9");

        Assert.Contains(RedactionService.PrivateIpPlaceholder, text);
        Assert.Contains(RedactionService.PublicIpPlaceholder, text);
        Assert.DoesNotContain("192.168.1.1", text);
    }

    [Fact]
    public void ComputerNameIsRemoved()
    {
        var text = RedactionService.RedactText("PingPilot on DESKTOP-TEST-01 completed", "DESKTOP-TEST-01");
        Assert.DoesNotContain("DESKTOP-TEST-01", text);
        Assert.Contains(RedactionService.HostNamePlaceholder, text);
    }

    [Fact]
    public void PrivateRangesAreDetected()
    {
        Assert.True(RedactionService.IsPrivate("10.0.0.5"));
        Assert.True(RedactionService.IsPrivate("172.16.4.4"));
        Assert.True(RedactionService.IsPrivate("192.168.0.1"));
        Assert.True(RedactionService.IsPrivate("169.254.1.1"));
        Assert.True(RedactionService.IsPrivate("127.0.0.1"));
        Assert.False(RedactionService.IsPrivate("1.1.1.1"));
        Assert.False(RedactionService.IsPrivate("203.0.113.5"));
    }

    [Fact]
    public void Ipv6IsRedacted()
    {
        var text = RedactionService.RedactText("Address 2001:db8::1 in use");
        Assert.DoesNotContain("2001:db8::1", text);
    }

    [Fact]
    public void NullInputIsSafe()
    {
        Assert.Equal(string.Empty, RedactionService.RedactText(null));
    }
}

public class PrivacyAndProtectionTests
{
    [Fact]
    public void PrivacyStatementListsWhatIsNeverCollected()
    {
        Assert.Contains(PrivacyStatement.NeverCollected, item => item.Contains("Wi-Fi passwords", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(PrivacyStatement.NeverTransmitted, item => item.Contains("diagnostic data", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("no telemetry", PrivacyStatement.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProtectionIsGuardedOnThisPlatform()
    {
        var protectedValue = DpapiProtector.Protect("secret");

        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(protectedValue);
            Assert.Null(DpapiProtector.TryUnprotect("not-base64"));
        }
    }

    [Fact]
    public void ElevationIsNeverReportedWithoutWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.False(PrivilegeGuard.IsElevated());
        }

        Assert.Contains("administrator", PrivilegeGuard.ElevationMessage, StringComparison.OrdinalIgnoreCase);
    }
}

public class AntiCheatBoundaryTests
{
    [Fact]
    public void GamingAssemblyContainsNoProcessManipulationApis()
    {
        var assembly = typeof(GamingSessionService).Assembly;
        var forbidden = new[] { "OpenProcess", "WriteProcessMemory", "ReadProcessMemory", "CreateRemoteThread", "VirtualAllocEx", "SetWindowsHookEx" };

        var methods = assembly.GetTypes()
            .Where(t => t.IsClass)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.Name)
            .ToList();

        foreach (var name in forbidden)
        {
            Assert.DoesNotContain(methods, m => m.Contains(name, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void GamingAssemblyReferencesNoNativeWin32Module()
    {
        var assembly = typeof(GamingSessionService).Assembly;
        var referenced = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

        Assert.DoesNotContain(referenced, name => name.Contains("wlanapi", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referenced, name => name.Contains("advapi32", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProhibitedOperationsAreDocumented()
    {
        Assert.Contains(VanguardSafetyBoundaries.ProhibitedOperations, p => p.Contains("Kernel", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(VanguardSafetyBoundaries.ProhibitedOperations, p => p.Contains("Anti-cheat", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(VanguardSafetyBoundaries.ProhibitedOperations, p => p.Contains("interception", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("does not attempt to evade detection", VanguardSafetyBoundaries.Statement, StringComparison.OrdinalIgnoreCase);
    }
}
