using System.Runtime.InteropServices;
using System.Text;

namespace PingPilot.Wifi;

internal sealed record BssRecord(
    string Ssid,
    string Bssid,
    int Rssi,
    uint CenterFrequencyKhz,
    int? Channel,
    int? ChannelWidthMhz,
    string PhyType,
    WlanApi.Dot11BssType BssType);

/// <summary>
/// Parses WLAN_BSS_LIST. Channel comes from the center frequency, which Windows reports in kHz.
/// Channel width is read from the HT Operation (61) and VHT Operation (191) information elements.
/// If the elements are absent the width stays null and the UI shows "unavailable".
/// </summary>
internal static class WifiBssReader
{
    public static IReadOnlyList<BssRecord> Read(IntPtr bssList)
    {
        var records = new List<BssRecord>();
        if (bssList == IntPtr.Zero || !OperatingSystem.IsWindows())
        {
            return records;
        }

        var count = Marshal.ReadInt32(bssList, 4);
        var entryPointer = IntPtr.Add(bssList, 8);
        var entrySize = Marshal.SizeOf<WlanApi.WlanBssEntry>();
        var guard = 0;

        for (var i = 0; i < count && guard < 512; i++)
        {
            guard++;
            var entry = Marshal.PtrToStructure<WlanApi.WlanBssEntry>(entryPointer);
            var ssidLength = (int)Math.Min(entry.Dot11Ssid.SsidLength, 32u);
            var ssid = ssidLength > 0 ? Encoding.UTF8.GetString(entry.Dot11Ssid.Ssid, 0, ssidLength) : string.Empty;
            var bssid = entry.Dot11Bssid is { Length: 6 }
                ? string.Join(':', entry.Dot11Bssid.Select(b => b.ToString("X2")))
                : string.Empty;

            var frequencyMhz = (int)(entry.CenterFrequency / 1000);
            int? channel = frequencyMhz > 0 ? Signal.Channels.FromFrequency(frequencyMhz) : null;
            int? width = null;

            if (entry.IesSize > 0 && entry.IesOffset > 0)
            {
                var ies = new byte[entry.IesSize];
                Marshal.Copy(IntPtr.Add(entryPointer, (int)entry.IesOffset), ies, 0, (int)entry.IesSize);
                width = ParseChannelWidth(ies, ref channel);
            }

            records.Add(new BssRecord(
                ssid,
                bssid,
                entry.Rssi,
                entry.CenterFrequency,
                channel,
                width,
                MapPhy(entry.Dot11BssPhyType),
                entry.Dot11BssType));

            var stride = (int)entry.IesOffset + (int)entry.IesSize;
            if (stride < entrySize)
            {
                stride = entrySize;
            }

            entryPointer = IntPtr.Add(entryPointer, stride);
        }

        return records;
    }

    private static int? ParseChannelWidth(byte[] ies, ref int? channel)
    {
        int? width = null;
        var index = 0;

        while (index + 1 < ies.Length)
        {
            var id = ies[index];
            var length = ies[index + 1];
            var body = index + 2;
            if (body + length > ies.Length)
            {
                break;
            }

            switch (id)
            {
                case 3 when length >= 1:
                    channel ??= ies[body];
                    break;

                case 61 when length >= 2:
                    var secondaryOffset = ies[body + 1];
                    width = secondaryOffset switch
                    {
                        1 or 3 => 40,
                        _ => 20
                    };
                    break;

                case 191 when length >= 1:
                    width = ies[body] switch
                    {
                        1 => 80,
                        2 => 160,
                        3 => 80,
                        _ => width
                    };
                    break;
            }

            index = body + length;
        }

        return width;
    }

    private static string MapPhy(uint phyType) => phyType switch
    {
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n (Wi-Fi 4)",
        8 => "802.11ac (Wi-Fi 5)",
        9 => "802.11ad",
        10 => "802.11ax (Wi-Fi 6)",
        11 => "802.11be (Wi-Fi 7)",
        _ => "Unavailable"
    };

    /// <summary>Small helper so the parser and the analyzer use the same channel maths.</summary>
    public static class Signal
    {
        public static class Channels
        {
            public static int? FromFrequency(int frequencyMhz) => frequencyMhz switch
            {
                0 => null,
                2484 => 14,
                >= 2412 and <= 2472 => (frequencyMhz - 2407) / 5,
                >= 5000 and <= 5925 => (frequencyMhz - 5000) / 5,
                >= 5955 and <= 7125 => (frequencyMhz - 5950) / 5,
                _ => null
            };
        }
    }
}
