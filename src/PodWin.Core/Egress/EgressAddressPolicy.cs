using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace PodWin.Core.Egress;

internal static class EgressAddressPolicy
{
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return IsPublic(BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()));
        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0)
            return false;
        if (address.IsIPv4MappedToIPv6)
            return IsPublic(address.MapToIPv4());

        ReadOnlySpan<byte> bytes = address.GetAddressBytes();
        if (IsNat64(bytes))
            return IsPublic(BinaryPrimitives.ReadUInt32BigEndian(bytes[^4..]));
        if ((bytes[0] & 0xe0) != 0x20)
            return false;
        return !(
            (bytes[0] == 0x20 && bytes[1] == 0x01 && (bytes[2] & 0xfe) == 0) ||
            (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8) ||
            (bytes[0] == 0x20 && bytes[1] == 0x02) ||
            (bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0));
    }

    private static bool IsPublic(uint value) =>
        !In(value, 0x00000000, 0xff000000) &&
        !In(value, 0x0a000000, 0xff000000) &&
        !In(value, 0x64400000, 0xffc00000) &&
        !In(value, 0x7f000000, 0xff000000) &&
        !In(value, 0xa9fe0000, 0xffff0000) &&
        !In(value, 0xac100000, 0xfff00000) &&
        !In(value, 0xc0000000, 0xffffff00) &&
        !In(value, 0xc0000200, 0xffffff00) &&
        !In(value, 0xc0586300, 0xffffff00) &&
        !In(value, 0xc0a80000, 0xffff0000) &&
        !In(value, 0xc6120000, 0xfffe0000) &&
        !In(value, 0xc6336400, 0xffffff00) &&
        !In(value, 0xcb007100, 0xffffff00) &&
        !In(value, 0xe0000000, 0xf0000000) &&
        !In(value, 0xf0000000, 0xf0000000) &&
        value != 0xa83f8110;

    private static bool In(uint value, uint prefix, uint mask) => (value & mask) == prefix;

    private static bool IsNat64(ReadOnlySpan<byte> bytes)
    {
        if (bytes[0] != 0 || bytes[1] != 0x64 || bytes[2] != 0xff || bytes[3] != 0x9b)
            return false;
        for (int index = 4; index < 12; index++)
            if (bytes[index] != 0)
                return false;
        return true;
    }
}
