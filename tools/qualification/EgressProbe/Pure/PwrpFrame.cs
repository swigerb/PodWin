using System.Buffers.Binary;

namespace PodWin.Qualification.EgressProbe;

internal enum PwrpFrameType : byte
{
    Hello = 0x01,
    Open = 0x02,
    OpenResult = 0x03,
    Data = 0x04,
    Window = 0x05,
    Close = 0x06
}

internal sealed record PwrpFrame(PwrpFrameType Type, uint Stream, ReadOnlyMemory<byte> Payload);

internal sealed class PwrpProtocolException(string message) : IOException(message);

internal delegate Task<int> PwrpExactRead(
    Memory<byte> destination, CancellationToken token);

internal sealed class PwrpEndOfStreamException(string label)
    : EndOfStreamException(label)
{
    public string Label { get; } = label;
}

internal readonly record struct PwrpExactReadResult(
    int BytesRead, int ReadCount, int SmallestChunkBytes, bool EndOfStream);

internal readonly record struct PwrpFrameReadObservation(
    int ReadCount, int SmallestChunkBytes);

internal static class PwrpExactReadLoop
{
    public static Task<int> ReadStderrAsync(
        PwrpExactRead read, Memory<byte> destination, CancellationToken token) =>
        read(destination, token);

    public static async Task<PwrpExactReadResult> ReadExactlyAsync(
        PwrpExactRead read, Memory<byte> destination, CancellationToken token)
    {
        int offset = 0;
        int readCount = 0;
        int smallestChunk = int.MaxValue;
        while (offset < destination.Length)
        {
            int count = await read(destination[offset..], token).ConfigureAwait(false);
            readCount++;
            if (count == 0)
            {
                return new(offset, readCount, smallestChunk == int.MaxValue ? 0 : smallestChunk, true);
            }
            if (count < 0 || count > destination.Length - offset)
                throw new IOException("The stream read returned an invalid byte count.");
            smallestChunk = Math.Min(smallestChunk, count);
            offset += count;
        }
        return new(offset, readCount, smallestChunk == int.MaxValue ? 0 : smallestChunk, false);
    }

    public static async Task<bool> DrainUntilEofAsync(
        PwrpExactRead read, int bufferLength, CancellationToken token)
    {
        byte[] buffer = new byte[bufferLength];
        while (true)
        {
            PwrpExactReadResult result =
                await ReadExactlyAsync(read, buffer, token).ConfigureAwait(false);
            if (result.EndOfStream)
                return true;
        }
    }
}

internal static class PwrpExactFrameReader
{
    public static async Task<PwrpFrame> ReadAsync(
        PwrpExactRead read, CancellationToken token,
        Action<PwrpFrameReadObservation>? observe = null)
    {
        byte[] header = new byte[PwrpFrameCodec.HeaderLength];
        PwrpExactReadResult headerRead =
            await PwrpExactReadLoop.ReadExactlyAsync(read, header, token).ConfigureAwait(false);
        if (headerRead.EndOfStream || headerRead.BytesRead != header.Length)
            throw new PwrpEndOfStreamException("eof-in-header");

        int payloadLength = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
        if (payloadLength > PwrpFrameCodec.MaximumPayloadLength)
            throw new PwrpProtocolException("PWRP payload exceeds 16384 bytes.");
        byte[] payload = new byte[payloadLength];
        var payloadRead = new PwrpExactReadResult(0, 0, int.MaxValue, false);
        if (payloadLength != 0)
        {
            payloadRead = await PwrpExactReadLoop.ReadExactlyAsync(
                read, payload, token).ConfigureAwait(false);
            if (payloadRead.EndOfStream || payloadRead.BytesRead != payloadLength)
                throw new PwrpEndOfStreamException("eof-in-payload");
        }
        int smallestChunk = Math.Min(
            headerRead.SmallestChunkBytes,
            payloadRead.SmallestChunkBytes);
        observe?.Invoke(new(
            headerRead.ReadCount + payloadRead.ReadCount,
            smallestChunk == int.MaxValue ? 0 : smallestChunk));
        return PwrpFrameCodec.DecodeFrame(header, payload);
    }
}

internal sealed class PwrpDecoder
{
    private byte[] buffered = [];

    public IReadOnlyList<PwrpFrame> Feed(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 0)
        {
            int offset = buffered.Length;
            Array.Resize(ref buffered, offset + bytes.Length);
            bytes.CopyTo(buffered.AsSpan(offset));
        }

        List<PwrpFrame> frames = [];
        int consumed = 0;
        while (buffered.Length - consumed >= PwrpFrameCodec.HeaderLength)
        {
            ReadOnlySpan<byte> header = buffered.AsSpan(consumed, PwrpFrameCodec.HeaderLength);
            int payloadLength = BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
            if (payloadLength > PwrpFrameCodec.MaximumPayloadLength)
                throw new PwrpProtocolException("PWRP payload exceeds 16384 bytes.");
            int frameLength = PwrpFrameCodec.HeaderLength + payloadLength;
            if (buffered.Length - consumed < frameLength)
                break;
            frames.Add(PwrpFrameCodec.DecodeFrame(header, buffered.AsSpan(
                consumed + PwrpFrameCodec.HeaderLength, payloadLength)));
            consumed += frameLength;
        }

        if (consumed != 0)
            buffered = consumed == buffered.Length ? [] : buffered[consumed..];
        return frames;
    }
}

internal static class PwrpFrameCodec
{
    public const int HeaderLength = 8;
    public const int MaximumPayloadLength = 16_384;
    public const uint InitialWindow = 131_072;

