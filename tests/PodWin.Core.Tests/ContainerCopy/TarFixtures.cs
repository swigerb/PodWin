using System.Text;

namespace PodWin.Core.Tests;

/// <summary>
/// One entry of a TAR that a test builds. Every field of the header can be set, so that a test can make the
/// archives that a hostile container could send, not only the ones that Docker writes.
/// </summary>
internal sealed record TarFixtureEntry(
    string Name,
    char Type = '0',
    byte[]? Data = null,
    long? DeclaredSize = null,
    string LinkName = "",
    byte[]? NameBytes = null,
    IReadOnlyList<KeyValuePair<string, string>>? Pax = null,
    bool CorruptChecksum = false,
    bool OmitMagic = false,
    string Magic = "ustar\0",
    string Version = "00",
    int Mode = 420,
    long ModifiedSeconds = 1_700_000_000)
{
    public static TarFixtureEntry File(string name, string text = "hello") => new(name, '0', Encoding.UTF8.GetBytes(text));

    public static TarFixtureEntry File(string name, byte[] data) => new(name, '0', data);

    public static TarFixtureEntry Directory(string name) =>
        new(name.EndsWith('/') ? name : name + "/", '5', Mode: 493);

    public static TarFixtureEntry Symlink(string name, string target) => new(name, '2', LinkName: target);

    public static TarFixtureEntry Hardlink(string name, string target) => new(name, '1', LinkName: target);

    public static TarFixtureEntry CharacterDevice(string name) => new(name, '3');

    public static TarFixtureEntry BlockDevice(string name) => new(name, '4');

    public static TarFixtureEntry Fifo(string name) => new(name, '6');

    public static KeyValuePair<string, string> PaxRecord(string key, string value) => new(key, value);
}

/// <summary>Builds TAR archives, the same way that Go's archive/tar lays them out, with every flaw a test asks for.</summary>
internal static class TarFixtures
{
    public const int Block = 512;

    public static byte[] Build(params TarFixtureEntry[] entries) => Build(entries, endMarker: true);

    public static byte[] Build(IEnumerable<TarFixtureEntry> entries, bool endMarker = true, int trailingZeroBytes = 0)
    {
        using var stream = new MemoryStream();
        foreach (var chunk in Chunks(entries))
            stream.Write(chunk);
        if (endMarker)
            stream.Write(new byte[Block * 2]);
        if (trailingZeroBytes > 0)
            stream.Write(new byte[trailingZeroBytes]);
        return stream.ToArray();
    }

    /// <summary>The archive without its last bytes, as a stream that ends early would deliver it.</summary>
    public static byte[] CutOff(byte[] archive, int length) => archive[..length];

    /// <summary>A stream that makes its blocks only when they are read, so that a test can send 100,001 entries cheaply.</summary>
    public static Stream Lazy(IEnumerable<TarFixtureEntry> entries, bool endMarker = true) =>
        new ChunkStream(LazyChunks(entries, endMarker));

    public static IEnumerable<byte[]> Chunks(IEnumerable<TarFixtureEntry> entries)
    {
        foreach (var entry in entries)
        {
            foreach (var chunk in EntryChunks(entry))
                yield return chunk;
        }
    }

    private static IEnumerable<byte[]> LazyChunks(IEnumerable<TarFixtureEntry> entries, bool endMarker)
    {
        foreach (var chunk in Chunks(entries))
            yield return chunk;
        if (endMarker)
            yield return new byte[Block * 2];
    }

