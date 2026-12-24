using System.Text;

namespace PodWin.Core.Archives;

internal enum TarKind { Regular, Directory, Symlink, Hardlink, CharDevice, BlockDevice, Fifo }

/// <summary>One entry of a tar archive after PAX and GNU extension records were applied. It is reused by the reader.</summary>
internal sealed class TarHeader
{
    private byte[] name = new byte[256];
    private byte[] linkName = new byte[64];

    public TarKind Kind { get; internal set; }

    /// <summary>The bytes of data that follow the header. Zero for everything but regular files.</summary>
    public long Size { get; internal set; }

    /// <summary>1 for the first entry.</summary>
    public long Number { get; internal set; }

    public int NameLength { get; private set; }
    public int LinkNameLength { get; private set; }

    public ReadOnlySpan<byte> Name => name.AsSpan(0, NameLength);
    public ReadOnlySpan<byte> LinkName => linkName.AsSpan(0, LinkNameLength);

    internal void SetName(ReadOnlySpan<byte> value)
    {
        if (name.Length < value.Length)
            name = new byte[Math.Max(value.Length, name.Length * 2)];
        value.CopyTo(name);
        NameLength = value.Length;
    }

    internal void SetLinkName(ReadOnlySpan<byte> value)
    {
        if (linkName.Length < value.Length)
            linkName = new byte[Math.Max(value.Length, linkName.Length * 2)];
        value.CopyTo(linkName);
        LinkNameLength = value.Length;
    }
}

/// <summary>
/// Reads the headers of a tar archive from a forward-only stream. It understands USTAR, GNU and PAX headers. The size of
/// a PAX or GNU extension record is checked before the record is read, which System.Formats.Tar does not allow.
/// </summary>
internal sealed class TarHeaderReader
{
    private const int blockSize = 512;
    private const int maxTailBytes = 64 * 1024;
    private const int nameOffset = 0, nameLength = 100;
    private const int sizeOffset = 124, sizeLength = 12;
    private const int checksumOffset = 148, checksumLength = 8;
    private const int typeOffset = 156;
    private const int linkOffset = 157, linkLength = 100;
    private const int magicOffset = 257, magicLength = 8;
    private const int prefixOffset = 345, prefixLength = 155;

    private readonly Stream stream;
    private readonly ImageArchiveLimits limits;
    private readonly CancellationToken token;
    private readonly byte[] block = new byte[blockSize];
    private readonly TarHeader entry = new();
    private byte[]? scratch;
    private long unreadBytes;
    private long entryNumber;
    private bool finished;

    public TarHeaderReader(Stream stream, ImageArchiveLimits limits, CancellationToken token)
    {
        this.stream = stream;
        this.limits = limits;
        this.token = token;
    }

    /// <summary>The number of entries returned so far. Extension records do not count.</summary>
    public long EntryCount => entryNumber;

    /// <summary>
    /// Reads the next entry. Data of the previous entry that was not read is skipped. Returns null at the end of the
    /// archive, after the end marker and the empty tail were checked and the stream was read to its end.
    /// </summary>
    public TarHeader? ReadNext()
    {
        if (finished)
            return null;
        SkipUnread();
        byte[]? paxPath = null, paxLink = null, longName = null, longLink = null;
        long? paxSize = null;
        bool sawPax = false, sawLongName = false, sawLongLink = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!ReadBlock())
                throw Refuse(ImageArchiveRefusal.TarNoEndMarker);
            if (IsEmpty(block))
            {
                // An extension record needs the entry it belongs to.
                if (sawPax || sawLongName || sawLongLink)
                    throw Refuse(ImageArchiveRefusal.TarDamaged);
                ReadEnd();
                finished = true;
                return null;
            }

