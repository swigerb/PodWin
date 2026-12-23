using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

public sealed class GzipDynamicBlockTests
{
    // A gzip member of the given number of blocks of the given kind, which give out nothing, and a last block that ends it. The
    // first output is stored in front of the blocks.
    private static byte[] EmptyBlocks(int count, Func<DeflateBits, bool, DeflateBits> block, byte[]? firstOutput = null)
    {
        var content = firstOutput ?? [];
        var bits = new DeflateBits();
        if (content.Length > 0)
            DeflateBlocks.StoredBlocks(bits, content, final: false);
        for (var i = 0; i < count; i++)
            block(bits, false);
        bits.BlockHeader(true, 1).FixedSymbol(256);
        return DeflateBlocks.Member(bits.ToArray(), content);
    }

    private static byte[] Decode(byte[] gzip, ImageArchiveLimits? limits = null, Stream? source = null)
    {
        using var decoder = new GzipDecoderStream(source ?? new MemoryStream(gzip), limits ?? ImageArchiveLimits.Default, default);
        using var output = new MemoryStream();
        decoder.CopyTo(output);
        return output.ToArray();
    }

    private static ImageArchiveRefusedException Refuse(byte[] gzip, ImageArchiveLimits? limits = null) =>
        Assert.Throws<ImageArchiveRefusedException>(() => Decode(gzip, limits));

    [Fact]
    public void AStreamOfDynamicBlocksThatGiveOutNothingIsRefusedBeforeItIsRead()
    {
        // About 1 MiB of the block that costs a decoder most for its size: it builds two tables for 31 bytes of input.
        var gzip = EmptyBlocks(33_826, DeflateBlocks.EmptyDeepBlock);
        var source = new MemoryStream(gzip);

        var refusal = Assert.Throws<ImageArchiveRefusedException>(() => Decode(gzip, source: source));

        Assert.Equal(ImageArchiveRefusal.GzipDamaged, refusal.Reason);
        Assert.Equal("blocks", refusal.Detail);
        Assert.True(source.Position <= 64 * 1024, $"The decoder read {source.Position} of {gzip.Length} bytes before it refused.");
    }

    [Theory]
    [InlineData(1024, true)]
    [InlineData(1025, false)]
    public void AStreamMayHaveAnAllowanceOfDynamicBlocksThatGiveOutNothingAndNotOneMore(int blocks, bool accepted)
    {
        var gzip = EmptyBlocks(blocks, DeflateBlocks.EmptyBlock);

        if (accepted)
            Assert.Empty(Decode(gzip));
        else
            Assert.Equal("blocks", Refuse(gzip).Detail);
    }

    [Theory]
    [InlineData(3072, 3, true)]
    [InlineData(3071, 3, false)]
    [InlineData(3071, 2, true)]
    [InlineData(3072, 4, false)]
    // More output than the buffer holds: what earlier reads gave out counts, and so does what the present one has decoded.
    [InlineData(196_605, 191, true)]
    [InlineData(196_605, 192, false)]
    public void EachDynamicBlockOverTheAllowanceHasToBringAKibibyteOfOutputOnAverage(int output, int over, bool accepted)
    {
        var content = Enumerable.Range(0, output).Select(i => (byte)(i % 251)).ToArray();
        var gzip = EmptyBlocks(1024 + over, DeflateBlocks.EmptyBlock, content);

        if (accepted)
            Assert.Equal(content, Decode(gzip));
        else
            Assert.Equal("blocks", Refuse(gzip).Detail);
    }

    [Fact]
    public void AnyNumberOfDynamicBlocksThatBringAKibibyteEachIsAccepted()
    {
        // The literal a and four matches of 258 bytes at distance 1 make 1,033 bytes. The code of the distances has one symbol.
        var literalLengths = new byte[286];
        literalLengths['a'] = 2;
        literalLengths[256] = 2;
        literalLengths[285] = 1;
        var distanceLengths = new byte[30];
        distanceLengths[0] = 1;
        var literal = HuffmanCodes.From(literalLengths);
        var distance = HuffmanCodes.From(distanceLengths);
        const int blocks = 3000;
        var bits = new DeflateBits();
        for (var i = 0; i < blocks; i++)
        {
            DeflateBlocks.Header(bits, i == blocks - 1, literalLengths, distanceLengths);
            literal.Write(bits, 'a');
            for (var match = 0; match < 4; match++)
                DeflateBlocks.Match(bits, literal, distance, 258, 1);
            literal.Write(bits, 256);
        }
        var content = Enumerable.Repeat((byte)'a', blocks * 1033).ToArray();

        Assert.Equal(content, Decode(DeflateBlocks.Member(bits.ToArray(), content)));
    }

