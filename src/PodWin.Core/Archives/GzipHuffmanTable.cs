using System.Runtime.CompilerServices;

namespace PodWin.Core.Archives;

/// <summary>
/// A canonical Huffman code (RFC 1951, 3.2.2) as lookup tables in two levels. The root table is indexed by the next ten bits of the
/// input, the first bit lowest. A code of more than ten bits points to a small table that is indexed by the bits after those ten.
/// The tables of any code have at most 2,560 entries, and not 32,768 as one table that is indexed by the longest code has. That
/// matters because a dynamic block builds its tables before it gives out anything, and a block can be 31 bytes.
/// </summary>
internal sealed class GzipHuffmanTable
{
    /// <summary>The bits that index the root table. A code that is shorter has a root table that its longest code indexes.</summary>
    public const int RootBits = 10;

    // A table of 2^s entries after the root has a code of 10 + s bits in it, and in a complete code that means at least s + 1
    // symbols. So the tables after the root have at most 2^5 / 6 = 5.34 entries for a symbol, and the 286 symbols of the largest
    // alphabet fill at most 1,527 of them. A canonical code needs about one for each symbol with a code of more than ten bits.
    private const int subTableEntries = 1536;

    // An entry that is not negative is a symbol and the length of its code: (symbol << 4) | length. It is 0 for bits that start
    // no code. A negative entry points to a table after the root: the sign bit, where the table starts, and the number of bits
    // that index it. The length of a symbol in such a table is the whole length of its code.
    public int[] Entries { get; } = new int[(1 << RootBits) + subTableEntries];

    /// <summary>Selects the root entry from the next bits.</summary>
    public int Mask { get; private set; }

    /// <summary>The entries that the code uses, which is what building it cost.</summary>
    public int Size { get; private set; }

    /// <summary>The entry after a pointer, for the same bits that gave the pointer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int After(int pointer, ulong bits) =>
        ((pointer >> 4) & 0x7FFFFFF) + ((int)(bits >> RootBits) & ((1 << (pointer & 15)) - 1));

    /// <summary>The symbol and length of the code that starts the bits, as one entry, or 0 when no code does.</summary>
    public int Lookup(ulong bits)
    {
        var entry = Entries[(int)bits & Mask];
        return entry < 0 ? Entries[After(entry, bits)] : entry;
    }

    public void Build(ReadOnlySpan<byte> lengths, bool mustBeComplete)
    {
        Span<int> count = stackalloc int[16];
        foreach (var length in lengths)
            count[length]++;
        count[0] = 0;
        var max = 15;
        while (max > 0 && count[max] == 0)
            max--;
        if (max == 0)
        {
            // No code at all.
            Mask = 0;
            Size = 1;
            Entries[0] = 0;
            return;
        }

        var left = 1;
        for (var length = 1; length <= 15; length++)
        {
            left = (left << 1) - count[length];
            if (left < 0)
                throw Damaged();
        }
        // A set of codes must be complete. Only one code of one bit may be alone, for a block with a single symbol.
        if (left > 0 && (mustBeComplete || max != 1))
            throw Damaged();

        Span<int> next = stackalloc int[16];
        var code = 0;
        for (var length = 1; length <= max; length++)
        {
            code = (code + count[length - 1]) << 1;
            next[length] = code;
        }

        // The codes as the input shows them: the first bit is the lowest.
        Span<int> reversed = stackalloc int[lengths.Length];
        for (var symbol = 0; symbol < lengths.Length; symbol++)
        {
            var length = lengths[symbol];
            if (length != 0)
                reversed[symbol] = Reverse(next[length]++, length);
        }

        var rootBits = Math.Min(max, RootBits);
        var rootSize = 1 << rootBits;
        var rootMask = rootSize - 1;
        Array.Clear(Entries, 0, rootSize);
        var size = rootSize;
        if (max > RootBits)
        {
            // A root entry whose bits start a longer code needs a table, as big as its longest code requires.
            Span<byte> tableBits = stackalloc byte[rootSize];
            for (var symbol = 0; symbol < lengths.Length; symbol++)
            {
                var length = lengths[symbol];
                if (length > RootBits)
                {
                    var index = reversed[symbol] & rootMask;
                    tableBits[index] = (byte)Math.Max(tableBits[index], length - RootBits);
                }
            }
            for (var index = 0; index < rootSize; index++)
            {
                if (tableBits[index] == 0)
                    continue;
                var tableSize = 1 << tableBits[index];
                if (size + tableSize > Entries.Length)
                    throw Damaged();
                Array.Clear(Entries, size, tableSize);
                Entries[index] = int.MinValue | (size << 4) | tableBits[index];
                size += tableSize;
            }
        }

        for (var symbol = 0; symbol < lengths.Length; symbol++)
        {
            var length = lengths[symbol];
            if (length == 0)
                continue;
            var entry = (symbol << 4) | length;
            if (length <= rootBits)
            {
                for (var index = reversed[symbol]; index < rootSize; index += 1 << length)
                    Entries[index] = entry;
                continue;
            }
            var pointer = Entries[reversed[symbol] & rootMask];
            var start = (pointer >> 4) & 0x7FFFFFF;
            var tableSize = 1 << (pointer & 15);
            for (var index = reversed[symbol] >> RootBits; index < tableSize; index += 1 << (length - RootBits))
                Entries[start + index] = entry;
        }
        Mask = rootMask;
        Size = size;
    }

    private static ImageArchiveRefusedException Damaged() => new(ImageArchiveRefusal.GzipDamaged, detail: "data");

    private static int Reverse(int code, int length)
    {
        var result = 0;
        for (var i = 0; i < length; i++)
        {
            result = (result << 1) | (code & 1);
            code >>= 1;
        }
        return result;
    }
}
