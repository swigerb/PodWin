using System.Formats.Tar;
using System.Text;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

public sealed class TarHeaderReaderTests
{
    private static readonly ImageArchiveLimits limits = ImageArchiveLimits.Default;

    private sealed record Seen(string Name, TarKind Kind, long Size, string Link);

    private static List<Seen> ReadAll(byte[] tar, ImageArchiveLimits? custom = null, bool forwardOnly = false)
    {
        Stream stream = forwardOnly ? new ForwardOnlyStream(tar) : new MemoryStream(tar);
        var reader = new TarHeaderReader(stream, custom ?? limits, CancellationToken.None);
        var seen = new List<Seen>();
        while (reader.ReadNext() is { } entry)
            seen.Add(new(Encoding.UTF8.GetString(entry.Name), entry.Kind, entry.Size, Encoding.UTF8.GetString(entry.LinkName)));
        return seen;
    }

    private static ImageArchiveRefusal Refusal(byte[] tar, ImageArchiveLimits? custom = null, bool forwardOnly = false) =>
        Assert.Throws<ImageArchiveRefusedException>(() => ReadAll(tar, custom, forwardOnly)).Reason;

    // The framework writes these archives, so the reader is checked against another writer than the tests' own.
    private static byte[] FrameworkTar(TarEntryFormat format, Action<TarWriter> write)
    {
        using var output = new MemoryStream();
        using (var writer = new TarWriter(output, format, leaveOpen: true))
            write(writer);
        return output.ToArray();
    }

