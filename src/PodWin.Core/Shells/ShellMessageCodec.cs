using System.Buffers.Binary;
using System.Text;

namespace PodWin.Core.Shells;

public enum ShellMessageSource
{
    Broker,
    App
}

/// <summary>A message was broken, too large, unknown, from the wrong side or out of range. The text never repeats the data.</summary>
public sealed class ShellProtocolException(string message) : Exception(message);

/// <summary>
/// Frames of the shell pipe: a 4-byte little-endian length, the protocol version, the message type, then the fields.
/// Strings are a 2-byte length and strict UTF-8. One broken or unexpected message ends the connection.
/// </summary>
public static class ShellMessageCodec
{
    private const int headerBytes = 4;
    private const byte helloType = 1;
    private const byte startType = 2;
    private const byte declinedType = 3;
    private const byte startedType = 4;
    private const byte startFailedType = 5;
    private const byte endedType = 6;

    private static readonly UTF8Encoding strictUtf8 = new(false, true);

    public static byte[] Encode(ShellMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        EnsureValid(message);
        using var payload = new MemoryStream();
        payload.WriteByte(ShellLimits.ProtocolVersion);
        switch (message)
        {
            case ShellBrokerHello hello:
                payload.WriteByte(helloType);
                WriteString(payload, hello.Token);
                break;
            case ShellStartMessage start:
                payload.WriteByte(startType);
                WriteString(payload, start.SessionName);
                WriteString(payload, start.ContainerId);
                WriteString(payload, start.ShellPath);
                WriteString(payload, start.Texts.Banner);
                WriteString(payload, start.Texts.StartFailed);
                WriteString(payload, start.Texts.ShellNotFound);
                WriteString(payload, start.Texts.EarlyExit);
                WriteString(payload, start.Texts.PressEnter);
                break;
            case ShellDeclinedMessage declined:
                payload.WriteByte(declinedType);
                WriteString(payload, declined.Text);
                WriteString(payload, declined.PressEnter);
                break;
            case ShellStartedMessage:
                payload.WriteByte(startedType);
                break;
            case ShellStartFailedMessage:
                payload.WriteByte(startFailedType);
                break;
            case ShellEndedMessage ended:
                payload.WriteByte(endedType);
                WriteInt32(payload, ended.ExitCode);
                WriteInt32(payload, ended.ElapsedMilliseconds);
                break;
            default:
                throw new ShellProtocolException("Unknown shell message.");
        }

        if (payload.Length > ShellLimits.MaxMessageBytes)
            throw new ShellProtocolException("A shell message is too large.");
        var frame = new byte[headerBytes + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, (int)payload.Length);
        payload.GetBuffer().AsSpan(0, (int)payload.Length).CopyTo(frame.AsSpan(headerBytes));
        return frame;
    }

    /// <summary>Decodes one payload (without the length) that came from <paramref name="source"/>.</summary>
    public static ShellMessage Decode(ReadOnlySpan<byte> payload, ShellMessageSource source)
    {
        if (payload.Length < 2 || payload.Length > ShellLimits.MaxMessageBytes)
            throw new ShellProtocolException("A shell message has an invalid size.");
        if (payload[0] != ShellLimits.ProtocolVersion)
            throw new ShellProtocolException("A shell message has an unsupported version.");
        var type = payload[1];
        var reader = new FieldReader(payload[2..]);
        ShellMessage message = type switch
        {
            helloType when source == ShellMessageSource.Broker => new ShellBrokerHello(reader.ReadString()),
            startType when source == ShellMessageSource.App => new ShellStartMessage(
                reader.ReadString(), reader.ReadString(), reader.ReadString(),
                new ShellBrokerTexts(
                    reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString())),
            declinedType when source == ShellMessageSource.App => new ShellDeclinedMessage(
                reader.ReadString(), reader.ReadString()),
            startedType when source == ShellMessageSource.Broker => new ShellStartedMessage(),
            startFailedType when source == ShellMessageSource.Broker => new ShellStartFailedMessage(),
            endedType when source == ShellMessageSource.Broker => new ShellEndedMessage(
                reader.ReadInt32(), reader.ReadInt32()),
            _ => throw new ShellProtocolException("A shell message has an unexpected type.")
        };
        reader.EnsureEnd();
        EnsureValid(message);
        return message;
    }

    /// <summary>Reads one message. Returns null when the peer closed the pipe between two messages.</summary>
    public static async ValueTask<ShellMessage?> ReadAsync(
        Stream stream, ShellMessageSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[headerBytes];
        var read = await stream.ReadAtLeastAsync(header, headerBytes, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        if (read == 0)
            return null;
        if (read < headerBytes)
            throw new ShellProtocolException("A shell message was cut off.");
        // The length is checked before anything is allocated.
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 2 || length > ShellLimits.MaxMessageBytes)
            throw new ShellProtocolException("A shell message has an invalid size.");
        var payload = new byte[length];
        read = await stream.ReadAtLeastAsync(payload, length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        if (read < length)
            throw new ShellProtocolException("A shell message was cut off.");
        return Decode(payload, source);
    }

    public static async ValueTask WriteAsync(Stream stream, ShellMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var frame = Encode(message);
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void EnsureValid(ShellMessage message)
    {
        var valid = message switch
        {
            ShellBrokerHello hello => ShellLaunchToken.TryParse(hello.Token, out _),
            ShellStartMessage start => ShellInput.IsValidSessionName(start.SessionName) &&
                ShellInput.IsValidContainerId(start.ContainerId) && ShellInput.IsValidShellPath(start.ShellPath) &&
                ShellInput.IsValid(start.Texts),
            ShellDeclinedMessage declined => ShellInput.IsValidText(declined.Text) &&
                ShellInput.IsValidText(declined.PressEnter),
            ShellEndedMessage ended => ended.ElapsedMilliseconds >= 0,
            ShellStartedMessage or ShellStartFailedMessage => true,
            _ => false
        };
        if (!valid)
            throw new ShellProtocolException("A shell message has an invalid field.");
    }

    private static void WriteString(MemoryStream stream, string value)
    {
        var bytes = strictUtf8.GetBytes(value);
        if (bytes.Length > ushort.MaxValue)
            throw new ShellProtocolException("A shell message has an invalid field.");
        Span<byte> length = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)bytes.Length);
        stream.Write(length);
        stream.Write(bytes);
    }

    private static void WriteInt32(MemoryStream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    private ref struct FieldReader
    {
        private ReadOnlySpan<byte> remaining;

        public FieldReader(ReadOnlySpan<byte> bytes) => remaining = bytes;

        public string ReadString()
        {
            if (remaining.Length < sizeof(ushort))
                throw new ShellProtocolException("A shell message was cut off.");
            var length = BinaryPrimitives.ReadUInt16LittleEndian(remaining);
            if (remaining.Length - sizeof(ushort) < length)
                throw new ShellProtocolException("A shell message was cut off.");
            var bytes = remaining.Slice(sizeof(ushort), length);
            remaining = remaining[(sizeof(ushort) + length)..];
            try { return strictUtf8.GetString(bytes); }
            catch (DecoderFallbackException) { throw new ShellProtocolException("A shell message has an invalid field."); }
        }

        public int ReadInt32()
        {
            if (remaining.Length < sizeof(int))
                throw new ShellProtocolException("A shell message was cut off.");
            var value = BinaryPrimitives.ReadInt32LittleEndian(remaining);
            remaining = remaining[sizeof(int)..];
            return value;
        }

        public readonly void EnsureEnd()
        {
            if (remaining.Length != 0)
                throw new ShellProtocolException("A shell message has extra data.");
        }
    }
}
