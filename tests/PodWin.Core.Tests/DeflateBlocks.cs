using System.Buffers.Binary;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>A canonical Huffman code (RFC 1951, 3.2.2) for a list of code lengths, to write symbols with.</summary>
internal sealed class HuffmanCodes
{
    private readonly int[] codes;
    private readonly byte[] lengths;

    private HuffmanCodes(int[] codes, byte[] lengths)
    {
        this.codes = codes;
        this.lengths = lengths;
    }

    public int Length(int symbol) => lengths[symbol];

    /// <summary>The code of a symbol as a number, whose highest bit is the first one that is written.</summary>
    public int Code(int symbol) => codes[symbol];

    public static HuffmanCodes From(IReadOnlyList<byte> lengths)
    {
        var counts = new int[16];
        foreach (var length in lengths)
            counts[length]++;
        counts[0] = 0;
        var next = new int[16];
        var code = 0;
        for (var length = 1; length <= 15; length++)
        {
            code = (code + counts[length - 1]) << 1;
            next[length] = code;
        }
        var codes = new int[lengths.Count];
        for (var symbol = 0; symbol < lengths.Count; symbol++)
        {
            if (lengths[symbol] != 0)
                codes[symbol] = next[lengths[symbol]]++;
        }
        return new(codes, [.. lengths]);
    }

    public DeflateBits Write(DeflateBits bits, int symbol)
    {
        if (lengths[symbol] == 0)
            throw new ArgumentException($"The code has no symbol {symbol}.", nameof(symbol));
        return bits.Code(codes[symbol], lengths[symbol]);
    }
}

/// <summary>The kinds of deflate block that a test can write with no output.</summary>
public enum DeflateBlockKind
{
    /// <summary>The smallest block of dynamic codes.</summary>
    Dynamic,

    /// <summary>A block of dynamic codes that costs the decoder most for its size.</summary>
    DynamicDeep,

    /// <summary>A block of the fixed code, which has no tables.</summary>
    Fixed,

    /// <summary>A stored block, which has no codes.</summary>
    Stored
}

/// <summary>
/// Writes dynamic blocks of a deflate stream (RFC 1951, 3.2.7) from code lengths that a test chooses, which no compressor
/// would choose: codes of 15 bits, blocks without output, codes that are not complete.
/// </summary>
internal static class DeflateBlocks
{
    private static readonly int[] codeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    public static readonly int[] LengthBase =
        [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];