            var type = ReadHeader(out var headerSize, out var headerName, out var headerLink);
            switch (type)
            {
                case (byte)'x':
                case (byte)'g':
                {
                    var data = ReadExtensionData(headerSize);
                    var global = type == (byte)'g';
                    if (!global)
                    {
                        if (sawPax)
                            throw Refuse(ImageArchiveRefusal.TarDamaged);
                        sawPax = true;
                    }
                    ParsePax(data, global, ref paxPath, ref paxLink, ref paxSize);
                    continue;
                }
                case (byte)'L':
                case (byte)'K':
                {
                    var data = ReadExtensionData(headerSize);
                    var end = Array.IndexOf(data, (byte)0);
                    var text = end < 0 ? data : data[..end];
                    if (text.Length == 0)
                        throw Refuse(ImageArchiveRefusal.TarDamaged);
                    if (type == (byte)'L')
                    {
                        if (sawLongName)
                            throw Refuse(ImageArchiveRefusal.TarDamaged);
                        sawLongName = true;
                        longName = text;
                    }
                    else
                    {
                        if (sawLongLink)
                            throw Refuse(ImageArchiveRefusal.TarDamaged);
                        sawLongLink = true;
                        longLink = text;
                    }
                    continue;
                }
            }

            var kind = type switch
            {
                (byte)'0' or 0 or (byte)'7' => TarKind.Regular,
                (byte)'1' => TarKind.Hardlink,
                (byte)'2' => TarKind.Symlink,
                (byte)'3' => TarKind.CharDevice,
                (byte)'4' => TarKind.BlockDevice,
                (byte)'5' => TarKind.Directory,
                (byte)'6' => TarKind.Fifo,
                _ => throw Refuse(ImageArchiveRefusal.UnsupportedMemberType)
            };
            var nameBytes = paxPath ?? longName ?? headerName;
            if (nameBytes.Length == 0 || Array.IndexOf(nameBytes, (byte)0) >= 0)
                throw Refuse(ImageArchiveRefusal.TarDamaged);
            var linkBytes = paxLink ?? longLink ?? headerLink;
            if (Array.IndexOf(linkBytes, (byte)0) >= 0)
                throw Refuse(ImageArchiveRefusal.TarDamaged);
            var size = kind == TarKind.Regular ? paxSize ?? headerSize : 0;
            if (kind == TarKind.Regular && type == 0 && nameBytes[^1] == (byte)'/')
            {
                // The old regular-file flag with a trailing slash is a directory. Data after it would hide the next header.
                if (size != 0)
                    throw Refuse(ImageArchiveRefusal.TarDamaged);
                kind = TarKind.Directory;
            }

