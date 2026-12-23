using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>
/// Writes tar archives byte by byte. It is independent of the code under test, and it can write what no good tool writes:
/// a wrong checksum, a huge extension record, a missing end marker.
/// </summary>
internal sealed class RawTar
{
    private readonly List<byte> buffer = [];

    public static byte[] Header(
        string name, long size, char type = '0', string link = "", string prefix = "", string magic = "ustar\0" + "00")
    {
        var block = new byte[512];
        Put(block, 0, 100, name);
        Octal(block, 100, 8, 420);
        Octal(block, 108, 8, 0);
        Octal(block, 116, 8, 0);
        Octal(block, 124, 12, size);
        Octal(block, 136, 12, 0);
        block[156] = (byte)type;
        Put(block, 157, 100, link);
        Encoding.ASCII.GetBytes(magic).CopyTo(block, 257);
        Octal(block, 329, 8, 0);
        Octal(block, 337, 8, 0);
        Put(block, 345, 155, prefix);
        Checksum(block);
        return block;
    }

    public static void Checksum(byte[] block)
    {
        block.AsSpan(148, 8).Fill((byte)' ');
        var sum = block.Sum(value => (int)value);
        Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0')).CopyTo(block, 148);
        block[154] = 0;
        block[155] = (byte)' ';
    }

    private static void Put(byte[] block, int offset, int length, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > length)
            throw new ArgumentException($"'{text}' does not fit in {length} bytes.");
        bytes.CopyTo(block, offset);
    }

    private static void Octal(byte[] block, int offset, int length, long value)
    {
        var digits = Convert.ToString(value, 8).PadLeft(length - 1, '0');
        Encoding.ASCII.GetBytes(digits).CopyTo(block, offset);
    }

    public RawTar File(string name, byte[] data, Action<byte[]>? patch = null, Action<byte[]>? corrupt = null) =>
        Entry(name, data.Length, '0', "", data, patch, corrupt);

    public RawTar Dir(string name) => Entry(name.EndsWith('/') ? name : name + "/", 0, '5', "", []);
    public RawTar Symlink(string name, string target) => Entry(name, 0, '2', target, []);
    public RawTar Hardlink(string name, string target) => Entry(name, 0, '1', target, []);
    public RawTar CharDevice(string name) => Entry(name, 0, '3', "", []);
    public RawTar BlockDevice(string name) => Entry(name, 0, '4', "", []);
    public RawTar Fifo(string name) => Entry(name, 0, '6', "", []);

    /// <summary>A PAX extended header for the entry that follows. The text of each record is <c>key=value</c>.</summary>
    public RawTar Pax(params (string Key, string Value)[] records) => Pax('x', records);

    public RawTar GlobalPax(params (string Key, string Value)[] records) => Pax('g', records);

    private RawTar Pax(char type, (string Key, string Value)[] records)
    {
        using var data = new MemoryStream();
        foreach (var (key, value) in records)
        {
            var body = Encoding.UTF8.GetBytes($" {key}={value}\n");
            // The length counts its own digits.
            var length = body.Length + 1;
            while (Digits(length) + body.Length != length)
                length = Digits(length) + body.Length;
            data.Write(Encoding.ASCII.GetBytes(length.ToString(CultureInfo.InvariantCulture)));
            data.Write(body);
        }
        return Entry("PaxHeaders/0", data.Length, type, "", data.ToArray());
    }

    private static int Digits(int value) => value.ToString(CultureInfo.InvariantCulture).Length;

    /// <summary>A GNU long name for the entry that follows.</summary>
    public RawTar GnuLongName(string name) => GnuLong('L', name);

    public RawTar GnuLongLink(string name) => GnuLong('K', name);

    private RawTar GnuLong(char type, string name)
    {
        var data = Encoding.UTF8.GetBytes(name + "\0");
        return Raw(Header("././@LongLink", data.Length, type, magic: "ustar  \0"), data);
    }

    /// <summary>An entry with a header that is as given, and data that is padded to a whole block.</summary>
    public RawTar Raw(byte[] header, byte[] data)
    {
        buffer.AddRange(header);
        buffer.AddRange(data);
        buffer.AddRange(new byte[(512 - data.Length % 512) % 512]);
        return this;
    }

    /// <summary>A header that claims a size, and no data. The padding is not written either.</summary>
    public RawTar HeaderOnly(byte[] header)
    {
        buffer.AddRange(header);
        return this;
    }

    private RawTar Entry(
        string name, long size, char type, string link, byte[] data, Action<byte[]>? patch = null, Action<byte[]>? corrupt = null)
    {
        string prefix = "";
        if (name.Length > 100)
        {
            // The USTAR way for a long name: split it at a slash into a prefix and a name.
            var cut = name.LastIndexOf('/', Math.Min(name.Length - 1, 155));
            while (cut > 0 && name.Length - cut - 1 > 100)
                cut = name.LastIndexOf('/', cut - 1);
            if (cut <= 0)
                throw new ArgumentException("The name needs a PAX or GNU record.");
            prefix = name[..cut];
            name = name[(cut + 1)..];
        }
        var header = Header(name, size, type, link, prefix);
        if (patch is not null)
        {
            // A change that the checksum still covers.
            patch(header);
            Checksum(header);
        }
        // A change that the checksum does not cover.
        corrupt?.Invoke(header);
        return Raw(header, data);
    }

    public byte[] ToArray(int endBlocks = 2) => [.. buffer, .. new byte[endBlocks * 512]];
}

