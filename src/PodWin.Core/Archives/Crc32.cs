using System.Buffers.Binary;

namespace PodWin.Core.Archives;

/// <summary>The CRC-32 that gzip uses, with the polynomial 0xEDB88320, in slices of eight bytes.</summary>
internal static class Crc32
{
    private static readonly uint[] tables = Build();

    private static uint[] Build()
    {
        var result = new uint[8 * 256];
        for (var i = 0; i < 256; i++)
        {
            var value = (uint)i;
            for (var bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            result[i] = value;
        }
        for (var i = 0; i < 256; i++)
        {
            var value = result[i];
            for (var table = 1; table < 8; table++)
            {
                value = result[(int)(value & 0xFF)] ^ (value >> 8);
                result[table * 256 + i] = value;
            }
        }
        return result;
    }

    /// <summary>The checksum of the data that <paramref name="crc"/> covers, followed by <paramref name="data"/>. Start with 0.</summary>
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        var t = tables;
        crc = ~crc;
        while (data.Length >= 8)
        {
            var low = BinaryPrimitives.ReadUInt32LittleEndian(data) ^ crc;
            var high = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
            crc = t[7 * 256 + (int)(low & 0xFF)] ^ t[6 * 256 + (int)((low >> 8) & 0xFF)] ^
                t[5 * 256 + (int)((low >> 16) & 0xFF)] ^ t[4 * 256 + (int)(low >> 24)] ^
                t[3 * 256 + (int)(high & 0xFF)] ^ t[2 * 256 + (int)((high >> 8) & 0xFF)] ^
                t[256 + (int)((high >> 16) & 0xFF)] ^ t[(int)(high >> 24)];
            data = data[8..];
        }
        foreach (var value in data)
            crc = t[(int)((crc ^ value) & 0xFF)] ^ (crc >> 8);
        return ~crc;
    }
}
