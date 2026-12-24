using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

public sealed class TarReaderTests
{
    private static async Task<List<(TarEntry Entry, byte[] Data)>> ReadAllAsync(Stream stream, ContainerCopyLimits? limits = null)
    {
        var reader = new TarReader(stream, limits ?? new ContainerCopyLimits());
        var entries = new List<(TarEntry, byte[])>();
        while (await reader.ReadNextAsync(CancellationToken.None) is { } entry)
        {
            using var data = new MemoryStream();
            var buffer = new byte[100];
            int count;
            while ((count = await reader.ReadDataAsync(buffer, CancellationToken.None)) > 0)
                data.Write(buffer, 0, count);
            entries.Add((entry, data.ToArray()));
        }
        return entries;
    }

    private static async Task<ContainerCopyRefusal> RefusalOfAsync(byte[] tar, ContainerCopyLimits? limits = null)
    {
        var exception = await Assert.ThrowsAsync<ContainerCopyRefusedException>(
            () => ReadAllAsync(new MemoryStream(tar), limits));
        return exception.Reason;
    }

    [Fact]
    public async Task ReadsTheNamesKindsSizesAndDataOfAnArchiveThatDockerWrites()
    {
        var tar = TarFixtures.Build(
            TarFixtureEntry.Directory("data"),
            TarFixtureEntry.File("data/a.txt", "alpha"),
            TarFixtureEntry.File("data/empty", ""),
            TarFixtureEntry.File("data/big.bin", new byte[1300]));

        var entries = await ReadAllAsync(new MemoryStream(tar));

        Assert.Equal(["data/", "data/a.txt", "data/empty", "data/big.bin"], entries.Select(item => item.Entry.Name));
        Assert.Equal(
            [TarEntryKind.Directory, TarEntryKind.File, TarEntryKind.File, TarEntryKind.File],
            entries.Select(item => item.Entry.Kind));
        Assert.Equal([0L, 5L, 0L, 1300L], entries.Select(item => item.Entry.Size));
        Assert.Equal("alpha", System.Text.Encoding.UTF8.GetString(entries[1].Data));
        Assert.Equal(1300, entries[3].Data.Length);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), entries[1].Entry.Modified);
    }

    [Fact]
    public async Task ALongNameComesFromAPaxRecordAndAFittingOneFromThePrefix()
    {
        var longName = "data/" + string.Join('/', Enumerable.Repeat(new string('d', 40), 6)) + "/file.txt";
        var splittable = "data/" + new string('p', 80) + "/" + new string('q', 80);
        var tar = TarFixtures.Build(
            TarFixtureEntry.File(longName),
            TarFixtureEntry.File(splittable),
            TarFixtureEntry.File("data/é-日本語.txt"));

        var entries = await ReadAllAsync(new MemoryStream(tar));

        Assert.Equal([longName, splittable, "data/é-日本語.txt"], entries.Select(item => item.Entry.Name));
    }

    [Fact]
    public async Task APaxSizeAndTimeReplaceTheHeaderOnes()
    {
        var tar = TarFixtures.Build(new TarFixtureEntry(
            "data/f", Data: new byte[700], DeclaredSize: 0,
            Pax: [TarFixtureEntry.PaxRecord("size", "700"), TarFixtureEntry.PaxRecord("mtime", "1600000000.123456789"),
                TarFixtureEntry.PaxRecord("SCHILY.xattr.user.x", "ignored"), TarFixtureEntry.PaxRecord("uid", "1000")]));

        var entries = await ReadAllAsync(new MemoryStream(tar));

        Assert.Equal(700, Assert.Single(entries).Entry.Size);
        Assert.Equal(700, entries[0].Data.Length);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_600_000_000), entries[0].Entry.Modified);
    }

    [Fact]
    public async Task ABinarySizeOfTwentyGigabytesIsReadWithoutReadingItsData()
    {
        var tar = TarFixtures.Build(new TarFixtureEntry("data/huge.bin", DeclaredSize: 20L << 30));
        var reader = new TarReader(new MemoryStream(tar), new ContainerCopyLimits());

        var entry = await reader.ReadNextAsync(CancellationToken.None);

        Assert.Equal(20L << 30, entry!.Size);
    }

    [Fact]
    public async Task ZeroPaddingAfterTheEndMarkerIsAcceptedUpToTheLimit()
    {
        var entries = new[] { TarFixtureEntry.File("a", "x") };

        Assert.Single(await ReadAllAsync(new MemoryStream(TarFixtures.Build(entries, trailingZeroBytes: 10_240))));
        var limits = new ContainerCopyLimits { MaxTrailingZeroBytes = 2048 };
        Assert.Single(await ReadAllAsync(new MemoryStream(TarFixtures.Build(entries, trailingZeroBytes: 2048)), limits));
        Assert.Equal(ContainerCopyRefusal.TrailingData,
            await RefusalOfAsync(TarFixtures.Build(entries, trailingZeroBytes: 2049), limits));
    }

    [Fact]
    public async Task OneHundredThousandEntriesAreReadAndTheNextOneIsRefused()
    {
        IEnumerable<TarFixtureEntry> Entries(int count) =>
            Enumerable.Range(0, count).Select(index => TarFixtureEntry.File("data/" + index, ""));

        var all = await ReadAllAsync(TarFixtures.Lazy(Entries(ContainerCopyLimits.DefaultMaxEntries)));
        var exception = await Assert.ThrowsAsync<ContainerCopyRefusedException>(
            () => ReadAllAsync(TarFixtures.Lazy(Entries(ContainerCopyLimits.DefaultMaxEntries + 1))));

        Assert.Equal(100_000, all.Count);
        Assert.Equal(ContainerCopyRefusal.TooManyEntries, exception.Reason);
    }

    [Fact]
    public async Task APaxHeaderCountsNoEntryOfItsOwn()
    {
        var tar = TarFixtures.Build(
            new TarFixtureEntry("data/a", Pax: [TarFixtureEntry.PaxRecord("comment", "x")]),
            new TarFixtureEntry("data/b", Pax: [TarFixtureEntry.PaxRecord("comment", "y")]));

        var entries = await ReadAllAsync(new MemoryStream(tar), new ContainerCopyLimits { MaxEntries = 2 });

        Assert.Equal(2, entries.Count);
    }

    public static IEnumerable<object[]> DamagedArchives()
    {
        yield return ["a non-octal size", Mutate(0, header => "12x4"u8.CopyTo(header.AsSpan(124)))];
        yield return ["a negative binary size", Mutate(0, header => { header[124] = 0xFF; header[135] = 0xFF; })];
        yield return ["a size field that is too large", Mutate(0, header =>
        {
            header[124] = 0x80;
            header.AsSpan(125, 11).Fill(0xFF);
        })];
        yield return ["a folder with a size", TarFixtures.Build(new TarFixtureEntry("data/", '5', DeclaredSize: 5))];
    }

    private static byte[] Mutate(int headerOffset, Action<byte[]> edit) =>
        TarFixtures.Edit(TarFixtures.Build(TarFixtureEntry.File("data/a")), headerOffset, edit);

    [Theory]
    [MemberData(nameof(DamagedArchives))]
    public async Task ADamagedHeaderIsRefusedAsDamaged(string name, byte[] tar)
    {
        Assert.NotEmpty(name);
        Assert.Equal(ContainerCopyRefusal.TarDamaged, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task AHeaderWithoutTheUstarWordIsNotAFormatPodWinReads()
    {
        var tar = TarFixtures.Build(new TarFixtureEntry("data/a", OmitMagic: true));

        Assert.Equal(ContainerCopyRefusal.UnsupportedEntry, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task AGnuHeaderIsReadWithoutItsPrefixField()
    {
        var tar = TarFixtures.Edit(
            TarFixtures.Build(TarFixtureEntry.File("data/a.txt", "x")), 0,
            header => "should-not-appear"u8.CopyTo(header.AsSpan(345)));
        tar = TarFixtures.Edit(tar, 0, header =>
        {
            "ustar  \0"u8.CopyTo(header.AsSpan(257));
        });

        var entries = await ReadAllAsync(new MemoryStream(tar));

        Assert.Equal("data/a.txt", Assert.Single(entries).Entry.Name);
    }

    [Theory]
    [InlineData("5 a=b\n")]
    [InlineData("13 path=abc\n")]
    [InlineData("x path=abc\n")]
    [InlineData("7 =abc\n")]
    [InlineData("11 path=abc")]
    public async Task AMalformedPaxRecordIsDamaged(string records)
    {
        var tar = TarFixtures.Build(new TarFixtureEntry(
            "pax", 'x', Data: System.Text.Encoding.UTF8.GetBytes(records)), TarFixtureEntry.File("data/a"));

        Assert.Equal(ContainerCopyRefusal.TarDamaged, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task APaxPathWithAZeroByteIsDamaged()
    {
        var tar = TarFixtures.Build(new TarFixtureEntry(
            "data/a", Pax: [TarFixtureEntry.PaxRecord("path", "data/a\0b")]));

        Assert.Equal(ContainerCopyRefusal.TarDamaged, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task APaxCharsetOrSparseRecordIsRefusedBecausePodWinDoesNotGuess()
    {
        Assert.Equal(ContainerCopyRefusal.UnsupportedEntry, await RefusalOfAsync(TarFixtures.Build(
            new TarFixtureEntry("data/a", Pax: [TarFixtureEntry.PaxRecord("hdrcharset", "BINARY")]))));
        Assert.Equal(ContainerCopyRefusal.UnsupportedEntry, await RefusalOfAsync(TarFixtures.Build(
            new TarFixtureEntry("data/a", Pax: [TarFixtureEntry.PaxRecord("GNU.sparse.name", "x")]))));
    }

    [Fact]
    public async Task APaxHeaderThatIsTooLargeIsRefusedBeforeItIsRead()
    {
        var tar = TarFixtures.Build(new TarFixtureEntry(
            "data/a", Pax: [TarFixtureEntry.PaxRecord("comment", new string('c', 3000))]));

        Assert.Equal(ContainerCopyRefusal.HeaderTooLarge,
            await RefusalOfAsync(tar, new ContainerCopyLimits { MaxExtendedHeaderBytes = 2048 }));
    }

    [Fact]
    public async Task APaxHeaderMustBeFollowedByAnEntry()
    {
        var pax = TarFixtures.Build(new TarFixtureEntry("pax", 'x',
            Data: TarFixtures.PaxData([TarFixtureEntry.PaxRecord("comment", "x")])));
        var endOnly = pax[..^(TarFixtures.Block * 2)];

        Assert.Equal(ContainerCopyRefusal.TarDamaged, await RefusalOfAsync(pax));
        Assert.Equal(ContainerCopyRefusal.NoEndMarker, await RefusalOfAsync(endOnly));
    }

    [Fact]
    public async Task TwoPaxHeadersInARowAreDamaged()
    {
        var records = TarFixtures.PaxData([TarFixtureEntry.PaxRecord("comment", "x")]);
        var tar = TarFixtures.Build(
            new TarFixtureEntry("pax1", 'x', Data: records), new TarFixtureEntry("pax2", 'x', Data: records),
            TarFixtureEntry.File("data/a"));

        Assert.Equal(ContainerCopyRefusal.TarDamaged, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task AnEmptyNameIsDamaged()
    {
        Assert.Equal(ContainerCopyRefusal.TarDamaged, await RefusalOfAsync(TarFixtures.Build(new TarFixtureEntry("", NameBytes: []))));
    }

    [Theory]
    [InlineData("x", 4096, true)]
    [InlineData("x", 4097, false)]
    [InlineData("é", 2048, true)]
    [InlineData("é", 2049, false)]
    public async Task ANameIsLimitedInBytesNotInCharacters(string character, int count, bool accepted)
    {
        var tar = TarFixtures.Build(TarFixtureEntry.File(string.Concat(Enumerable.Repeat(character, count))));

        if (accepted)
            Assert.Equal(count, Assert.Single(await ReadAllAsync(new MemoryStream(tar))).Entry.Name.Length);
        else
            Assert.Equal(ContainerCopyRefusal.NameTooLong, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task AnotherLimitOfNameBytesIsHonored()
    {
        var tar = TarFixtures.Build(TarFixtureEntry.File("data/" + new string('n', 60)));

        Assert.Equal(ContainerCopyRefusal.NameTooLong,
            await RefusalOfAsync(tar, new ContainerCopyLimits { MaxNameBytes = 64 }));
    }

    [Fact]
    public async Task ANameThatIsTooLongIsRefusedBeforeItIsDecodedSoItsBytesNeverNeedToBeValid()
    {
        // 5000 bytes that are no UTF-8 at all. Decoding them first would say "not UTF-8" instead.
        var value = Enumerable.Repeat((byte)0xFF, 5000).ToArray();
        var body = System.Text.Encoding.ASCII.GetBytes(" path=").Concat(value).Concat("\n"u8.ToArray()).ToArray();
        var length = body.Length + 1;
        while (length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + body.Length != length)
            length = length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + body.Length;
        var records = System.Text.Encoding.ASCII.GetBytes(length.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Concat(body).ToArray();
        var tar = TarFixtures.Build(new TarFixtureEntry("pax", 'x', Data: records), TarFixtureEntry.File("data/a"));

        Assert.Equal(ContainerCopyRefusal.NameTooLong, await RefusalOfAsync(tar));
    }

    [Fact]
    public async Task ATarWhoseDataIsReadOnlyPartlyIsStillSkippedInFull()
    {
        var tar = TarFixtures.Build(TarFixtureEntry.File("data/a", new byte[1500]), TarFixtureEntry.File("data/b", "second"));
        var reader = new TarReader(new MemoryStream(tar), new ContainerCopyLimits());

        var first = await reader.ReadNextAsync(CancellationToken.None);
        await reader.ReadDataAsync(new byte[10], CancellationToken.None);
        var second = await reader.ReadNextAsync(CancellationToken.None);

        Assert.Equal("data/a", first!.Name);
        Assert.Equal("data/b", second!.Name);
        Assert.Null(await reader.ReadNextAsync(CancellationToken.None));
        Assert.True(reader.EndOfStreamReached);
    }

    [Fact]
    public async Task TheEndOfAStreamThatEndedEarlyIsSeenByTheReader()
    {
        var reader = new TarReader(new MemoryStream(HostileTars.CutOffInTheData()), new ContainerCopyLimits());
        await reader.ReadNextAsync(CancellationToken.None);
        await reader.ReadNextAsync(CancellationToken.None);

        await Assert.ThrowsAsync<ContainerCopyRefusedException>(async () =>
        {
            await reader.ReadDataAsync(new byte[5000], CancellationToken.None);
            await reader.ReadDataAsync(new byte[5000], CancellationToken.None);
        });
        Assert.True(reader.EndOfStreamReached);
    }
}
