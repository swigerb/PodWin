using System.Text;

namespace PodWin.Core.ContainerCopy;

internal enum TarEntryKind
{
    File,
    Directory,
    Symlink,
    Hardlink,
    CharacterDevice,
    BlockDevice,
    Fifo
}

/// <param name="Name">The name as the stream gave it, decoded from UTF-8, with its slashes and without its NUL.</param>
/// <param name="Size">The bytes of data that follow. Only a file has any.</param>
/// <param name="Modified">The time of the last change, when the header has a usable one.</param>
internal sealed record TarEntry(string Name, TarEntryKind Kind, long Size, DateTimeOffset? Modified);

/// <summary>
/// Reads a TAR stream forward, one entry at a time, and trusts nothing in it. A damaged header, a size that does not
/// fit, a stream that ends early and extra data after the end are all refused with a fixed reason. It reads what Docker
/// writes: USTAR headers with PAX extended records. It refuses every other extension instead of guessing.
/// </summary>
internal sealed class TarReader(Stream stream, ContainerCopyLimits limits)
{
    private const int blockSize = 512;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private readonly byte[] header = new byte[blockSize];
    private readonly byte[] skipBuffer = new byte[16 * 1024];
    private long dataRemaining;
    private long paddingRemaining;
    private bool finished;

    public int EntryCount { get; private set; }

    /// <summary>True once a read returned nothing, which is how a stream that ended, however early, looks.</summary>
    public bool EndOfStreamReached { get; private set; }

    /// <summary>
    /// The next file or folder, or null after the end marker. Null comes only when the stream ended the way a TAR does:
    /// two zero blocks, then at most zero padding, then nothing.
    /// </summary>
    public async ValueTask<TarEntry?> ReadNextAsync(CancellationToken cancellationToken)
    {
        await SkipUnreadAsync(cancellationToken).ConfigureAwait(false);
        if (finished)
            return null;

        PaxRecords? pax = null;
        while (true)
        {
            if (!await ReadBlockAsync(cancellationToken).ConfigureAwait(false))
                throw Refuse(ContainerCopyRefusal.NoEndMarker);
            if (IsZero(header))
            {
                // Zero blocks where an extended header's entry should be is a damaged stream, not an end.
                if (pax is not null)
                    throw Refuse(ContainerCopyRefusal.TarDamaged);
                if (!await ReadBlockAsync(cancellationToken).ConfigureAwait(false))
                    throw Refuse(ContainerCopyRefusal.NoEndMarker);
                if (!IsZero(header))
                    throw Refuse(ContainerCopyRefusal.TarDamaged);
                await DrainTrailingAsync(cancellationToken).ConfigureAwait(false);
                finished = true;
                return null;
            }

            if (!HasValidChecksum(header))
                throw Refuse(ContainerCopyRefusal.TarDamaged);
            var posix = HasMagic(header, out var usesPrefix);
            if (!posix)
                throw Refuse(ContainerCopyRefusal.UnsupportedEntry);
            if (!TryParseNumber(header.AsSpan(124, 12), out var headerSize) || headerSize < 0)
                throw Refuse(ContainerCopyRefusal.TarDamaged);

            var type = header[156];
            if (type == (byte)'x')
            {
                if (pax is not null)
                    throw Refuse(ContainerCopyRefusal.TarDamaged);
                pax = ParsePax(await ReadExtendedDataAsync(headerSize, cancellationToken).ConfigureAwait(false));
                continue;
            }

            var kind = type switch
            {
                (byte)'0' or 0 => TarEntryKind.File,
                (byte)'5' => TarEntryKind.Directory,
                (byte)'2' => TarEntryKind.Symlink,
                (byte)'1' => TarEntryKind.Hardlink,
                (byte)'3' => TarEntryKind.CharacterDevice,
                (byte)'4' => TarEntryKind.BlockDevice,
                (byte)'6' => TarEntryKind.Fifo,
                // A global header, a GNU long name, a sparse file or a vendor type changes what the next entry
                // means. PodWin does not guess; it refuses.
                _ => throw Refuse(ContainerCopyRefusal.UnsupportedEntry)
            };

            var size = pax?.Size ?? headerSize;
            if (kind == TarEntryKind.Directory && size != 0)
                throw Refuse(ContainerCopyRefusal.TarDamaged);
            var name = DecodeName(pax?.Path, header.AsSpan(0, 100), header.AsSpan(345, 155), usesPrefix);
            EntryCount++;
            if (EntryCount > limits.MaxEntries)
                throw Refuse(ContainerCopyRefusal.TooManyEntries);

            if (kind == TarEntryKind.File)
            {
                dataRemaining = size;
                paddingRemaining = PaddingFor(size);
            }
            else
            {
                size = 0;
            }

            return new TarEntry(name, kind, size, pax?.Modified ?? ModifiedFromHeader(header));
        }
    }

