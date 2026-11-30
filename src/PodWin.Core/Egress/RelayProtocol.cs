using System.Buffers.Binary;
using System.Text;
namespace PodWin.Core.Egress;

internal enum RelayFrameType : byte
{
    Hello = 1,
    Open,
    OpenResult,
    Data,
    Window,
    Close,
    Reset,
    Notice,
    GoAway
}

internal enum RelayReason : byte
{
    Ok,
    NotAllowed,
    PortNotAllowed,
    IpLiteral,
    InvalidName,
    NonPublicAddress,
    ResolveFailed,
    ConnectFailed,
    StreamLimit,
    ByteLimit,
    SniMismatch,
    NotTls,
    IdleTimeout,
    PlainHttp,
    BadRequest,
    RelayShutdown,
    DestinationError,
    EchRefused,
    ListenFailed,
    ProtocolError
}

internal enum RelayViolation
{
    UnknownType,
    NonZeroFlags,
    OversizedPayload,
    HighBitStreamId,
    StreamIdZero,
    NonZeroConnectionStream,
    InvalidPayloadLength,
    InvalidHello,
    InvalidOpen,
    InvalidWindow,
    InvalidReason,
    Truncated
}

internal sealed record RelayFrame(RelayFrameType Type, uint Stream, ReadOnlyMemory<byte> Payload);
internal sealed class RelayProtocolException(RelayViolation violation) : IOException("PWRP protocol violation.")
{
    public RelayViolation Violation { get; } = violation;
}

internal static class RelayProtocol
{
    public const int HeaderLength = 8;
    public const int MaximumPayloadLength = 16_384;
    public const uint InitialWindow = 131_072;