    [Fact]
    public void OnlyBlocksOfDynamicCodesAreCounted()
    {
        // Blocks of the fixed code and stored blocks need no tables, and cost no more than their size.
        var bits = new DeflateBits();
        for (var i = 0; i < 3000; i++)
        {
            bits.BlockHeader(false, 1).FixedSymbol(256);
            bits.Stored(false, []);
        }
        bits.BlockHeader(true, 1).FixedSymbol(256);

        Assert.Empty(Decode(DeflateBlocks.Member(bits.ToArray(), [])));
    }

    private static int Reverse(int code, int length)
    {
        var result = 0;
        for (var i = 0; i < length; i++)
        {
            result = (result << 1) | ((code >> i) & 1);
        }
        return result;
    }

    // Builds the table of a code and looks up every symbol by the bits of its code, with other bits after them.
    private static GzipHuffmanTable Build(byte[] lengths)
    {
        var table = new GzipHuffmanTable();
        table.Build(lengths, mustBeComplete: true);
        var codes = HuffmanCodes.From(lengths);
        var random = new Random(5);
        for (var symbol = 0; symbol < lengths.Length; symbol++)
        {
            if (lengths[symbol] == 0)
                continue;
            var reversed = (ulong)Reverse(codes.Code(symbol), lengths[symbol]);
            for (var trial = 0; trial < 3; trial++)
            {
                var bits = reversed | ((ulong)random.NextInt64() << lengths[symbol]);
                Assert.Equal((symbol << 4) | lengths[symbol], table.Lookup(bits));
            }
        }
        return table;
    }

    [Fact]
    public void ACodeOfFifteenBitsNeedsOneSmallTableAfterTheRoot()
    {
        var table = Build(DeflateBlocks.DeepCode(16));

        Assert.Equal((1 << GzipHuffmanTable.RootBits) + 32, table.Size);
    }

    [Fact]
    public void ACodeOfTenBitsOrLessHasOnlyTheRoot()
    {
        // The root is as big as the longest code needs, which is 5 bits here.
        var lengths = new byte[286];
        new byte[] { 1, 2, 3, 4, 5, 5 }.CopyTo(lengths, 0);

        var table = Build(lengths);

        Assert.Equal(1 << 5, table.Size);
    }