    private static IEnumerable<byte[]> EntryChunks(TarFixtureEntry entry)
    {
        var nameBytes = entry.NameBytes ?? Encoding.UTF8.GetBytes(entry.Name);
        var pax = entry.Pax?.ToList() ?? [];
        byte[] shortName = nameBytes;
        byte[] prefix = [];
        if (entry.NameBytes is null && nameBytes.Length > 100 && !TrySplit(nameBytes, out prefix, out shortName))
        {
            pax.Add(new("path", entry.Name));
            shortName = nameBytes[..100];
            prefix = [];
        }

        if (pax.Count > 0)
        {
            var records = PaxData(pax);
            yield return Header(Encoding.ASCII.GetBytes("PaxHeaders.0/pax"), [], 'x', records.Length, "", 420,
                entry.ModifiedSeconds, false, "ustar\0", "00");
            yield return Padded(records);
        }

        var size = entry.DeclaredSize ?? entry.Data?.Length ?? 0;
        yield return Header(shortName, prefix, entry.Type, size, entry.LinkName, entry.Mode, entry.ModifiedSeconds,
            entry.CorruptChecksum, entry.OmitMagic ? "" : entry.Magic, entry.Version);
        if (entry.Data is { Length: > 0 } data)
            yield return Padded(data);
    }

