using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class TlsClientHelloInspectorTests
{
    private static readonly string[] validFixtures =
    [
        "clienthello-tls12.hex", "clienthello-tls13.hex",
        "clienthello-tls13-pq.hex", "clienthello-grease.hex"
    ];

    [Theory]
    [InlineData("clienthello-tls12.hex", "example.test")]
    [InlineData("clienthello-tls13.hex", "example.test")]
    [InlineData("clienthello-tls13-pq.hex", "example.test")]
    [InlineData("clienthello-grease.hex", "fixture.test")]
    public void ValidClientHelloYieldsServerName(string fixture, string expected)
    {
        var result = TlsClientHelloInspector.Inspect(ReadFixture(fixture));
        Assert.Equal(TlsClientHelloStatus.Valid, result.Status);
        Assert.Equal(expected, result.ServerName);
    }

    [Theory]
    [InlineData("no-sni", "NotTls")]
    [InlineData("two-names", "NotTls")]
    [InlineData("ip-sni", "NotTls")]
    [InlineData("ech", "EchRefused")]
    [InlineData("duplicate-extension", "NotTls")]
    [InlineData("split-record", "NotTls")]
    [InlineData("ssl3-record", "NotTls")]
    [InlineData("handshake-length", "NotTls")]
    [InlineData("extensions-length", "NotTls")]
    [InlineData("session-length", "NotTls")]
    [InlineData("odd-cipher-length", "NotTls")]
    [InlineData("illegal-name", "NotTls")]
    public void ClientHelloRefusals(string mutation, string expected)
    {
        byte[] bytes = mutation switch
        {
            "no-sni" => ClientHello([]),
            "two-names" => ClientHello(["example.test", "other.test"]),
            "ip-sni" => ClientHello(["192.0.2.1"]),
            "ech" => ClientHello(["example.test"], ech: true),
            "duplicate-extension" => ClientHello(["example.test"], duplicateSni: true),
            "split-record" => SplitRecord(ClientHello(["example.test"])),
            "ssl3-record" => Mutate(ClientHello(["example.test"]), 2, 0),
            "handshake-length" => Mutate(ClientHello(["example.test"]), 8, 1),
            "extensions-length" => ClientHello(["example.test"], extensionsLengthDelta: -1),
            "session-length" => ClientHello(["example.test"], sessionLength: 33),
            "odd-cipher-length" => ClientHello(["example.test"], cipherLength: 3),
            "illegal-name" => ClientHello(["bad/name"]),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        var result = TlsClientHelloInspector.Inspect(bytes);
        Assert.Equal(Enum.Parse<TlsClientHelloStatus>(expected), result.Status);
    }

    [Fact]
    public void NeedMoreDataUntilRecordComplete()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        for (int length = 0; length < hello.Length; length++)
        {
            var result = TlsClientHelloInspector.Inspect(hello.AsSpan(0, length));
            Assert.Equal(TlsClientHelloStatus.NeedMoreData, result.Status);
        }
        Assert.Equal(TlsClientHelloStatus.Valid,
            TlsClientHelloInspector.Inspect(hello).Status);
    }

    [Fact]
    public void CapturedFixturesExerciseGreaseAndHybridKeyShares()
    {
        Assert.Contains(0x0a0a, ExtensionTypes(ReadFixture("clienthello-grease.hex")));
        Assert.Contains(0x11ec, KeyShareGroups(ReadFixture("clienthello-tls13-pq.hex")));
    }

    [Fact]
    public void SeededMutationFuzzNeverThrows()
    {
        var random = new Random(550);
        byte[][] fixtures = validFixtures.Select(ReadFixture).ToArray();
        var clock = Stopwatch.StartNew();
        for (int iteration = 0; iteration < 20_000; iteration++)
        {
            byte[] source = fixtures[random.Next(fixtures.Length)];
            int length = random.Next(4) == 0 ? random.Next(source.Length + 1) : source.Length;
            byte[] input = source.AsSpan(0, length).ToArray();
            if (input.Length != 0)
            {
                int mutations = random.Next(1, 5);
                for (int i = 0; i < mutations; i++)
                    input[random.Next(input.Length)] = (byte)random.Next(256);
            }
            TlsClientHelloInspection result = default;
            Exception? exception = Record.Exception(
                () => result = TlsClientHelloInspector.Inspect(input));
            Assert.Null(exception);
            Assert.True(Enum.IsDefined(result.Status));
        }
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2),
            $"20,000 mutations took {clock.Elapsed}.");
    }

    private static byte[] ReadFixture(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        return Convert.FromHexString(string.Concat(
            File.ReadAllText(path).Where(c => !char.IsWhiteSpace(c))));
    }

    private static List<int> ExtensionTypes(byte[] hello)
    {
        int offset = ExtensionsOffset(hello);
        int end = offset + 2 + BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(offset));
        offset += 2;
        var types = new List<int>();
        while (offset < end)
        {
            types.Add(BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(offset)));
            offset += 4 + BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(offset + 2));
        }
        return types;
    }

    private static List<int> KeyShareGroups(byte[] hello)
    {
        int extensionOffset = ExtensionsOffset(hello);
        int offset = extensionOffset + 2;
        int end = offset + BinaryPrimitives.ReadUInt16BigEndian(
            hello.AsSpan(extensionOffset));
        while (offset < end)
        {
            int type = BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(offset));
            int length = BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(offset + 2));
            if (type == 0x33)
            {
                var groups = new List<int>();
                int keyOffset = offset + 6;
                int keyEnd = keyOffset + BinaryPrimitives.ReadUInt16BigEndian(
                    hello.AsSpan(offset + 4));
                while (keyOffset < keyEnd)
                {
                    groups.Add(BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(keyOffset)));
                    keyOffset += 4 + BinaryPrimitives.ReadUInt16BigEndian(
                        hello.AsSpan(keyOffset + 2));
                }
                return groups;
            }
            offset += 4 + length;
        }
        return [];
    }

    private static int ExtensionsOffset(byte[] hello)
    {
        int offset = 9 + 2 + 32;
        offset += 1 + hello[offset];
        int cipherLength = BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(offset));
        offset += 2 + cipherLength;
        return offset + 1 + hello[offset];
    }

    private static byte[] ClientHello(
        string[] names, bool ech = false, bool duplicateSni = false,
        int sessionLength = 0, int cipherLength = 2, int extensionsLengthDelta = 0)
    {
        using var extensions = new MemoryStream();
        if (names.Length != 0)
        {
            WriteExtension(extensions, 0, SniList(names));
            if (duplicateSni)
                WriteExtension(extensions, 0, SniList(names));
        }
        if (ech)
            WriteExtension(extensions, 0xfe0d, []);

        using var body = new MemoryStream();
        WriteU16(body, 0x0303);
        body.Write(Enumerable.Range(0, 32).Select(value => (byte)value).ToArray());
        body.WriteByte((byte)sessionLength);
        body.Write(new byte[sessionLength]);
        WriteU16(body, (ushort)cipherLength);
        body.Write(Enumerable.Range(0, cipherLength).Select(value => (byte)(value + 1)).ToArray());
        body.WriteByte(1);
        body.WriteByte(0);
        WriteU16(body, checked((ushort)(extensions.Length + extensionsLengthDelta)));
        body.Write(extensions.ToArray());

        using var handshake = new MemoryStream();
        handshake.WriteByte(1);
        WriteU24(handshake, checked((int)body.Length));
        handshake.Write(body.ToArray());

        using var record = new MemoryStream();
        record.WriteByte(0x16);
        record.WriteByte(3);
        record.WriteByte(3);
        WriteU16(record, checked((ushort)handshake.Length));
        record.Write(handshake.ToArray());
        return record.ToArray();
    }

    private static byte[] SniList(string[] names)
    {
        using var entries = new MemoryStream();
        foreach (string name in names)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(name);
            entries.WriteByte(0);
            WriteU16(entries, checked((ushort)bytes.Length));
            entries.Write(bytes);
        }
        using var list = new MemoryStream();
        WriteU16(list, checked((ushort)entries.Length));
        list.Write(entries.ToArray());
        return list.ToArray();
    }

    private static void WriteExtension(MemoryStream output, ushort type, byte[] data)
    {
        WriteU16(output, type);
        WriteU16(output, checked((ushort)data.Length));
        output.Write(data);
    }

    private static void WriteU16(Stream output, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static void WriteU24(Stream output, int value)
    {
        output.WriteByte((byte)(value >> 16));
        output.WriteByte((byte)(value >> 8));
        output.WriteByte((byte)value);
    }

    private static byte[] Mutate(byte[] source, int index, byte value)
    {
        byte[] result = source.ToArray();
        result[index] = value;
        return result;
    }

    private static byte[] SplitRecord(byte[] source)
    {
        const int payloadLength = 12;
        byte[] result = source.AsSpan(0, 5 + payloadLength).ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(3), payloadLength);
        return result;
    }
}
