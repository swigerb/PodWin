using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace PodWin.Core.Egress;

internal enum TlsClientHelloStatus { NeedMoreData, Valid, NotTls, EchRefused }
internal readonly record struct TlsClientHelloInspection(
    TlsClientHelloStatus Status, string? ServerName = null);

internal static class TlsClientHelloInspector
{
    public static TlsClientHelloInspection Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 5)
            return Result(TlsClientHelloStatus.NeedMoreData);
        if (bytes[0] != 0x16 || bytes[1] != 3 || bytes[2] is < 1 or > 4)
            return Result(TlsClientHelloStatus.NotTls);
        int recordLength = BinaryPrimitives.ReadUInt16BigEndian(bytes[3..5]);
        if (recordLength is < 4 or > 16_384)
            return Result(TlsClientHelloStatus.NotTls);
        if (bytes.Length < 5 + recordLength)
            return Result(TlsClientHelloStatus.NeedMoreData);

        ReadOnlySpan<byte> hello = bytes.Slice(5, recordLength);
        if (!Take(ref hello, 1, out var type) || type[0] != 1 ||
            !U24(ref hello, out int handshakeLength) || handshakeLength != hello.Length ||
            !Take(ref hello, 2, out var version) || version[0] != 3 ||
            !Take(ref hello, 32, out _) ||
            !U8(ref hello, out int sessionLength) || sessionLength > 32 ||
            !Take(ref hello, sessionLength, out _) ||
            !U16(ref hello, out int cipherLength) ||
            cipherLength is < 2 or > 65_534 || (cipherLength & 1) != 0 ||
            !Take(ref hello, cipherLength, out _) ||
            !U8(ref hello, out int compressionLength) || compressionLength == 0 ||
            !Take(ref hello, compressionLength, out _) ||
            !U16(ref hello, out int extensionsLength) ||
            extensionsLength != hello.Length)
            return Result(TlsClientHelloStatus.NotTls);

        var seen = new HashSet<ushort>();
        string? serverName = null;
        ReadOnlySpan<byte> extensions = hello;
        while (!extensions.IsEmpty)
        {
            if (!U16(ref extensions, out int extensionType) ||
                !seen.Add((ushort)extensionType) ||
                !U16(ref extensions, out int length) ||
                !Take(ref extensions, length, out var data))
                return Result(TlsClientHelloStatus.NotTls);
            if (extensionType == 0xfe0d)
                return Result(TlsClientHelloStatus.EchRefused);
            if (extensionType == 0 && !TryServerName(data, out serverName))
                return Result(TlsClientHelloStatus.NotTls);
        }
        return serverName is null
            ? Result(TlsClientHelloStatus.NotTls)
            : new(TlsClientHelloStatus.Valid, serverName);
    }

    private static bool TryServerName(ReadOnlySpan<byte> data, out string? name)
    {
        name = null;
        if (!U16(ref data, out int listLength) || listLength != data.Length ||
            !U8(ref data, out int nameType) || nameType != 0 ||
            !U16(ref data, out int nameLength) ||
            nameLength is < 1 or > 254 || !Take(ref data, nameLength, out var raw) ||
            !data.IsEmpty)
            return false;

        bool trailingDot = raw[^1] == '.';
        int canonicalLength = raw.Length - (trailingDot ? 1 : 0);
        if (canonicalLength is < 1 or > 253)
            return false;
        foreach (byte value in raw)
            if (!(value is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5a or
                >= 0x61 and <= 0x7a or 0x2e or 0x2d))
                return false;

        string candidate = Encoding.ASCII.GetString(raw[..canonicalLength]);
        if (IPAddress.TryParse(candidate, out _))
            return false;
        name = candidate;
        return true;
    }

    private static bool U8(ref ReadOnlySpan<byte> value, out int parsed)
    {
        parsed = 0;
        if (!Take(ref value, 1, out var bytes)) return false;
        parsed = bytes[0];
        return true;
    }

    private static bool U16(ref ReadOnlySpan<byte> value, out int parsed)
    {
        parsed = 0;
        if (!Take(ref value, 2, out var bytes)) return false;
        parsed = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        return true;
    }

    private static bool U24(ref ReadOnlySpan<byte> value, out int parsed)
    {
        parsed = 0;
        if (!Take(ref value, 3, out var bytes)) return false;
        parsed = bytes[0] << 16 | bytes[1] << 8 | bytes[2];
        return true;
    }

    private static bool Take(
        ref ReadOnlySpan<byte> value, int count, out ReadOnlySpan<byte> parsed)
    {
        if (count < 0 || count > value.Length)
        {
            parsed = default;
            return false;
        }
        parsed = value[..count];
        value = value[count..];
        return true;
    }

    private static TlsClientHelloInspection Result(TlsClientHelloStatus status) => new(status);
}
