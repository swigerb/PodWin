using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

public sealed class GzipDynamicBlockTests
{
    // A gzip member of the given number of blocks in all, which give out nothing and are all of one kind, and the last of them is
    // the final block. Output that comes first is stored in front of them, in stored blocks, which are blocks in all too.
    private static byte[] EmptyBlocks(int total, DeflateBlockKind kind, byte[]? firstOutput = null)
    {
        var content = firstOutput ?? [];
        var bits = new DeflateBits();
        var written = 0;
        if (content.Length > 0)
        {
            DeflateBlocks.StoredBlocks(bits, content, final: false);
            written = (content.Length + 65_534) / 65_535;
        }
        for (; written < total - 1; written++)
            DeflateBlocks.EmptyBlockOf(bits, kind);
        DeflateBlocks.EmptyBlockOf(bits, kind, final: true);
        return DeflateBlocks.Member(bits.ToArray(), content);
    }

    private static byte[] StoredMember(byte[] content)
    {
        var bits = new DeflateBits();
        DeflateBlocks.StoredBlocks(bits, content, final: true);
        return DeflateBlocks.Member(bits.ToArray(), content);
    }

    private static byte[] Decode(byte[] gzip, ImageArchiveLimits? limits = null, Stream? source = null, GzipBlockBudget? budget = null)
    {
        limits ??= ImageArchiveLimits.Default;
        using var decoder = new GzipDecoderStream(
            source ?? new MemoryStream(gzip), limits, budget ?? new GzipBlockBudget(limits), default);
        using var output = new MemoryStream();
        decoder.CopyTo(output);
        return output.ToArray();
    }

    private static ImageArchiveRefusedException Refuse(byte[] gzip, ImageArchiveLimits? limits = null, GzipBlockBudget? budget = null) =>
        Assert.Throws<ImageArchiveRefusedException>(() => Decode(gzip, limits, budget: budget));

    [Theory]
    // About 1 MiB of the block that costs a decoder most for its size: it builds two tables for 31 bytes of input.
    [InlineData(DeflateBlockKind.DynamicDeep, 33_826)]
    // A block of the fixed code is a byte and a quarter long, and a stored block is five bytes. A file of a few hundred
    // kibibytes of them is read to its end when they are not counted.
    [InlineData(DeflateBlockKind.Fixed, 200_000)]
    [InlineData(DeflateBlockKind.Stored, 50_000)]
    public void AStreamOfBlocksThatGiveOutNothingIsRefusedBeforeItIsRead(DeflateBlockKind kind, int blocks)
    {
        var gzip = EmptyBlocks(blocks, kind);
        var source = new MemoryStream(gzip);

        var refusal = Assert.Throws<ImageArchiveRefusedException>(() => Decode(gzip, source: source));

        Assert.Equal(ImageArchiveRefusal.GzipDamaged, refusal.Reason);
        Assert.Equal("blocks", refusal.Detail);
        Assert.True(source.Position <= 64 * 1024, $"The decoder read {source.Position} of {gzip.Length} bytes before it refused.");
    }

    [Theory]
    [InlineData(DeflateBlockKind.Dynamic, 1024, true)]
    [InlineData(DeflateBlockKind.Dynamic, 1025, false)]
    [InlineData(DeflateBlockKind.Fixed, 1024, true)]
    [InlineData(DeflateBlockKind.Fixed, 1025, false)]
    [InlineData(DeflateBlockKind.Stored, 1024, true)]
    [InlineData(DeflateBlockKind.Stored, 1025, false)]
    public void ACheckMayHaveAnAllowanceOfBlocksThatGiveOutNothingAndNotOneMore(DeflateBlockKind kind, int blocks, bool accepted)
    {
        var gzip = EmptyBlocks(blocks, kind);

        if (accepted)
            Assert.Empty(Decode(gzip));
        else
            Assert.Equal("blocks", Refuse(gzip).Detail);
    }

