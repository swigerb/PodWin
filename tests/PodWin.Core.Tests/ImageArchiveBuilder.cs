using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    public RawTar Entry(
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

internal enum ArchiveKind { Flat, FlatBareConfig, DockerBlobs, DockerLegacy, Podman, OciPodman, OciBuildx }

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

    /// <summary>The image manifest, in an OCI layout.</summary>
    public Member? ImageManifest { get; init; }

    /// <summary>The index of platforms that the image manifest is listed in, in an OCI layout that has one.</summary>
    public Member? ImageIndex { get; init; }

    public Member Find(string name) => Members.Single(member => member.Name == name);

    public byte[] ToTar(int endBlocks = 2)
    {
        var tar = new RawTar();
        foreach (var member in Members)
        {
            if (member.Raw is { } raw)
                tar.HeaderOnly(raw);
            else
                tar.Entry(member.Name, member.Data.Length, member.Type, member.Link, member.Data, member.Patch, member.Corrupt);
        }
        return tar.ToArray(endBlocks);
    }

    public byte[] ToGzip(CompressionLevel level = CompressionLevel.Optimal) => TestArchive.Gzip(ToTar(), level);
}

/// <summary>A tiny Linux image, and the bytes that every layout of it is made from.</summary>
internal sealed record TinyImage
{
    public IReadOnlyList<string> Tags { get; init; } = ["example.invalid/base:v2", "example.invalid/base:local"];
    public string Os { get; init; } = "linux";
    public string Architecture { get; init; } = "amd64";
    public string? Variant { get; init; }

    /// <summary>The unpacked layers, base first. Each is a tar archive with its end marker.</summary>
    public IReadOnlyList<byte[]> Layers { get; init; } = DefaultLayers();

    /// <summary>
    /// How an archive stores a layer, from the index of the layer and its unpacked bytes: unchanged when it is null, or
    /// packed by gzip. Names and hashes in the archive are those of the stored bytes. The config always lists the hashes of
    /// the unpacked layers.
    /// </summary>
    public Func<int, byte[], byte[]>? StoreLayer { get; init; }

    public byte[] Stored(int index) => StoreLayer?.Invoke(index, Layers[index]) ?? Layers[index];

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