    private static TarEntry Regular(TarEntryFormat format, string name, byte[] data)
    {
        TarEntry entry = format switch
        {
            TarEntryFormat.Ustar => new UstarTarEntry(TarEntryType.RegularFile, name),
            TarEntryFormat.Pax => new PaxTarEntry(TarEntryType.RegularFile, name),
            TarEntryFormat.Gnu => new GnuTarEntry(TarEntryType.RegularFile, name),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        entry.DataStream = new MemoryStream(data);
        return entry;
    }

    // A header with a size that is written as a base-256 number: a marker, and then eleven bytes, the highest first.
    private static byte[] HeaderWithBase256Size(string name, long size)
    {
        var header = RawTar.Header(name, 0);
        header[124] = 0x80;
        for (var i = 0; i < 11; i++)
        {
            var shift = 8 * (10 - i);
            header[125 + i] = shift >= 64 ? (byte)0 : (byte)(size >> shift);
        }
        RawTar.Checksum(header);
        return header;
    }

    [Theory]
    [InlineData(TarEntryFormat.Ustar)]
    [InlineData(TarEntryFormat.Pax)]
    [InlineData(TarEntryFormat.Gnu)]
    public void ReadsWhatTheFrameworkWritesForEveryKindOfEntry(TarEntryFormat format)
    {
        var tar = FrameworkTar(format, writer =>
        {
            writer.WriteEntry(Regular(format, "file.txt", [1, 2, 3]));
            writer.WriteEntry(format switch
            {
                TarEntryFormat.Ustar => new UstarTarEntry(TarEntryType.Directory, "dir/"),
                TarEntryFormat.Pax => new PaxTarEntry(TarEntryType.Directory, "dir/"),
                _ => new GnuTarEntry(TarEntryType.Directory, "dir/")
            });
            writer.WriteEntry(format switch
            {
                TarEntryFormat.Ustar => new UstarTarEntry(TarEntryType.SymbolicLink, "sym") { LinkName = "file.txt" },
                TarEntryFormat.Pax => new PaxTarEntry(TarEntryType.SymbolicLink, "sym") { LinkName = "file.txt" },
                _ => new GnuTarEntry(TarEntryType.SymbolicLink, "sym") { LinkName = "file.txt" }
            });
            writer.WriteEntry(format switch
            {
                TarEntryFormat.Ustar => new UstarTarEntry(TarEntryType.HardLink, "hard") { LinkName = "file.txt" },
                TarEntryFormat.Pax => new PaxTarEntry(TarEntryType.HardLink, "hard") { LinkName = "file.txt" },
                _ => new GnuTarEntry(TarEntryType.HardLink, "hard") { LinkName = "file.txt" }
            });
        });

        Assert.Equal(
        [
            new("file.txt", TarKind.Regular, 3, ""),
            new("dir/", TarKind.Directory, 0, ""),
            new("sym", TarKind.Symlink, 0, "file.txt"),
            new("hard", TarKind.Hardlink, 0, "file.txt")
        ], ReadAll(tar));
    }

    [Theory]
    [InlineData(TarEntryFormat.Pax)]
    [InlineData(TarEntryFormat.Gnu)]
    public void ReadsALongNameThatTheFrameworkWritesAsAPaxOrGnuRecord(TarEntryFormat format)
    {
        var longName = string.Join("/", Enumerable.Repeat(new string('n', 70), 4)) + "/file";
        var tar = FrameworkTar(format, writer => writer.WriteEntry(Regular(format, longName, [1])));

        Assert.Equal([new(longName, TarKind.Regular, 1, "")], ReadAll(tar));
    }

    [Fact]
    public void ReadsALongNameThatNeedsAGnuRecordForAnEntryAndForItsLink()
    {
        var name = new string('a', 150);
        var link = new string('b', 150);
        var tar = new RawTar().GnuLongName(name).GnuLongLink(link)
            .Raw(RawTar.Header("short", 0, '2', magic: "ustar  \0"), []).ToArray();

        Assert.Equal([new(name, TarKind.Symlink, 0, link)], ReadAll(tar));
    }

    [Fact]
    public void ThePaxSizeOverridesTheHeaderSizeAndTheDataIsSkippedByIt()
    {
        var data = new byte[600];
        var tar = new RawTar().Pax(("size", "600")).Raw(RawTar.Header("big", 5), data).File("after", [1]).ToArray();

        Assert.Equal([new("big", TarKind.Regular, 600, ""), new("after", TarKind.Regular, 1, "")], ReadAll(tar));
        Assert.Equal(ReadAll(tar), ReadAll(tar, forwardOnly: true));
    }

    [Fact]
    public void ThePaxPathOverridesTheGnuNameAndTheHeaderName()
    {
        var tar = new RawTar().GnuLongName("from-gnu").Pax(("path", "from-pax")).File("from-header", [1]).ToArray();

        Assert.Equal("from-pax", Assert.Single(ReadAll(tar)).Name);
    }

    [Fact]
    public void AnEmptyPaxValueRemovesTheFieldAndALaterRecordWins()
    {
        var removed = new RawTar().Pax(("path", "x"), ("path", "")).File("from-header", [1]).ToArray();
        var later = new RawTar().Pax(("path", "first"), ("path", "second")).File("from-header", [1]).ToArray();

        Assert.Equal("from-header", Assert.Single(ReadAll(removed)).Name);
        Assert.Equal("second", Assert.Single(ReadAll(later)).Name);
    }

    [Fact]
    public void UnknownPaxKeysAndAGlobalHeaderWithoutNamesAreIgnored()
    {
        var tar = new RawTar().GlobalPax(("comment", "0123456789abcdef"))
            .Pax(("SCHILY.xattr.security.capability", "x"), ("mtime", "1.5")).File("file", [1]).ToArray();

        Assert.Equal([new("file", TarKind.Regular, 1, "")], ReadAll(tar));
    }

    [Fact]
    public void ReadsAGnuBaseTwoFiftySixSize()
    {
        var header = RawTar.Header("big", 0);
        header[124] = 0x80;
        for (var i = 125; i < 136; i++)
            header[i] = 0;
        header[134] = 0x03;
        header[135] = 0xE8;
        RawTar.Checksum(header);
        var tar = new RawTar().Raw(header, new byte[1000]).File("after", [1]).ToArray();

        Assert.Equal([new("big", TarKind.Regular, 1000, ""), new("after", TarKind.Regular, 1, "")], ReadAll(tar));
    }

    [Theory]
    [InlineData("00000000007", 7)]
    [InlineData("00000000010", 8)]
    [InlineData("00000000008", -1)]
    [InlineData("00000000009", -1)]
    [InlineData("0000000000/", -1)]
    public void OnlyTheDigitsZeroToSevenMakeAnOctalSize(string digits, long expected)
    {
        var header = RawTar.Header("n", 0);
        Encoding.ASCII.GetBytes(digits + "\0").CopyTo(header, 124);
        RawTar.Checksum(header);
        var tar = new RawTar().Raw(header, new byte[Math.Max(expected, 0)]).ToArray();

        if (expected < 0)
            Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(tar));
        else
            Assert.Equal(expected, Assert.Single(ReadAll(tar)).Size);
    }

