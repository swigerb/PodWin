using System.Buffers.Binary;
using System.Text;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellMessageCodecTests
{
    private static readonly string token = new string('1', 64);

    public static TheoryData<ShellMessage, ShellMessageSource> Messages() => new()
    {
        { new ShellBrokerHello(token), ShellMessageSource.Broker },
        { new ShellStartedMessage(), ShellMessageSource.Broker },
        { new ShellStartFailedMessage(), ShellMessageSource.Broker },
        { new ShellEndedMessage(127, 4321), ShellMessageSource.Broker },
        { new ShellEndedMessage(-1073741510, 0), ShellMessageSource.Broker },
        { new ShellDeclinedMessage("Not started", "Press Enter."), ShellMessageSource.App },
        {
            new ShellStartMessage("my \"session\";100%", new string('f', 64), "/opt/a b/sh\\", ShellTestData.Texts()),
            ShellMessageSource.App
        },
        {
            new ShellStartMessage("日本語", new string('0', 64), "/日本/sh", new ShellBrokerTexts(
                new string('é', 512), new string('日', 341), "ü", "ß", "ñ")),
            ShellMessageSource.App
        }
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public async Task EveryMessageSurvivesTheWireUnchanged(ShellMessage message, ShellMessageSource source)
    {
        using var stream = new MemoryStream(ShellMessageCodec.Encode(message));

        var read = await ShellMessageCodec.ReadAsync(stream, source, CancellationToken.None);

        Assert.Equal(message, read);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void TheLargestRequestStaysBelowTheLimit()
    {
        var biggest = new ShellStartMessage(
            new string('日', ShellLimits.MaxSessionNameLength), new string('f', 64),
            "/" + new string('日', ShellLimits.MaxShellPathLength - 1),
            new ShellBrokerTexts(Text(), Text(), Text(), Text(), Text()));

        var frame = ShellMessageCodec.Encode(biggest);

        Assert.InRange(frame.Length - 4, 1, ShellLimits.MaxMessageBytes);
        string Text() => new('x', ShellLimits.MaxTextBytes);
    }

    [Fact]
    public async Task AFrameAcceptsAnySplitOfItsBytesAcrossReads()
    {
        var message = new ShellStartMessage("PodWin", new string('a', 64), "/bin/sh", ShellTestData.Texts());
        using var stream = new OneByteAtATimeStream(
            [.. ShellMessageCodec.Encode(message), .. ShellMessageCodec.Encode(new ShellDeclinedMessage("No", "Enter"))]);

        var first = await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.App, CancellationToken.None);
        var second = await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.App, CancellationToken.None);
        var end = await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.App, CancellationToken.None);

        Assert.Equal(message, first);
        Assert.Equal(new ShellDeclinedMessage("No", "Enter"), second);
        Assert.Null(end);
    }

    [Fact]
    public async Task ASizeAboveTheLimitIsRefusedBeforeAnythingIsAllocatedOrRead()
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, ShellLimits.MaxMessageBytes + 1);
        using var stream = new HeaderOnlyStream(header);

        await Assert.ThrowsAsync<ShellProtocolException>(async () =>
            await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.App, CancellationToken.None));
        Assert.Equal(4, stream.BytesServed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task ASizeOutsideTheLimitsIsRefused(int size)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, size);
        using var stream = new MemoryStream(header);

        await Assert.ThrowsAsync<ShellProtocolException>(async () =>
            await ShellMessageCodec.ReadAsync(stream, ShellMessageSource.App, CancellationToken.None));
    }

    [Fact]
    public async Task AClosedPipeBetweenMessagesIsNotAnErrorButACutOffMessageIs()
    {
        using var empty = new MemoryStream();
        Assert.Null(await ShellMessageCodec.ReadAsync(empty, ShellMessageSource.Broker, CancellationToken.None));

        var frame = ShellMessageCodec.Encode(new ShellEndedMessage(0, 1));
        foreach (var length in new[] { 2, 4, frame.Length - 1 })
        {
            using var cut = new MemoryStream(frame[..length]);
            await Assert.ThrowsAsync<ShellProtocolException>(async () =>
                await ShellMessageCodec.ReadAsync(cut, ShellMessageSource.Broker, CancellationToken.None));
        }
    }

    [Fact]
    public void AMessageFromTheWrongSideIsRefused()
    {
        var fromBroker = Payload(ShellMessageCodec.Encode(new ShellStartedMessage()));
        var fromApp = Payload(ShellMessageCodec.Encode(
            new ShellStartMessage("PodWin", new string('a', 64), "/bin/sh", ShellTestData.Texts())));

        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(fromBroker, ShellMessageSource.App));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(fromApp, ShellMessageSource.Broker));
    }

    [Fact]
    public void AnUnknownTypeIsRefused()
    {
        var payload = Payload(ShellMessageCodec.Encode(new ShellStartedMessage()));

        payload[1] = 99;

        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(payload, ShellMessageSource.Broker));
    }

    [Fact]
    public void AnUnsupportedVersionIsRefused()
    {
        var payload = Payload(ShellMessageCodec.Encode(new ShellStartedMessage()));

        payload[0] = (byte)(ShellLimits.ProtocolVersion + 1);

        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(payload, ShellMessageSource.Broker));
    }

    [Fact]
    public void ExtraBytesAfterAMessageAreRefused()
    {
        var payload = Payload(ShellMessageCodec.Encode(new ShellStartedMessage())).Append((byte)0).ToArray();

        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(payload, ShellMessageSource.Broker));
    }

    [Fact]
    public void AStringThatClaimsMoreBytesThanTheMessageHasIsRefused()
    {
        var payload = new byte[] { (byte)ShellLimits.ProtocolVersion, 3, 0xFF, 0x7F, (byte)'x' };

        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(payload, ShellMessageSource.App));
    }

    [Fact]
    public void FieldsThatBreakTheSharedRulesAreRefusedOnDecodeEvenWhenTheBytesAreWellFormed()
    {
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(
            RawStart("-session", new string('a', 64), "/bin/sh", "Banner"), ShellMessageSource.App));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(
            RawStart("PodWin", "web1", "/bin/sh", "Banner"), ShellMessageSource.App));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(
            RawStart("PodWin", new string('a', 64), "bin/sh", "Banner"), ShellMessageSource.App));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(
            RawStart("PodWin", new string('a', 64), "/bin/sh", "Banner\u001b[2J"), ShellMessageSource.App));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(
            RawStart("PodWin", new string('a', 64), "/bin/sh", new string('x', 1025)), ShellMessageSource.App));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(
            Payload(ShellMessageCodec.Encode(new ShellEndedMessage(0, 1))).With(6, 0xFF, 0xFF, 0xFF, 0xFF), ShellMessageSource.Broker));
    }

    [Fact]
    public void InvalidUtf8IsRefused()
    {
        var payload = Payload(ShellMessageCodec.Encode(new ShellDeclinedMessage("Not started", "Press Enter.")));

        // 0xC3 opens a two-byte sequence and the next byte is a letter. A lenient decoder would show it as U+FFFD
        // and accept the message.
        payload[4] = 0xC3;

        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Decode(payload, ShellMessageSource.App));
    }

    [Fact]
    public void EncodeRefusesFieldsThatDecodeWouldRefuse()
    {
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Encode(new ShellBrokerHello("short")));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Encode(
            new ShellStartMessage("PodWin", new string('a', 64), "/bin/sh", ShellTestData.Texts() with { Banner = "a\nb" })));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Encode(new ShellEndedMessage(0, -1)));
        Assert.Throws<ShellProtocolException>(() => ShellMessageCodec.Encode(new ShellDeclinedMessage("", "Enter")));
    }

    private static byte[] Payload(byte[] frame) => frame[4..];

    private static byte[] RawStart(string session, string id, string shell, string banner)
    {
        using var payload = new MemoryStream();
        payload.WriteByte((byte)ShellLimits.ProtocolVersion);
        payload.WriteByte(2);
        Span<byte> length = stackalloc byte[2];
        foreach (var text in new[] { session, id, shell, banner, "b", "c", "d", "e" })
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)bytes.Length);
            payload.Write(length);
            payload.Write(bytes);
        }
        return payload.ToArray();
    }

    private sealed class OneByteAtATimeStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    // Serves only the header. Any read past it would hang the test instead of returning.
    private sealed class HeaderOnlyStream(byte[] header) : MemoryStream(header)
    {
        public int BytesServed { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position >= Length)
                throw new InvalidOperationException("The codec read past the header of an oversized message.");
            var read = await base.ReadAsync(buffer, cancellationToken);
            BytesServed += read;
            return read;
        }
    }
}

internal static class ByteArrayExtensions
{
    public static byte[] With(this byte[] bytes, int offset, params byte[] replacement)
    {
        var copy = (byte[])bytes.Clone();
        replacement.CopyTo(copy, offset);
        return copy;
    }
}