    public static readonly int[] LengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];

    public static readonly int[] DistanceBase =
        [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];

    public static readonly int[] DistanceExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];

    /// <summary>
    /// The lengths of a complete code of the given number of symbols that is as deep as it can be: 1, 2, 3 and so on, and the
    /// last length twice. With 16 symbols the longest codes have the 15 bits that deflate allows. The lengths are for the
    /// symbols from 0 up, and the rest of the alphabet has none.
    /// </summary>
    public static byte[] DeepCode(int symbols, int alphabet = 286)
    {
        if (symbols < 2 || symbols > Math.Min(16, alphabet))
            throw new ArgumentOutOfRangeException(nameof(symbols));
        var lengths = new byte[alphabet];
        for (var i = 0; i < symbols; i++)
            lengths[i] = (byte)Math.Min(i + 1, symbols - 1);
        return lengths;
    }

    /// <summary>
    /// Writes the header of a dynamic block. The lengths of the literal and length alphabet have 257 to 286 entries and the
    /// distance lengths 1 to 30. The code of the code lengths is made complete, whatever the lengths are.
    /// </summary>
    public static DeflateBits Header(DeflateBits bits, bool final, byte[] literalLengths, byte[] distanceLengths)
    {
        var items = new List<(int Symbol, int ExtraBits, int ExtraValue)>();
        var all = literalLengths.Concat(distanceLengths).ToArray();
        for (var i = 0; i < all.Length;)
        {
            if (all[i] != 0)
            {
                items.Add((all[i], 0, 0));
                i++;
                continue;
            }
            var run = 0;
            while (i + run < all.Length && all[i + run] == 0)
                run++;
            i += run;
            while (run > 0)
            {
                if (run >= 11)
                {
                    var take = Math.Min(run, 138);
                    items.Add((18, 7, take - 11));
                    run -= take;
                }
                else if (run >= 3)
                {
                    items.Add((17, 3, run - 3));
                    run = 0;
                }
                else
                {
                    items.Add((0, 0, 0));
                    run--;
                }
            }
        }

        var used = items.Select(item => item.Symbol).Distinct().Order().ToList();
        // A code with one symbol is not complete. A second symbol that is never used makes it so.
        for (var spare = 0; used.Count < 2; spare++)
        {
            if (!used.Contains(spare))
                used = [.. used.Append(spare).Order()];
        }
        var depth = 1;
        while (1 << depth < used.Count)
            depth++;
        var shallow = (1 << depth) - used.Count;
        var codeLengths = new byte[19];
        for (var i = 0; i < used.Count; i++)
            codeLengths[used[i]] = (byte)(i < shallow ? depth - 1 : depth);
        var codes = HuffmanCodes.From(codeLengths);

        var count = 19;
        while (count > 4 && codeLengths[codeLengthOrder[count - 1]] == 0)
            count--;
        bits.BlockHeader(final, 2).Bits(literalLengths.Length - 257, 5).Bits(distanceLengths.Length - 1, 5).Bits(count - 4, 4);
        for (var i = 0; i < count; i++)
            bits.Bits(codeLengths[codeLengthOrder[i]], 3);
        foreach (var (symbol, extraBits, extraValue) in items)
        {
            codes.Write(bits, symbol);
            if (extraBits > 0)
                bits.Bits(extraValue, extraBits);
        }
        return bits;
    }

    /// <summary>A match of the given length and distance, in the codes of a dynamic block.</summary>
    public static DeflateBits Match(DeflateBits bits, HuffmanCodes literal, HuffmanCodes distanceCodes, int length, int distance)
    {
        var lengthSymbol = Array.FindLastIndex(LengthBase, value => value <= length);
        literal.Write(bits, 257 + lengthSymbol);
        bits.Bits(length - LengthBase[lengthSymbol], LengthExtra[lengthSymbol]);
        var distanceSymbol = Array.FindLastIndex(DistanceBase, value => value <= distance);
        distanceCodes.Write(bits, distanceSymbol);
        return bits.Bits(distance - DistanceBase[distanceSymbol], DistanceExtra[distanceSymbol]);
    }

    /// <summary>A match in a block of the fixed code.</summary>
    public static DeflateBits FixedMatch(DeflateBits bits, int length, int distance)
    {
        var lengthSymbol = Array.FindLastIndex(LengthBase, value => value <= length);
        bits.FixedSymbol(257 + lengthSymbol);
        bits.Bits(length - LengthBase[lengthSymbol], LengthExtra[lengthSymbol]);
        var distanceSymbol = Array.FindLastIndex(DistanceBase, value => value <= distance);
        bits.FixedDistance(distanceSymbol);
        return bits.Bits(distance - DistanceBase[distanceSymbol], DistanceExtra[distanceSymbol]);
    }

    /// <summary>
    /// A block of the kind that costs the decoder most for its size: both codes are as deep as they can be, and the block has
    /// no output, only the end of the block. It is a little over 30 bytes.
    /// </summary>
    public static DeflateBits EmptyDeepBlock(DeflateBits bits, bool final = false)
    {
        // Symbols 0 to 14 have the codes of 2 to 15 bits, and the end of the block the shortest code of 1 bit.
        var literal = new byte[286];
        var deep = DeepCode(16, alphabet: 16);
        for (var i = 0; i < 15; i++)
            literal[i] = deep[i + 1];
        literal[256] = 1;
        var distance = DeepCode(16, alphabet: 16);
        Header(bits, final, literal, distance);
        return HuffmanCodes.From(literal).Write(bits, 256);
    }

    /// <summary>The smallest block of dynamic codes without output: one code of one bit for the end of the block, and one for a distance.</summary>
    public static DeflateBits EmptyBlock(DeflateBits bits, bool final = false)
    {
        var literal = new byte[257];
        literal[256] = 1;
        Header(bits, final, literal, [1]);
        return HuffmanCodes.From(literal).Write(bits, 256);
    }

    /// <summary>A block of the given kind that gives out nothing, which is all that the kinds have in common.</summary>
    public static DeflateBits EmptyBlockOf(DeflateBits bits, DeflateBlockKind kind, bool final = false) => kind switch
    {
        DeflateBlockKind.Dynamic => EmptyBlock(bits, final),
        DeflateBlockKind.DynamicDeep => EmptyDeepBlock(bits, final),
        DeflateBlockKind.Fixed => bits.BlockHeader(final, 1).FixedSymbol(256),
        _ => bits.Stored(final, [])
    };

    private static readonly byte[] plainHeader = [0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF];

    /// <summary>
    /// The bytes as stored blocks of at most 65,535 bytes. The last of them is the final block of the stream when
    /// <paramref name="final"/> is set, also for no bytes at all.
    /// </summary>
    public static DeflateBits StoredBlocks(DeflateBits bits, byte[] data, bool final)
    {
        var offset = 0;
        do
        {
            var take = Math.Min(65_535, data.Length - offset);
            bits.Stored(final && offset + take == data.Length, data[offset..(offset + take)]);
            offset += take;
        }
        while (offset < data.Length);
        return bits;
    }

    /// <summary>A gzip member of the given deflate data, with the trailer for the given content.</summary>
    public static byte[] Member(byte[] deflate, byte[] content)
    {
        var trailer = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(0, 4), Crc32.Update(0, content));
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(4, 4), (uint)content.Length);
        return [.. plainHeader, .. deflate, .. trailer];
    }
}