/// <summary>One member of an outer archive that a test builds.</summary>
internal sealed class Member
{
    public required string Name { get; set; }
    public byte[] Data { get; set; } = [];
    public char Type { get; set; } = '0';
    public string Link { get; set; } = "";

    /// <summary>Changes the header before its checksum is set.</summary>
    public Action<byte[]>? Patch { get; set; }

    /// <summary>Changes the header after its checksum was set, so that the checksum is wrong.</summary>
    public Action<byte[]>? Corrupt { get; set; }

    /// <summary>Bytes that are written as they are instead of an entry.</summary>
    public byte[]? Raw { get; set; }

    public static Member File(string name, byte[] data) => new() { Name = name, Data = data };
    public static Member Dir(string name) => new() { Name = name.TrimEnd('/') + "/", Type = '5' };
    public static Member Symlink(string name, string target) => new() { Name = name, Type = '2', Link = target };
    public static Member Hardlink(string name, string target) => new() { Name = name, Type = '1', Link = target };
    public static Member Of(string name, char type) => new() { Name = name, Type = type };
    public static Member Bytes(byte[] raw) => new() { Name = "", Raw = raw };
}

internal enum ArchiveKind { Flat, FlatBareConfig }

/// <summary>The outer archive of one image in one layout, before it is written. A test can change it first.</summary>
internal sealed class ArchiveModel
{
    public required ArchiveKind Kind { get; init; }
    public List<Member> Members { get; } = [];

    /// <summary>The member that holds the config.</summary>
    public required Member Config { get; init; }

    /// <summary>The member that holds each layer, in image order. The same member can appear twice.</summary>
    public required IReadOnlyList<Member> Layers { get; init; }

    /// <summary>The <c>manifest.json</c>, or the <c>index.json</c> of a layout without a manifest.</summary>
    public required Member Manifest { get; init; }

    public Member Find(string name) => Members.Single(member => member.Name == name);

    public byte[] ToTar(int endBlocks = 2)
    {
        var tar = new RawTar();
        foreach (var member in Members)
        {
            if (member.Raw is { } raw)
            {
                tar.HeaderOnly(raw);
                continue;
            }
            switch (member.Type)
            {
                case '5':
                    tar.Dir(member.Name);
                    break;
                case '2':
                    tar.Symlink(member.Name, member.Link);
                    break;
                case '1':
                    tar.Hardlink(member.Name, member.Link);
                    break;
                case '3':
                    tar.CharDevice(member.Name);
                    break;
                case '4':
                    tar.BlockDevice(member.Name);
                    break;
                case '6':
                    tar.Fifo(member.Name);
                    break;
                default:
                    tar.File(member.Name, member.Data, member.Patch, member.Corrupt);
                    break;
            }
        }
        return tar.ToArray(endBlocks);
    }

    public byte[] ToGzip(CompressionLevel level = CompressionLevel.Optimal) => TestArchive.Gzip(ToTar(), level);
}

/// <summary>A tiny Linux image, and the bytes that every layout of it is made from.</summary>
internal sealed class TinyImage
{
    public IReadOnlyList<string> Tags { get; init; } = ["example.invalid/base:v2", "example.invalid/base:local"];
    public string Os { get; init; } = "linux";
    public string Architecture { get; init; } = "amd64";
    public string? Variant { get; init; }

    /// <summary>The unpacked layers, base first. Each is a tar archive with its end marker.</summary>
    public IReadOnlyList<byte[]> Layers { get; init; } = DefaultLayers();

    /// <summary>Another config than the one built from the layers, for a config that does not match.</summary>
    public byte[]? ConfigOverride { get; init; }

    public byte[] Config => ConfigOverride ?? ConfigFor(DiffIds);

    public IReadOnlyList<string> DiffIds => Layers.Select(TestArchive.Sha256).ToArray();

    /// <summary>The config of this image, with other layer hashes than the layers have.</summary>
    public byte[] ConfigFor(IEnumerable<string> diffIds)
    {
        var variant = Variant is null ? "" : $",\"variant\":\"{Variant}\"";
        var ids = string.Join(",", diffIds.Select(id => $"\"sha256:{id}\""));
        var history = string.Join(",", Layers.Select((_, i) => $"{{\"created\":\"2026-01-01T00:00:00Z\",\"created_by\":\"layer {i}\"}}"));
        return Encoding.UTF8.GetBytes(
            $"{{\"architecture\":\"{Architecture}\"{variant},\"author\":\"podwin-tests\",\"config\":{{\"Cmd\":[\"/bin/hello\"]}}," +
            $"\"created\":\"2026-01-01T00:00:00Z\",\"history\":[{history}],\"os\":\"{Os}\"," +
            $"\"rootfs\":{{\"type\":\"layers\",\"diff_ids\":[{ids}]}}}}");
    }

