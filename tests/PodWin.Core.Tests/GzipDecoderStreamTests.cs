using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>Builds the bits of a deflate stream by hand, for streams that no compressor writes.</summary>
internal sealed class DeflateBits
{
    private readonly List<byte> bytes = [];
    private int current;
    private int count;

    /// <summary>Writes the lowest <paramref name="length"/> bits of the value, the lowest first.</summary>
    public DeflateBits Bits(int value, int length)
    {
        for (var i = 0; i < length; i++)
        {
            current |= ((value >> i) & 1) << count;
            if (++count == 8)
            {
                bytes.Add((byte)current);
                current = 0;
                count = 0;
            }
        }
        return this;
    }

    /// <summary>A Huffman code. It is written from its highest bit to its lowest, unlike a number.</summary>
    public DeflateBits Code(int code, int length)
    {
        for (var i = length - 1; i >= 0; i--)
            Bits((code >> i) & 1, 1);
        return this;
    }

    public DeflateBits BlockHeader(bool final, int type) => Bits(final ? 1 : 0, 1).Bits(type, 2);

    /// <summary>A symbol of the fixed literal and length code: a literal, the end of the block, or a length.</summary>
    public DeflateBits FixedSymbol(int symbol) => symbol switch
    {
        < 144 => Code(0x30 + symbol, 8),
        < 256 => Code(0x190 + symbol - 144, 9),
        < 280 => Code(symbol - 256, 7),
        _ => Code(0xC0 + symbol - 280, 8)
    };

    public DeflateBits FixedDistance(int symbol) => Code(symbol, 5);

    /// <summary>A stored block, from the next whole byte on.</summary>
    public DeflateBits Stored(bool final, byte[] data, int lengthField = -1, int complementField = -1)
    {
        BlockHeader(final, 0);
        if (count != 0)
            Bits(0, 8 - count);
        var length = lengthField >= 0 ? lengthField : data.Length;
        var complement = complementField >= 0 ? complementField : length ^ 0xFFFF;
        Bits(length, 16).Bits(complement, 16);
        foreach (var value in data)
            Bits(value, 8);
        return this;
    }

    public byte[] ToArray()
    {
        var result = bytes.ToList();
        if (count > 0)
            result.Add((byte)current);
        return [.. result];
    }
}

public sealed class GzipDecoderStreamTests
{
    private static readonly byte[] plainHeader = [0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF];