    // The output goes into stored blocks in front of the empty ones, which are blocks of the allowance too: the last of the
    // blocks is the 1,024 + over, and has to have brought over times a kibibyte.
    public static TheoryData<DeflateBlockKind, int, int, bool> OutputForTheBlocksOverTheAllowance()
    {
        var data = new TheoryData<DeflateBlockKind, int, int, bool>();
        foreach (var kind in new[] { DeflateBlockKind.Dynamic, DeflateBlockKind.Fixed, DeflateBlockKind.Stored })
        {
            data.Add(kind, 3072, 3, true);
            data.Add(kind, 3071, 3, false);
            data.Add(kind, 3071, 2, true);
            data.Add(kind, 3072, 4, false);
            // More output than the buffer holds: what earlier reads gave out counts, and so does what the present one has decoded.
            data.Add(kind, 196_605, 191, true);
            data.Add(kind, 196_605, 192, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(OutputForTheBlocksOverTheAllowance))]
    public void EachBlockOverTheAllowanceHasToBringAKibibyteOfOutputOnAverage(DeflateBlockKind kind, int output, int over, bool accepted)
    {
        var content = Enumerable.Range(0, output).Select(i => (byte)(i % 251)).ToArray();
        var gzip = EmptyBlocks(1024 + over, kind, content);

        if (accepted)
            Assert.Equal(content, Decode(gzip));
        else
            Assert.Equal("blocks", Refuse(gzip).Detail);
    }

    [Theory]
    [InlineData(DeflateBlockKind.Dynamic)]
    [InlineData(DeflateBlockKind.Fixed)]
    [InlineData(DeflateBlockKind.Stored)]
    public void AnyNumberOfBlocksThatBringAKibibyteEachIsAccepted(DeflateBlockKind kind)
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
            var final = i == blocks - 1;
            switch (kind)
            {
                case DeflateBlockKind.Dynamic:
                    DeflateBlocks.Header(bits, final, literalLengths, distanceLengths);
                    literal.Write(bits, 'a');
                    for (var match = 0; match < 4; match++)
                        DeflateBlocks.Match(bits, literal, distance, 258, 1);
                    literal.Write(bits, 256);
                    break;
                case DeflateBlockKind.Fixed:
                    bits.BlockHeader(final, 1).FixedSymbol('a');
                    for (var match = 0; match < 4; match++)
                        DeflateBlocks.FixedMatch(bits, 258, 1);
                    bits.FixedSymbol(256);
                    break;
                default:
                    bits.Stored(final, Enumerable.Repeat((byte)'a', 1033).ToArray());
                    break;
            }
        }
        var content = Enumerable.Repeat((byte)'a', blocks * 1033).ToArray();

        Assert.Equal(content, Decode(DeflateBlocks.Member(bits.ToArray(), content)));
    }

    [Fact]
    public void TheStreamsOfOneCheckShareTheAllowance()
    {
        // 600 blocks are under the allowance of 1,024, and two members of them are over it.
        var member = EmptyBlocks(600, DeflateBlockKind.Dynamic);
        var shared = new GzipBlockBudget(ImageArchiveLimits.Default);

        Assert.Empty(Decode(member, budget: shared));
        var refusal = Refuse(member, budget: shared);

        Assert.Equal((ImageArchiveRefusal.GzipDamaged, "blocks"), (refusal.Reason, refusal.Detail));
        // Each member with a count of its own would be accepted, however many of them there are.
        Assert.Empty(Decode(member));
        Assert.Empty(Decode(member));
    }

    [Theory]
    // 3,072 bytes pay for the three blocks over the allowance that come after the first stream, which had one block.
    [InlineData(1026, true)]
    [InlineData(1027, false)]
    public void TheOutputOfOneStreamIsCreditForTheBlocksOfTheNextOne(int blocks, bool accepted)
    {
        var shared = new GzipBlockBudget(ImageArchiveLimits.Default);
        var first = new byte[3072];
        var second = EmptyBlocks(blocks, DeflateBlockKind.Dynamic);

        Assert.Equal(first, Decode(StoredMember(first), budget: shared));

        if (accepted)
        {
            Assert.Empty(Decode(second, budget: shared));
            // Alone, the same stream has no credit for its blocks over the allowance.
            Assert.Equal("blocks", Refuse(second).Detail);
        }
        else
        {
            Assert.Equal("blocks", Refuse(second, budget: shared).Detail);
        }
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