    public static byte[] Encode(PwrpFrame frame)
    {
        Validate(frame);
        byte[] bytes = new byte[HeaderLength + frame.Payload.Length];
        bytes[0] = (byte)frame.Type;
        bytes[1] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), checked((ushort)frame.Payload.Length));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), frame.Stream);
        frame.Payload.Span.CopyTo(bytes.AsSpan(HeaderLength));
        return bytes;
    }

    public static PwrpFrame Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderLength)
            throw new PwrpProtocolException("PWRP frame is truncated.");
        int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[2..]);
        if (bytes.Length != HeaderLength + length)
            throw new PwrpProtocolException("PWRP frame length does not match its payload.");
        return DecodeFrame(bytes[..HeaderLength], bytes[HeaderLength..]);
    }

    public static PwrpFrame Hello(byte role, byte variant, ushort port)
    {
        byte[] payload =
        [
            (byte)'P', (byte)'W', (byte)'R', (byte)'P',
            1, role, variant, 0, (byte)(port >> 8), (byte)port
        ];
        return new(PwrpFrameType.Hello, 0, payload);
    }

    public static PwrpFrame Open(uint stream, ushort port, string host)
    {
        if (host.Length is < 1 or > 253 ||
            host.Any(value => value is < '!' or > '~'))
            throw new PwrpProtocolException("OPEN host must contain 1-253 printable ASCII bytes.");
        byte[] hostBytes = System.Text.Encoding.ASCII.GetBytes(host);
        byte[] payload = new byte[3 + hostBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload, port);
        payload[2] = checked((byte)hostBytes.Length);
        hostBytes.CopyTo(payload.AsSpan(3));
        return new(PwrpFrameType.Open, stream, payload);
    }

    public static PwrpFrame OpenResult(uint stream, byte reason) =>
        new(PwrpFrameType.OpenResult, stream, new byte[] { reason });

    public static PwrpFrame Data(uint stream, ReadOnlyMemory<byte> data) =>
        new(PwrpFrameType.Data, stream, data);

    public static PwrpFrame Window(uint stream, uint increment)
    {
        byte[] payload = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(payload, increment);
        return new(PwrpFrameType.Window, stream, payload);
    }

    public static PwrpFrame Close(uint stream) => new(PwrpFrameType.Close, stream, ReadOnlyMemory<byte>.Empty);

    public static (ushort Port, string Host) DecodeOpen(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4 || payload[2] is < 1 or > 253 ||
            payload.Length != 3 + payload[2])
            throw new PwrpProtocolException("OPEN payload has an invalid length.");
        ReadOnlySpan<byte> host = payload[3..];
        foreach (byte value in host)
            if (value is < 0x21 or > 0x7e)
                throw new PwrpProtocolException("OPEN host must contain printable ASCII bytes.");
        return (BinaryPrimitives.ReadUInt16BigEndian(payload), System.Text.Encoding.ASCII.GetString(host));
    }

    public static uint DecodeWindow(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != 4)
            throw new PwrpProtocolException("WINDOW payload must contain four bytes.");
        return BinaryPrimitives.ReadUInt32BigEndian(payload);
    }

    internal static PwrpFrame DecodeFrame(ReadOnlySpan<byte> header, ReadOnlySpan<byte> payload)
    {
        if (header[1] != 0)
            throw new PwrpProtocolException("PWRP flags must be zero.");
        if (!Enum.IsDefined(typeof(PwrpFrameType), header[0]))
            throw new PwrpProtocolException("Unknown PWRP frame type.");
        uint stream = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        PwrpFrame frame = new((PwrpFrameType)header[0], stream, payload.ToArray());
        Validate(frame);
        return frame;
    }

    private static void Validate(PwrpFrame frame)
    {
        if (frame.Payload.Length > MaximumPayloadLength)
            throw new PwrpProtocolException("PWRP payload exceeds 16384 bytes.");
        if ((frame.Stream & 0x80000000) != 0)
            throw new PwrpProtocolException("PWRP stream IDs cannot use the high bit.");
        bool connection = frame.Type is PwrpFrameType.Hello;
        if ((frame.Stream == 0) != connection)
            throw new PwrpProtocolException("PWRP stream ID is invalid for this frame type.");
        int? expectedLength = frame.Type switch
        {
            PwrpFrameType.Hello => 10,
            PwrpFrameType.OpenResult => 1,
            PwrpFrameType.Window => 4,
            PwrpFrameType.Close => 0,
            _ => null
        };
        if (expectedLength.HasValue && frame.Payload.Length != expectedLength)
            throw new PwrpProtocolException("PWRP frame has the wrong fixed payload length.");
        if (frame.Type is PwrpFrameType.Data && frame.Payload.Length is 0)
            throw new PwrpProtocolException("PWRP DATA payload cannot be empty.");
        ReadOnlySpan<byte> payload = frame.Payload.Span;
        if (frame.Type == PwrpFrameType.Hello)
        {
            if (!payload[..4].SequenceEqual("PWRP"u8) || payload[4] != 1 ||
                payload[5] is not (1 or 2) || payload[7] != 0 ||
                (payload[5] == 1 && payload[6] != 0) ||
                (payload[5] == 2 && payload[6] is not (1 or 2)))
                throw new PwrpProtocolException("PWRP HELLO payload is invalid.");
        }
        else if (frame.Type == PwrpFrameType.Open)
        {
            DecodeOpen(payload);
        }
        else if (frame.Type == PwrpFrameType.Window)
        {
            uint increment = DecodeWindow(payload);
            if (increment is 0 or > 1u << 30)
                throw new PwrpProtocolException("PWRP WINDOW increment is invalid.");
        }
    }
}