    /// <summary>A gzip member of the given deflate data, with the trailer for the given content.</summary>
    private static byte[] Member(byte[] deflate, byte[] content, byte[]? header = null, uint? crc = null, uint? size = null)
    {
        var trailer = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(0, 4), crc ?? Crc32.Update(0, content));
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(4, 4), size ?? (uint)content.Length);
        return [.. header ?? plainHeader, .. deflate, .. trailer];
    }

    private static byte[] Gzip(byte[] data, CompressionLevel level = CompressionLevel.Optimal) => TestArchive.Gzip(data, level);

    private static byte[] Decode(byte[] gzip, ImageArchiveLimits? limits = null, int chunk = 1 << 20, Stream? source = null)
    {
        limits ??= ImageArchiveLimits.Default;
        using var decoder = new GzipDecoderStream(source ?? new MemoryStream(gzip), limits, new GzipBlockBudget(limits), default);
        using var output = new MemoryStream();
        var buffer = new byte[chunk];
        int read;
        while ((read = decoder.Read(buffer, 0, buffer.Length)) > 0)
            output.Write(buffer, 0, read);
        // The end stays the end.
        Assert.Equal(0, decoder.Read(buffer, 0, buffer.Length));
        return output.ToArray();
    }

    private static ImageArchiveRefusedException Refusal(byte[] gzip, ImageArchiveLimits? limits = null) =>
        Assert.Throws<ImageArchiveRefusedException>(() => Decode(gzip, limits));

    private static byte[] Text(int length)
    {
        var words = new[] { "layer", "image", "docker", "podman", "archive", "the", "of", "and", "tar", "gzip", "\n" };
        var random = new Random(7);
        var builder = new StringBuilder();
        while (builder.Length < length)
            builder.Append(words[random.Next(words.Length)]).Append(' ');
        return Encoding.ASCII.GetBytes(builder.ToString(0, length));
    }

    private static byte[] RandomBytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    public static TheoryData<string, int> Contents() => new()
    {
        { "empty", 0 },
        { "one", 1 },
        { "text", 100 },
        { "text", 32768 },
        { "text", 300_000 },
        { "random", 100 },
        { "random", 32768 },
        { "random", 300_000 },
        { "zeros", 100 },
        { "zeros", 65536 },
        { "zeros", 3_000_000 },
        { "pattern", 32767 },
        { "pattern", 131072 },
        { "pattern", 300_000 },
        { "mixed", 300_000 },
        { "mixed", 3_000_000 }
    };

    private static byte[] Content(string kind, int length) => kind switch
    {
        "empty" => [],
        "one" => [42],
        "text" => Text(length),
        "random" => RandomBytes(length),
        "zeros" => new byte[length],
        // Matches that overlap themselves, and distances all the way to the window size.
        "pattern" => Enumerable.Range(0, length).Select(i => (byte)(i % 7 == 0 ? i / 7 % 251 : i % 5)).ToArray(),
        "mixed" => [.. Text(length / 3), .. RandomBytes(length / 3, 2), .. new byte[length / 3], .. Text(length - 3 * (length / 3))],
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    [Theory]
    [MemberData(nameof(Contents))]
    public void WhatALibraryCompressesComesOutUnchanged(string kind, int length)
    {
        var content = Content(kind, length);
        foreach (var level in new[] { CompressionLevel.Optimal, CompressionLevel.Fastest, CompressionLevel.SmallestSize, CompressionLevel.NoCompression })
            Assert.True(content.AsSpan().SequenceEqual(Decode(Gzip(content, level))), $"{kind} {length} {level}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(512)]
    [InlineData(4093)]
    public void TheSameBytesComeOutWhateverTheSizeOfTheReads(int chunk)
    {
        var content = Content("mixed", 400_000);
        var gzip = Gzip(content);
        Assert.True(content.AsSpan().SequenceEqual(Decode(gzip, chunk: chunk)));
    }

    private sealed class SlowStream(byte[] bytes, int most) : Stream
    {
        private int position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var take = Math.Min(Math.Min(count, most), bytes.Length - position);
            Array.Copy(bytes, position, buffer, offset, take);
            position += take;
            return take;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(1000)]
    public void ASourceThatGivesItsBytesInSmallPiecesIsReadTheSame(int most)
    {
        var content = Content("mixed", 300_000);
        foreach (var level in new[] { CompressionLevel.Optimal, CompressionLevel.NoCompression })
        {
            var gzip = Gzip(content, level);
            Assert.True(content.AsSpan().SequenceEqual(Decode(gzip, source: new SlowStream(gzip, most))));
        }
    }

    // Written by Go's compress/gzip, which chooses other blocks than the library does: Huffman codes only; the default level
    // with a flush after every 100 bytes and a name, a comment and an extra field in the header; and stored blocks.
    // The content is "go gzip test of a layer " twelve times.
    [Theory]
    [InlineData("H4sIAAAAAAAA/wTAsQkAIAxE0VX+ailiEIQTvcZM7ytRPTfOazQIVrw8lKieG+c1GgQrXh5KVM+N8xoNghUvDyWq58Z5jQbBipeHEtVz47xGg2DFy0OJ6rlxXqNBsOLloUT13Div0SBY8fJQonpunNdoEKx4eShRPTfOazQIVrw8lKieG+c1GgQrXh5KVM+N8xoNghUvDyWq58Z5jQbBipeHHwAA//9/vMzzIAEAAA==")]
    [InlineData("H4sIHAAAAAAA/wQAAQIDBGxheWVyLnRhcgBtYWRlIGJ5IGdvAErPV0ivyixQKEktLlHIT1NIVMhJrEwtUqCmOAAAAP//ooc4AAAA//+ilTgAAAD//wEAAP//f7zM8yABAAA=")]
    [InlineData("H4sIAAAAAAAA/wAgAd/+Z28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgZ28gZ3ppcCB0ZXN0IG9mIGEgbGF5ZXIgAQAA//9/vMzzIAEAAA==")]
    public void WhatGoWritesComesOutUnchanged(string base64)
    {
        var expected = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("go gzip test of a layer ", 12)));
        Assert.Equal(expected, Decode(Convert.FromBase64String(base64)));
    }

    [Fact]
    public void ABlockThatReachesAcrossTheWholeWindowIsCopiedRight()
    {
        // 32,768 bytes back is the longest distance, and a match of 258 bytes is the longest match.
        var head = RandomBytes(32768, 3);
        var content = new byte[head.Length * 3];
        for (var i = 0; i < 3; i++)
            head.CopyTo(content, i * head.Length);
        Assert.True(content.AsSpan().SequenceEqual(Decode(Gzip(content, CompressionLevel.SmallestSize))));
    }

    [Fact]
    public void TheHeaderMayCarryAnExtraFieldANameACommentAndACheckSum()
    {
        var content = Text(5000);
        var deflate = DeflateOf(content);
        var header = new List<byte> { 0x1F, 0x8B, 8, 0x04 | 0x08 | 0x10 | 0x02, 1, 2, 3, 4, 0, 3 };
        header.AddRange([5, 0, 1, 2, 3, 4, 5]);
        header.AddRange(Encoding.ASCII.GetBytes("layer.tar\0"));
        header.AddRange(Encoding.ASCII.GetBytes("a comment\0"));
        var headerCrc = Crc32.Update(0, [.. header]);
        header.AddRange([(byte)headerCrc, (byte)(headerCrc >> 8)]);
        Assert.True(content.AsSpan().SequenceEqual(Decode(Member(deflate, content, [.. header]))));

        // The check sum of the header has to be right too.
        header[^1] ^= 1;
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(Member(deflate, content, [.. header])).Reason);
    }

    // The deflate data of a library, without its gzip wrapper.
    private static byte[] DeflateOf(byte[] content)
    {
        var gzip = Gzip(content);
        return gzip[10..^8];
    }

    [Theory]
    [InlineData(0x20)]
    [InlineData(0x40)]
    [InlineData(0x80)]
    public void ReservedFlagsAreRefused(int flags)
    {
        var header = plainHeader.ToArray();
        header[3] = (byte)flags;
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(Member(DeflateOf([1]), [1], header)).Reason);
    }

    [Fact]
    public void AnotherMethodThanDeflateIsRefused()
    {
        var header = plainHeader.ToArray();
        header[2] = 7;
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(Member(DeflateOf([1]), [1], header)).Reason);
    }

    [Fact]
    public void ANameWithoutAnEndIsRefusedAtTheLimitAndNotReadForEver()
    {
        var header = plainHeader.ToArray();
        header[3] = 0x08;
        var gzip = new byte[header.Length + 200_000];
        header.CopyTo(gzip, 0);
        Array.Fill(gzip, (byte)'a', header.Length, 200_000);
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(gzip).Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(9)]
    [InlineData(10)]
    public void AFileThatEndsInTheHeaderIsDamagedAndNotEmpty(int length)
    {
        var gzip = Gzip(Text(1000))[..length];
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(gzip).Reason);
    }

    [Fact]
    public void EveryCutOfAStreamIsRefusedAndNeverEndsEarlyAsASuccess()
    {
        var content = Content("mixed", 40_000);
        foreach (var level in new[] { CompressionLevel.Optimal, CompressionLevel.NoCompression })
        {
            var gzip = Gzip(content, level);
            // All cuts inside the header and the trailer, and one in every 97 bytes of the data.
            var cuts = Enumerable.Range(0, 40).Concat(Enumerable.Range(gzip.Length - 40, 40)).Concat(Enumerable.Range(0, gzip.Length / 97).Select(i => i * 97));
            foreach (var cut in cuts.Where(cut => cut < gzip.Length).Distinct())
            {
                var exception = Assert.ThrowsAny<Exception>(() => Decode(gzip[..cut]));
                var refusal = Assert.IsType<ImageArchiveRefusedException>(exception);
                Assert.Equal(ImageArchiveRefusal.GzipDamaged, refusal.Reason);
            }
        }
    }

    [Fact]
    public void AWrongCheckSumOrLengthIsRefused()
    {
        var content = Text(3000);
        var deflate = DeflateOf(content);
        Assert.Equal(content, Decode(Member(deflate, content)));
        Assert.Equal("checksum", Refusal(Member(deflate, content, crc: Crc32.Update(0, content) ^ 1)).Detail);
        Assert.Equal("checksum", Refusal(Member(deflate, content, size: (uint)content.Length + 1)).Detail);
        Assert.Equal("checksum", Refusal(Member(deflate, content, size: (uint)content.Length ^ 0x80000000u)).Detail);
    }

    [Fact]
    public void DataAfterTheMemberIsNamedForWhatItIs()
    {
        var gzip = Gzip(Text(3000));
        Assert.Equal(ImageArchiveRefusal.GzipTrailingData, Refusal([.. gzip, 0]).Reason);
        Assert.Equal(ImageArchiveRefusal.GzipTrailingData, Refusal([.. gzip, .. new byte[512]]).Reason);
        Assert.Equal(ImageArchiveRefusal.GzipTrailingData, Refusal([.. gzip, .. "tail"u8.ToArray()]).Reason);
        Assert.Equal(ImageArchiveRefusal.GzipTrailingData, Refusal([.. gzip, 0x1F]).Reason);
        // A second member, whole or only begun.
        Assert.Equal(ImageArchiveRefusal.GzipSeveralMembers, Refusal([.. gzip, .. Gzip([1, 2, 3])]).Reason);
        Assert.Equal(ImageArchiveRefusal.GzipSeveralMembers, Refusal([.. gzip, 0x1F, 0x8B]).Reason);
        Assert.Equal(ImageArchiveRefusal.GzipSeveralMembers, Refusal([.. gzip, 0x1F, 0x8B, 8, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9]).Reason);
    }

    [Fact]
    public void AMemberThatCoversTheWholeFileIsFine()
    {
        var gzip = Gzip(Text(3000));
        Assert.Equal(Text(3000), Decode(gzip));
    }

    [Theory]
    [InlineData("block-type")]
    [InlineData("stored-length")]
    [InlineData("stored-cut")]
    [InlineData("fixed-distance-before-the-start")]
    [InlineData("fixed-distance-symbol-30")]
    [InlineData("fixed-length-symbol-286")]
    [InlineData("fixed-cut-inside-a-symbol")]
    [InlineData("dynamic-too-many-literal-codes")]
    [InlineData("dynamic-too-many-distance-codes")]
    [InlineData("dynamic-oversubscribed-code-lengths")]
    [InlineData("dynamic-incomplete-code-lengths")]
    [InlineData("dynamic-repeat-without-a-length")]
    [InlineData("dynamic-without-end-of-block")]
    [InlineData("dynamic-lengths-run-over")]
    [InlineData("dynamic-oversubscribed-literal-codes")]
    public void DeflateDataThatIsNotValidIsRefused(string defect)
    {
        var bits = new DeflateBits();
        switch (defect)
        {
            case "block-type":
                bits.BlockHeader(true, 3);
                break;
            case "stored-length":
                bits.Stored(true, [1, 2, 3], complementField: 1234);
                break;
            case "stored-cut":
                bits.Stored(true, [1, 2, 3], lengthField: 10, complementField: 10 ^ 0xFFFF);
                break;
            case "fixed-distance-before-the-start":
                // One literal, then a match of length 3 that reaches 5 bytes back.
                bits.BlockHeader(true, 1).FixedSymbol('a').FixedSymbol(257).FixedDistance(4).Bits(0, 1).FixedSymbol(256);
                break;
            case "fixed-distance-symbol-30":
                bits.BlockHeader(true, 1).FixedSymbol('a').FixedSymbol(257).FixedDistance(30).Bits(0, 13).FixedSymbol(256);
                break;
            case "fixed-length-symbol-286":
                bits.BlockHeader(true, 1).FixedSymbol('a').FixedSymbol(286).FixedSymbol(256);
                break;
            case "fixed-cut-inside-a-symbol":
                bits.BlockHeader(true, 1).FixedSymbol('a').Bits(1, 1);
                break;
            case "dynamic-too-many-literal-codes":
                bits.BlockHeader(true, 2).Bits(30, 5).Bits(0, 5).Bits(0, 4);
                break;
            case "dynamic-too-many-distance-codes":
                bits.BlockHeader(true, 2).Bits(0, 5).Bits(30, 5).Bits(0, 4);
                break;
            case "dynamic-oversubscribed-code-lengths":
                // Four symbols of the code of the code lengths, all of one bit.
                bits.BlockHeader(true, 2).Bits(0, 5).Bits(0, 5).Bits(0, 4).Bits(1, 3).Bits(1, 3).Bits(1, 3).Bits(1, 3);
                break;
            case "dynamic-incomplete-code-lengths":
                bits.BlockHeader(true, 2).Bits(0, 5).Bits(0, 5).Bits(0, 4).Bits(2, 3).Bits(0, 3).Bits(0, 3).Bits(0, 3);
                break;
            case "dynamic-repeat-without-a-length":
                // Symbol 16 repeats the length before it, and none has been given. 16 is the code 0, 17 is 10, 18 is 11.
                bits.BlockHeader(true, 2).Bits(0, 5).Bits(0, 5).Bits(0, 4).Bits(1, 3).Bits(2, 3).Bits(2, 3).Bits(0, 3)
                    .Code(0, 1).Bits(0, 2);
                break;
            case "dynamic-without-end-of-block":
                DynamicBlockWithOneLiteral(bits, endOfBlock: false);
                break;
            case "dynamic-lengths-run-over":
                // 257 literal and 1 distance lengths are asked for. A repeat of 138 zeros twice runs over the 258.
                bits.BlockHeader(true, 2).Bits(0, 5).Bits(0, 5).Bits(0, 4).Bits(0, 3).Bits(0, 3).Bits(1, 3).Bits(1, 3)
                    .Code(1, 1).Bits(127, 7).Code(1, 1).Bits(127, 7).Code(1, 1).Bits(127, 7);
                break;
            case "dynamic-oversubscribed-literal-codes":
                DynamicBlockWithOneLiteral(bits, endOfBlock: true, oversubscribe: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(defect));
        }

        var gzip = Member(bits.ToArray(), [1, 2, 3]);
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(gzip).Reason);
    }

    // A dynamic block with a code for the literal 'a' and one for the end of the block, both of one bit, and no distance code.
    // The code of the code lengths has only the lengths 0 and 1, one bit each, so every length is written as one bit.
    private static void DynamicBlockWithOneLiteral(DeflateBits bits, bool endOfBlock, bool oversubscribe = false)
    {
        // 257 codes for literals and lengths, 1 for distances, and 18 lengths for the code of the code lengths.
        bits.BlockHeader(true, 2).Bits(0, 5).Bits(0, 5).Bits(14, 4);
        // The lengths come in the order 16 17 18 0 8 7 9 6 10 5 11 4 12 3 13 2 14 1. Only 0 and 1 get one.
        var order = new[] { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1 };
        foreach (var symbol in order)
            bits.Bits(symbol is 0 or 1 ? 1 : 0, 3);
        for (var symbol = 0; symbol < 258; symbol++)
        {
            var length = symbol == 'a' || symbol == 256 && endOfBlock ? 1 : 0;
            // Three more codes of one bit make five, and two bits cannot tell five codes apart.
            if (oversubscribe && symbol is 98 or 99 or 100)
                length = 1;
            bits.Code(length, 1);
        }
        // The data: 'a' and then the end of the block.
        bits.Code(0, 1).Code(1, 1);
    }

    [Fact]
    public void AValidDynamicBlockIsDecoded()
    {
        var bits = new DeflateBits();
        DynamicBlockWithOneLiteral(bits, endOfBlock: true);
        Assert.Equal("a"u8.ToArray(), Decode(Member(bits.ToArray(), "a"u8.ToArray())));
    }

    [Fact]
    public void AValidHandMadeStreamIsDecoded()
    {
        // The fixed code: "abc", a match of 6 bytes 3 back (overlapping), the end of the block.
        var bits = new DeflateBits().BlockHeader(true, 1).FixedSymbol('a').FixedSymbol('b').FixedSymbol('c')
            .FixedSymbol(260).FixedDistance(2).FixedSymbol(256);
        var expected = "abcabcabc"u8.ToArray();
        Assert.Equal(expected, Decode(Member(bits.ToArray(), expected)));

        // Two stored blocks and an empty one in a row, then a fixed block.
        var several = new DeflateBits().Stored(false, [1, 2, 3]).Stored(false, []).Stored(false, [4, 5])
            .BlockHeader(true, 1).FixedSymbol(6).FixedSymbol(256);
        var content = new byte[] { 1, 2, 3, 4, 5, 6 };
        Assert.Equal(content, Decode(Member(several.ToArray(), content)));
    }

    [Fact]
    public void AStreamOfNothingIsAnEmptyFile()
    {
        var bits = new DeflateBits().BlockHeader(true, 1).FixedSymbol(256);
        Assert.Empty(Decode(Member(bits.ToArray(), [])));
    }

    [Theory]
    [InlineData(3, 3, true)]
    [InlineData(3, 4, false)]
    [InlineData(0, 1, false)]
    public void AMatchMayReachBackToTheFirstByteAndNotOneByteFurther(int literals, int distance, bool accepted)
    {
        var bits = new DeflateBits().BlockHeader(true, 1);
        var content = new List<byte>();
        for (var i = 0; i < literals; i++)
        {
            bits.FixedSymbol('a' + i);
            content.Add((byte)('a' + i));
        }
        DeflateBlocks.FixedMatch(bits, 3, distance);
        bits.FixedSymbol(256);

        if (accepted)
        {
            for (var i = 0; i < 3; i++)
                content.Add(content[^distance]);
            Assert.Equal(content.ToArray(), Decode(Member(bits.ToArray(), [.. content])));
        }
        else
        {
            Assert.Equal(ImageArchiveRefusal.GzipDamaged, Refusal(Member(bits.ToArray(), [1, 2, 3])).Reason);
        }
    }

    [Fact]
    public void AfterTheWindowMovesAMatchReadsTheRightByteAtEveryDistanceFromOneToTheLongest()
    {
        // Two stored blocks of 65,535 bytes fill the buffer to the point where it moves its last 32 KiB to the front. The first
        // match is the first thing after the move. A byte differs from its neighbors, so a window that is one byte off, or one
        // byte short, gives out another byte.
        var content = Enumerable.Range(0, 2 * 65_535).Select(i => (byte)(i % 251)).ToList();
        var bits = new DeflateBits();
        DeflateBlocks.StoredBlocks(bits, [.. content], final: false);
        bits.BlockHeader(true, 1);
        foreach (var distance in new[] { 32_768, 1, 32_767, 2, 16_384 })
        {
            DeflateBlocks.FixedMatch(bits, 20, distance);
            for (var i = 0; i < 20; i++)
                content.Add(content[^distance]);
        }
        bits.FixedSymbol(256);

        Assert.Equal(content.ToArray(), Decode(Member(bits.ToArray(), content.ToArray())));
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(200, false)]
    public void AStreamIsStoppedWhenItsRatioIsOverTheLimitAndNotOnlyWhenItIsFarOverIt(int ratio, bool stopped)
    {
        // A literal and a thousand matches of 258 bytes at distance 1. A match takes 13 bits, so the ratio is about 157.
        var bits = new DeflateBits().BlockHeader(true, 1).FixedSymbol('a');
        for (var i = 0; i < 1000; i++)
            DeflateBlocks.FixedMatch(bits, 258, 1);
        bits.FixedSymbol(256);
        var content = Enumerable.Repeat((byte)'a', 1 + 258 * 1000).ToArray();
        var gzip = Member(bits.ToArray(), content);
        var limits = ImageArchiveLimits.Default with { GzipRatioFloorBytes = 100_000, GzipRatio = ratio };
        Assert.InRange(content.Length / (double)gzip.Length, 150, 160);

        if (stopped)
        {
            var exception = Refusal(gzip, limits);
            Assert.Equal(ImageArchiveRefusal.ExpansionTooLarge, exception.Reason);
            Assert.Equal("100", exception.Detail);
        }
        else
        {
            Assert.Equal(content, Decode(gzip, limits));
        }
    }

    [Fact]
    public void AStreamThatExpandsFarMoreThanItsSizeIsStopped()
    {
        var limits = ImageArchiveLimits.Default with { GzipRatioFloorBytes = 100_000, GzipRatio = 50 };
        var bomb = Gzip(new byte[5_000_000], CompressionLevel.SmallestSize);
        Assert.True(bomb.Length < 10_000);
        var exception = Refusal(bomb, limits);
        Assert.Equal(ImageArchiveRefusal.ExpansionTooLarge, exception.Reason);
        Assert.Equal("50", exception.Detail);
    }

    [Fact]
    public void TheLimitsOnExpansionNeedBothTheSizeAndTheRatio()
    {
        var limits = ImageArchiveLimits.Default with { GzipRatioFloorBytes = 100_000, GzipRatio = 50 };
        // Far over the ratio but under the size, and over the size but under the ratio.
        Assert.Equal(new byte[60_000], Decode(Gzip(new byte[60_000], CompressionLevel.SmallestSize), limits));
        var random = RandomBytes(400_000);
        Assert.Equal(random, Decode(Gzip(random), limits));
    }

    [Fact]
    public void AStreamIsNotStoppedBelowOneGibibyteWhateverItsRatioIs()
    {
        // About 280 MiB of one byte, which a layer can hold as a file of zeros, from about 300 KB: a ratio of 1,000, which is far
        // over 200. The product limits used to ask about the ratio from 256 MiB, and now ask from 1 GiB. The test reads 270 MB.
        var literalLengths = new byte[286];
        literalLengths['a'] = 2;
        literalLengths[256] = 2;
        literalLengths[285] = 1;
        var distanceLengths = new byte[30];
        distanceLengths[0] = 1;
        var literal = HuffmanCodes.From(literalLengths);
        var distance = HuffmanCodes.From(distanceLengths);
        var bits = new DeflateBits();
        DeflateBlocks.Header(bits, true, literalLengths, distanceLengths);
        literal.Write(bits, 'a');
        for (var i = 0; i < 1_100_000; i++)
            DeflateBlocks.Match(bits, literal, distance, 258, 1);
        literal.Write(bits, 256);
        var gzip = Member(bits.ToArray(), []);
        const long wanted = 270_000_000;
        Assert.True(wanted > 256L * 1024 * 1024 && wanted / (double)gzip.Length > 500);

        using var decoder = new GzipDecoderStream(
            new MemoryStream(gzip), ImageArchiveLimits.Default, new GzipBlockBudget(ImageArchiveLimits.Default), default);
        var buffer = new byte[1 << 16];
        long read = 0;
        while (read < wanted)
        {
            var count = decoder.Read(buffer, 0, buffer.Length);
            Assert.True(count > 0);
            read += count;
        }
    }

    [Fact]
    public void AStreamThatIsStoppedIsStoppedBeforeItIsReadToTheEnd()
    {
        var limits = ImageArchiveLimits.Default with { GzipRatioFloorBytes = 100_000, GzipRatio = 50 };
        using var decoder = new GzipDecoderStream(
            new MemoryStream(Gzip(new byte[50_000_000], CompressionLevel.SmallestSize)), limits, new GzipBlockBudget(limits), default);
        var buffer = new byte[64 * 1024];
        long total = 0;
        var exception = Assert.Throws<ImageArchiveRefusedException>(() =>
        {
            int read;
            while ((read = decoder.Read(buffer, 0, buffer.Length)) > 0)
                total += read;
        });
        Assert.Equal(ImageArchiveRefusal.ExpansionTooLarge, exception.Reason);
        Assert.True(total < 1_000_000, $"{total} bytes came out before the stop.");
    }

    [Fact]
    public void ACanceledReadStops()
    {
        using var source = new CancellationTokenSource();
        using var decoder = new GzipDecoderStream(
            new MemoryStream(Gzip(Content("mixed", 3_000_000))), ImageArchiveLimits.Default,
            new GzipBlockBudget(ImageArchiveLimits.Default), source.Token);
        var buffer = new byte[4096];
        Assert.True(decoder.Read(buffer, 0, buffer.Length) > 0);
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
        {
            while (decoder.Read(buffer, 0, buffer.Length) > 0)
            {
            }
        });
    }

    [Fact]
    public void TheCheckSumIsTheOneOfTheStandard()
    {
        Assert.Equal(0xCBF43926u, Crc32.Update(0, "123456789"u8));
        Assert.Equal(0u, Crc32.Update(0, []));
        var data = RandomBytes(1000, 5);
        // The slices of eight bytes and the single bytes agree, and so do pieces and the whole.
        for (var length = 0; length <= 40; length++)
        {
            uint one = 0;
            foreach (var value in data.AsSpan(0, length))
                one = Crc32.Update(one, [value]);
            Assert.Equal(one, Crc32.Update(0, data.AsSpan(0, length)));
        }
        Assert.Equal(Crc32.Update(0, data), Crc32.Update(Crc32.Update(0, data.AsSpan(0, 333)), data.AsSpan(333)));
    }
}
