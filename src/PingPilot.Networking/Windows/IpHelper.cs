using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace PingPilot.Networking.Windows;

/// <summary>
/// Thin wrapper over the documented IP Helper API (GetAdaptersAddresses, GetIpForwardTable).
/// Only documented calls are used. No undocumented kernel interaction.
/// </summary>
public static class IpHelper
{
    private const int MaxTries = 3;
    private const uint GaaFlagSkipAnycast = 0x0004;
    private const uint GaaFlagSkipMulticast = 0x0008;
    private const uint GaaFlagSkipFriendlyName = 0x0010;
    private const uint GaaFlagIncludePrefix = 0x0020;

    public sealed record AdapterAddresses(
        string AdapterName,
        string FriendlyName,
        string Description,
        uint IfIndex,
        uint Mtu,
        uint IfType,
        bool IsUp,
        ulong TransmitLinkSpeed,
        ulong ReceiveLinkSpeed,
        uint Ipv4Metric,
        uint Ipv6Metric,
        string? DhcpServer,
        string? Gateway,
        string? Ipv4Address,
        string? Ipv6Address,
        IReadOnlyList<string> DnsServers);

    public sealed record Ipv4Route(string Destination, string Mask, string NextHop, uint IfIndex, int Metric);

    public static IReadOnlyList<AdapterAddresses> GetAdapterAddresses()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<AdapterAddresses>();
        }

        var size = 16 * 1024u;
        var buffer = IntPtr.Zero;
        try
        {
            for (var attempt = 0; attempt < MaxTries; attempt++)
            {
                buffer = Marshal.AllocHGlobal((int)size);
                var result = GetAdaptersAddresses((uint)AddressFamily.Unspecified,
                    GaaFlagSkipAnycast | GaaFlagSkipMulticast | GaaFlagIncludePrefix, IntPtr.Zero, buffer, ref size, IntPtr.Zero);

                if (result == 0)
                {
                    return ParseAdapterList(buffer);
                }

                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;

                if (result != 111) // ERROR_BUFFER_OVERFLOW
                {
                    return Array.Empty<AdapterAddresses>();
                }
            }

            return Array.Empty<AdapterAddresses>();
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static IReadOnlyList<AdapterAddresses> ParseAdapterList(IntPtr buffer)
    {
        var list = new List<AdapterAddresses>();
        var current = buffer;

        while (current != IntPtr.Zero)
        {
            var entry = Marshal.PtrToStructure<IP_ADAPTER_ADDRESSES_LH>(current);

            var dnsServers = new List<string>();
            var dns = entry.FirstDnsServerAddress;
            while (dns != IntPtr.Zero)
            {
                var address = Marshal.PtrToStructure<IP_ADAPTER_UNICAST_ADDRESS_LH>(dns);
                var ip = ReadSocketAddressStruct(address.Address);
                if (ip is not null)
                {
                    dnsServers.Add(ip);
                }

                dns = address.Next;
            }

            string? ipv4 = null;
            string? ipv6 = null;
            var unicast = entry.FirstUnicastAddress;
            while (unicast != IntPtr.Zero)
            {
                var address = Marshal.PtrToStructure<IP_ADAPTER_UNICAST_ADDRESS_LH>(unicast);
                var ip = ReadSocketAddressStruct(address.Address);
                if (ip is not null)
                {
                    if (ip.Contains(':'))
                    {
                        ipv6 ??= ip;
                    }
                    else
                    {
                        ipv4 ??= ip;
                    }
                }

                unicast = address.Next;
            }

            var gateway = ReadSocketAddressPointer(entry.FirstGatewayAddress);
            var dhcp = ReadSocketAddressStruct(entry.Dhcpv4Server);

            list.Add(new AdapterAddresses(
                Marshal.PtrToStringUni(entry.AdapterName) ?? string.Empty,
                Marshal.PtrToStringUni(entry.FriendlyName) ?? string.Empty,
                Marshal.PtrToStringUni(entry.Description) ?? string.Empty,
                entry.IfIndex,
                entry.Mtu,
                entry.IfType,
                entry.OperStatus == 1,
                entry.TransmitLinkSpeed,
                entry.ReceiveLinkSpeed,
                entry.Ipv4Metric,
                entry.Ipv6Metric,
                dhcp,
                gateway,
                ipv4,
                ipv6,
                dnsServers));

            current = entry.Next;
        }

        return list;
    }

    private static string? ReadSocketAddressPointer(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        return ReadSocketAddressStruct(Marshal.PtrToStructure<SOCKET_ADDRESS>(pointer));
    }

    private static string? ReadSocketAddressStruct(SOCKET_ADDRESS socketAddress)
    {
        if (socketAddress.lpSockaddr == IntPtr.Zero || socketAddress.iSockaddrLength < 2)
        {
            return null;
        }

        var family = Marshal.ReadInt16(socketAddress.lpSockaddr);
        return family switch
        {
            2 => ReadInet4(socketAddress.lpSockaddr),
            23 => ReadInet6(socketAddress.lpSockaddr),
            _ => null
        };
    }

    private static string? ReadInet4(IntPtr pointer)
    {
        var bytes = new byte[4];
        Marshal.Copy(IntPtr.Add(pointer, 4), bytes, 0, 4);
        return new IPAddress(bytes).ToString();
    }

    private static string? ReadInet6(IntPtr pointer)
    {
        var bytes = new byte[16];
        Marshal.Copy(IntPtr.Add(pointer, 8), bytes, 0, 16);
        var address = new IPAddress(bytes);
        return address.Equals(IPAddress.IPv6Any) ? null : address.ToString();
    }

    public static IReadOnlyList<Ipv4Route> GetIpv4Routes()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<Ipv4Route>();
        }

        var size = 0;
        _ = GetIpForwardTable(IntPtr.Zero, ref size, false);
        if (size <= 0)
        {
            return Array.Empty<Ipv4Route>();
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpForwardTable(buffer, ref size, false) != 0)
            {
                return Array.Empty<Ipv4Route>();
            }

            var count = Marshal.ReadInt32(buffer);
            var rowSize = Marshal.SizeOf<MIB_IPFORWARDROW>();
            var rows = new List<Ipv4Route>(count);
            var rowPointer = IntPtr.Add(buffer, 4);

            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_IPFORWARDROW>(IntPtr.Add(rowPointer, i * rowSize));
                if (row.dwForwardType is 3 or 4) // direct or indirect
                {
                    rows.Add(new Ipv4Route(
                        new IPAddress(row.dwForwardDest).ToString(),
                        new IPAddress(row.dwForwardMask).ToString(),
                        new IPAddress(row.dwForwardNextHop).ToString(),
                        row.dwForwardIfIndex,
                        (int)row.dwForwardMetric1));
                }
            }

            return rows;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetAdaptersAddresses(uint family, uint flags, IntPtr reserved, IntPtr addresses, ref uint size, IntPtr order);

    [DllImport("iphlpapi.dll")]
    private static extern int GetIpForwardTable(IntPtr table, ref int size, bool order);

    [StructLayout(LayoutKind.Sequential)]
    private struct SOCKET_ADDRESS
    {
        public IntPtr lpSockaddr;
        public int iSockaddrLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IP_ADAPTER_UNICAST_ADDRESS_LH
    {
        public long Length;
        public IntPtr Next;
        public SOCKET_ADDRESS Address;
        public int PrefixOrigin;
        public int SuffixOrigin;
        public int DadState;
        public uint ValidLifetime;
        public uint PreferredLifetime;
        public uint LeaseLifetime;
        public byte OnLinkPrefixLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IP_ADAPTER_ADDRESSES_LH
    {
        public long Length;
        public IntPtr Next;
        public IntPtr AdapterName;
        public IntPtr FirstUnicastAddress;
        public IntPtr FirstAnycastAddress;
        public IntPtr FirstMulticastAddress;
        public IntPtr FirstDnsServerAddress;
        public IntPtr DnsSuffix;
        public IntPtr Description;
        public IntPtr FriendlyName;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] PhysicalAddress;

        public uint PhysicalAddressLength;
        public uint Flags;
        public uint Mtu;
        public uint IfType;
        public uint OperStatus;
        public uint Ipv6IfIndex;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public uint[] ZoneIndices;

        public IntPtr FirstPrefix;
        public ulong TransmitLinkSpeed;
        public ulong ReceiveLinkSpeed;
        public IntPtr FirstWinsServerAddress;
        public IntPtr FirstGatewayAddress;
        public uint Ipv4Metric;
        public uint Ipv6Metric;
        public ulong Luid;
        public SOCKET_ADDRESS Dhcpv4Server;
        public uint CompartmentId;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public uint TunnelType;
        public SOCKET_ADDRESS Dhcpv6Server;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 130)]
        public byte[] Dhcpv6ClientDuid;

        public uint Dhcpv6ClientDuidLength;
        public uint Dhcpv6Iaid;
        public IntPtr FirstDnsSuffix;

        // The first field is a union of ULONGLONG Alignment and struct { ULONG Length; DWORD IfIndex; }.
        public readonly uint IfIndex => (uint)(Length >> 32);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_IPFORWARDROW
    {
        public uint dwForwardDest;
        public uint dwForwardMask;
        public uint dwForwardPolicy;
        public uint dwForwardNextHop;
        public uint dwForwardIfIndex;
        public uint dwForwardType;
        public uint dwForwardProto;
        public uint dwForwardAge;
        public uint dwForwardNextHopAS;
        public uint dwForwardMetric1;
        public uint dwForwardMetric2;
        public uint dwForwardMetric3;
        public uint dwForwardMetric4;
        public uint dwForwardMetric5;
    }
}