    public static byte[] Gunzip(byte[] bytes)
    {
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    public static bool IsGzip(byte[] bytes) => bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static readonly JsonSerializerOptions readableJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The compact JSON of a tree, with a plus sign written as a plus sign.</summary>
    public static byte[] Json(JsonNode node) => Utf8(node.ToJsonString(readableJson));

    /// <summary>The <c>manifest.json</c> that go-containerregistry, Docker and Podman write.</summary>
    public static byte[] DockerManifest(string config, IEnumerable<string> tags, IEnumerable<string> layers) =>
        Utf8(DockerManifestText(config, tags, layers));

    public static string DockerManifestText(string config, IEnumerable<string> tags, IEnumerable<string> layers) =>
        "[{\"Config\":\"" + config + "\",\"RepoTags\":[" + string.Join(",", tags.Select(tag => $"\"{tag}\"")) +
        "],\"Layers\":[" + string.Join(",", layers.Select(layer => $"\"{layer}\"")) + "]}]";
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
        for (var i = 0; i < image.Layers.Count; i++)
        {
            // go-containerregistry names a layer by the hash of the bytes that it stores, and ends the name in .tar.gz for gzip.
            var stored = image.Stored(i);
            var hash = TestArchive.Sha256(stored);
            if (!byHash.TryGetValue(hash, out var member))
                byHash[hash] = member = Member.File(hash + (TestArchive.IsGzip(stored) ? ".tar.gz" : ".tar"), stored);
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

    private static string BlobName(byte[] bytes) => "blobs/sha256/" + TestArchive.Sha256(bytes);

    /// <summary>
    /// What <c>docker save</c> writes since Docker 25 and <c>docker buildx build --output type=docker</c> writes: every file
    /// is a blob under <c>blobs/sha256/</c> named by the hash of its bytes, and <c>manifest.json</c> names them. Next to
    /// them are an OCI <c>index.json</c> with a manifest that Docker makes up, <c>oci-layout</c> and <c>repositories</c>,
    /// all of which Docker's own loader does not use here. The members come in the sorted order of Docker's folder walk.
    /// </summary>
    public static ArchiveModel DockerBlobs(TinyImage image)
    {
        var config = image.Config;
        var configHash = TestArchive.Sha256(config);
        var configMember = Member.File(BlobName(config), config);
        var blobs = new SortedDictionary<string, Member>(StringComparer.Ordinal) { [configMember.Name] = configMember };
        var layerMembers = new List<Member>();
        var sizes = new Dictionary<string, (string Stored, int Size)>();
        for (var i = 0; i < image.Layers.Count; i++)
        {
            var stored = image.Stored(i);
            var name = BlobName(stored);
            if (!blobs.TryGetValue(name, out var member))
                blobs[name] = member = Member.File(name, stored);
            sizes[TestArchive.Sha256(image.Layers[i])] = (TestArchive.Sha256(stored), stored.Length);
            layerMembers.Add(member);
        }

        // A config in the old v1 format for each layer, and a manifest of Docker's own making. Nothing uses them.
        for (var i = 0; i < image.Layers.Count; i++)
        {
            var legacy = TestArchive.Utf8(
                $"{{\"id\":\"{TestArchive.Sha256(TestArchive.Utf8("v1-" + i))}\",\"created\":\"1970-01-01T00:00:00Z\"," +
                "\"container_config\":{\"Cmd\":null},\"os\":\"linux\"}");
            blobs[BlobName(legacy)] = Member.File(BlobName(legacy), legacy);
        }
        var platform = $"{{\"architecture\":\"{image.Architecture}\",\"os\":\"{image.Os}\"}}";
        var made = TestArchive.Utf8(
            "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"config\":" +
            $"{{\"mediaType\":\"application/vnd.oci.image.config.v1+json\",\"digest\":\"sha256:{configHash}\"," +
            $"\"size\":{config.Length},\"platform\":{platform}}},\"layers\":null}}");
        blobs[BlobName(made)] = Member.File(BlobName(made), made);

        var descriptors = string.Join(",", image.Tags.Select(tag =>
            "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"digest\":\"sha256:" + TestArchive.Sha256(made) +
            $"\",\"size\":{made.Length},\"platform\":{platform},\"annotations\":{{\"io.containerd.image.name\":\"{tag}\"," +
            $"\"org.opencontainers.image.ref.name\":\"{tag[(tag.LastIndexOf(':') + 1)..]}\"}}}}"));
        var index = Member.File("index.json", TestArchive.Utf8(
            "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.index.v1+json\",\"manifests\":[" + descriptors + "]}"));
        var layerSources = string.Join(",", sizes.Select(pair =>
            $"\"sha256:{pair.Key}\":{{\"mediaType\":\"application/vnd.oci.image.layer.v1.tar\",\"size\":{pair.Value.Size}," +
            $"\"digest\":\"sha256:{pair.Value.Stored}\"}}"));
        var plainManifest = TestArchive.DockerManifestText(
            configMember.Name, image.Tags, layerMembers.Select(member => member.Name));
        var manifest = Member.File("manifest.json",
            TestArchive.Utf8(plainManifest[..^2] + ",\"LayerSources\":{" + layerSources + "}}]"));
        var repositories = Repositories(image, TestArchive.Sha256(image.Layers[^1]));

        var model = new ArchiveModel { Kind = ArchiveKind.DockerBlobs, Config = configMember, Layers = layerMembers, Manifest = manifest };
        model.Members.Add(Member.Dir("blobs"));
        model.Members.Add(Member.Dir("blobs/sha256"));
        model.Members.AddRange(blobs.Values);
        model.Members.Add(index);
        model.Members.Add(manifest);
        model.Members.Add(Member.File("oci-layout", TestArchive.Utf8("{\"imageLayoutVersion\": \"1.0.0\"}")));
        model.Members.Add(repositories);
        return model;
    }

    private static Member Repositories(TinyImage image, string topLayer) =>
        Member.File("repositories", TestArchive.Utf8(
            "{" + string.Join(",", image.Tags.GroupBy(tag => tag[..tag.LastIndexOf(':')]).Select(group =>
                $"\"{group.Key}\":{{" + string.Join(",", group.Select(tag =>
                    $"\"{tag[(tag.LastIndexOf(':') + 1)..]}\":\"{topLayer}\"")) + "}")) + "}\n"));

    private static byte[] LegacyLayerJson(string id, string parent) =>
        TestArchive.Utf8(
            $"{{\"id\":\"{id}\"" + (parent.Length == 0 ? "" : $",\"parent\":\"{parent}\"") +
            ",\"created\":\"1970-01-01T00:00:00Z\",\"container_config\":{\"Cmd\":null},\"os\":\"linux\"}");

    /// <summary>
    /// What <c>docker save</c> wrote before Docker 25: a folder for each layer with <c>VERSION</c>, <c>json</c> and
    /// <c>layer.tar</c>, the config as <c>&lt;hash&gt;.json</c>, <c>manifest.json</c> and <c>repositories</c>. A layer that
    /// the image has twice is a symbolic link to the file in the folder that has it first.
    /// </summary>
    public static ArchiveModel DockerLegacy(TinyImage image)
    {
        var config = image.Config;
        var configMember = Member.File(TestArchive.Sha256(config) + ".json", config);
        var members = new List<Member> { configMember };
        var layerMembers = new List<Member>();
        var folderOf = new Dictionary<string, string>();
        var parent = "";
        for (var i = 0; i < image.Layers.Count; i++)
        {
            var hash = TestArchive.Sha256(image.Layers[i]);
            var id = TestArchive.Sha256(TestArchive.Utf8($"v1 {i} {hash}"));
            members.Add(Member.Dir(id));
            members.Add(Member.File(id + "/VERSION", TestArchive.Utf8("1.0")));
            members.Add(Member.File(id + "/json", LegacyLayerJson(id, parent)));
            Member layer;
            if (folderOf.TryGetValue(hash, out var first))
                layer = Member.Symlink(id + "/layer.tar", "../" + first + "/layer.tar");
            else
            {
                folderOf[hash] = id;
                layer = Member.File(id + "/layer.tar", image.Stored(i));
            }
            members.Add(layer);
            layerMembers.Add(layer);
            parent = id;
        }
        var manifest = Member.File("manifest.json",
            TestArchive.DockerManifest(configMember.Name, image.Tags, layerMembers.Select(member => member.Name)));
        members.Add(manifest);
        members.Add(Repositories(image, parent));

        var model = new ArchiveModel { Kind = ArchiveKind.DockerLegacy, Config = configMember, Layers = layerMembers, Manifest = manifest };
        model.Members.AddRange(members.OrderBy(member => member.Name, StringComparer.Ordinal));
        return model;
    }

    /// <summary>
    /// What <c>podman save</c> and <c>skopeo copy</c> write as a docker-archive: the layers as <c>&lt;hash&gt;.tar</c> and the
    /// config as <c>&lt;hash&gt;.json</c> in the root; then for each layer a folder of the old format whose
    /// <c>layer.tar</c> is a link to the file in the root; then <c>manifest.json</c> and <c>repositories</c>. The manifest does
    /// not use the folders.
    /// </summary>
    public static ArchiveModel Podman(TinyImage image)
    {
        var config = image.Config;
        var configMember = Member.File(TestArchive.Sha256(config) + ".json", config);
        var members = new List<Member>();
        var layerMembers = new List<Member>();
        var byHash = new Dictionary<string, Member>();
        for (var i = 0; i < image.Layers.Count; i++)
        {
            var stored = image.Stored(i);
            var hash = TestArchive.Sha256(stored);
            if (!byHash.TryGetValue(hash, out var member))
            {
                byHash[hash] = member = Member.File(hash + ".tar", stored);
                members.Add(member);
            }
            layerMembers.Add(member);
        }
        members.Add(configMember);
        var parent = "";
        for (var i = 0; i < layerMembers.Count; i++)
        {
            var id = TestArchive.Sha256(TestArchive.Utf8($"podman {i} {layerMembers[i].Name}"));
            members.Add(Member.Symlink(id + "/layer.tar", "../" + layerMembers[i].Name));
            members.Add(Member.File(id + "/VERSION", TestArchive.Utf8("1.0")));
            members.Add(Member.File(id + "/json", LegacyLayerJson(id, parent)));
            parent = id;
        }
        var manifest = Member.File("manifest.json",
            TestArchive.DockerManifest(configMember.Name, image.Tags, layerMembers.Select(member => member.Name)));
        members.Add(manifest);
        members.Add(Repositories(image, parent));

        var model = new ArchiveModel { Kind = ArchiveKind.Podman, Config = configMember, Layers = layerMembers, Manifest = manifest };
        model.Members.AddRange(members);
        return model;
    }

    private const string ociManifestType = "application/vnd.oci.image.manifest.v1+json";
    private const string ociIndexType = "application/vnd.oci.image.index.v1+json";

    private static JsonObject OciDescriptor(string mediaType, byte[] bytes) => new()
    {
        ["mediaType"] = mediaType,
        ["digest"] = "sha256:" + TestArchive.Sha256(bytes),
        ["size"] = bytes.Length
    };

    private static JsonObject WithAnnotations(JsonObject descriptor, params (string Key, string Value)[] annotations)
    {
        var node = new JsonObject();
        foreach (var (key, value) in annotations)
            node[key] = value;
        descriptor["annotations"] = node;
        return descriptor;
    }

    private static string PlainWord(string text) =>
        new([.. text.ToLowerInvariant().Where(character => char.IsAsciiLetterOrDigit(character))]);

    private static JsonObject OciManifestJson(TinyImage image)
    {
        var layers = new JsonArray();
        for (var i = 0; i < image.Layers.Count; i++)
        {
            var stored = image.Stored(i);
            layers.Add(OciDescriptor(
                TestArchive.IsGzip(stored) ? "application/vnd.oci.image.layer.v1.tar+gzip" : "application/vnd.oci.image.layer.v1.tar",
                stored));
        }
        return new()
        {
            ["schemaVersion"] = 2,
            ["mediaType"] = ociManifestType,
            ["config"] = OciDescriptor("application/vnd.oci.image.config.v1+json", image.Config),
            ["layers"] = layers
        };
    }

    // The blobs of an OCI layout, by name. A blob that comes twice is stored once.
    private sealed class OciBlobs
    {
        public SortedDictionary<string, Member> Members { get; } = new(StringComparer.Ordinal);

        public Member Add(byte[] bytes)
        {
            var name = BlobName(bytes);
            if (!Members.TryGetValue(name, out var member))
                Members[name] = member = Member.File(name, bytes);
            return member;
        }
    }

    private static ArchiveModel OciModel(
        ArchiveKind kind, OciBlobs blobs, Member config, List<Member> layers, Member imageManifest, Member? imageIndex,
        JsonArray topDescriptors)
    {
        var index = Member.File("index.json", TestArchive.Json(new JsonObject
        {
            ["schemaVersion"] = 2,
            ["manifests"] = topDescriptors
        }));
        var model = new ArchiveModel
        {
            Kind = kind,
            Config = config,
            Layers = layers,
            Manifest = index,
            ImageManifest = imageManifest,
            ImageIndex = imageIndex
        };
        model.Members.Add(Member.Dir("blobs"));
        model.Members.Add(Member.Dir("blobs/sha256"));
        model.Members.AddRange(blobs.Members.Values);
        model.Members.Add(index);
        model.Members.Add(Member.File("oci-layout", TestArchive.Utf8("{\"imageLayoutVersion\":\"1.0.0\"}")));
        return model;
    }

    /// <summary>
    /// What <c>podman save --format oci-archive</c> and <c>skopeo copy</c> to an OCI archive write: an <c>index.json</c>
    /// whose descriptors name the image manifest directly, with the name in the annotation
    /// <c>org.opencontainers.image.ref.name</c> as a full reference, and the blobs. One descriptor for each tag.
    /// </summary>
    public static ArchiveModel OciPodman(TinyImage image)
    {
        var blobs = new OciBlobs();
        var config = blobs.Add(image.Config);
        var layers = Enumerable.Range(0, image.Layers.Count).Select(i => blobs.Add(image.Stored(i))).ToList();
        var manifest = blobs.Add(TestArchive.Json(OciManifestJson(image)));
        var descriptors = new JsonArray();
        foreach (var tag in image.Tags)
        {
            descriptors.Add(WithAnnotations(
                OciDescriptor(ociManifestType, manifest.Data), ("org.opencontainers.image.ref.name", tag)));
        }
        return OciModel(ArchiveKind.OciPodman, blobs, config, layers, manifest, null, descriptors);
    }

    /// <summary>
    /// What <c>docker buildx build --output type=oci</c> writes: the names are in the annotations of the descriptors of
    /// <c>index.json</c>, <c>io.containerd.image.name</c> as a full reference and <c>org.opencontainers.image.ref.name</c>
    /// as the tag alone. They point to an index of platforms with the image and an attestation, whose blobs nothing else
    /// reads.
    /// </summary>
    public static ArchiveModel OciBuildx(TinyImage image)
    {
        var blobs = new OciBlobs();
        var config = blobs.Add(image.Config);
        var layers = Enumerable.Range(0, image.Layers.Count).Select(i => blobs.Add(image.Stored(i))).ToList();
        var manifest = blobs.Add(TestArchive.Json(OciManifestJson(image)));

        var statement = TestArchive.Utf8(
            "{\"_type\":\"https://in-toto.io/Statement/v0.1\",\"predicateType\":\"https://slsa.dev/provenance/v0.2\",\"subject\":[]}");
        var attestationConfig = TestArchive.Utf8(
            "{\"architecture\":\"unknown\",\"os\":\"unknown\",\"config\":{},\"rootfs\":{\"type\":\"layers\",\"diff_ids\":[\"sha256:" +
            TestArchive.Sha256(statement) + "\"]}}");
        blobs.Add(statement);
        blobs.Add(attestationConfig);
        var attestation = blobs.Add(TestArchive.Json(new JsonObject
        {
            ["schemaVersion"] = 2,
            ["mediaType"] = ociManifestType,
            ["config"] = OciDescriptor("application/vnd.oci.image.config.v1+json", attestationConfig),
            ["layers"] = new JsonArray(WithAnnotations(
                OciDescriptor("application/vnd.in-toto+json", statement),
                ("in-toto.io/predicate-type", "https://slsa.dev/provenance/v0.2")))
        }));

        // A tool writes the platform from values that it knows are plain, whatever the config says.
        var platform = new JsonObject
        {
            ["architecture"] = PlainWord(image.Architecture),
            ["os"] = PlainWord(image.Os)
        };
        if (image.Variant is not null)
            platform["variant"] = PlainWord(image.Variant);
        var real = OciDescriptor(ociManifestType, manifest.Data);
        real["platform"] = platform;
        var attestationEntry = WithAnnotations(
            OciDescriptor(ociManifestType, attestation.Data),
            ("vnd.docker.reference.digest", "sha256:" + TestArchive.Sha256(manifest.Data)),
            ("vnd.docker.reference.type", "attestation-manifest"));
        attestationEntry["platform"] = new JsonObject { ["architecture"] = "unknown", ["os"] = "unknown" };
        var imageIndex = blobs.Add(TestArchive.Json(new JsonObject
        {
            ["schemaVersion"] = 2,
            ["mediaType"] = ociIndexType,
            ["manifests"] = new JsonArray(real, attestationEntry)
        }));

        var descriptors = new JsonArray();
        foreach (var tag in image.Tags)
        {
            descriptors.Add(WithAnnotations(
                OciDescriptor(ociIndexType, imageIndex.Data),
                ("io.containerd.image.name", tag),
                ("org.opencontainers.image.ref.name", tag[(tag.LastIndexOf(':') + 1)..])));
        }
        return OciModel(ArchiveKind.OciBuildx, blobs, config, layers, manifest, imageIndex, descriptors);
    }
}

/// <summary>The layouts that the tests run every accepted-input check and every hostile fixture against.</summary>
internal static class ArchiveLayouts
{
    public const string GzipSuffix = "+gz";
    public const string GzipLayersSuffix = "+gzl";

    private static readonly string[] plain =
        ["flat", "flat-bare", "docker-blobs", "docker-legacy", "podman", "oci-podman", "oci-buildx"];

    // Every layout also comes with gzip layers, and as a .tar.gz of itself, and both.
    private static readonly string[] all =
    [
        .. plain,
        .. plain.Select(name => name + GzipSuffix),
        .. plain.Select(name => name + GzipLayersSuffix),
        .. plain.Select(name => name + GzipLayersSuffix + GzipSuffix)
    ];

    public static IReadOnlyList<string> All => all;

    /// <summary>The whole archive is a gzip file.</summary>
    public static bool IsGzip(string layout) => layout.EndsWith(GzipSuffix, StringComparison.Ordinal);

    /// <summary>The layers in the archive are gzip files.</summary>
    public static bool HasGzipLayers(string layout) => layout.Contains(GzipLayersSuffix, StringComparison.Ordinal);

    /// <summary>The layout without the gzip around the archive or around its layers.</summary>
    public static string BaseOf(string layout) => layout.Contains('+', StringComparison.Ordinal) ? layout[..layout.IndexOf('+', StringComparison.Ordinal)] : layout;

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var name in all)
            data.Add(name);
        return data;
    }

