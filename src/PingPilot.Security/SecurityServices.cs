using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace PingPilot.Security;

/// <summary>Protects local configuration with DPAPI for the current user.</summary>
public static class DpapiProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PingPilot.Settings.v2");

    public static bool IsAvailable => OperatingSystem.IsWindows();

    public static string? Protect(string plainText)
    {
        if (!IsAvailable || string.IsNullOrEmpty(plainText))
        {
            return null;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(plainText);
            var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public static string? TryUnprotect(string? protectedText)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(protectedText))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(protectedText);
            var plain = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}

public static class PrivilegeGuard
{
    public static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public const string ElevationMessage =
        "This operation needs administrator rights. Restart PingPilot with 'Run as administrator'. " +
        "PingPilot never installs a privileged service.";
}

/// <summary>
/// Optional Credential Manager storage. PingPilot stores no Wi-Fi passwords or router credentials,
/// so this is only available for future opt-in values and is never called by default.
/// </summary>
public static class WindowsCredentialStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public static bool Write(string target, string userName, string secret)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var blob = Encoding.UTF8.GetBytes(secret);
        var blobPtr = Marshal.AllocHGlobal(blob.Length);
        var targetPtr = Marshal.StringToCoTaskMemUni(target);
        var userPtr = Marshal.StringToCoTaskMemUni(userName);

        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var credential = new CREDENTIAL
            {
                Type = CredTypeGeneric,
                TargetName = targetPtr,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                UserName = userPtr
            };

            return CredWrite(ref credential, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(blobPtr);
            Marshal.FreeCoTaskMem(targetPtr);
            Marshal.FreeCoTaskMem(userPtr);
        }
    }

    public static string? Read(string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (!CredRead(target, CredTypeGeneric, 0, out var pointer))
        {
            return null;
        }

        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIAL>(pointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
            {
                return string.Empty;
            }

            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public static bool Delete(string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return CredDelete(target, CredTypeGeneric, 0) || Marshal.GetLastWin32Error() == ErrorNotFound;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}

/// <summary>The exact privacy position of the application, shown in Settings and docs.</summary>
public static class PrivacyStatement
{
    public static IReadOnlyList<string> StoredLocally { get; } = new[]
    {
        "Latency samples and aggregated history",
        "Diagnostic reports and optimization history",
        "Adapter names, driver versions and Wi-Fi signal values",
        "Application settings",
        "An optional Riot API key, protected with Windows DPAPI for your user account"
    };

    public static IReadOnlyList<string> NeverCollected { get; } = new[]
    {
        "Wi-Fi passwords or WLAN keys",
        "Router administrator credentials",
        "MAC addresses outside the local diagnostics file",
        "Serial numbers",
        "Browsing history or game account data (Riot ID, PUUID, match history)",
        "Screenshots or input content"
    };

    public static IReadOnlyList<string> NeverTransmitted { get; } = new[]
    {
        "Any local diagnostic data",
        "Your Riot API key: it goes only to Riot's own API host, in the request header",
        "Private IP addresses or adapter identifiers",
        "Internet usage or personal identifiers"
    };

    public const string Summary =
        "PingPilot has no account, no cloud dependency and no telemetry. All history stays in the local app data folder. " +
        "Network tests contact only the probe targets and DNS servers you or the defaults select.";
}