    public static RelayFrame Hello(byte role, byte variant, ushort port, uint pid)
    {
        byte[] payload = new byte[14];
        "PWRP"u8.CopyTo(payload);
        payload[4] = 1;
        payload[5] = role;
        payload[6] = variant;
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(8), port);
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(10), pid);
        return new(RelayFrameType.Hello, 0, payload);
    }
    public static RelayFrame Open(uint stream, ushort port, string host)
    {
        if (host is null ||
            host.Length is < 1 or > 253 ||
            host.Any(value => value is < '!' or > '~'))
        {
            throw new RelayProtocolException(RelayViolation.InvalidOpen);
        }
        byte[] name = Encoding.ASCII.GetBytes(host);
        byte[] payload = new byte[3 + name.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload, port);
        payload[2] = (byte)name.Length;
        name.CopyTo(payload.AsSpan(3));
        return new(RelayFrameType.Open, stream, payload);
    }
    public static RelayFrame OpenResult(uint stream, RelayReason reason) =>
        new(RelayFrameType.OpenResult, stream, new[] { (byte)reason });
    public static RelayFrame Data(uint stream, ReadOnlyMemory<byte> data) =>
        new(RelayFrameType.Data, stream, data);
    public static RelayFrame Window(uint stream, uint increment)
    {
        byte[] payload = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(payload, increment);
        return new(RelayFrameType.Window, stream, payload);
    }
    public static RelayFrame Close(uint stream) =>
        new(RelayFrameType.Close, stream, ReadOnlyMemory<byte>.Empty);
    public static RelayFrame Reset(uint stream, RelayReason reason) =>
        new(RelayFrameType.Reset, stream, new[] { (byte)reason });
    public static RelayFrame Notice(RelayReason reason) =>
        new(RelayFrameType.Notice, 0, new[] { (byte)reason });
    public static RelayFrame GoAway(RelayReason reason) =>
        new(RelayFrameType.GoAway, 0, new[] { (byte)reason });
    public static byte[] Encode(RelayFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Validate(frame.Type, frame.Stream, frame.Payload.Span);
        byte[] bytes = new byte[HeaderLength + frame.Payload.Length];
        bytes[0] = (byte)frame.Type;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), (ushort)frame.Payload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), frame.Stream);
        frame.Payload.Span.CopyTo(bytes.AsSpan(HeaderLength));
        return bytes;
    }
    public static RelayFrame Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderLength)
            throw new RelayProtocolException(RelayViolation.Truncated);
        int length = PayloadLength(bytes[..HeaderLength]);
        if (bytes.Length != HeaderLength + length)
            throw new RelayProtocolException(RelayViolation.Truncated);
        return DecodeFrame(bytes[..HeaderLength], bytes[HeaderLength..]);
    }
    public static (byte Role, byte Variant, ushort Port, uint Pid) DecodeHello(
        ReadOnlySpan<byte> payload) =>
        (
            payload[5],
            payload[6],
            BinaryPrimitives.ReadUInt16BigEndian(payload[8..]),
            BinaryPrimitives.ReadUInt32BigEndian(payload[10..])
        );
    public static (ushort Port, string Host) DecodeOpen(ReadOnlySpan<byte> payload) =>
        (BinaryPrimitives.ReadUInt16BigEndian(payload), Encoding.ASCII.GetString(payload[3..]));
    public static uint DecodeWindow(ReadOnlySpan<byte> payload) => BinaryPrimitives.ReadUInt32BigEndian(payload);
    internal static int PayloadLength(ReadOnlySpan<byte> header)
    {
        if (header.Length != HeaderLength)
            throw new RelayProtocolException(RelayViolation.Truncated);
        int length = BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
        if (length > MaximumPayloadLength)
            throw new RelayProtocolException(RelayViolation.OversizedPayload);
        if (header[1] != 0)
            throw new RelayProtocolException(RelayViolation.NonZeroFlags);
        if (!Enum.IsDefined(typeof(RelayFrameType), header[0]))
            throw new RelayProtocolException(RelayViolation.UnknownType);
        ValidateShape((RelayFrameType)header[0],
            BinaryPrimitives.ReadUInt32BigEndian(header[4..]), length);
        return length;
    }
    internal static RelayFrame DecodeFrame(ReadOnlySpan<byte> header, ReadOnlySpan<byte> payload)
    {
        if (payload.Length != PayloadLength(header))
            throw new RelayProtocolException(RelayViolation.Truncated);
        var type = (RelayFrameType)header[0];
        uint stream = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        Validate(type, stream, payload);
        return new(type, stream, payload.ToArray());
    }
    private static void ValidateShape(RelayFrameType type, uint stream, int length)
    {
        if ((stream & 0x80000000) != 0)
            throw new RelayProtocolException(RelayViolation.HighBitStreamId);
        bool connection = type is RelayFrameType.Hello or RelayFrameType.Notice or RelayFrameType.GoAway;
        if (connection && stream != 0)
            throw new RelayProtocolException(RelayViolation.NonZeroConnectionStream);
        if (!connection && stream == 0)
            throw new RelayProtocolException(RelayViolation.StreamIdZero);
        bool valid = type switch
        {
            RelayFrameType.Hello => length == 14,
            RelayFrameType.Open => length is >= 4 and <= 256,
            RelayFrameType.OpenResult or RelayFrameType.Reset or
                RelayFrameType.Notice or RelayFrameType.GoAway => length == 1,
            RelayFrameType.Data => length is >= 1 and <= MaximumPayloadLength,
            RelayFrameType.Window => length == 4,
            RelayFrameType.Close => length == 0,
            _ => false
        };
        if (!valid)
            throw new RelayProtocolException(RelayViolation.InvalidPayloadLength);
    }
    private static void Validate(RelayFrameType type, uint stream, ReadOnlySpan<byte> payload)
    {
        if (!Enum.IsDefined(type) || payload.Length > MaximumPayloadLength)
            throw new RelayProtocolException(payload.Length > MaximumPayloadLength
                ? RelayViolation.OversizedPayload : RelayViolation.UnknownType);
        ValidateShape(type, stream, payload.Length);
        if (type is RelayFrameType.Hello &&
            (!payload[..4].SequenceEqual("PWRP"u8) || payload[4] != 1 || payload[7] != 0 ||
             payload[5] is not (1 or 2) ||
             (payload[5] == 1 && (payload[6] != 0 ||
                BinaryPrimitives.ReadUInt32BigEndian(payload[10..]) != 0)) ||
             (payload[5] == 2 && (payload[6] is not (1 or 2) ||
                BinaryPrimitives.ReadUInt32BigEndian(payload[10..]) == 0))))
        {
            throw new RelayProtocolException(RelayViolation.InvalidHello);
        }
        if (type is RelayFrameType.Open &&
            (payload[2] is < 1 or > 253 || payload.Length != 3 + payload[2] ||
             payload[3..].IndexOfAnyExceptInRange((byte)0x21, (byte)0x7e) >= 0))
        {
            throw new RelayProtocolException(RelayViolation.InvalidOpen);
        }
        if (type is RelayFrameType.Window &&
            BinaryPrimitives.ReadUInt32BigEndian(payload) is 0 or > 1u << 30)
        {
            throw new RelayProtocolException(RelayViolation.InvalidWindow);
        }
        if (type is RelayFrameType.Notice && (RelayReason)payload[0] is not
            (RelayReason.PlainHttp or RelayReason.BadRequest or RelayReason.StreamLimit))
        {
            throw new RelayProtocolException(RelayViolation.InvalidReason);
        }
        if (type is RelayFrameType.OpenResult or RelayFrameType.Reset or RelayFrameType.GoAway &&
            !Enum.IsDefined(typeof(RelayReason), payload[0]))
        {
            throw new RelayProtocolException(RelayViolation.InvalidReason);
        }
    }
}
internal sealed class RelayFrameReader(Stream input, Action<int>? payloadAllocated = null)
{
    public async Task<RelayFrame?> ReadAsync(CancellationToken token = default)
    {
        byte[] header = new byte[RelayProtocol.HeaderLength];
        if (await ReadExactlyAsync(header, true, token).ConfigureAwait(false) == 0)
            return null;
        int length = RelayProtocol.PayloadLength(header);
        byte[] payload = length == 0 ? [] : new byte[length];
        if (length != 0)
        {
            payloadAllocated?.Invoke(length);
            await ReadExactlyAsync(payload, false, token).ConfigureAwait(false);
        }
        return RelayProtocol.DecodeFrame(header, payload);
    }
    private async Task<int> ReadExactlyAsync(Memory<byte> destination, bool allowCleanEof, CancellationToken token)
    {
        int offset = 0;
        while (offset < destination.Length)
        {
            int count = await input.ReadAsync(destination[offset..], token).ConfigureAwait(false);
            if (count == 0)
            {
                if (allowCleanEof && offset == 0)
                    return 0;
                throw new RelayProtocolException(RelayViolation.Truncated);
            }
            if (count < 0 || count > destination.Length - offset)
                throw new IOException("The stream read returned an invalid byte count.");
            offset += count;
        }
        return offset;
    }
}
internal sealed class RelayFrameWriter(Stream output)
{
    public async Task WriteAsync(RelayFrame frame, CancellationToken token = default)
    {
        await output.WriteAsync(RelayProtocol.Encode(frame), token).ConfigureAwait(false);
        await output.FlushAsync(token).ConfigureAwait(false);
    }
}
