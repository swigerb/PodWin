using System.Buffers.Binary;

namespace PodWin.Core.Archives;

/// <summary>
/// Reads one gzip member (RFC 1952) and gives out the bytes that it holds. It decodes the deflate data (RFC 1951) itself,
/// so that it knows exactly where the data ends. Then it checks the CRC-32 and the length that the member ends with, and
/// requires that nothing follows. A stream of a library does not tell how far it read ahead, and so cannot do that.
/// It stops a stream that gives out more than the limits allow for its size. A damaged stream throws
/// <see cref="ImageArchiveRefusedException"/>, and the stream cannot be used after that.
/// </summary>
internal sealed class GzipDecoderStream : Stream
{
    private const int windowSize = 32 * 1024;
    private const int maxMatch = 258;
    private const int outputSize = 4 * windowSize;
    private const int inputSize = 64 * 1024;

    // Bytes that stay in front of the read position when the input is refilled, so that bytes that were read ahead into the
    // bit buffer can be given back at the end of the deflate data.
    private const int history = 8;
    private const int maxHeaderText = 64 * 1024;

    private enum State { Header, BlockHeader, Stored, Codes, Trailer, Done }

    private static readonly ushort[] lengthBase =
        [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];

    private static readonly byte[] lengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];

    private static readonly ushort[] distanceBase =
        [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];

    private static readonly byte[] distanceExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];

    private static readonly byte[] codeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private static readonly Table fixedLiteral = BuildFixedLiteral();
    private static readonly Table fixedDistance = BuildFixedDistance();

    private readonly Stream source;
    private readonly ImageArchiveLimits limits;
    private readonly CancellationToken token;

    private readonly byte[] input = new byte[history + inputSize];
    private int inputPos;
    private int inputEnd;
    private long inputBase;
    private bool sourceEnded;

    private ulong bits;
    private int bitCount;

    private readonly byte[] output = new byte[outputSize];
    private int outputRead;
    private int outputEnd;
    private long totalOut;
    private uint crc;

    private State state = State.Header;
    private bool finalBlock;
    private int storedLeft;
    private Table literal = fixedLiteral;
    private Table distance = fixedDistance;
    private readonly Table dynamicLiteral = new();
    private readonly Table dynamicDistance = new();
    private readonly Table codeLengths = new();

    public GzipDecoderStream(Stream source, ImageArchiveLimits limits, CancellationToken token)
    {
        this.source = source;
        this.limits = limits;
        this.token = token;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> destination)
    {
        if (destination.IsEmpty)
            return 0;
        while (outputRead == outputEnd)
        {
            if (state == State.Done)
                return 0;
            Produce();
        }
        var count = Math.Min(destination.Length, outputEnd - outputRead);
        output.AsSpan(outputRead, count).CopyTo(destination);
        outputRead += count;
        return count;
    }

    private static ImageArchiveRefusedException Damaged(string detail) => new(ImageArchiveRefusal.GzipDamaged, detail: detail);

    // ---- The input

    // Makes sure that there is a byte to take. False when the source has ended.
    private bool Refill()
    {
        if (inputPos < inputEnd)
            return true;
        if (sourceEnded)
            return false;
        token.ThrowIfCancellationRequested();
        var keep = Math.Min(history, inputEnd);
        if (keep > 0)
            Buffer.BlockCopy(input, inputEnd - keep, input, 0, keep);
        inputBase += inputEnd - keep;
        inputPos = keep;
        inputEnd = keep;
        var read = source.Read(input, keep, inputSize);
        if (read == 0)
        {
            sourceEnded = true;
            return false;
        }
        inputEnd += read;
        return true;
    }

    private int NextByte()
    {
        if (inputPos == inputEnd && !Refill())
            return -1;
        return input[inputPos++];
    }

    private byte RequireByte() => NextByte() is var value and >= 0 ? (byte)value : throw Damaged("truncated");

    // Takes bytes into the bit buffer until it holds more than 56 bits or the source has ended.
    private void RefillBits()
    {
        while (bitCount <= 56)
        {
            if (inputPos == inputEnd && !Refill())
                return;
            bits |= (ulong)input[inputPos++] << bitCount;
            bitCount += 8;
        }
    }

    private void Need(int count)
    {
        if (bitCount >= count)
            return;
        RefillBits();
        if (bitCount < count)
            throw Damaged("truncated");
    }

    private int TakeBits(int count)
    {
        if (count == 0)
            return 0;
        Need(count);
        var value = (int)(bits & ((1UL << count) - 1));
        bits >>= count;
        bitCount -= count;
        return value;
    }

    // The deflate data ends inside a byte. Whole bytes that were read ahead belong to what follows, and go back.
    private void AlignToByte()
    {
        inputPos -= bitCount >> 3;
        bits = 0;
        bitCount = 0;
    }

    // ---- The member

    private void Produce()
    {
        token.ThrowIfCancellationRequested();
        if (state == State.Header)
        {
            ReadHeader();
            state = State.BlockHeader;
        }

        // Everything that was decoded has been handed out. Keep the window, and make room after it.
        if (outputEnd > outputSize - maxMatch)
        {
            Buffer.BlockCopy(output, outputEnd - windowSize, output, 0, windowSize);
            outputEnd = windowSize;
            outputRead = windowSize;
        }

        var start = outputEnd;
        while (outputEnd <= outputSize - maxMatch && state is State.BlockHeader or State.Stored or State.Codes)
        {
            switch (state)
            {
                case State.BlockHeader:
                    ReadBlockHeader();
                    break;
                case State.Stored:
                    CopyStored();
                    break;
                default:
                    DecodeCodes();
                    break;
            }
        }

        if (outputEnd > start)
        {
            crc = Crc32.Update(crc, output.AsSpan(start, outputEnd - start));
            totalOut += outputEnd - start;
            if (totalOut > limits.GzipRatioFloorBytes && totalOut > (long)limits.GzipRatio * (inputBase + inputPos))
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.ExpansionTooLarge, detail: ScanBudget.Digits(limits.GzipRatio));
        }
        if (state == State.Trailer)
            ReadTrailer();
    }

    private void ReadHeader()
    {
        uint headerCrc = 0;
        byte Next()
        {
            var value = RequireByte();
            headerCrc = Crc32.Update(headerCrc, new ReadOnlySpan<byte>(in value));
            return value;
        }

        if (Next() != 0x1F || Next() != 0x8B || Next() != 8)
            throw Damaged("header");
        var flags = Next();
        // Bit 0 only says that the content may be text. The top three bits are reserved.
        if ((flags & 0xE0) != 0)
            throw Damaged("header");
        for (var i = 0; i < 6; i++)
            Next();
        if ((flags & 0x04) != 0)
        {
            var extra = Next() | Next() << 8;
            for (var i = 0; i < extra; i++)
                Next();
        }
        foreach (var flag in new[] { 0x08, 0x10 })
        {
            if ((flags & flag) == 0)
                continue;
            var length = 0;
            while (Next() != 0)
            {
                if (++length > maxHeaderText)
                    throw Damaged("header");
            }
        }
        if ((flags & 0x02) != 0)
        {
            var expected = headerCrc & 0xFFFF;
            var stored = (uint)(RequireByte() | RequireByte() << 8);
            if (stored != expected)
                throw Damaged("header");
        }
    }

    private void ReadBlockHeader()
    {
        finalBlock = TakeBits(1) == 1;
        switch (TakeBits(2))
        {
            case 0:
            {
                // A stored block starts at the next byte.
                var extra = bitCount & 7;
                bits >>= extra;
                bitCount -= extra;
                var length = TakeBits(16);
                if ((length ^ 0xFFFF) != TakeBits(16))
                    throw Damaged("data");
                storedLeft = length;
                state = storedLeft == 0 ? EndOfBlock() : State.Stored;
                break;
            }
            case 1:
                literal = fixedLiteral;
                distance = fixedDistance;
                state = State.Codes;
                break;
            case 2:
                ReadDynamicTables();
                state = State.Codes;
                break;
            default:
                throw Damaged("data");
        }
    }

    private State EndOfBlock() => finalBlock ? State.Trailer : State.BlockHeader;

    private void CopyStored()
    {
        var count = Math.Min(storedLeft, outputSize - outputEnd);
        var copied = 0;
        // Whole bytes can sit in the bit buffer. They come first.
        while (copied < count && bitCount >= 8)
        {
            output[outputEnd + copied++] = (byte)bits;
            bits >>= 8;
            bitCount -= 8;
        }
        // What is left above the counted bits is a copy of the next input bytes. It must go before they are taken directly.
        if (bitCount == 0)
            bits = 0;
        while (copied < count)
        {
            if (inputPos == inputEnd && !Refill())
                throw Damaged("truncated");
            var take = Math.Min(count - copied, inputEnd - inputPos);
            Buffer.BlockCopy(input, inputPos, output, outputEnd + copied, take);
            inputPos += take;
            copied += take;
        }
        outputEnd += count;
        storedLeft -= count;
        if (storedLeft == 0)
            state = EndOfBlock();
    }

    private void ReadDynamicTables()
    {
        var literalCount = TakeBits(5) + 257;
        var distanceCount = TakeBits(5) + 1;
        var codeCount = TakeBits(4) + 4;
        if (literalCount > 286 || distanceCount > 30)
            throw Damaged("data");
        Span<byte> codeLengthLengths = stackalloc byte[19];
        for (var i = 0; i < codeCount; i++)
            codeLengthLengths[codeLengthOrder[i]] = (byte)TakeBits(3);
        codeLengths.Build(codeLengthLengths, mustBeComplete: true);

        var total = literalCount + distanceCount;
        Span<byte> lengths = stackalloc byte[286 + 30];
        var filled = 0;
        while (filled < total)
        {
            var symbol = DecodeHeaderSymbol(codeLengths);
            if (symbol < 16)
            {
                lengths[filled++] = (byte)symbol;
                continue;
            }
            int repeat;
            byte value = 0;
            if (symbol == 16)
            {
                if (filled == 0)
                    throw Damaged("data");
                value = lengths[filled - 1];
                repeat = 3 + TakeBits(2);
            }
            else if (symbol == 17)
                repeat = 3 + TakeBits(3);
            else
                repeat = 11 + TakeBits(7);
            if (filled + repeat > total)
                throw Damaged("data");
            lengths.Slice(filled, repeat).Fill(value);
            filled += repeat;
        }

        // Without a code for the end of the block a block could not end.
        if (lengths[256] == 0)
            throw Damaged("data");
        dynamicLiteral.Build(lengths[..literalCount], mustBeComplete: false);
        dynamicDistance.Build(lengths.Slice(literalCount, distanceCount), mustBeComplete: false);
        literal = dynamicLiteral;
        distance = dynamicDistance;
    }

    private int DecodeHeaderSymbol(Table table)
    {
        if (bitCount < 15)
            RefillBits();
        var entry = table.Entries[(int)bits & table.Mask];
        var length = entry & 15;
        if (length == 0 || length > bitCount)
            throw Damaged("data");
        bits >>= length;
        bitCount -= length;
        return entry >> 4;
    }

    // Decodes literals and matches until the block ends or the output has no room for another match.
    private void DecodeCodes()
    {
        var literalEntries = literal.Entries;
        var literalMask = literal.Mask;
        var distanceEntries = distance.Entries;
        var distanceMask = distance.Mask;
        var buffer = output;
        var end = outputEnd;
        var limit = outputSize - maxMatch;
        var bitBuffer = bits;
        var count = bitCount;
        var inBuffer = input;
        var position = inputPos;
        var inEnd = inputEnd;

        while (end <= limit)
        {
            if (count < 48)
            {
                if (inEnd - position >= 8)
                {
                    bitBuffer |= BinaryPrimitives.ReadUInt64LittleEndian(inBuffer.AsSpan(position)) << count;
                    position += (63 - count) >> 3;
                    count |= 56;
                }
                else
                {
                    bits = bitBuffer;
                    bitCount = count;
                    inputPos = position;
                    RefillBits();
                    bitBuffer = bits;
                    count = bitCount;
                    position = inputPos;
                    inEnd = inputEnd;
                }
            }

            int entry = literalEntries[(int)bitBuffer & literalMask];
            var length = entry & 15;
            if (length == 0 || length > count)
                throw Damaged("data");
            bitBuffer >>= length;
            count -= length;
            var symbol = entry >> 4;
            if (symbol < 256)
            {
                buffer[end++] = (byte)symbol;
                continue;
            }
            if (symbol == 256)
            {
                state = EndOfBlock();
                break;
            }

            symbol -= 257;
            if (symbol >= 29)
                throw Damaged("data");
            var extra = lengthExtra[symbol];
            if (count < extra)
                throw Damaged("truncated");
            var matchLength = lengthBase[symbol] + (int)(bitBuffer & ((1UL << extra) - 1));
            bitBuffer >>= extra;
            count -= extra;

            entry = distanceEntries[(int)bitBuffer & distanceMask];
            length = entry & 15;
            if (length == 0 || length > count)
                throw Damaged("data");
            bitBuffer >>= length;
            count -= length;
            symbol = entry >> 4;
            if (symbol >= 30)
                throw Damaged("data");
            extra = distanceExtra[symbol];
            if (count < extra)
                throw Damaged("truncated");
            var back = distanceBase[symbol] + (int)(bitBuffer & ((1UL << extra) - 1));
            bitBuffer >>= extra;
            count -= extra;

            // A match cannot reach back to before the first byte.
            if (back > end)
                throw Damaged("data");
            var from = end - back;
            if (back >= matchLength)
                buffer.AsSpan(from, matchLength).CopyTo(buffer.AsSpan(end));
            else
            {
                for (var i = 0; i < matchLength; i++)
                    buffer[end + i] = buffer[from + i];
            }
            end += matchLength;
        }

        outputEnd = end;
        bits = bitBuffer;
        bitCount = count;
        inputPos = position;
    }

    private void ReadTrailer()
    {
        AlignToByte();
        var storedCrc = ReadUInt32();
        var storedSize = ReadUInt32();
        if (storedCrc != crc || storedSize != (uint)totalOut)
            throw Damaged("checksum");
        // The member ends the file. Another member, or anything else, is named for what it is.
        var next = NextByte();
        if (next >= 0)
        {
            throw new ImageArchiveRefusedException(
                next == 0x1F && NextByte() == 0x8B ? ImageArchiveRefusal.GzipSeveralMembers : ImageArchiveRefusal.GzipTrailingData);
        }
        state = State.Done;
    }

    private uint ReadUInt32()
    {
        Span<byte> bytes = stackalloc byte[4];
        for (var i = 0; i < 4; i++)
            bytes[i] = RequireByte();
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }

    private static Table BuildFixedLiteral()
    {
        var lengths = new byte[288];
        lengths.AsSpan(0, 144).Fill(8);
        lengths.AsSpan(144, 112).Fill(9);
        lengths.AsSpan(256, 24).Fill(7);
        lengths.AsSpan(280, 8).Fill(8);
        var table = new Table();
        table.Build(lengths, mustBeComplete: true);
        return table;
    }

    // Thirty-two codes of five bits. The last two never occur in data.
    private static Table BuildFixedDistance()
    {
        var lengths = new byte[32];
        lengths.AsSpan().Fill(5);
        var table = new Table();
        table.Build(lengths, mustBeComplete: true);
        return table;
    }

    /// <summary>A canonical Huffman code as one lookup table. The index is the next bits of the input, lowest first.</summary>
    private sealed class Table
    {
        public ushort[] Entries { get; } = new ushort[1 << 15];

        public int Mask { get; private set; }

        // An entry is the symbol and the length of its code in four bits. An entry of 0 is a code that does not exist.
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
                Entries[0] = 0;
                return;
            }

            var left = 1;
            for (var length = 1; length <= 15; length++)
            {
                left = (left << 1) - count[length];
                if (left < 0)
                    throw Damaged("data");
            }
            // A set of codes must be complete. Only one code of one bit may be alone, for a block with a single symbol.
            if (left > 0 && (mustBeComplete || max != 1))
                throw Damaged("data");

            Span<int> next = stackalloc int[16];
            var code = 0;
            for (var length = 1; length <= max; length++)
            {
                code = (code + count[length - 1]) << 1;
                next[length] = code;
            }
            var size = 1 << max;
            Array.Clear(Entries, 0, size);
            for (var symbol = 0; symbol < lengths.Length; symbol++)
            {
                var length = lengths[symbol];
                if (length == 0)
                    continue;
                var reversed = Reverse(next[length]++, length);
                var entry = (ushort)((symbol << 4) | length);
                for (var index = reversed; index < size; index += 1 << length)
                    Entries[index] = entry;
            }
            Mask = size - 1;
        }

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
}