    /// <summary>Reads the data of the current file. Returns 0 when all of it has been read.</summary>
    public async ValueTask<int> ReadDataAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (dataRemaining == 0 || buffer.Length == 0)
            return 0;
        var wanted = (int)Math.Min(buffer.Length, dataRemaining);
        var count = await stream.ReadAsync(buffer[..wanted], cancellationToken).ConfigureAwait(false);
        if (count == 0)
        {
            EndOfStreamReached = true;
            throw Refuse(ContainerCopyRefusal.TarTruncated);
        }
        dataRemaining -= count;
        return count;
    }

    private async ValueTask SkipUnreadAsync(CancellationToken cancellationToken)
    {
        await SkipAsync(dataRemaining, cancellationToken).ConfigureAwait(false);
        dataRemaining = 0;
        await SkipAsync(paddingRemaining, cancellationToken).ConfigureAwait(false);
        paddingRemaining = 0;
    }

    private async ValueTask SkipAsync(long count, CancellationToken cancellationToken)
    {
        while (count > 0)
        {
            var read = await stream.ReadAsync(
                skipBuffer.AsMemory(0, (int)Math.Min(skipBuffer.Length, count)), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                EndOfStreamReached = true;
                throw Refuse(ContainerCopyRefusal.TarTruncated);
            }
            count -= read;
        }
    }

    /// <summary>Reads one block into the header buffer. False means the stream ended exactly between two blocks.</summary>
    private async ValueTask<bool> ReadBlockAsync(CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < blockSize)
        {
            var count = await stream.ReadAsync(header.AsMemory(read, blockSize - read), cancellationToken)
                .ConfigureAwait(false);
            if (count == 0)
            {
                EndOfStreamReached = true;
                if (read == 0)
                    return false;
                throw Refuse(ContainerCopyRefusal.TarTruncated);
            }
            read += count;
        }
        return true;
    }

    private async ValueTask<byte[]> ReadExtendedDataAsync(long size, CancellationToken cancellationToken)
    {
        if (size > limits.MaxExtendedHeaderBytes)
            throw Refuse(ContainerCopyRefusal.HeaderTooLarge);
        var data = new byte[size];
        var read = 0;
        while (read < data.Length)
        {
            var count = await stream.ReadAsync(data.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                EndOfStreamReached = true;
                throw Refuse(ContainerCopyRefusal.TarTruncated);
            }
            read += count;
        }
        await SkipAsync(PaddingFor(size), cancellationToken).ConfigureAwait(false);
        return data;
    }

    // After the end marker only zero padding may follow, and only a bounded amount of it. A container that sends
    // anything else, or never stops, is not sending a TAR.
    private async ValueTask DrainTrailingAsync(CancellationToken cancellationToken)
    {
        long total = 0;
        while (true)
        {
            var count = await stream.ReadAsync(skipBuffer, cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                EndOfStreamReached = true;
                return;
            }
            total += count;
            if (total > limits.MaxTrailingZeroBytes || !IsZero(skipBuffer.AsSpan(0, count)))
                throw Refuse(ContainerCopyRefusal.TrailingData);
        }
    }

    private static bool IsZero(ReadOnlySpan<byte> block) => !block.ContainsAnyExcept((byte)0);

    private static long PaddingFor(long size) => (blockSize - size % blockSize) % blockSize;

    // Both the unsigned and the signed sum are accepted, because old writers used the signed one.
    internal static bool HasValidChecksum(ReadOnlySpan<byte> block)
    {
        if (!TryParseNumber(block.Slice(148, 8), out var stored))
            return false;
        long unsigned = 0;
        long signed = 0;
        for (var index = 0; index < blockSize; index++)
        {
            var value = index is >= 148 and < 156 ? (byte)' ' : block[index];
            unsigned += value;
            signed += (sbyte)value;
        }
        return stored == unsigned || stored == signed;
    }

    // "ustar" followed by NUL and "00" is POSIX, where the prefix field extends the name. "ustar" and a space is GNU,
    // where that field means something else. Anything without the word is a format PodWin does not read.
    private static bool HasMagic(ReadOnlySpan<byte> block, out bool usesPrefix)
    {
        usesPrefix = false;
        if (!block.Slice(257, 5).SequenceEqual("ustar"u8))
            return false;
        usesPrefix = block[262] == 0 && block[263] == (byte)'0' && block[264] == (byte)'0';
        return true;
    }

    private string DecodeName(byte[]? paxPath, ReadOnlySpan<byte> name, ReadOnlySpan<byte> prefix, bool usesPrefix)
    {
        var raw = paxPath ?? Combine(usesPrefix ? CString(prefix) : [], CString(name));
        // The bytes are counted before they are decoded and split, so that a name of 256 KiB costs nothing more.
        if (raw.Length > limits.MaxNameBytes)
            throw Refuse(ContainerCopyRefusal.NameTooLong);
        if (raw.Length == 0 || raw.Contains((byte)0))
            throw Refuse(ContainerCopyRefusal.TarDamaged);
        try
        {
            return strictUtf8.GetString(raw);
        }
        catch (DecoderFallbackException)
        {
            throw Refuse(ContainerCopyRefusal.NameNotUtf8);
        }
    }

    private static byte[] Combine(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> name)
    {
        if (prefix.Length == 0)
            return name.ToArray();
        var combined = new byte[prefix.Length + 1 + name.Length];
        prefix.CopyTo(combined);
        combined[prefix.Length] = (byte)'/';
        name.CopyTo(combined.AsSpan(prefix.Length + 1));
        return combined;
    }

    private static ReadOnlySpan<byte> CString(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return end < 0 ? field : field[..end];
    }

    private static DateTimeOffset? ModifiedFromHeader(ReadOnlySpan<byte> block) =>
        TryParseNumber(block.Slice(136, 12), out var seconds) ? FromSeconds(seconds) : null;

    private static DateTimeOffset? FromSeconds(long seconds) =>
        seconds is >= 0 and <= 253_402_300_799 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    /// <summary>An octal number, or a GNU binary number when the first byte has its high bit set. False when it is neither.</summary>
    internal static bool TryParseNumber(ReadOnlySpan<byte> field, out long value)
    {
        value = 0;
        if ((field[0] & 0x80) != 0)
        {
            // The second bit marks a negative number. A size or a checksum is never negative.
            if ((field[0] & 0x40) != 0)
                return false;
            long binary = field[0] & 0x3F;
            for (var index = 1; index < field.Length; index++)
            {
                if (binary > long.MaxValue >> 8)
                    return false;
                binary = (binary << 8) | field[index];
            }
            value = binary;
            return true;
        }

        var position = 0;
        while (position < field.Length && field[position] == (byte)' ')
            position++;
        long octal = 0;
        for (; position < field.Length; position++)
        {
            var digit = field[position];
            if (digit is 0 or (byte)' ')
                break;
            if (digit is < (byte)'0' or > (byte)'7' || octal > long.MaxValue >> 3)
                return false;
            octal = (octal << 3) | (uint)(digit - '0');
        }
        value = octal;
        return true;
    }

    private static PaxRecords ParsePax(ReadOnlySpan<byte> data)
    {
        var result = new PaxRecords();
        var position = 0;
        while (position < data.Length)
        {
            // "<length> <key>=<value>\n", and the length counts the whole record, its own digits included.
            var rest = data[position..];
            var space = rest.IndexOf((byte)' ');
            if (space is <= 0 or > 10 || !TryParseDecimal(rest[..space], out var length) ||
                length < space + 4 || length > rest.Length || rest[(int)length - 1] != (byte)'\n')
                throw Refuse(ContainerCopyRefusal.TarDamaged);
            var record = rest.Slice(space + 1, (int)length - space - 2);
            var equals = record.IndexOf((byte)'=');
            if (equals <= 0)
                throw Refuse(ContainerCopyRefusal.TarDamaged);
            string key;
            try
            {
                key = strictUtf8.GetString(record[..equals]);
            }
            catch (DecoderFallbackException)
            {
                throw Refuse(ContainerCopyRefusal.TarDamaged);
            }

            var value = record[(equals + 1)..];
            switch (key)
            {
                case "path":
                    result.Path = value.ToArray();
                    break;
                case "size":
                    if (!TryParseDecimal(value, out var size))
                        throw Refuse(ContainerCopyRefusal.TarDamaged);
                    result.Size = size;
                    break;
                case "mtime":
                    result.Modified = ParsePaxTime(value);
                    break;
                case "hdrcharset":
                    throw Refuse(ContainerCopyRefusal.UnsupportedEntry);
                default:
                    // A sparse file would need to be rebuilt, so PodWin refuses it. Every other record, such as
                    // owners, times, extended attributes and capabilities, says nothing PodWin keeps.
                    if (key.StartsWith("GNU.sparse.", StringComparison.Ordinal))
                        throw Refuse(ContainerCopyRefusal.UnsupportedEntry);
                    break;
            }
            position += (int)length;
        }
        return result;
    }

    private static DateTimeOffset? ParsePaxTime(ReadOnlySpan<byte> value)
    {
        var dot = value.IndexOf((byte)'.');
        return TryParseDecimal(dot < 0 ? value : value[..dot], out var seconds) ? FromSeconds(seconds) : null;
    }

    private static bool TryParseDecimal(ReadOnlySpan<byte> digits, out long value)
    {
        value = 0;
        if (digits.Length is 0 or > 18)
            return false;
        foreach (var digit in digits)
        {
            if (digit is < (byte)'0' or > (byte)'9')
                return false;
            value = value * 10 + (digit - '0');
        }
        return true;
    }

    private static ContainerCopyRefusedException Refuse(ContainerCopyRefusal reason) => new(reason);

    private sealed class PaxRecords
    {
        public byte[]? Path { get; set; }
        public long? Size { get; set; }
        public DateTimeOffset? Modified { get; set; }
    }
}