    public static ArchiveModel Model(string layout, TinyImage image)
    {
        // A fixture that says how a layer is stored keeps its say, whatever the layout.
        if (HasGzipLayers(layout) && image.StoreLayer is null)
            image = image with { StoreLayer = (_, bytes) => TestArchive.Gzip(bytes) };
        return BaseOf(layout) switch
        {
            "flat" => ImageArchiveBuilder.Flat(image),
            "flat-bare" => ImageArchiveBuilder.Flat(image, bareConfigName: true),
            "docker-blobs" => ImageArchiveBuilder.DockerBlobs(image),
            "docker-legacy" => ImageArchiveBuilder.DockerLegacy(image),
            "podman" => ImageArchiveBuilder.Podman(image),
            "oci-podman" => ImageArchiveBuilder.OciPodman(image),
            "oci-buildx" => ImageArchiveBuilder.OciBuildx(image),
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, null)
        };
    }

    /// <summary>The bytes of a model in the transport of the layout: a tar, or a tar that gzip packed.</summary>
    public static byte[] Pack(string layout, ArchiveModel model) =>
        IsGzip(layout) ? TestArchive.Gzip(model.ToTar()) : model.ToTar();

    public static byte[] Build(string layout, TinyImage image) => Pack(layout, Model(layout, image));

    public static ImageArchiveFormat FormatOf(string layout) => BaseOf(layout) switch
    {
        "flat" or "flat-bare" => ImageArchiveFormat.Flat,
        "docker-blobs" => ImageArchiveFormat.DockerBlobs,
        "docker-legacy" or "podman" => ImageArchiveFormat.DockerLegacy,
        "oci-podman" or "oci-buildx" => ImageArchiveFormat.OciLayout,
        _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, null)
    };

    public static ImageArchiveCompression CompressionOf(string layout) =>
        (IsGzip(layout) ? ImageArchiveCompression.Archive : ImageArchiveCompression.None) |
        (HasGzipLayers(layout) ? ImageArchiveCompression.Layers : ImageArchiveCompression.None);
}
