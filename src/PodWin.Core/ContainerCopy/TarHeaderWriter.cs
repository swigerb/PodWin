using System.Text;

namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Writes the headers of a TAR for a copy into a container. The owner is root (0:0), files are 0644 and folders 0755,
/// so that nothing from this PC decides who owns what in the container, and a program in it can't be made to run by
/// accident. The time of the last change is kept. A name that does not fit the header, or that is not plain ASCII, goes
/// into a PAX record, the way Docker writes them.
/// </summary>
internal static class TarHeaderWriter
{
    public const int BlockSize = 512;
    private const long maxOctal = 8_589_934_591;
    private const int fileMode = 0b110_100_100;
    private const int folderMode = 0b111_101_101;

    /// <summary>The header block of one entry, with the PAX block in front of it when the name needs one.</summary>
    public static byte[] Entry(string name, bool isFolder, long size, long modifiedUnixSeconds)
    {
        var path = Encoding.UTF8.GetBytes(isFolder ? name + "/" : name);
        var modified = Math.Clamp(modifiedUnixSeconds, 0, maxOctal);
        byte[] shortName = path;
        byte[] prefix = [];
        byte[]? pax = null;
        if (!IsAscii(path) || (path.Length > 100 && !TrySplit(path, out prefix, out shortName)))
        {
            pax = PaxPath(path);
            shortName = Sanitized(path, 100);
            prefix = [];
        }

        var entry = Block(shortName, prefix, isFolder ? '5' : '0', isFolder ? 0 : size, isFolder ? folderMode : fileMode, modified);
        if (pax is null)
            return entry;

        var paxName = Encoding.ASCII.GetBytes("PaxHeaders.0/").Concat(Sanitized(path, 50)).ToArray();
        var paxBlock = Block(paxName, [], 'x', pax.Length, fileMode, modified);
        var padding = PaddingFor(pax.Length);
        var result = new byte[paxBlock.Length + pax.Length + padding + entry.Length];
        paxBlock.CopyTo(result, 0);
        pax.CopyTo(result, paxBlock.Length);
        entry.CopyTo(result, paxBlock.Length + pax.Length + padding);
        return result;
    }

    public static byte[] EndMarker() => new byte[BlockSize * 2];

    public static int PaddingFor(long size) => (int)((BlockSize - size % BlockSize) % BlockSize);

    private static byte[] Block(byte[] name, byte[] prefix, char type, long size, int mode, long modified)
    {
        var block = new byte[BlockSize];
        name.AsSpan(0, Math.Min(name.Length, 100)).CopyTo(block);
        Octal(block.AsSpan(100, 8), mode);
        Octal(block.AsSpan(108, 8), 0);
        Octal(block.AsSpan(116, 8), 0);
        Octal(block.AsSpan(124, 12), size);
        Octal(block.AsSpan(136, 12), modified);
        block.AsSpan(148, 8).Fill((byte)' ');
        block[156] = (byte)type;
        "ustar\0"u8.CopyTo(block.AsSpan(257));
        "00"u8.CopyTo(block.AsSpan(263));
        Octal(block.AsSpan(329, 8), 0);
        Octal(block.AsSpan(337, 8), 0);
        prefix.AsSpan(0, Math.Min(prefix.Length, 155)).CopyTo(block.AsSpan(345));

        long sum = 0;
        foreach (var value in block)
            sum += value;
        Octal(block.AsSpan(148, 7), sum);
        block[155] = (byte)' ';
        return block;
    }

    // Zero-filled octal that leaves one byte for the NUL that ends it.
    private static void Octal(Span<byte> field, long value)
    {
        var digits = Convert.ToString(value, 8).PadLeft(field.Length - 1, '0');
        Encoding.ASCII.GetBytes(digits, field);
        field[^1] = 0;
    }

    private static byte[] PaxPath(byte[] path)
    {
        // "<length> path=<name>\n", where the length counts its own digits.
        var body = Encoding.ASCII.GetBytes(" path=").Concat(path).Append((byte)'\n').ToArray();
        var length = body.Length + 1;
        while (Digits(length) + body.Length != length)
            length = Digits(length) + body.Length;
        return Encoding.ASCII.GetBytes(length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Concat(body).ToArray();
    }

    private static int Digits(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;

    private static bool IsAscii(byte[] value) => !value.Any(character => character is >= 0x80 or < 0x20 or 0x7F);

    // A readable stand-in for readers that ignore PAX records. The PAX path is the name that counts.
    private static byte[] Sanitized(byte[] path, int length) =>
        path.Take(length).Select(character => character is >= 0x20 and < 0x7F ? character : (byte)'_').ToArray();

    // The header splits a name at a slash: at most 155 bytes of prefix and 100 of name.
    private static bool TrySplit(byte[] name, out byte[] prefix, out byte[] shortName)
    {
        prefix = [];
        shortName = [];
        for (var index = Math.Min(155, name.Length - 2); index > 0; index--)
        {
            if (name[index] != (byte)'/')
                continue;
            if (name.Length - index - 1 is > 0 and <= 100)
            {
                prefix = name[..index];
                shortName = name[(index + 1)..];
                return true;
            }
        }
        return false;
    }
}