    [Theory]
    // Complete.
    [InlineData(new byte[] { 1, 1 }, false, true)]
    [InlineData(new byte[] { 1, 1 }, true, true)]
    // One code of one bit may be alone, but not in the code of the code lengths.
    [InlineData(new byte[] { 1 }, false, true)]
    [InlineData(new byte[] { 1 }, true, false)]
    // Every other code that is not complete is refused: one code of two bits, three of two bits, and a code of 15 bits that lacks
    // only the last of its codes.
    [InlineData(new byte[] { 2 }, false, false)]
    [InlineData(new byte[] { 2, 2, 2 }, false, false)]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }, false, false)]
    // More codes than the bits can tell apart.
    [InlineData(new byte[] { 1, 1, 1 }, false, false)]
    public void ACodeHasToBeCompleteExceptOneCodeOfOneBitAlone(byte[] lengths, bool mustBeComplete, bool accepted)
    {
        var table = new GzipHuffmanTable();

        if (accepted)
        {
            table.Build(lengths, mustBeComplete);
            return;
        }
        var refusal = Assert.Throws<ImageArchiveRefusedException>(() => table.Build(lengths, mustBeComplete));
        Assert.Equal(ImageArchiveRefusal.GzipDamaged, refusal.Reason);
    }

    [Fact]
    public void ACodeWithManyLongCodesNeedsAboutOneEntryAfterTheRootForEach()
    {
        // Six short codes that take 978 of the 1,024 codes of ten bits, and 46 chains of six codes from 11 to 15 bits that take
        // the last 46: 276 symbols with a code of more than ten bits.
        var lengths = new byte[286];
        var next = 0;
        foreach (var length in new byte[] { 1, 2, 3, 4, 6, 9 })
            lengths[next++] = length;
        for (var chain = 0; chain < 46; chain++)
        {
            foreach (var length in new byte[] { 11, 12, 13, 14, 15, 15 })
                lengths[next++] = length;
        }

        var table = Build(lengths);

        Assert.InRange(table.Size, 1 << GzipHuffmanTable.RootBits, (1 << GzipHuffmanTable.RootBits) + 300);
    }

    // The depth of each leaf of a random tree in which every node has two leaves or none, and no leaf is deeper than 15. A skew
    // near 1 splits one of the deepest leaves again and again, which makes a chain of long codes.
    private static int[] RandomDepths(Random random, int leaves, double skew)
    {
        var depths = new List<int> { 0 };
        while (depths.Count < leaves)
        {
            var open = Enumerable.Range(0, depths.Count).Where(i => depths[i] < 15).ToList();
            var pick = random.NextDouble() < skew ? open.MaxBy(i => depths[i]) : open[random.Next(open.Count)];
            depths[pick]++;
            depths.Add(depths[pick]);
        }
        return [.. depths];
    }

    private static byte[] RandomCode(Random random, int alphabet, int count, double skew, params int[] required)
    {
        var symbols = new HashSet<int>(required);
        while (symbols.Count < count)
            symbols.Add(random.Next(alphabet));
        var lengths = new byte[alphabet];
        if (symbols.Count == 1)
        {
            // One code of one bit is the only set of codes that does not have to be complete.
            lengths[symbols.Single()] = 1;
            return lengths;
        }
        var depths = RandomDepths(random, symbols.Count, skew).OrderBy(_ => random.Next()).ToArray();
        var index = 0;
        foreach (var symbol in symbols.Order())
            lengths[symbol] = (byte)depths[index++];
        return lengths;
    }

    private static int CountOfSymbols(Random random) => random.Next(4) switch
    {
        0 => random.Next(3, 20),
        1 => random.Next(20, 120),
        _ => random.Next(120, 287)
    };

    // One to three blocks of random codes, with random literals and matches that those codes can write.
    private static (byte[] Deflate, byte[] Output, int Deepest) RandomStream(int seed)
    {
        var random = new Random(seed);
        var bits = new DeflateBits();
        var output = new List<byte>();
        var deepest = 0;
        var blocks = random.Next(1, 4);
        for (var block = 0; block < blocks; block++)
        {
            var literalLengths = RandomCode(
                random, 286, CountOfSymbols(random), random.NextDouble(), 256, random.Next(256), random.Next(256));
            var distanceLengths = RandomCode(random, 30, random.Next(1, 31), random.NextDouble());
            deepest = Math.Max(deepest, Math.Max(literalLengths.Max(), distanceLengths.Max()));
            DeflateBlocks.Header(bits, block == blocks - 1, literalLengths, distanceLengths);
            var literal = HuffmanCodes.From(literalLengths);
            var distance = HuffmanCodes.From(distanceLengths);
            var literals = Enumerable.Range(0, 256).Where(symbol => literalLengths[symbol] > 0).ToList();
            var lengthSymbols = Enumerable.Range(257, 29).Where(symbol => literalLengths[symbol] > 0).ToList();
            var distanceSymbols = Enumerable.Range(0, 30).Where(symbol => distanceLengths[symbol] > 0).ToList();

            for (var item = random.Next(20, 300); item > 0; item--)
            {
                var reachable = distanceSymbols.Where(symbol => DeflateBlocks.DistanceBase[symbol] <= output.Count).ToList();
                if (lengthSymbols.Count == 0 || reachable.Count == 0 || random.Next(3) != 0)
                {
                    var symbol = literals[random.Next(literals.Count)];
                    literal.Write(bits, symbol);
                    output.Add((byte)symbol);
                    continue;
                }

                var lengthSymbol = lengthSymbols[random.Next(lengthSymbols.Count)];
                var lengthIndex = lengthSymbol - 257;
                // Symbol 284 with all its extra bits set would say 258, which has a symbol of its own.
                var lengthExtra = random.Next(lengthIndex == 27 ? 31 : 1 << DeflateBlocks.LengthExtra[lengthIndex]);
                var length = DeflateBlocks.LengthBase[lengthIndex] + lengthExtra;
                var distanceSymbol = reachable[random.Next(reachable.Count)];
                var distanceValue = Math.Min(
                    DeflateBlocks.DistanceBase[distanceSymbol] + random.Next(1 << DeflateBlocks.DistanceExtra[distanceSymbol]), output.Count);
                literal.Write(bits, lengthSymbol);
                bits.Bits(lengthExtra, DeflateBlocks.LengthExtra[lengthIndex]);
                distance.Write(bits, distanceSymbol);
                bits.Bits(distanceValue - DeflateBlocks.DistanceBase[distanceSymbol], DeflateBlocks.DistanceExtra[distanceSymbol]);
                for (var i = 0; i < length; i++)
                    output.Add(output[^distanceValue]);
            }
            literal.Write(bits, 256);
        }
        return (bits.ToArray(), [.. output], deepest);
    }

    [Fact]
    public void BlocksOfRandomCodesComeOutAsWhatWasWritten()
    {
        var longCodes = 0;
        for (var seed = 0; seed < 300; seed++)
        {
            var (deflate, output, deepest) = RandomStream(seed);
            longCodes += deepest > GzipHuffmanTable.RootBits ? 1 : 0;

            Assert.True(output.AsSpan().SequenceEqual(Decode(DeflateBlocks.Member(deflate, output))), $"The stream of seed {seed} came out wrong.");
        }
        // The streams have to use the tables after the root often, or this proves little.
        Assert.True(longCodes >= 100, $"Only {longCodes} of 300 streams have a code of more than ten bits.");
    }
}
