using System.Runtime.InteropServices;

namespace PingPilot.Wifi;

/// <summary>
/// Wrapper over the documented Native Wifi API (wlanapi.dll). Only documented opcodes and calls
/// are used. No packet capture driver, no filter driver and no monitor mode.
/// </summary>
internal static class WlanApi
{
    public const uint ClientVersion = 2;
    public const uint WlanAvailableNetworkIncludeAllAdhocProfiles = 0x00000002;

    public enum WlanInterfaceState
    {
        NotReady = 0,
        Connected = 1,
        AdHocNetworkFormed = 2,
        Disconnecting = 3,
        Disconnected = 4,
        Associating = 5,
        Discovering = 6,
        Authenticating = 7
    }

    public enum WlanIntfOpcode
    {
        AutoconfEnabled = 1,
        BackgroundScanEnabled = 2,
        MediaStreamingMode = 3,
        RadioState = 4,
        BssType = 5,
        InterfaceState = 6,
        CurrentConnection = 7,
        ChannelNumber = 8,
        SupportedInfrastructureAuthCipherPairs = 9,
        SupportedAdhocAuthCipherPairs = 10,
        SupportedCountryOrRegionStringList = 11,
        CurrentOperationMode = 12,
        Statistics = 13,
        Rssi = 14
    }

    public enum Dot11BssType
    {
        Infrastructure = 1,
        Independent = 2,
        Any = 3
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Dot11Ssid
    {
        public uint SsidLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Ssid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanInterfaceInfo
    {
        public Guid InterfaceGuid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string InterfaceDescription;

        public WlanInterfaceState IsState;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanInterfaceInfoList
    {
        public uint NumberOfItems;
        public uint Index;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
        public WlanInterfaceInfo[] InterfaceInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanAssociationAttributes
    {
        public Dot11Ssid Dot11Ssid;
        public Dot11BssType Dot11BssType;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] Dot11Bssid;

        public uint Dot11PhyType;
        public uint Dot11PhyIndex;
        public uint WlanSignalQuality;
        public uint RxRate;
        public uint TxRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanSecurityAttributes
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool SecurityEnabled;

        [MarshalAs(UnmanagedType.Bool)]
        public bool OneXEnabled;

        public uint Dot11AuthAlgorithm;
        public uint Dot11CipherAlgorithm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanConnectionAttributes
    {
        public WlanInterfaceState IsState;
        public uint WlanConnectionMode;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string ProfileName;

        public WlanAssociationAttributes AssociationAttributes;
        public WlanSecurityAttributes SecurityAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanAvailableNetwork
    {
        public Dot11Ssid Dot11Ssid;
        public Dot11BssType Dot11BssType;
        public uint NumberOfBssids;
        [MarshalAs(UnmanagedType.Bool)]
        public bool NetworkConnectable;
        public uint NotConnectableReason;
        public uint NumberOfPhyTypes;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public uint[] Dot11PhyTypes;

        [MarshalAs(UnmanagedType.Bool)]
        public bool MorePhyTypes;
        public uint WlanSignalQuality;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SecurityEnabled;
        public uint Dot11DefaultAuthAlgorithm;
        public uint Dot11DefaultCipherAlgorithm;
        public uint Flags;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanAvailableNetworkList
    {
        public uint NumberOfItems;
        public uint Index;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
        public WlanAvailableNetwork[] Network;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanRateSet
    {
        public uint RateSetLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 126)]
        public ushort[] RateSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanBssEntry
    {
        public Dot11Ssid Dot11Ssid;
        public uint PhyId;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] Dot11Bssid;

        public Dot11BssType Dot11BssType;
        public uint Dot11BssPhyType;
        public int Rssi;
        public uint LinkQuality;
        [MarshalAs(UnmanagedType.U1)]
        public bool InRegDomain;
        public ushort BeaconPeriod;
        public ulong Timestamp;
        public ulong HostTimestamp;
        public ushort CapabilityInformation;
        public uint CenterFrequency;
        public WlanRateSet RateSet;
        public uint IesOffset;
        public uint IesSize;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
        public byte[] Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WlanBssList
    {
        public uint TotalSize;
        public uint NumberOfItems;
        public WlanBssEntry Entry;
    }

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern void WlanFreeMemory(IntPtr memory);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanQueryInterface(
        IntPtr clientHandle,
        ref Guid interfaceGuid,
        WlanIntfOpcode opcode,
        IntPtr reserved,
        out uint dataSize,
        out IntPtr data,
        out uint opcodeValueType);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanGetAvailableNetworkList(
        IntPtr clientHandle,
        ref Guid interfaceGuid,
        uint flags,
        IntPtr reserved,
        out IntPtr availableNetworkList);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanGetNetworkBssList(
        IntPtr clientHandle,
        ref Guid interfaceGuid,
        IntPtr ssid,
        Dot11BssType bssType,
        [MarshalAs(UnmanagedType.Bool)] bool securityEnabled,
        IntPtr reserved,
        out IntPtr bssList);

    [DllImport("wlanapi.dll", SetLastError = true)]
    public static extern uint WlanScan(
        IntPtr clientHandle,
        ref Guid interfaceGuid,
        IntPtr ssid,
        IntPtr ieData,
        IntPtr reserved);

    public static string DescribeError(uint code) => code switch
    {
        0 => "success",
        5 => "access denied",
        87 => "invalid parameter",
        1062 => "the wireless service is not running",
        1168 => "the wireless interface was not found",
        1169 => "the wireless interface is not ready",
        _ => $"Win32 error {code}"
    };
}