    public static byte[] PaxData(IEnumerable<KeyValuePair<string, string>> records)
    {
        using var stream = new MemoryStream();
        foreach (var (key, value) in records)
        {
            var body = Encoding.UTF8.GetBytes(" " + key + "=" + value + "\n");
            // The length counts its own digits.
            var length = body.Length + 1;
            while (Digits(length) + body.Length != length)
                length = Digits(length) + body.Length;
            stream.Write(Encoding.ASCII.GetBytes(length.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            stream.Write(body);
        }
        return stream.ToArray();
    }

    private static int Digits(int number) =>
        number.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;

    public static byte[] Header(
        byte[] name, byte[] prefix, char type, long size, string linkName, int mode, long modifiedSeconds,
        bool corruptChecksum, string magic, string version)
    {
        var header = new byte[Block];
        Put(header, 0, 100, name);
        Octal(header, 100, 8, mode);
        Octal(header, 108, 8, 0);
        Octal(header, 116, 8, 0);
        Size(header, size);
        Octal(header, 136, 12, modifiedSeconds);
        header.AsSpan(148, 8).Fill((byte)' ');
        header[156] = (byte)type;
        Put(header, 157, 100, Encoding.UTF8.GetBytes(linkName));
        if (magic.Length > 0)
        {
            Put(header, 257, 6, Encoding.ASCII.GetBytes(magic));
            Put(header, 263, 2, Encoding.ASCII.GetBytes(version));
        }
        Put(header, 265, 32, "root"u8.ToArray());
        Put(header, 297, 32, "root"u8.ToArray());
        Octal(header, 329, 8, 0);
        Octal(header, 337, 8, 0);
        Put(header, 345, 155, prefix);
        SetChecksum(header, corruptChecksum);
        return header;
    }

    public static void SetChecksum(byte[] header, bool corrupt = false)
    {
        header.AsSpan(148, 8).Fill((byte)' ');
        long sum = 0;
        foreach (var value in header.AsSpan(0, Block))
            sum += value;
        if (corrupt)
            sum += 1;
        var digits = Convert.ToString(sum, 8).PadLeft(6, '0');
        Put(header, 148, 6, Encoding.ASCII.GetBytes(digits));
        header[154] = 0;
        header[155] = (byte)' ';
    }

    /// <summary>Rewrites one header of an archive and makes its checksum right again.</summary>
    public static byte[] Edit(byte[] archive, int headerOffset, Action<byte[]> edit)
    {
        var copy = (byte[])archive.Clone();
        var header = copy.AsSpan(headerOffset, Block).ToArray();
        edit(header);
        SetChecksum(header);
        header.CopyTo(copy.AsSpan(headerOffset, Block));
        return copy;
    }

    public static void Size(byte[] header, long size)
    {
        if (size is >= 0 and <= 8_589_934_591)
        {
            Octal(header, 124, 12, size);
            return;
        }

        // GNU base-256: the high bit of the first byte marks a binary number, and the next bit marks a negative one.
        header.AsSpan(124, 12).Clear();
        header[124] = size < 0 ? (byte)0xFF : (byte)0x80;
        var value = size;
        for (var index = 135; index >= 125; index--)
        {
            header[index] = (byte)(value & 0xFF);
            value >>= 8;
        }
    }

    private static bool TrySplit(byte[] name, out byte[] prefix, out byte[] shortName)
    {
        prefix = [];
        shortName = [];
        for (var index = name.Length - 1; index > 0; index--)
        {
            if (name[index] != (byte)'/')
                continue;
            if (index <= 155 && name.Length - index - 1 is > 0 and <= 100)
            {
                prefix = name[..index];
                shortName = name[(index + 1)..];
                return true;
            }
        }
        return false;
    }

    private static byte[] Padded(byte[] data)
    {
        var length = (data.Length + Block - 1) / Block * Block;
        var padded = new byte[length];
        data.CopyTo(padded, 0);
        return padded;
    }

    private static void Put(byte[] target, int offset, int width, byte[] value) =>
        value.AsSpan(0, Math.Min(width, value.Length)).CopyTo(target.AsSpan(offset, width));

    private static void Octal(byte[] target, int offset, int width, long value)
    {
        var digits = Convert.ToString(value, 8).PadLeft(width - 1, '0');
        Put(target, offset, width, Encoding.ASCII.GetBytes(digits));
        target[offset + width - 1] = 0;
    }

    private sealed class ChunkStream(IEnumerable<byte[]> chunks) : Stream
    {
        private readonly IEnumerator<byte[]> source = chunks.GetEnumerator();
        private byte[] current = [];
        private int position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            while (position == current.Length)
            {
                if (!source.MoveNext())
                    return 0;
                current = source.Current;
                position = 0;
            }

            var count = Math.Min(buffer.Length, current.Length - position);
            current.AsSpan(position, count).CopyTo(buffer);
            position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                source.Dispose();
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// The hostile archives of #339, one for each way that a container can try to write outside the chosen folder or to
/// leave something behind that PodWin must not keep. Each one has a valid first entry, so that a refusal in the middle
/// shows that nothing written before it stays.
/// </summary>
internal static class HostileTars
{
    public const string Top = "data";

    private static TarFixtureEntry Good => TarFixtureEntry.File(Top + "/first.txt", "first");

    private static byte[] WithBad(params TarFixtureEntry[] bad) =>
        TarFixtures.Build([TarFixtureEntry.Directory(Top), Good, .. bad]);

    public static byte[] Symlink() => WithBad(TarFixtureEntry.Symlink(Top + "/link", "/etc/passwd"));

    public static byte[] SymlinkToAFolder() => WithBad(TarFixtureEntry.Symlink(Top + "/link", ".."));

    public static byte[] Hardlink() => WithBad(TarFixtureEntry.Hardlink(Top + "/hard", Top + "/first.txt"));

    public static byte[] CharacterDevice() => WithBad(TarFixtureEntry.CharacterDevice(Top + "/null"));

    public static byte[] BlockDevice() => WithBad(TarFixtureEntry.BlockDevice(Top + "/disk"));

    public static byte[] Fifo() => WithBad(TarFixtureEntry.Fifo(Top + "/pipe"));

    public static byte[] ParentFolder() => WithBad(TarFixtureEntry.File("../x"));

    public static byte[] ParentFolderInTheMiddle() => WithBad(TarFixtureEntry.File(Top + "/a/../../x"));

    public static byte[] AbsoluteName() => WithBad(TarFixtureEntry.File("/x"));

    public static byte[] DriveLetterName() => WithBad(TarFixtureEntry.File(Top + "/C:x"));

    public static byte[] StreamName() => WithBad(TarFixtureEntry.File(Top + "/a:b"));

    public static byte[] DotComponent() => WithBad(TarFixtureEntry.File(Top + "/./x"));

    public static byte[] EmptyComponent() => WithBad(TarFixtureEntry.File(Top + "//x"));

    public static byte[] ReservedName(string name) => WithBad(TarFixtureEntry.File(Top + "/" + name));

    public static byte[] UnstorableName(string name) => WithBad(TarFixtureEntry.File(Top + "/" + name));

    public static byte[] TrailingDot() => WithBad(TarFixtureEntry.File(Top + "/x."));

    public static byte[] TrailingSpace() => WithBad(TarFixtureEntry.File(Top + "/x "));

    public static byte[] CaseOnlyDuplicate() => WithBad(TarFixtureEntry.File(Top + "/FIRST.TXT", "other"));

    public static byte[] CaseOnlyDuplicateFolder() =>
        WithBad(TarFixtureEntry.Directory(Top + "/Sub"), TarFixtureEntry.Directory(Top + "/sub"));

    public static byte[] ExactDuplicate() => WithBad(TarFixtureEntry.File(Top + "/first.txt", "again"));

    public static byte[] FileThenFolderOfTheSameName() =>
        WithBad(TarFixtureEntry.File(Top + "/a", "file"), TarFixtureEntry.File(Top + "/a/inner", "inner"));

    public static byte[] FolderThenFileOfTheSameName() =>
        WithBad(TarFixtureEntry.Directory(Top + "/a"), TarFixtureEntry.File(Top + "/a", "file"));

    public static byte[] SecondTopLevelName() => WithBad(TarFixtureEntry.File("other/x"));

    public static byte[] InvalidUtf8Name() =>
        WithBad(new TarFixtureEntry("", NameBytes: [.. "data/bad-"u8.ToArray(), 0xFF, 0xFE]));

    public static byte[] SizeThatLies(long declared) =>
        WithBad(new TarFixtureEntry(Top + "/big.bin", DeclaredSize: declared));

    public static byte[] CutOffInTheData()
    {
        var full = TarFixtures.Build(TarFixtureEntry.Directory(Top), TarFixtureEntry.File(Top + "/big.bin", new byte[2000]));
        // The directory header, the file header and 300 of its 2,000 bytes.
        return TarFixtures.CutOff(full, TarFixtures.Block * 2 + 300);
    }

    public static byte[] CutOffInTheHeader()
    {
        var full = TarFixtures.Build(TarFixtureEntry.Directory(Top), Good);
        return TarFixtures.CutOff(full, TarFixtures.Block + 200);
    }

    public static byte[] NoEndMarker() =>
        TarFixtures.Build([TarFixtureEntry.Directory(Top), Good], endMarker: false);

    public static byte[] OneZeroBlockThenTheEnd() =>
        [.. TarFixtures.Build([TarFixtureEntry.Directory(Top), Good], endMarker: false), .. new byte[TarFixtures.Block]];

    public static byte[] DataAfterTheEndMarker() =>
        [.. TarFixtures.Build(TarFixtureEntry.Directory(Top), Good), .. "late"u8.ToArray()];

    public static byte[] NothingButTheEndMarker() => TarFixtures.Build();

    public static byte[] CorruptChecksum() =>
        TarFixtures.Build(TarFixtureEntry.Directory(Top), Good, new TarFixtureEntry(Top + "/x", CorruptChecksum: true));

    public static byte[] NotATar() => new byte[2048].Select((_, index) => (byte)(index % 251 + 1)).ToArray();

    public static byte[] SparseFile() =>
        WithBad(new TarFixtureEntry(Top + "/sparse", Pax: [TarFixtureEntry.PaxRecord("GNU.sparse.major", "1")]));

    public static byte[] GlobalExtendedHeader() =>
        WithBad(new TarFixtureEntry("pax_global_header", 'g', Data: TarFixtures.PaxData([TarFixtureEntry.PaxRecord("path", "x")])));

    public static byte[] GnuLongName() =>
        WithBad(new TarFixtureEntry("././@LongLink", 'L', Data: Encoding.UTF8.GetBytes(Top + "/" + new string('n', 150) + "\0")));
}