    [Theory]
    [InlineData("negative")]
    [InlineData("not-octal")]
    [InlineData("overflow")]
    public void RefusesASizeThatIsNotAPlainNumber(string kind)
    {
        var header = RawTar.Header("odd", 0);
        switch (kind)
        {
            case "negative":
                header[124] = 0xFF;
                break;
            case "not-octal":
                Encoding.ASCII.GetBytes("12a45678901\0").CopyTo(header, 124);
                break;
            default:
                header[124] = 0x80;
                for (var i = 125; i < 136; i++)
                    header[i] = 0xFF;
                break;
        }
        RawTar.Checksum(header);

        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(new RawTar().Raw(header, []).ToArray()));
    }

    [Fact]
    public void ASizeThatWrapsAroundWithItsPaddingIsRefusedAndNeverHidesTheNextHeaderAsData()
    {
        // The size and the padding of its last block add up to 2^63. A reader that adds them in a long skips nothing, reads the
        // data of this entry as headers, and shows an entry that Go and every other tool do not see.
        var tar = new RawTar().Raw(HeaderWithBase256Size("big", long.MaxValue), [])
            .Raw(RawTar.Header("forged", 3), [1, 2, 3]).ToArray();

        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(tar));
        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(tar, forwardOnly: true));
    }

    [Theory]
    [InlineData(long.MaxValue - 512, ImageArchiveRefusal.TarTruncated)]
    [InlineData(long.MaxValue - 511, ImageArchiveRefusal.TarDamaged)]
    public void ASizeIsReadUpToWhatItsPaddingCanBeAddedToAndRefusedBeyondIt(long size, ImageArchiveRefusal expected)
    {
        var tar = new RawTar().Raw(HeaderWithBase256Size("big", size), []).File("after", [1]).ToArray();

        Assert.Equal(expected, Refusal(tar));
        Assert.Equal(expected, Refusal(tar, forwardOnly: true));
    }

    [Fact]
    public void TheSizeOfALinkADirectoryOrADeviceIsNotData()
    {
        // Go and the POSIX rules read no data for these kinds, whatever their size field says.
        var tar = new RawTar()
            .Raw(RawTar.Header("sym", 512, '2', "target"), [])
            .Raw(RawTar.Header("dir/", 512, '5'), [])
            .Raw(RawTar.Header("dev", 512, '3'), [])
            .Raw(RawTar.Header("pipe", 512, '6'), [])
            .File("after", [1]).ToArray();

        Assert.Equal(
            ["sym", "dir/", "dev", "pipe", "after"], ReadAll(tar).Select(seen => seen.Name));
    }

    [Fact]
    public void AnOldRegularFlagWithATrailingSlashIsADirectoryOnlyWithoutData()
    {
        var directory = new RawTar().Raw(RawTar.Header("old/", 0, '\0'), []).ToArray();
        var hiding = new RawTar().Raw(RawTar.Header("old/", 512, '\0'), new byte[512]).ToArray();

        Assert.Equal(TarKind.Directory, Assert.Single(ReadAll(directory)).Kind);
        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(hiding));
    }

    [Fact]
    public void PrefixIsJoinedForPosixAndIgnoredForGnu()
    {
        var posix = new RawTar().Raw(RawTar.Header("c", 0, prefix: "a/b"), []).ToArray();
        var gnu = new RawTar().Raw(RawTar.Header("c", 0, prefix: "a/b", magic: "ustar  \0"), []).ToArray();

        Assert.Equal("a/b/c", Assert.Single(ReadAll(posix)).Name);
        Assert.Equal("c", Assert.Single(ReadAll(gnu)).Name);
    }

    [Fact]
    public void AUstarMagicWithAnEmptyVersionIsUstarAndItsPrefixIsJoined()
    {
        // Go decides by the six bytes of the magic. Some tools write NUL NUL where the standard says 0 0.
        var tar = new RawTar().Raw(RawTar.Header("c", 0, prefix: "a/b", magic: "ustar\0\0\0"), []).ToArray();

        Assert.Equal("a/b/c", Assert.Single(ReadAll(tar)).Name);
    }

    [Fact]
    public void ReadsAHeaderWithoutAMagicAndRefusesAnotherMagic()
    {
        var v7 = new RawTar().Raw(RawTar.Header("old", 0, magic: "\0\0\0\0\0\0\0\0"), []).ToArray();
        var other = new RawTar().Raw(RawTar.Header("odd", 0, magic: "star\0\0\0\0"), []).ToArray();

        Assert.Equal("old", Assert.Single(ReadAll(v7)).Name);
        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(other));
    }

    [Fact]
    public void AcceptsTheSignedChecksumOfOldTools()
    {
        var header = RawTar.Header("caf\u00e9", 0);
        Encoding.ASCII.GetBytes(Convert.ToString(header.Sum(value => (sbyte)value) - header[148..156].Sum(value => (sbyte)value) + 8 * ' ', 8).PadLeft(6, '0'))
            .CopyTo(header, 148);
        header[154] = 0;
        header[155] = (byte)' ';

        Assert.Equal("caf\u00e9", Assert.Single(ReadAll(new RawTar().Raw(header, []).ToArray())).Name);
    }

    [Fact]
    public void ExtensionRecordsDoNotCountAsEntries()
    {
        var tar = new RawTar().Pax(("path", "a")).File("x", [1]).GnuLongName("b").File("y", [1]).ToArray();
        var reader = new TarHeaderReader(new MemoryStream(tar), limits, CancellationToken.None);
        var numbers = new List<long>();
        while (reader.ReadNext() is { } entry)
            numbers.Add(entry.Number);

        Assert.Equal([1L, 2L], numbers);
        Assert.Equal(2, reader.EntryCount);
    }

    [Fact]
    public void DataThatTheCallerDidNotReadIsSkippedOnASeekableAndOnAForwardOnlyStream()
    {
        var tar = new RawTar().File("a", new byte[1300]).File("b", new byte[10]).File("c", []).ToArray();

        Assert.Equal(["a", "b", "c"], ReadAll(tar).Select(seen => seen.Name));
        Assert.Equal(["a", "b", "c"], ReadAll(tar, forwardOnly: true).Select(seen => seen.Name));
    }

    [Fact]
    public void TheDataStreamEndsAtTheSizeAndNeverReadsTheNextHeader()
    {
        var tar = new RawTar().File("a", [1, 2, 3, 4, 5]).File("b", [9]).ToArray();
        var reader = new TarHeaderReader(new MemoryStream(tar), limits, CancellationToken.None);
        Assert.NotNull(reader.ReadNext());
        using var data = reader.OpenData();
        var buffer = new byte[100];

        Assert.Equal(5, data.Read(buffer));
        Assert.Equal(0, data.Read(buffer));
        Assert.Equal("b", Encoding.ASCII.GetString(reader.ReadNext()!.Name));
    }

    [Fact]
    public void DataThatEndsEarlyIsTruncatedWhetherItIsReadOrSkipped()
    {
        var tar = new RawTar().File("a", new byte[2000]).ToArray()[..1500];

        Assert.Equal(ImageArchiveRefusal.TarTruncated, Refusal(tar));
        Assert.Equal(ImageArchiveRefusal.TarTruncated, Refusal(tar, forwardOnly: true));
        var reader = new TarHeaderReader(new MemoryStream(tar), limits, CancellationToken.None);
        reader.ReadNext();
        using var data = reader.OpenData();
        Assert.Equal(ImageArchiveRefusal.TarTruncated,
            Assert.Throws<ImageArchiveRefusedException>(() => data.CopyTo(Stream.Null)).Reason);
    }

    [Theory]
    [InlineData(511, true)]
    [InlineData(512, true)]
    [InlineData(513, false)]
    public void AnExtensionRecordIsAllowedUpToTheLimitAndRefusedBeyondIt(int size, bool allowed)
    {
        // A PAX record of exactly this many bytes: its length digits, a space, a key, a value and a newline.
        var prefix = "999 comment=";
        var value = new string('v', size - prefix.Length - 1);
        var record = $"{size} comment={value}\n";
        Assert.Equal(size, record.Length);
        var tar = new RawTar().Raw(RawTar.Header("PaxHeaders/0", size, 'x'), Encoding.ASCII.GetBytes(record))
            .File("file", [1]).ToArray();
        var lowered = limits with { MaxExtensionRecordBytes = 512 };

        if (allowed)
            Assert.Equal("file", Assert.Single(ReadAll(tar, lowered)).Name);
        else
            Assert.Equal(ImageArchiveRefusal.ExtensionRecordTooLarge, Refusal(tar, lowered));
    }

    [Theory]
    [InlineData("a b=c\n")]
    [InlineData("12 path\n")]
    [InlineData("7 =value\n")]
    [InlineData("3 p=\nxx")]
    [InlineData("6 path=a")]
    [InlineData("size=5\n")]
    [InlineData("11 size=-5\n")]
    public void RefusesAPaxRecordThatIsNotWellFormed(string text)
    {
        var tar = new RawTar().Raw(RawTar.Header("PaxHeaders/0", text.Length, 'x'), Encoding.ASCII.GetBytes(text))
            .File("file", [1]).ToArray();

        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(tar));
    }

    [Fact]
    public void AnEmptyGnuLongNameIsRefused()
    {
        var tar = new RawTar().Raw(RawTar.Header("././@LongLink", 1, 'L', magic: "ustar  \0"), [0])
            .File("file", [1]).ToArray();

        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(tar));
    }

    [Fact]
    public void AnArchiveThatEndsWithOneEmptyBlockAndTheEndOfTheStreamIsRead()
    {
        // Go takes this as the end of an archive, and so do some tools that write one.
        var tar = new RawTar().File("a", [1]).ToArray(endBlocks: 1);

        Assert.Equal("a", Assert.Single(ReadAll(tar)).Name);
        Assert.Equal("a", Assert.Single(ReadAll(tar, forwardOnly: true)).Name);
    }

    [Fact]
    public void OneEmptyBlockIsNotAnEndWhenWhatFollowsIsNotAWholeEmptyBlock()
    {
        var oneBlock = new RawTar().File("a", [1]).ToArray(endBlocks: 1);
        var cut = oneBlock.Concat(new byte[100]).ToArray();
        var header = oneBlock.Concat(new RawTar().File("b", [2]).ToArray()).ToArray();

        Assert.Equal(ImageArchiveRefusal.TarTruncated, Refusal(cut));
        Assert.Equal(ImageArchiveRefusal.TarDamaged, Refusal(header));
    }

    [Fact]
    public void AnArchiveWithoutAnyEmptyBlockHasNoEnd()
    {
        var tar = new RawTar().File("a", [1]).ToArray(endBlocks: 0);

        Assert.Equal(ImageArchiveRefusal.TarNoEndMarker, Refusal(tar));
    }

    [Theory]
    [InlineData(2 * 512, true)]
    [InlineData(64 * 1024, true)]
    [InlineData(64 * 1024 + 1, false)]
    public void AZeroTailIsAllowedUpToTheLimit(int tailBytes, bool allowed)
    {
        var tar = new RawTar().File("a", [1]).ToArray(endBlocks: 0);
        var padded = tar.Concat(new byte[tailBytes]).ToArray();

        if (allowed)
            Assert.Single(ReadAll(padded));
        else
            Assert.Equal(ImageArchiveRefusal.TarTrailingData, Refusal(padded));
    }

    [Fact]
    public void ACanceledReadStopsAtTheNextHeader()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var reader = new TarHeaderReader(new MemoryStream(new RawTar().File("a", [1]).ToArray()), limits, stop.Token);

        Assert.ThrowsAny<OperationCanceledException>(() => reader.ReadNext());
    }

    [Theory]
    [InlineData("a/b", false)]
    [InlineData("..", true)]
    [InlineData("../a", true)]
    [InlineData("a/..", true)]
    [InlineData("a/../b", true)]
    [InlineData("a/..b", false)]
    [InlineData("a/b..", false)]
    [InlineData("a/.../b", false)]
    [InlineData("a/./b", false)]
    [InlineData("a\\..\\b", false)]
    [InlineData("/..", true)]
    [InlineData("", false)]
    public void OnlyAWholePartThatIsTwoDotsIsAParentPart(string name, bool expected) =>
        Assert.Equal(expected, TarLayerScanner.HasParentPart(Encoding.UTF8.GetBytes(name)));

    // A stream that cannot seek, like a decompressor.
    private sealed class ForwardOnlyStream(byte[] bytes) : Stream
    {
        private int position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = Math.Min(count, bytes.Length - position);
            Array.Copy(bytes, position, buffer, offset, read);
            position += read;
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