            entry.Kind = kind;
            entry.Size = size;
            entry.Number = ++entryNumber;
            entry.SetName(nameBytes);
            entry.SetLinkName(linkBytes);
            unreadBytes = size + PaddingFor(size);
            return entry;
        }
    }

    /// <summary>The data of the entry that <see cref="ReadNext"/> returned last. Reading past its end is not possible.</summary>
    public Stream OpenData() => new DataStream(this, entry.Size);

    private byte ReadHeader(out long size, out byte[] name, out byte[] link)
    {
        if (!HasValidChecksum(block))
            throw Refuse(ImageArchiveRefusal.TarDamaged);
        var magic = block.AsSpan(magicOffset, magicLength);
        // Go decides between USTAR and the others by the six bytes of the magic, and does not look at the version.
        var posix = magic[..6].SequenceEqual("ustar\0"u8);
        var gnu = magic.SequenceEqual("ustar  \0"u8);
        if (!posix && !gnu && magic.ContainsAnyExcept((byte)0))
            throw Refuse(ImageArchiveRefusal.TarDamaged);
        // The size and the padding of its last block have to fit in a long. If they did not, skipping them would skip nothing,
        // and the data of the entry would be read as headers.
        if (!TryParseNumber(block.AsSpan(sizeOffset, sizeLength), out size) || size < 0 || size > long.MaxValue - blockSize)
            throw Refuse(ImageArchiveRefusal.TarDamaged);

        var shortName = CString(block.AsSpan(nameOffset, nameLength));
        var prefix = posix ? CString(block.AsSpan(prefixOffset, prefixLength)) : [];
        if (prefix.Length == 0)
            name = shortName.ToArray();
        else
        {
            name = new byte[prefix.Length + 1 + shortName.Length];
            prefix.CopyTo(name);
            name[prefix.Length] = (byte)'/';
            shortName.CopyTo(name.AsSpan(prefix.Length + 1));
        }
        link = CString(block.AsSpan(linkOffset, linkLength)).ToArray();
        return block[typeOffset];
    }

    /// <summary>True when the checksum field of a 512-byte header matches the sum of its bytes, unsigned or signed.</summary>
    internal static bool HasValidChecksum(ReadOnlySpan<byte> header)
    {
        if (header.Length < blockSize ||
            !TryParseNumber(header.Slice(checksumOffset, checksumLength), out var stored) || stored < 0)
            return false;
        long unsigned = 0, signed = 0;
        for (var i = 0; i < blockSize; i++)
        {
            var value = i is >= checksumOffset and < checksumOffset + checksumLength ? (byte)' ' : header[i];
            unsigned += value;
            signed += (sbyte)value;
        }
        return stored == unsigned || stored == signed;
    }

    private static ReadOnlySpan<byte> CString(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return end < 0 ? field : field[..end];
    }

    private static bool TryParseNumber(ReadOnlySpan<byte> field, out long value)
    {
        value = 0;
        if ((field[0] & 0x80) != 0)
        {
            // GNU base-256. A set sign bit would be a negative number, which no field of an entry can have.
            if (field[0] == 0xFF)
                return false;
            long result = field[0] & 0x7F;
            for (var i = 1; i < field.Length; i++)
            {
                if (result > (long.MaxValue >> 8))
                    return false;
                result = (result << 8) | field[i];
            }
            value = result;
            return true;
        }

        var index = 0;
        while (index < field.Length && field[index] is (byte)' ' or 0)
            index++;
        long number = 0;
        var digits = 0;
        for (; index < field.Length && field[index] is >= (byte)'0' and <= (byte)'7'; index++, digits++)
        {
            if (number > (long.MaxValue >> 3))
                return false;
            number = (number << 3) | (long)(field[index] - '0');
        }
        for (; index < field.Length; index++)
        {
            if (field[index] is not ((byte)' ' or 0))
                return false;
        }
        value = number;
        return true;
    }

    private byte[] ReadExtensionData(long size)
    {
        // The size is checked before a byte of the record is read or allocated.
        if (size > limits.MaxExtensionRecordBytes)
            throw Refuse(ImageArchiveRefusal.ExtensionRecordTooLarge);
        var data = new byte[size];
        ReadExactly(data);
        SkipBytes(PaddingFor(size));
        return data;
    }

    private static void ParsePax(byte[] data, bool global, ref byte[]? path, ref byte[]? link, ref long? size)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            var span = data.AsSpan(offset);
            var digits = 0;
            long length = 0;
            while (digits < span.Length && span[digits] is >= (byte)'0' and <= (byte)'9' && digits < 10)
                length = length * 10 + (span[digits++] - '0');
            if (digits == 0 || digits >= span.Length || span[digits] != (byte)' ' || length <= digits + 1 ||
                length > span.Length || span[(int)length - 1] != (byte)'\n')
                throw Refuse(ImageArchiveRefusal.TarDamaged);
            var body = span.Slice(digits + 1, (int)length - digits - 2);
            var equals = body.IndexOf((byte)'=');
            if (equals <= 0)
                throw Refuse(ImageArchiveRefusal.TarDamaged);
            var key = body[..equals];
            var value = body[(equals + 1)..];
            offset += (int)length;

            if (key.StartsWith("GNU.sparse."u8))
                throw Refuse(ImageArchiveRefusal.UnsupportedMemberType);
            var isPath = key.SequenceEqual("path"u8);
            var isLink = key.SequenceEqual("linkpath"u8);
            var isSize = key.SequenceEqual("size"u8);
            if (!isPath && !isLink && !isSize)
                continue;
            // A global record for a name or a size would change every later entry.
            if (global)
                throw Refuse(ImageArchiveRefusal.UnsupportedMemberType);
            // An empty value removes the field, as POSIX says.
            if (value.Length == 0)
            {
                if (isPath) path = null;
                else if (isLink) link = null;
                else size = null;
                continue;
            }
            if (isPath)
                path = value.ToArray();
            else if (isLink)
                link = value.ToArray();
            else
            {
                if (value.Length > 18 || value.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
                    throw Refuse(ImageArchiveRefusal.TarDamaged);
                size = long.Parse(Encoding.ASCII.GetString(value), System.Globalization.CultureInfo.InvariantCulture);
            }
        }
    }

    // An empty block ends the archive when a second one follows it, or the end of the stream, as Go reads it. Only empty blocks
    // may follow, up to the tail limit, and then the stream ends.
    private void ReadEnd()
    {
        if (!ReadBlock())
            return;
        if (!IsEmpty(block))
            throw Refuse(ImageArchiveRefusal.TarDamaged);
        var tail = (long)blockSize * 2;
        var buffer = scratch ??= new byte[64 * 1024];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
                return;
            tail += read;
            if (tail > maxTailBytes || buffer.AsSpan(0, read).ContainsAnyExcept((byte)0))
                throw Refuse(ImageArchiveRefusal.TarTrailingData);
        }
    }

    /// <summary>Reads one block. False at a clean end of the stream. A partial block is a truncated archive.</summary>
    private bool ReadBlock()
    {
        var filled = 0;
        while (filled < blockSize)
        {
            var read = stream.Read(block, filled, blockSize - filled);
            if (read == 0)
            {
                if (filled == 0)
                    return false;
                throw Refuse(ImageArchiveRefusal.TarTruncated);
            }
            filled += read;
        }
        return true;
    }

    private void ReadExactly(byte[] buffer)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, filled, buffer.Length - filled);
            if (read == 0)
                throw Refuse(ImageArchiveRefusal.TarTruncated);
            filled += read;
        }
    }

    private void SkipUnread()
    {
        var count = unreadBytes;
        unreadBytes = 0;
        SkipBytes(count);
    }

    private void SkipBytes(long count)
    {
        if (count <= 0)
            return;
        if (stream.CanSeek)
        {
            if (stream.Length - stream.Position < count)
                throw Refuse(ImageArchiveRefusal.TarTruncated);
            stream.Seek(count, SeekOrigin.Current);
            return;
        }
        var buffer = scratch ??= new byte[64 * 1024];
        while (count > 0)
        {
            token.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0)
                throw Refuse(ImageArchiveRefusal.TarTruncated);
            count -= read;
        }
    }

    private static long PaddingFor(long size) => (blockSize - size % blockSize) % blockSize;

    private static bool IsEmpty(ReadOnlySpan<byte> value) => !value.ContainsAnyExcept((byte)0);

    private static ImageArchiveRefusedException Refuse(ImageArchiveRefusal reason) => new(reason);

    private sealed class DataStream : Stream
    {
        private readonly TarHeaderReader reader;
        private readonly long size;
        private long remaining;

        public DataStream(TarHeaderReader reader, long size)
        {
            this.reader = reader;
            this.size = size;
            remaining = size;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => size;

        public override long Position
        {
            get => size - remaining;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (remaining == 0 || buffer.IsEmpty)
                return 0;
            reader.token.ThrowIfCancellationRequested();
            var read = reader.stream.Read(buffer[..(int)Math.Min(buffer.Length, remaining)]);
            if (read == 0)
                throw Refuse(ImageArchiveRefusal.TarTruncated);
            remaining -= read;
            reader.unreadBytes -= read;
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
