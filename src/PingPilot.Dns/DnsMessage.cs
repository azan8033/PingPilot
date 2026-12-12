using System.Text;

namespace PingPilot.Dns;

/// <summary>
/// Minimal DNS wire format support for A record lookups. No external DNS library and no paid API.
/// The encoder is strict: invalid names are rejected instead of sent.
/// </summary>
public static class DnsMessage
{
    public const int HeaderLength = 12;
    public const ushort TypeA = 1;
    public const ushort ClassInternet = 1;

    public sealed record DnsResponse(ushort Id, bool IsResponse, int ResponseCode, int AnswerCount, int AuthorityCount, bool Truncated)
    {
        public bool IsNoError => IsResponse && ResponseCode == 0;
        public bool HasAnswers => IsNoError && AnswerCount > 0;
    }

    public static byte[] CreateQuery(ushort id, string domain, ushort queryType = TypeA)
    {
        var labels = ValidateAndSplit(domain);
        using var stream = new MemoryStream();
        var writer = new BinaryWriter(stream, Encoding.ASCII, true);

        WriteUInt16BigEndian(writer, id);
        WriteUInt16BigEndian(writer, 0x0100); // Standard query, recursion desired
        WriteUInt16BigEndian(writer, 1);      // QDCOUNT
        WriteUInt16BigEndian(writer, 0);      // ANCOUNT
        WriteUInt16BigEndian(writer, 0);      // NSCOUNT
        WriteUInt16BigEndian(writer, 0);      // ARCOUNT

        foreach (var label in labels)
        {
            writer.Write((byte)label.Length);
            writer.Write(Encoding.ASCII.GetBytes(label));
        }

        writer.Write((byte)0);
        WriteUInt16BigEndian(writer, queryType);
        WriteUInt16BigEndian(writer, ClassInternet);
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteUInt16BigEndian(BinaryWriter writer, ushort value)
    {
        writer.Write((byte)(value >> 8));
        writer.Write((byte)(value & 0xFF));
    }

    public static bool TryParseResponse(ReadOnlySpan<byte> message, out DnsResponse response)
    {
        response = new DnsResponse(0, false, -1, 0, 0, false);
        if (message.Length < HeaderLength)
        {
            return false;
        }

        var id = (ushort)((message[0] << 8) | message[1]);
        var flags = (ushort)((message[2] << 8) | message[3]);
        var answerCount = (message[6] << 8) | message[7];
        var authorityCount = (message[8] << 8) | message[9];

        response = new DnsResponse(
            id,
            (flags & 0x8000) != 0,
            flags & 0x000F,
            answerCount,
            authorityCount,
            (flags & 0x0200) != 0);
        return true;
    }

    private static IReadOnlyList<string> ValidateAndSplit(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            throw new ArgumentException("A DNS name is required.", nameof(domain));
        }

        var trimmed = domain.Trim().TrimEnd('.');
        if (trimmed.Length is 0 or > 253)
        {
            throw new ArgumentException("The DNS name length is not valid.", nameof(domain));
        }

        var labels = trimmed.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63)
            {
                throw new ArgumentException($"The DNS label '{label}' is not valid.", nameof(domain));
            }

            foreach (var character in label)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))
                {
                    throw new ArgumentException($"The DNS name contains the invalid character '{character}'.", nameof(domain));
                }
            }
        }

        return labels;
    }
}