    /// <summary>
    /// Three layers like real ones: folders, files, a symlink, a hard link, a device and a pipe; a name that needs a PAX
    /// record and one that needs a GNU long name; and a whiteout.
    /// </summary>
    public static IReadOnlyList<byte[]> DefaultLayers()
    {
        var longPath = "usr/share/doc/" + new string('d', 60) + "/" + new string('e', 60) + "/README";
        var first = new RawTar()
            .Dir("etc").File("etc/os-release", Encoding.ASCII.GetBytes("ID=tiny\n"))
            .Dir("bin").File("bin/hello", Encoding.ASCII.GetBytes("#!/bin/sh\necho hello\n"))
            .Symlink("bin/sh", "hello").Hardlink("bin/hello2", "bin/hello")
            .Dir("dev").CharDevice("dev/null").Fifo("dev/log")
            .ToArray();
        var second = new RawTar()
            .Pax(("path", longPath), ("SCHILY.xattr.user.test", "1")).File("long-pax-name", Encoding.ASCII.GetBytes("pax\n"))
            .GnuLongName(longPath + "-gnu").File("long-gnu-name", Encoding.ASCII.GetBytes("gnu\n"))
            .File("etc/motd", new byte[1500])
            .ToArray();
        var third = new RawTar()
            .File("bin/.wh.hello2", [])
            .File("var/last", Encoding.ASCII.GetBytes("last\n"))
            .ToArray();
        return [first, second, third];
    }
}

internal static class TestArchive
{
    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static byte[] Gzip(byte[] bytes, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, level, leaveOpen: true))
            gzip.Write(bytes);
        return output.ToArray();
    }

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>The <c>manifest.json</c> that go-containerregistry, Docker and Podman write.</summary>
    public static byte[] DockerManifest(string config, IEnumerable<string> tags, IEnumerable<string> layers) =>
        Utf8("[{\"Config\":\"" + config + "\",\"RepoTags\":[" + string.Join(",", tags.Select(tag => $"\"{tag}\"")) +
            "],\"Layers\":[" + string.Join(",", layers.Select(layer => $"\"{layer}\"")) + "]}]");
}

/// <summary>Builds the archive of a <see cref="TinyImage"/> in each layout that PodWin reads.</summary>
internal static class ImageArchiveBuilder
{
    /// <summary>
    /// The flat layout of go-containerregistry: the config, the layers named by their hash, and <c>manifest.json</c> last.
    /// Older versions name the config <c>sha256:</c> and its hash, newer versions only its hash.
    /// </summary>
    public static ArchiveModel Flat(TinyImage image, bool bareConfigName = false)
    {
        var config = image.Config;
        var configName = (bareConfigName ? "" : "sha256:") + TestArchive.Sha256(config);
        var configMember = Member.File(configName, config);
        var layerMembers = new List<Member>();
        var byHash = new Dictionary<string, Member>();
        foreach (var layer in image.Layers)
        {
            var hash = TestArchive.Sha256(layer);
            if (!byHash.TryGetValue(hash, out var member))
                byHash[hash] = member = Member.File(hash + ".tar", layer);
            layerMembers.Add(member);
        }
        var manifest = Member.File("manifest.json",
            TestArchive.DockerManifest(configName, image.Tags, layerMembers.Select(member => member.Name)));
        var model = new ArchiveModel
        {
            Kind = bareConfigName ? ArchiveKind.FlatBareConfig : ArchiveKind.Flat,
            Config = configMember,
            Layers = layerMembers,
            Manifest = manifest
        };
        model.Members.Add(configMember);
        model.Members.AddRange(byHash.Values);
        model.Members.Add(manifest);
        return model;
    }
}

/// <summary>The layouts that the tests run every accepted-input check and every hostile fixture against.</summary>
internal static class ArchiveLayouts
{
    private static readonly string[] all = ["flat", "flat-bare"];

    public static IReadOnlyList<string> All => all;

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var name in all)
            data.Add(name);
        return data;
    }

    public static ArchiveModel Model(string layout, TinyImage image) => layout switch
    {
        "flat" => ImageArchiveBuilder.Flat(image),
        "flat-bare" => ImageArchiveBuilder.Flat(image, bareConfigName: true),
        _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, null)
    };

    public static byte[] Build(string layout, TinyImage image) => Model(layout, image).ToTar();

    public static ImageArchiveFormat FormatOf(string layout) => layout switch
    {
        "flat" or "flat-bare" => ImageArchiveFormat.Flat,
        _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, null)
    };

    public static ImageArchiveCompression CompressionOf(string layout) => ImageArchiveCompression.None;
}
