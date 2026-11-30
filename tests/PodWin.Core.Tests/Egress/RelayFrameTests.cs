using System.Buffers.Binary;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class RelayFrameTests
{
    private static readonly int[] shortReadFragments = [4, 1, 7, 2, 3, 6, 5];
    private static readonly string[] exactFrameNames =
    [
        "host-hello", "relay-hello", "open", "open-result", "data",
        "window", "close", "reset", "notice", "goaway"
    ];

    public static TheoryData<string, byte[]> ExactFrames => new()
    {
        {
            "host-hello",
            new byte[]
            {
                0x01, 0x00, 0x00, 0x0e, 0x00, 0x00, 0x00, 0x00,
                0x50, 0x57, 0x52, 0x50, 0x01, 0x01, 0x00, 0x00,
                0x12, 0x34, 0x00, 0x00, 0x00, 0x00
            }
        },
        {
            "relay-hello",
            new byte[]
            {
                0x01, 0x00, 0x00, 0x0e, 0x00, 0x00, 0x00, 0x00,
                0x50, 0x57, 0x52, 0x50, 0x01, 0x02, 0x01, 0x00,
                0x23, 0x45, 0x01, 0x02, 0x03, 0x04
            }
        },
        {
            "open",
            [0x02, 0x00, 0x00, 0x0b, 0, 0, 0, 1, 0x01, 0xbb, 0x08, 0x70, 0x79, 0x70, 0x69, 0x2e, 0x6f, 0x72, 0x67]
        },
        {
            "open-result",
            [0x03, 0, 0, 1, 0, 0, 0, 1, 0]
        },
        {
            "data",
            [0x04, 0, 0, 3, 0, 0, 0, 7, 0xde, 0xad, 0xbe]
        },
        {
            "window",
            [0x05, 0, 0, 4, 0, 0, 0, 7, 0, 0, 0x80, 0]
        },
        {
            "close",
            [0x06, 0, 0, 0, 0, 0, 0, 7]
        },
        {
            "reset",
            [0x07, 0, 0, 1, 0, 0, 0, 7, 11]
        },
        {
            "notice",
            [0x08, 0, 0, 1, 0, 0, 0, 0, 13]
        },
        {
            "goaway",
            [0x09, 0, 0, 1, 0, 0, 0, 0, 18]
        }
    };

    public static TheoryData<byte[], string> InvalidHeaders => new()
    {
        { Raw(0xfe, 0, 0, 0, []), "UnknownType" },
        { Raw(0x04, 1, 1, 1, [1]), "NonZeroFlags" },
        { Raw(0x04, 0, 1, 0x80000001, [1]), "HighBitStreamId" },
        { Raw(0x04, 0, 1, 0, [1]), "StreamIdZero" },
        { Raw(0x08, 0, 1, 1, [(byte)RelayReason.PlainHttp]), "NonZeroConnectionStream" },
        { Raw(0x01, 0, 13, 0, new byte[13]), "InvalidPayloadLength" },
        { Raw(0x03, 0, 2, 1, [0, 0]), "InvalidPayloadLength" },
        { Raw(0x05, 0, 3, 1, [0, 0, 1]), "InvalidPayloadLength" },
        { Raw(0x06, 0, 1, 1, [0]), "InvalidPayloadLength" },
        { Raw(0x07, 0, 0, 1, []), "InvalidPayloadLength" },
        { Raw(0x08, 0, 0, 0, []), "InvalidPayloadLength" },
        { Raw(0x09, 0, 2, 0, [0, 0]), "InvalidPayloadLength" },
        {
            Raw(0x01, 0, 14, 0,
                [(byte)'P', (byte)'W', (byte)'R', (byte)'P', 1, 2, 1, 0, 0, 1, 0, 0, 0, 0]),
            "InvalidHello"
        },
        { Raw(0x02, 0, 4, 1, [0, 0, 0, 0]), "InvalidOpen" },
        { Raw(0x05, 0, 4, 1, [0, 0, 0, 0]), "InvalidWindow" },
        { Raw(0x08, 0, 1, 0, [0xff]), "InvalidReason" }
    };

    [Theory]
    [MemberData(nameof(ExactFrames))]
    public async Task EveryFrameTypeRoundTripsExactBytes(string name, byte[] expected)
    {
        RelayFrame frame = ExactFrame(name);
        byte[] encoded = RelayProtocol.Encode(frame);
        Assert.Equal(expected, encoded);
        AssertFrameEqual(frame, RelayProtocol.Decode(encoded));
        using var output = new MemoryStream();
        var writer = new RelayFrameWriter(output);
        await writer.WriteAsync(frame);
        Assert.Equal(expected, output.ToArray());
        output.Position = 0;
        AssertFrameEqual(frame, await new RelayFrameReader(output).ReadAsync());
    }

    [Fact]
    public async Task SplitReadsYieldIdenticalFrames()
    {
        RelayFrame[] frames =
        [
            RelayProtocol.Hello(2, 2, 0x4321, 0x10203040),
            RelayProtocol.Open(5, 443, "example.test"),
            RelayProtocol.Data(5, Enumerable.Range(0, 257).Select(value => (byte)value).ToArray())
        ];
        byte[] encoded = frames.SelectMany(RelayProtocol.Encode).ToArray();
        var random = new Random(550);
        int[] chunks = Enumerable.Range(0, 100).Select(_ => random.Next(1, 19)).ToArray();

        foreach (IReadOnlyList<int>? lengths in new IReadOnlyList<int>?[] { null, [1], chunks })
        {
            FakeRelayReadMode mode = lengths is null
                ? FakeRelayReadMode.Complete
                : FakeRelayReadMode.Fragmenting;
            await using var relay = new FakeRelay(mode, lengths);
            await relay.SendAsync(encoded);
            relay.Exit();
            var reader = new RelayFrameReader(relay.Output);
            for (int index = 0; index < frames.Length; index++)
                AssertFrameEqual(frames[index], await reader.ReadAsync());
        }
    }

    [Fact]
    public async Task PayloadBoundaries()
    {
        Assert.Empty(RelayProtocol.Encode(RelayProtocol.Close(1))[8..]);
        Assert.Single(RelayProtocol.Encode(RelayProtocol.Data(1, new byte[] { 1 }))[8..]);
        Assert.Equal(16_384, RelayProtocol.Encode(RelayProtocol.Data(
            1, new byte[16_384]))[8..].Length);

        var oversized = new RelayFrame(
            RelayFrameType.Data, 1, new byte[RelayProtocol.MaximumPayloadLength + 1]);
        AssertViolation(
            RelayViolation.OversizedPayload,
            () => RelayProtocol.Encode(oversized));

        byte[] header = Raw(0x04, 0, 16_385, 1, []);
        int allocations = 0;
        using var input = new MemoryStream(header);
        RelayProtocolException exception = await Assert.ThrowsAsync<RelayProtocolException>(
            () => new RelayFrameReader(input, _ => allocations++).ReadAsync());
        Assert.Equal(RelayViolation.OversizedPayload, exception.Violation);
        Assert.Equal(0, allocations);
    }

    [Theory]
    [MemberData(nameof(InvalidHeaders))]
    public void HeaderViolationsAreTyped(
        byte[] bytes, string expectedName)
    {
        var expected = Enum.Parse<RelayViolation>(expectedName);
        RelayProtocolException exception =
            Assert.Throws<RelayProtocolException>(() => RelayProtocol.Decode(bytes));

        Assert.Equal(expected, exception.Violation);
        Assert.False(exception.Message.Contains(Convert.ToHexString(bytes), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(11)]
    public async Task TruncatedFrameAtEofIsReported(int bytesToKeep)
    {
        byte[] frame = RelayProtocol.Encode(RelayProtocol.Data(
            1, new byte[] { 1, 2, 3, 4 }));
        using var input = new MemoryStream(frame[..bytesToKeep]);

        RelayProtocolException exception = await Assert.ThrowsAsync<RelayProtocolException>(
            () => new RelayFrameReader(input).ReadAsync());

        Assert.Equal(RelayViolation.Truncated, exception.Violation);
    }

    [Fact]
    public async Task ShortReadsAreReassembledAndOnlyZeroIsEof()
    {
        RelayFrame[] expected =
        [
            .. exactFrameNames.Select(ExactFrame)
        ];
        await using var relay = new FakeRelay(
            FakeRelayReadMode.Fragmenting, shortReadFragments);
        foreach (RelayFrame frame in expected)
            await relay.SendAsync(frame);
        relay.Exit();

        var reader = new RelayFrameReader(relay.Output);
        foreach (RelayFrame frame in expected)
            AssertFrameEqual(frame, await reader.ReadAsync());

        Assert.Null(await reader.ReadAsync());
        Assert.True(relay.ReadCount > expected.Length * 2);
        Assert.Equal(1, relay.SmallestRead);
        Assert.Equal(1, relay.ZeroReadCount);
    }

    [Fact]
    public async Task SeededFuzzProducesOnlyTypedProtocolViolations()
    {
        var random = new Random(0x550);
        RelayFrame[] exactFrames = exactFrameNames.Select(ExactFrame).ToArray();

        for (int iteration = 0; iteration < 5_000; iteration++)
        {
            RelayFrame source = exactFrames[random.Next(exactFrames.Length)];
            byte[] input = RelayProtocol.Encode(source);

            switch (random.Next(5))
            {
                case 0:
                    input[random.Next(input.Length)] ^= (byte)(1 << random.Next(8));
                    break;
                case 1:
                    BinaryPrimitives.WriteUInt16BigEndian(
                        input.AsSpan(2),
                        (ushort)random.Next(0, RelayProtocol.MaximumPayloadLength + 2));
                    break;
                case 2:
                    input = input[..random.Next(1, input.Length)];
                    break;
                case 3:
                    input[0] = (byte)random.Next(1, 10);
                    break;
                case 4:
                    switch (source.Type)
                    {
                        case RelayFrameType.Hello:
                            input[random.Next(8, 14)] ^= 0xff;
                            break;
                        case RelayFrameType.Open:
                            input[10] = (byte)random.Next(0, 254);
                            break;
                        case RelayFrameType.Window:
                            BinaryPrimitives.WriteUInt32BigEndian(
                                input.AsSpan(8),
                                random.Next(2) == 0
                                    ? 0
                                    : 1u << 30 | 1u);
                            break;
                        case RelayFrameType.Notice:
                            input[8] = 0xff;
                            break;
                        default:
                            input[random.Next(input.Length)] ^= 0xff;
                            break;
                    }
                    break;
            }

            await using var relay = new FakeRelay(
                FakeRelayReadMode.Fragmenting,
                shortReadFragments);
            await relay.SendAsync(input);
            relay.Exit();

            try
            {
                RelayFrame? frame = await new RelayFrameReader(relay.Output).ReadAsync();
                Assert.True(frame is null || Enum.IsDefined(frame.Type));
            }
            catch (RelayProtocolException exception)
            {
                Assert.True(Enum.IsDefined(exception.Violation));
                Assert.False(exception.Message.Contains(
                    Convert.ToHexString(input),
                    StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void OpenLengthMismatchIsInvalid()
    {
        byte[] encoded = RelayProtocol.Encode(RelayProtocol.Open(1, 443, "pypi.org"));
        byte[] malformed = new byte[encoded.Length + 1];
        encoded.CopyTo(malformed, 0);
        malformed[^1] = (byte)'x';
        BinaryPrimitives.WriteUInt16BigEndian(
            malformed.AsSpan(2),
            (ushort)(malformed.Length - RelayProtocol.HeaderLength));

        AssertViolation(
            RelayViolation.InvalidOpen,
            () => RelayProtocol.Decode(malformed));
    }

    [Fact]
    public void SandboxEgressFeatureRemainsDisabled() =>
        Assert.False(SandboxEgressFeature.IsEnabled);

    private static void AssertViolation(
        RelayViolation expected, Action action)
    {
        Assert.Equal(expected, Assert.Throws<RelayProtocolException>(action).Violation);
    }

    private static RelayFrame ExactFrame(string name) => name switch
    {
        "host-hello" => RelayProtocol.Hello(1, 0, 0x1234, 0),
        "relay-hello" => RelayProtocol.Hello(2, 1, 0x2345, 0x01020304),
        "open" => RelayProtocol.Open(1, 443, "pypi.org"),
        "open-result" => RelayProtocol.OpenResult(1, RelayReason.Ok),
        "data" => RelayProtocol.Data(7, new byte[] { 0xde, 0xad, 0xbe }),
        "window" => RelayProtocol.Window(7, 32_768),
        "close" => RelayProtocol.Close(7),
        "reset" => RelayProtocol.Reset(7, RelayReason.NotTls),
        "notice" => RelayProtocol.Notice(RelayReason.PlainHttp),
        "goaway" => RelayProtocol.GoAway(RelayReason.ListenFailed),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    private static void AssertFrameEqual(RelayFrame expected, RelayFrame? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(expected.Stream, actual.Stream);
        Assert.True(expected.Payload.Span.SequenceEqual(actual.Payload.Span));
    }

    private static byte[] Raw(
        byte type, byte flags, int length, uint stream, byte[] payload)
    {
        byte[] bytes = new byte[8 + payload.Length];
        bytes[0] = type;
        bytes[1] = flags;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), checked((ushort)length));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), stream);
        payload.CopyTo(bytes.AsSpan(8));
        return bytes;
    }
}
