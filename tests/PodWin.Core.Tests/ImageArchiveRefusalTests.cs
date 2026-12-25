using System.Text;
using System.Text.Json.Nodes;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>
/// One hostile archive: a good image in one layout with one defect. A defect can change the image before it is built (so
/// that all names and hashes still match), the members after it is built, or the bytes of the finished archive.
/// </summary>
internal sealed record Defect(
    string Name,
    ImageArchiveRefusal Expected,
    Func<TinyImage, TinyImage>? Image = null,
    Action<ArchiveModel>? Model = null,
    Func<byte[], byte[]>? Bytes = null,
    Func<ArchiveModel, ImageArchiveLimits>? Limits = null,
    int? Layer = null,
    string? Detail = null,
    Func<string, bool>? AppliesTo = null,
    Func<byte[], byte[]>? Gzip = null)
{
    /// <summary>For a refusal whose detail is a number that the test does not repeat.</summary>
    public const string AnyDetail = "*";

    public bool Applies(string layout) => AppliesTo?.Invoke(layout) ?? true;

    // A defect in the gzip of an archive can only be in a layout that has one.
    public (byte[] Archive, ImageArchiveLimits Limits) Build(string layout)
    {
        var image = Image?.Invoke(new TinyImage()) ?? new TinyImage();
        var model = ArchiveLayouts.Model(layout, image);
        Model?.Invoke(model);
        var bytes = model.ToTar();
        if (Bytes is not null)
            bytes = Bytes(bytes);
        if (ArchiveLayouts.IsGzip(layout))
        {
            bytes = TestArchive.Gzip(bytes);
            if (Gzip is not null)
                bytes = Gzip(bytes);
        }
        return (bytes, Limits?.Invoke(model) ?? ImageArchiveLimits.Default);
    }
}

public sealed class ImageArchiveRefusalTests
{
    private static readonly IReadOnlyList<byte[]> layers = TinyImage.DefaultLayers();

    private static Func<TinyImage, TinyImage> ChangeLayer(int index, Func<byte[], byte[]> change) => image =>
        new() { Layers = [.. image.Layers.Select((layer, i) => i == index ? change(layer) : layer)] };

    private static Func<TinyImage, TinyImage> ReplaceLayer(int index, byte[] bytes) => ChangeLayer(index, _ => bytes);

    private static Func<TinyImage, TinyImage> Config(string json) => _ => new() { ConfigOverride = TestArchive.Utf8(json) };

    private static Func<TinyImage, TinyImage> Config(Func<TinyImage, byte[]> build) =>
        image => new() { ConfigOverride = build(image) };

    private static Action<ArchiveModel> Manifest(Func<string, string> edit) => model =>
        model.Manifest.Data = TestArchive.Utf8(edit(Encoding.UTF8.GetString(model.Manifest.Data)));

    private static Action<ArchiveModel> ManifestIs(string json) => model => model.Manifest.Data = TestArchive.Utf8(json);

    // Changes the one image of the manifest and writes the manifest again.
    private static Action<ArchiveModel> EditItem(Action<JsonObject> edit) => model =>
    {
        var array = JsonNode.Parse(model.Manifest.Data)!.AsArray();
        edit(array[0]!.AsObject());
        model.Manifest.Data = TestArchive.Utf8(array.ToJsonString());
    };

    private static byte[] PaddedConfig(int length) =>
        TestArchive.Utf8("{\"os\":\"linux\",\"padding\":\"" + new string('x', length) + "\"}");

    // The config of the image with one piece of its text replaced.
    private static byte[] ConfigWith(TinyImage image, string from, string to)
    {
        var text = Encoding.UTF8.GetString(image.Config);
        Assert.Contains(from, text, StringComparison.Ordinal);
        return TestArchive.Utf8(text.Replace(from, to, StringComparison.Ordinal));
    }

    private static Func<byte[], byte[]> Prefix(params byte[] head) => bytes => [.. head, .. bytes];

    // Puts one byte into a document right after the first appearance of a marker, which is where a string begins.
    private static byte[] InsertAfter(byte[] data, string marker, byte value)
    {
        var at = data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker));
        Assert.True(at >= 0, $"The document has no {marker}.");
        at += marker.Length;
        return [.. data[..at], value, .. data[at..]];
    }

    private static Func<byte[], byte[]> Cut(int length) => bytes => bytes[..length];

    private static Func<byte[], byte[]> Drop(int length) => bytes => bytes[..^length];

    private static Func<byte[], byte[]> Append(params byte[] tail) => bytes => [.. bytes, .. tail];

    private static byte[] Fill(int length) => Enumerable.Repeat((byte)'x', length).ToArray();

    private static byte[] Hostile(Func<RawTar, RawTar> build) => build(new RawTar()).ToArray();

    private static ImageArchiveLimits Lower(Func<ImageArchiveLimits, ImageArchiveLimits> change) =>
        change(ImageArchiveLimits.Default);

    private static bool Flat(string layout) => ArchiveLayouts.BaseOf(layout).StartsWith("flat", StringComparison.Ordinal);

    private static bool Blobs(string layout) => ArchiveLayouts.BaseOf(layout) == "docker-blobs";

    // The folders of Docker before 25, whose layer names are IDs of the old format and not hashes.
    private static bool Legacy(string layout) => ArchiveLayouts.BaseOf(layout) == "docker-legacy";

    private static bool NotLegacy(string layout) => !Legacy(layout);

    // Layers in files that are named by the hash of their bytes.
    private static bool HashNamedFiles(string layout) => Flat(layout) || ArchiveLayouts.BaseOf(layout) == "podman";

    private static bool Oci(string layout) => ArchiveLayouts.BaseOf(layout).StartsWith("oci", StringComparison.Ordinal);

    private static bool OciPodman(string layout) => ArchiveLayouts.BaseOf(layout) == "oci-podman";

    private static bool OciBuildx(string layout) => ArchiveLayouts.BaseOf(layout) == "oci-buildx";

    // The layouts in which a manifest.json names the config and the layers.
    private static bool ManifestJson(string layout) => !Oci(layout);

    // A file that gzip packed, and one that it did not.
    private static bool Gzipped(string layout) => ArchiveLayouts.IsGzip(layout);

    private static bool NotGzipped(string layout) => !Gzipped(layout);

    // The layers in the archive are gzip files.
    private static bool GzipLayers(string layout) => ArchiveLayouts.HasGzipLayers(layout);

    // The second layer is stored as the given bytes, and the others as they are.
    private static Func<TinyImage, TinyImage> StoreSecond(byte[] bytes) =>
        _ => new() { StoreLayer = (index, unpacked) => index == 1 ? bytes : unpacked };

    // The second layer is stored as a gzip file that a change has damaged. The others are good gzip files.
    private static Func<TinyImage, TinyImage> GzipSecond(Func<byte[], byte[]> damage) =>
        _ => new() { StoreLayer = (index, unpacked) => index == 1 ? damage(TestArchive.Gzip(unpacked)) : TestArchive.Gzip(unpacked) };

    // Every layer is stored as a gzip file that the same change has damaged. The check shares its allowance for blocks between
    // the layers, so once one layer has used it up the layers that it reads after that are refused too, and which of them that
    // is depends on the order of the files. The first layer is refused whatever that order is.
    private static Func<TinyImage, TinyImage> GzipEvery(Func<byte[], byte[]> damage) =>
        _ => new() { StoreLayer = (_, unpacked) => damage(TestArchive.Gzip(unpacked)) };

    // A member gets another name, and the manifest names it so.
    private static void Rename(ArchiveModel model, Member member, string name)
    {
        var old = member.Name;
        member.Name = name;
        model.Manifest.Data = TestArchive.Utf8(Encoding.UTF8.GetString(model.Manifest.Data).Replace(old, name, StringComparison.Ordinal));
    }

    // The same bytes in a gzip member that has blocks of one kind without output in front of its last part, and after the first
    // part of the output, which is stored.
    private static byte[] WithEmptyBlocks(byte[] gzip, int blocks, DeflateBlockKind kind = DeflateBlockKind.Dynamic, int outputFirst = 0)
    {
        var content = TestArchive.Gunzip(gzip);
        var bits = new DeflateBits();
        if (outputFirst > 0)
            DeflateBlocks.StoredBlocks(bits, content[..outputFirst], final: false);
        for (var i = 0; i < blocks; i++)
            DeflateBlocks.EmptyBlockOf(bits, kind);
        DeflateBlocks.StoredBlocks(bits, content[outputFirst..], final: true);
        return DeflateBlocks.Member(bits.ToArray(), content);
    }

    // Changes the index.json of an OCI layout. No hash covers it, so no other document changes.
    private static Action<ArchiveModel> EditIndex(Action<JsonObject> edit) => model =>
    {
        var root = JsonNode.Parse(model.Manifest.Data)!.AsObject();
        edit(root);
        model.Manifest.Data = TestArchive.Json(root);
    };

    private static Action<ArchiveModel> EditImageManifest(Action<JsonObject> edit) =>
        model => OciEdit.EditBlob(model, model.ImageManifest!, edit);

    private static Action<ArchiveModel> EditImageIndex(Action<JsonObject> edit) =>
        model => OciEdit.EditBlob(model, model.ImageIndex!, edit);

    private static Action<ArchiveModel> EditDescriptorsOf(Func<ArchiveModel, Member> blob, Action<JsonObject> edit) =>
        model => OciEdit.EditDescriptors(model, blob(model), edit);

    private static JsonObject Entry(string mediaType, string architecture, string digestFill = "c") => new()
    {
        ["mediaType"] = mediaType,
        ["digest"] = "sha256:" + new string(digestFill[0], 64),
        ["size"] = 100,
        ["platform"] = new JsonObject { ["architecture"] = architecture, ["os"] = "linux" }
    };

    private static void SetAnnotations(JsonObject index, params (string Key, JsonNode Value)[] annotations)
    {
        foreach (var descriptor in index["manifests"]!.AsArray())
        {
            var node = new JsonObject();
            foreach (var (key, value) in annotations)
                node[key] = value.DeepClone();
            descriptor!["annotations"] = node;
        }
    }

    internal static readonly IReadOnlyList<Defect> Defects =
    [
        // The bytes are not a tar archive, or the tar is damaged or cut.
        new("empty-file", ImageArchiveRefusal.NotAnArchive, Bytes: _ => []),
        new("short-file", ImageArchiveRefusal.NotAnArchive, Bytes: bytes => bytes[..100]),
        new("random-bytes", ImageArchiveRefusal.NotAnArchive, Bytes: _ => Fill(4096)),
        new("only-the-end-marker", ImageArchiveRefusal.NotAnImageArchive, Bytes: _ => new byte[1024]),
        new("first-header-checksum", ImageArchiveRefusal.TarDamaged, Model: model => model.Members[0].Corrupt = h => h[10] ^= 1),
        new("later-header-checksum", ImageArchiveRefusal.TarDamaged, Model: model => model.Manifest.Corrupt = h => h[10] ^= 1),
        new("cut-inside-a-header", ImageArchiveRefusal.TarTruncated, Bytes: bytes => bytes[..(bytes.Length / 2 / 512 * 512 + 100)]),
        new("cut-inside-a-file", ImageArchiveRefusal.TarTruncated, Bytes: bytes => bytes[..(512 + 100)]),
        new("no-end-marker", ImageArchiveRefusal.TarNoEndMarker, Bytes: Drop(1024)),
        new("data-after-the-end-marker", ImageArchiveRefusal.TarTrailingData, Bytes: Append(1, 2, 3)),
        new("data-in-the-end-marker", ImageArchiveRefusal.TarDamaged, Bytes: bytes => { bytes[^1] = 1; return bytes; }),
        new("zeros-without-end", ImageArchiveRefusal.TarTrailingData, Bytes: Append(new byte[70 * 1024])),
        new("unsupported-typeflag", ImageArchiveRefusal.UnsupportedMemberType, Model: model => model.Config.Patch = h => h[156] = (byte)'S'),
        new("sparse-record", ImageArchiveRefusal.UnsupportedMemberType,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.Pax(("GNU.sparse.major", "1"))).AsSpan(..^1024).ToArray()))),
        new("global-path-record", ImageArchiveRefusal.UnsupportedMemberType,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.GlobalPax(("path", "x"))).AsSpan(..^1024).ToArray()))),
        new("extension-record-too-large", ImageArchiveRefusal.ExtensionRecordTooLarge,
            Model: model => model.Members.Insert(0, Member.Bytes(RawTar.Header("PaxHeaders/0", 2 * 1024 * 1024, 'x')))),
        new("gnu-name-too-large", ImageArchiveRefusal.ExtensionRecordTooLarge,
            Model: model => model.Members.Insert(0, Member.Bytes(RawTar.Header("././@LongLink", 2 * 1024 * 1024, 'L', magic: "ustar  \0")))),
        new("extension-record-over-the-lowered-limit", ImageArchiveRefusal.ExtensionRecordTooLarge,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.Pax(("comment", new string('x', 600)))).AsSpan(..^1024).ToArray())),
            Limits: _ => Lower(limits => limits with { MaxExtensionRecordBytes = 512 })),
        new("pax-record-length-is-wrong", ImageArchiveRefusal.TarDamaged,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.Raw(
                RawTar.Header("PaxHeaders/0", 12, 'x'), TestArchive.Utf8("99 path=a/b\n"))).AsSpan(..^1024).ToArray()))),
        new("extension-record-without-an-entry", ImageArchiveRefusal.TarDamaged,
            Bytes: _ => Hostile(tar => tar.Pax(("path", "x")))),
        new("two-pax-records-in-a-row", ImageArchiveRefusal.TarDamaged,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.Pax(("a", "b")).Pax(("c", "d"))).AsSpan(..^1024).ToArray()))),

        // Compression that PodWin does not read. A gzip file is read, so these cannot be gzip files.
        new("zstd-file", ImageArchiveRefusal.UnsupportedCompression, AppliesTo: NotGzipped,
            Bytes: Prefix(0x28, 0xB5, 0x2F, 0xFD), Detail: "zstd"),
        new("bzip2-file", ImageArchiveRefusal.UnsupportedCompression, AppliesTo: NotGzipped,
            Bytes: Prefix((byte)'B', (byte)'Z', (byte)'h', (byte)'9'), Detail: "bzip2"),
        new("xz-file", ImageArchiveRefusal.UnsupportedCompression, AppliesTo: NotGzipped,
            Bytes: Prefix(0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00), Detail: "xz"),

        // A gzip file that is damaged, or is more than one member, or gives out far more than its size.
        new("gzip-method-is-not-deflate", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "header",
            Gzip: bytes => { var copy = bytes.ToArray(); copy[2] = 7; return copy; }),
        new("gzip-flags-are-reserved", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "header",
            Gzip: bytes => { var copy = bytes.ToArray(); copy[3] |= 0x80; return copy; }),
        new("gzip-ends-in-the-header", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "truncated", Gzip: Cut(5)),
        new("gzip-is-cut-in-the-data", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped,
            Gzip: bytes => bytes[..(bytes.Length / 2)], Detail: Defect.AnyDetail),
        new("gzip-is-cut-in-the-trailer", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "truncated", Gzip: Drop(3)),
        new("gzip-first-block-has-a-type-that-does-not-exist", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "data",
            Gzip: bytes => { var copy = bytes.ToArray(); copy[10] |= 0x06; return copy; }),
        new("gzip-checksum-is-wrong", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "checksum",
            Gzip: bytes => { var copy = bytes.ToArray(); copy[^8] ^= 1; return copy; }),
        new("gzip-length-is-wrong", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped, Detail: "checksum",
            Gzip: bytes => { var copy = bytes.ToArray(); copy[^1] ^= 1; return copy; }),
        new("gzip-has-trailing-zeros", ImageArchiveRefusal.GzipTrailingData, AppliesTo: Gzipped, Gzip: Append(0, 0, 0, 0)),
        new("gzip-has-trailing-text", ImageArchiveRefusal.GzipTrailingData, AppliesTo: Gzipped, Gzip: Append((byte)'t', (byte)'a', (byte)'i', (byte)'l')),
        new("gzip-has-a-second-member", ImageArchiveRefusal.GzipSeveralMembers, AppliesTo: Gzipped,
            Gzip: bytes => [.. bytes, .. TestArchive.Gzip([1, 2, 3])]),
        new("gzip-has-the-start-of-a-second-member", ImageArchiveRefusal.GzipSeveralMembers, AppliesTo: Gzipped,
            Gzip: Append(0x1F, 0x8B)),
        new("gzip-is-packed-twice", ImageArchiveRefusal.NotAnArchive, AppliesTo: Gzipped, Gzip: bytes => TestArchive.Gzip(bytes)),
        new("gzip-expands-far-more-than-its-size", ImageArchiveRefusal.ExpansionTooLarge, AppliesTo: Gzipped, Detail: "20",
            Bytes: bytes => [.. bytes[..^1024], .. new byte[3_000_000]],
            Limits: _ => Lower(limits => limits with { GzipRatioFloorBytes = 100_000, GzipRatio = 20 })),
        new("gzip-unpacks-to-more-than-the-limit-for-a-file", ImageArchiveRefusal.UnpackedTooLarge, AppliesTo: Gzipped,
            Detail: Defect.AnyDetail,
            Limits: model => Lower(limits => limits with { MaxOuterBytes = model.ToTar().Length / 2 })),
        new("gzip-has-more-dynamic-blocks-without-output-than-the-allowance", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped,
            Detail: "blocks", Gzip: gzip => WithEmptyBlocks(gzip, blocks: 3),
            Limits: _ => Lower(limits => limits with { GzipBlockAllowance = 2 })),
        new("gzip-has-more-blocks-of-the-fixed-code-without-output-than-the-allowance", ImageArchiveRefusal.GzipDamaged,
            AppliesTo: Gzipped, Detail: "blocks", Gzip: gzip => WithEmptyBlocks(gzip, blocks: 3, DeflateBlockKind.Fixed),
            Limits: _ => Lower(limits => limits with { GzipBlockAllowance = 2 })),
        new("gzip-has-more-stored-blocks-without-output-than-the-allowance", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped,
            Detail: "blocks", Gzip: gzip => WithEmptyBlocks(gzip, blocks: 3, DeflateBlockKind.Stored),
            Limits: _ => Lower(limits => limits with { GzipBlockAllowance = 2 })),
        // 4,000 bytes of output pay for three blocks over the allowance at a kibibyte each, which is the default, and for one at
        // 4,000 each. The member has three blocks over the allowance.
        new("gzip-has-blocks-that-bring-less-output-than-they-must", ImageArchiveRefusal.GzipDamaged, AppliesTo: Gzipped,
            Detail: "blocks", Gzip: gzip => WithEmptyBlocks(gzip, blocks: 1_025, outputFirst: 4_000),
            Limits: _ => Lower(limits => limits with { GzipBytesPerBlock = 4_000 })),

        // Names of members of the outer archive.
        Name("absolute-name", "/etc/passwd", ImageArchiveRefusal.UnsafeName),
        Name("parent-name", "../evil", ImageArchiveRefusal.UnsafeName),
        Name("parent-in-the-middle", "docs/../../evil", ImageArchiveRefusal.UnsafeName),
        Name("dot-in-the-middle", "docs/./notes", ImageArchiveRefusal.UnsafeName),
        Name("backslash", @"docs\notes", ImageArchiveRefusal.UnsafeName),
        Name("drive-letter", "c:evil", ImageArchiveRefusal.UnsafeName),
        Name("colon-that-is-not-a-hash", "sha256:abc", ImageArchiveRefusal.UnsafeName),
        Name("empty-part", "docs//notes", ImageArchiveRefusal.UnsafeName),
        Name("control-character", "docs/no\u0001tes", ImageArchiveRefusal.UnsafeName),
        Name("starts-with-dot-slash-and-a-parent", "./../notes", ImageArchiveRefusal.UnsafeName),
        Name("starts-with-dot-slash-twice", "././notes", ImageArchiveRefusal.UnsafeName),
        Name("starts-with-dot-slash-and-a-slash", ".//notes", ImageArchiveRefusal.UnsafeName),
        Name("the-folder-itself-as-a-file", "./", ImageArchiveRefusal.UnsafeName),
        Name("one-dot-as-a-file", ".", ImageArchiveRefusal.UnsafeName),
        new("name-is-not-utf-8", ImageArchiveRefusal.UnsafeName,
            Model: model => model.Members.Insert(0, new Member { Name = "x", Data = [1], Patch = h => h[0] = 0xFF })),
        new("name-in-a-pax-record-has-a-parent", ImageArchiveRefusal.UnsafeName,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.Pax(("path", "docs/../../evil")).File("notes", [1])).AsSpan(..^1024).ToArray()))),
        new("same-name-twice", ImageArchiveRefusal.DuplicateName, Model: model => model.Members.Add(Member.File(model.Manifest.Name, [1]))),
        new("same-name-by-case", ImageArchiveRefusal.DuplicateName,
            Model: model => model.Members.Add(Member.File(model.Manifest.Name.ToUpperInvariant(), [1]))),
        new("same-name-with-and-without-dot-slash", ImageArchiveRefusal.DuplicateName,
            Model: model => model.Members.Add(Member.File("./" + model.Manifest.Name, [1]))),
        new("file-and-folder-with-one-name", ImageArchiveRefusal.DuplicateName,
            Model: model => { model.Members.Add(Member.File("docs", [1])); model.Members.Add(Member.Dir("docs")); }),
        new("too-many-members", ImageArchiveRefusal.TooManyMembers,
            Limits: model => Lower(limits => limits with { MaxOuterMembers = model.Members.Count - 1 }), Detail: Defect.AnyDetail),
        new("names-and-links-are-over-the-total-that-is-held-in-memory", ImageArchiveRefusal.MemberTextTooLarge, Detail: "100",
            Limits: _ => Lower(limits => limits with { MaxMemberTextBytes = 100 })),
        new("device-in-the-outer-archive", ImageArchiveRefusal.UnsupportedMemberType, Model: model => model.Members.Add(Member.Of("null", '3'))),
        new("pipe-in-the-outer-archive", ImageArchiveRefusal.UnsupportedMemberType, Model: model => model.Members.Add(Member.Of("fifo", '6'))),

        // Links in the outer archive that the manifest uses.
        new("config-is-a-link", ImageArchiveRefusal.LinkNotAllowed,
            Model: model => ReplaceWithLink(model.Config, "../../etc/passwd")),
        new("manifest-is-a-link", ImageArchiveRefusal.LinkNotAllowed, Model: model => ReplaceWithLink(model.Manifest, "elsewhere")),
        new("layer-is-a-link", ImageArchiveRefusal.LinkNotAllowed, AppliesTo: NotLegacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../" + model.Layers[0].Name)),
        new("layer-is-a-hard-link", ImageArchiveRefusal.LinkNotAllowed, AppliesTo: NotLegacy, Layer: 2,
            Model: model => ReplaceWithHardLink(model.Layers[1], model.Layers[0].Name)),

        // The manifest.
        new("manifest-is-not-json", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson, Model: ManifestIs("this is not json")),
        new("manifest-is-not-an-array", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson, Model: ManifestIs("{}")),
        new("manifest-is-an-empty-array", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson, Model: ManifestIs("[]")),
        new("manifest-has-two-images", ImageArchiveRefusal.SeveralImages, AppliesTo: ManifestJson,
            Model: Manifest(text => "[" + text.TrimStart('[').TrimEnd(']') + "," + text.TrimStart('[').TrimEnd(']') + "]")),
        new("manifest-repeats-a-key", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"RepoTags\"", "\"Config\":\"other\",\"RepoTags\""))),
        new("manifest-repeats-a-key-by-case", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"RepoTags\"", "\"config\":\"other\",\"RepoTags\""))),
        new("manifest-has-a-twin-of-layers", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"Layers\":", "\"Layer\u017F\":[],\"Layers\":"))),
        new("manifest-has-a-twin-of-repotags", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"RepoTags\":", "\"RepoTag\u017F\":[\"example.invalid/other:v1\"],\"RepoTags\":"))),
        new("manifest-has-a-name-outside-ascii-that-nothing-reads", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"Layers\":", "\"\u00E9\":1,\"Layers\":"))),
        new("manifest-has-no-config", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"Config\"", "\"Konfig\""))),
        new("manifest-has-no-layers", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text[..text.IndexOf("\"Layers\"", StringComparison.Ordinal)] + "\"Layers\":[]}]")),
        new("manifest-layer-is-not-a-string", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"Layers\":[", "\"Layers\":[7,"))),
        new("manifest-nests-too-deep", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"Layers\"", "\"Extra\":" + new string('[', 40) + new string(']', 40) + ",\"Layers\""))),
        // The parser throws for these only when a string is read, long after it accepted the document.
        new("manifest-has-bytes-that-are-not-utf-8", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: model => model.Manifest.Data = InsertAfter(model.Manifest.Data, "\":\"", 0xFF)),
        new("manifest-has-a-lone-surrogate", ImageArchiveRefusal.ManifestInvalid, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2\\ud800"))),
        new("manifest-is-over-the-json-limit", ImageArchiveRefusal.JsonTooLarge,
            Limits: model => Lower(limits => limits with { MaxJsonBytes = model.Manifest.Data.Length - 1 })),
        new("config-is-over-the-json-limit", ImageArchiveRefusal.JsonTooLarge,
            Image: _ => new() { ConfigOverride = PaddedConfig(4096) },
            Limits: _ => Lower(limits => limits with { MaxJsonBytes = 3000 })),
        new("config-name-is-not-a-known-form", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: ManifestJson,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"Config\":\"[^\"]*\"", "\"Config\":\"config.txt\""))),
        new("layer-name-is-not-a-known-form", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: HashNamedFiles, Layer: 1,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\\.tar(\\.gz)?\"", ".layer\""))),
        new("layer-is-named-as-a-zstd-file", ImageArchiveRefusal.UnsupportedCompression, AppliesTo: layout => Flat(layout) && !GzipLayers(layout),
            Layer: 2, Detail: "zstd", Image: StoreSecond([0x28, 0xB5, 0x2F, 0xFD, 1, 2, 3, 4]),
            Model: model => Rename(model, model.Layers[1], model.Layers[1].Name + ".zst")),
        new("manifest-names-a-parent-folder", ImageArchiveRefusal.UnsafeName, AppliesTo: ManifestJson, Layer: 1,
            Model: Manifest(text => text.Replace("\"Layers\":[\"", "\"Layers\":[\"../"))),
        new("manifest-uses-a-layer-from-a-url", ImageArchiveRefusal.ForeignLayer, AppliesTo: ManifestJson,
            Model: EditItem(item => item["LayerSources"] = new JsonObject
            {
                ["sha256:" + new string('a', 64)] = new JsonObject
                {
                    ["mediaType"] = "application/vnd.docker.image.rootfs.foreign.diff.tar.gzip",
                    ["size"] = 1,
                    ["digest"] = "sha256:" + new string('b', 64),
                    ["urls"] = new JsonArray("https://example.invalid/layer")
                }
            })),

        // The names of the image.
        new("no-tags", ImageArchiveRefusal.NoImageName, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("\"RepoTags\":[", "\"RepoTags\":[],\"X\":["))),
        new("tags-are-null", ImageArchiveRefusal.NoImageName, AppliesTo: ManifestJson,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"RepoTags\":\\[[^\\]]*\\]", "\"RepoTags\":null"))),
        new("tag-has-upper-case", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "Base:v2"))),
        new("tag-without-a-tag", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base"))),
        new("tag-is-a-digest", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("example.invalid/base:v2", "example.invalid/base@sha256:" + new string('c', 64)))),
        // One odd character at the end of an otherwise good tag. The text goes into the JSON of the private archive.
        new("tag-ends-with-a-newline", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2\\n"))),
        new("tag-ends-with-a-quote", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2\\\""))),
        new("tag-ends-with-a-backslash", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2\\\\"))),
        new("tag-ends-with-a-semicolon", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2;"))),
        new("tag-ends-with-a-nul", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2\\u0000"))),
        new("tag-is-longer-than-a-reference-can-be", ImageArchiveRefusal.InvalidTag, AppliesTo: ManifestJson,
            Model: Manifest(text => text.Replace("base:v2", "base:v2" + new string('x', 600)))),
        new("nine-tags", ImageArchiveRefusal.TooManyTags, Detail: "8",
            Image: _ => new() { Tags = [.. Enumerable.Range(1, 9).Select(i => $"example.invalid/base:t{i}")] }),
        // A list is refused by its length, or cut at the limit, before the rest of it is read. Each of these has an element behind
        // the limit that would be refused for another reason if it were read, so a reader that reads first says that reason.
        new("tag-list-is-cut-at-the-first-tag-over-the-limit", ImageArchiveRefusal.TooManyTags, AppliesTo: ManifestJson, Detail: "8",
            Image: _ => new() { Tags = [.. Enumerable.Range(1, 9).Select(i => $"example.invalid/base:t{i}"), "example.invalid/Base:t10"] }),

        // The config.
        new("config-is-swapped", ImageArchiveRefusal.HashMismatch,
            Model: model => model.Config.Data = TestArchive.Utf8("{\"os\":\"linux\"}")),
        new("config-is-missing", ImageArchiveRefusal.MissingMember, Model: model => model.Members.Remove(model.Config)),
        new("config-is-not-json", ImageArchiveRefusal.ConfigInvalid, Image: Config("this is not json")),
        new("config-is-not-an-object", ImageArchiveRefusal.ConfigInvalid, Image: Config("[]")),
        new("config-has-a-byte-order-mark", ImageArchiveRefusal.ConfigInvalid,
            Image: image => new() { ConfigOverride = [0xEF, 0xBB, 0xBF, .. image.Config] }),
        new("config-has-text-after-the-end", ImageArchiveRefusal.ConfigInvalid,
            Image: image => new() { ConfigOverride = [.. image.Config, .. "{}"u8.ToArray()] }),
        new("config-has-bytes-that-are-not-utf-8", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => InsertAfter(image.Config, "\"os\":\"", 0xFF))),
        new("config-has-a-lone-surrogate", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(
                Encoding.UTF8.GetString(image.Config).Replace("\"os\":\"linux\"", "\"os\":\"lin\\ud800ux\"")))),
        new("config-repeats-a-key", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"os\":", "\"os\":\"windows\",\"os\":")))),
        new("config-repeats-a-key-by-case", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"os\":", "\"OS\":\"windows\",\"os\":")))),
        // Go reads a name without regard to case and folds U+017F to s, so for Docker "diff_idſ" is "diff_ids". PodWin's own
        // comparison does not, so it would read one value and Docker another. A name outside ASCII is refused instead.
        new("config-has-a-twin-of-os", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => ConfigWith(image, "\"os\":\"linux\"", "\"os\":\"linux\",\"o\u017F\":\"windows\""))),
        new("config-has-a-twin-of-rootfs", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => ConfigWith(image, "\"rootfs\":", "\"rootf\u017F\":{\"type\":\"scratch\"},\"rootfs\":"))),
        new("config-has-a-name-outside-ascii-that-nothing-reads", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => ConfigWith(image, "\"os\":\"linux\"", "\"os\":\"linux\",\"\u00E9\":1"))),
        new("rootfs-has-a-twin-of-diff-ids", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => ConfigWith(
                image, "\"diff_ids\":[", "\"diff_id\u017F\":[\"sha256:" + new string('a', 64) + "\"],\"diff_ids\":["))),
        new("rootfs-has-a-name-outside-ascii-that-nothing-reads", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => ConfigWith(image, "\"type\":\"layers\"", "\"type\":\"layers\",\"\u00E9\":1"))),
        new("config-has-no-os", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"os\":", "\"system\":")))),
        new("config-has-no-architecture", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"architecture\":", "\"arch\":")))),
        new("architecture-is-not-a-plain-word", ImageArchiveRefusal.ConfigInvalid, Image: _ => new() { Architecture = "AMD 64" }),
        new("variant-is-not-a-plain-word", ImageArchiveRefusal.ConfigInvalid, Image: _ => new() { Variant = "v 8" }),
        new("config-has-no-root-filesystem", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"rootfs\":", "\"root\":")))),
        new("root-filesystem-is-not-layers", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"type\":\"layers\"", "\"type\":\"scratch\"")))),
        new("root-filesystem-lists-no-layers", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => image.ConfigFor([]))),
        new("layer-hash-is-not-a-hash", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => image.ConfigFor(["xyz", .. image.DiffIds.Skip(1)]))),
        new("windows-image", ImageArchiveRefusal.WindowsImage, Image: _ => new() { Os = "windows" }),
        new("image-for-another-system", ImageArchiveRefusal.UnsupportedSystem, Image: _ => new() { Os = "darwin" }),
        new("config-lists-too-few-layers", ImageArchiveRefusal.LayerCountMismatch,
            Image: Config(image => image.ConfigFor(image.DiffIds.Take(2)))),
        new("config-lists-too-many-layers", ImageArchiveRefusal.LayerCountMismatch,
            Image: Config(image => image.ConfigFor([.. image.DiffIds, new string('d', 64)]))),
        new("config-lists-another-hash-for-a-layer", ImageArchiveRefusal.DiffIdMismatch, Layer: 2,
            Image: Config(image => image.ConfigFor([image.DiffIds[0], new string('e', 64), image.DiffIds[2]]))),

        // The layers of the archive.
        new("layer-is-missing", ImageArchiveRefusal.MissingMember, Layer: 2,
            Model: model => model.Members.Remove(model.Layers[1])),
        new("layer-is-swapped", ImageArchiveRefusal.HashMismatch, AppliesTo: NotLegacy, Layer: 2,
            Model: model => Swap(model.Layers[1])),
        new("layer-is-not-a-tar", ImageArchiveRefusal.NotAnArchive, Layer: 2, Image: ReplaceLayer(1, Fill(2048))),
        new("layer-is-empty", ImageArchiveRefusal.NotAnArchive, Layer: 2, Image: ReplaceLayer(1, [])),
        new("layer-is-cut-inside-a-header", ImageArchiveRefusal.TarTruncated, Layer: 2, Image: ChangeLayer(1, bytes => bytes[..1300])),
        new("layer-is-cut-inside-a-file", ImageArchiveRefusal.TarTruncated, Layer: 2,
            Image: ChangeLayer(1, bytes => bytes[..(bytes.Length - 1024 - 800)])),
        new("layer-has-no-end-marker", ImageArchiveRefusal.TarNoEndMarker, Layer: 2, Image: ChangeLayer(1, bytes => bytes[..^1024])),
        new("layer-has-data-after-the-end", ImageArchiveRefusal.TarTrailingData, Layer: 2,
            Image: ChangeLayer(1, bytes => [.. bytes, 7])),
        new("layer-has-a-wrong-checksum", ImageArchiveRefusal.TarDamaged, Layer: 2,
            Image: ChangeLayer(1, bytes => { var copy = bytes.ToArray(); copy[1024 + 20] ^= 1; return copy; })),
        new("layer-name-has-a-parent", ImageArchiveRefusal.UnsafeName, Layer: 2,
            Image: ReplaceLayer(1, new RawTar().File("../evil", [1]).ToArray())),
        new("layer-name-in-a-pax-record-has-a-parent", ImageArchiveRefusal.UnsafeName, Layer: 2,
            Image: ReplaceLayer(1, new RawTar().Pax(("path", "usr/../../evil")).File("x", [1]).ToArray())),
        new("layer-name-in-a-gnu-record-has-a-parent", ImageArchiveRefusal.UnsafeName, Layer: 2,
            Image: ReplaceLayer(1, new RawTar().GnuLongName("usr/../../evil").File("x", [1]).ToArray())),
        new("layer-has-an-oversized-extension-record", ImageArchiveRefusal.ExtensionRecordTooLarge, Layer: 2,
            Image: ReplaceLayer(1, RawTar.Header("PaxHeaders/0", 5 * 1024 * 1024, 'x'))),
        new("layer-has-a-sparse-file", ImageArchiveRefusal.UnsupportedMemberType, Layer: 2,
            Image: ReplaceLayer(1, new RawTar().File("sparse", [], patch: h => h[156] = (byte)'S').ToArray())),
        new("layer-has-an-unknown-kind-of-entry", ImageArchiveRefusal.UnsupportedMemberType, Layer: 2,
            Image: ReplaceLayer(1, new RawTar().File("odd", [], patch: h => h[156] = (byte)'Z').ToArray())),

        // Layers that are not plain tar archives: other compression, and gzip that is damaged or gives out too much.
        new("layer-is-zstd", ImageArchiveRefusal.UnsupportedCompression, Layer: 2, Detail: "zstd",
            Image: StoreSecond([0x28, 0xB5, 0x2F, 0xFD, 1, 2, 3, 4])),
        new("layer-is-bzip2", ImageArchiveRefusal.UnsupportedCompression, Layer: 2, Detail: "bzip2",
            Image: StoreSecond([(byte)'B', (byte)'Z', (byte)'h', (byte)'9', 1, 2, 3, 4])),
        new("layer-is-xz", ImageArchiveRefusal.UnsupportedCompression, Layer: 2, Detail: "xz",
            Image: StoreSecond([0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00, 1, 2, 3])),
        new("layer-gzip-method-is-not-deflate", ImageArchiveRefusal.GzipDamaged, AppliesTo: GzipLayers, Layer: 2, Detail: "header",
            Image: GzipSecond(gzip => { gzip[2] = 7; return gzip; })),
        new("layer-gzip-is-cut", ImageArchiveRefusal.GzipDamaged, AppliesTo: GzipLayers, Layer: 2, Detail: Defect.AnyDetail,
            Image: GzipSecond(gzip => gzip[..(gzip.Length / 2)])),
        new("layer-gzip-checksum-is-wrong", ImageArchiveRefusal.GzipDamaged, AppliesTo: GzipLayers, Layer: 2, Detail: "checksum",
            Image: GzipSecond(gzip => { gzip[^8] ^= 1; return gzip; })),
        new("layer-gzip-has-trailing-zeros", ImageArchiveRefusal.GzipTrailingData, AppliesTo: GzipLayers, Layer: 2,
            Image: GzipSecond(gzip => [.. gzip, 0, 0, 0, 0])),
        new("layer-gzip-has-a-second-member", ImageArchiveRefusal.GzipSeveralMembers, AppliesTo: GzipLayers, Layer: 2,
            Image: GzipSecond(gzip => [.. gzip, .. TestArchive.Gzip([1])])),
        new("layer-is-packed-twice", ImageArchiveRefusal.NotAnArchive, AppliesTo: GzipLayers, Layer: 2,
            Image: GzipSecond(gzip => TestArchive.Gzip(gzip))),
        new("layer-gzip-expands-far-more-than-its-size", ImageArchiveRefusal.ExpansionTooLarge, AppliesTo: GzipLayers, Layer: 2,
            Detail: "20",
            Image: _ => new()
            {
                Layers = [layers[0], [.. layers[1], .. new byte[3_000_000]], layers[2]],
                StoreLayer = (_, unpacked) => TestArchive.Gzip(unpacked)
            },
            Limits: _ => Lower(limits => limits with { GzipRatioFloorBytes = 100_000, GzipRatio = 20 })),
        new("layer-gzip-has-more-dynamic-blocks-without-output-than-the-allowance", ImageArchiveRefusal.GzipDamaged,
            AppliesTo: GzipLayers, Layer: 1, Detail: "blocks",
            Image: GzipEvery(gzip => WithEmptyBlocks(gzip, blocks: 3)),
            Limits: _ => Lower(limits => limits with { GzipBlockAllowance = 2, GzipBytesPerBlock = 1 << 20 })),
        new("layer-gzip-has-more-blocks-of-the-fixed-code-without-output-than-the-allowance", ImageArchiveRefusal.GzipDamaged,
            AppliesTo: GzipLayers, Layer: 1, Detail: "blocks",
            Image: GzipEvery(gzip => WithEmptyBlocks(gzip, blocks: 3, DeflateBlockKind.Fixed)),
            Limits: _ => Lower(limits => limits with { GzipBlockAllowance = 2, GzipBytesPerBlock = 1 << 20 })),
        new("layer-gzip-has-more-stored-blocks-without-output-than-the-allowance", ImageArchiveRefusal.GzipDamaged,
            AppliesTo: GzipLayers, Layer: 1, Detail: "blocks",
            Image: GzipEvery(gzip => WithEmptyBlocks(gzip, blocks: 3, DeflateBlockKind.Stored)),
            Limits: _ => Lower(limits => limits with { GzipBlockAllowance = 2, GzipBytesPerBlock = 1 << 20 })),

        // Names in the layout of Docker 25, where every file is a blob named by its hash.
        new("blob-folder-has-another-hash-algorithm", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Blobs, Layer: 1,
            Model: EditItem(item =>
            {
                var layers = item["Layers"]!.AsArray();
                layers[0] = layers[0]!.GetValue<string>().Replace("sha256", "sha512", StringComparison.Ordinal);
            })),
        new("config-blob-is-in-another-folder", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Blobs,
            Model: EditItem(item => item["Config"] = item["Config"]!.GetValue<string>().Replace("blobs/sha256/", "images/", StringComparison.Ordinal))),
        new("layer-name-is-from-another-layout", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: ManifestJson, Layer: 1,
            Model: EditItem(item =>
            {
                var layers = item["Layers"]!.AsArray();
                var name = layers[0]!.GetValue<string>();
                layers[0] = name.StartsWith("blobs/", StringComparison.Ordinal) ? name[^64..] + ".tar" : "blobs/sha256/" + name[..64];
            })),

        // Links in the folders of the old format. A layer may be a link to the layer file of another folder, and no more.
        new("legacy-link-points-to-a-missing-folder", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../" + new string('0', 64) + "/layer.tar")),
        new("legacy-link-leaves-the-archive", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../../../etc/passwd")),
        new("legacy-link-climbs-above-the-root-and-comes-back", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../../" + model.Layers[0].Name)),
        new("legacy-link-is-absolute", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "/etc/passwd")),
        new("legacy-link-has-a-backslash", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], @"..\" + model.Layers[0].Name)),
        new("legacy-link-has-an-empty-part", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "..//" + model.Layers[0].Name)),
        new("legacy-link-has-no-target", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "")),
        new("legacy-link-points-to-a-folder", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], ".")),
        new("legacy-link-points-to-a-folder-with-the-name-of-a-layer", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model =>
            {
                var folder = new string('7', 64) + "/layer.tar";
                model.Members.Add(Member.Dir(folder));
                ReplaceWithLink(model.Layers[1], "../" + folder);
            }),
        new("legacy-link-points-to-a-file-that-is-no-layer", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../" + model.Config.Name)),
        new("legacy-link-points-to-another-link", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 3,
            Model: model =>
            {
                ReplaceWithLink(model.Layers[1], "../" + model.Layers[0].Name);
                ReplaceWithLink(model.Layers[2], "../" + model.Layers[1].Name);
            }),
        // The link would be followed, but its target is longer than the reader keeps, so nothing can follow it.
        new("legacy-link-target-is-over-the-limit-for-a-target", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../" + model.Layers[0].Name),
            Limits: _ => Lower(limits => limits with { MaxLinkTargetBytes = 20 })),
        new("legacy-hard-link-leaves-the-archive", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithHardLink(model.Layers[1], "../" + model.Layers[0].Name)),
        new("legacy-link-points-to-another-layer", ImageArchiveRefusal.DiffIdMismatch, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../" + model.Layers[0].Name)),
        new("legacy-hard-link-points-to-another-layer", ImageArchiveRefusal.DiffIdMismatch, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithHardLink(model.Layers[1], model.Layers[0].Name)),
        new("legacy-layer-is-swapped", ImageArchiveRefusal.DiffIdMismatch, AppliesTo: Legacy, Layer: 2,
            Model: model => Swap(model.Layers[1])),
        new("legacy-layer-name-is-not-a-hash-folder", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Legacy, Layer: 1,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"Layers\":\\[\"[0-9a-f]{64}/", "\"Layers\":[\"layer1/"))),

        // The files of an OCI layout.
        new("oci-layout-file-is-missing", ImageArchiveRefusal.NotAnImageArchive, AppliesTo: Oci,
            Model: model => model.Members.Remove(model.Find("oci-layout"))),
        new("oci-index-is-missing", ImageArchiveRefusal.NotAnImageArchive, AppliesTo: Oci,
            Model: model => model.Members.Remove(model.Manifest)),
        new("oci-layout-has-another-version", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = TestArchive.Utf8("{\"imageLayoutVersion\":\"3.0.0\"}")),
        new("oci-layout-has-no-version", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = TestArchive.Utf8("{}")),
        new("oci-layout-is-not-json", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = TestArchive.Utf8("layout")),
        new("oci-layout-is-an-array", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = TestArchive.Utf8("[]")),
        new("oci-layout-repeats-a-key", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = TestArchive.Utf8("{\"imageLayoutVersion\":\"1.0.0\",\"imageLayoutVersion\":\"1.0.0\"}")),
        new("oci-layout-has-a-twin-of-its-version", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = TestArchive.Utf8("{\"imageLayoutVersion\":\"1.0.0\",\"imageLayoutVer\u017Fion\":\"3.0.0\"}")),
        new("oci-layout-has-bytes-that-are-not-utf-8", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: model => model.Find("oci-layout").Data = InsertAfter(model.Find("oci-layout").Data, "\":\"", 0xFF)),
        new("oci-layout-is-a-link", ImageArchiveRefusal.LinkNotAllowed, AppliesTo: Oci,
            Model: model => ReplaceWithLink(model.Find("oci-layout"), "elsewhere")),

        // The index.json of an OCI layout, and the descriptors in it.
        new("index-is-not-json", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci, Model: ManifestIs("this is not json")),
        new("index-is-an-array", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci, Model: ManifestIs("[]")),
        new("index-repeats-a-key", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: ManifestIs("{\"schemaVersion\":2,\"schemaVersion\":2,\"manifests\":[]}")),
        new("index-has-a-twin-of-manifests", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: Manifest(text => text.Replace("\"manifests\":", "\"manifest\u017F\":[],\"manifests\":"))),
        new("index-has-a-name-outside-ascii-that-nothing-reads", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["\u00E9"] = 1)),
        new("index-has-bytes-that-are-not-utf-8", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: model => model.Manifest.Data = InsertAfter(model.Manifest.Data, "\":\"", 0xFF)),
        new("index-nests-too-deep", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: ManifestIs("{\"schemaVersion\":2,\"manifests\":[],\"x\":" + new string('[', 40) + new string(']', 40) + "}")),
        new("index-has-another-schema-version", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["schemaVersion"] = 1)),
        new("index-has-no-schema-version", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root.Remove("schemaVersion"))),
        new("index-has-no-manifests", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root.Remove("manifests"))),
        new("index-manifests-is-not-a-list", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"] = "none")),
        new("index-says-it-is-something-else", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["mediaType"] = "application/json")),
        new("index-lists-no-images", ImageArchiveRefusal.NotAnImageArchive, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"] = new JsonArray())),
        new("index-lists-something-that-is-no-descriptor", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"] = new JsonArray(7))),
        new("descriptor-has-no-media-type", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!.AsObject().Remove("mediaType"))),
        new("descriptor-digest-is-not-sha256", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["digest"] = "sha512:" + new string('a', 128))),
        new("descriptor-digest-has-upper-case", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["digest"] = "sha256:" + new string('A', 64))),
        new("descriptor-digest-is-short", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["digest"] = "sha256:abc")),
        new("descriptor-has-no-size", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!.AsObject().Remove("size"))),
        new("descriptor-size-is-negative", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["size"] = -1)),
        new("descriptor-size-is-not-a-number", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["size"] = "12")),
        new("descriptor-has-a-twin-of-digest", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["dige\u017Ft"] = "sha256:" + new string('0', 64))),

        // What an OCI layout says about the name of the image, and how many images it holds.
        new("image-has-no-name", ImageArchiveRefusal.NoImageName, AppliesTo: Oci,
            Model: EditIndex(root => { foreach (var descriptor in root["manifests"]!.AsArray()) descriptor!.AsObject().Remove("annotations"); })),
        new("image-name-is-only-a-tag", ImageArchiveRefusal.NoImageName, AppliesTo: Oci,
            Model: EditIndex(root => SetAnnotations(root, ("org.opencontainers.image.ref.name", "v2")))),
        new("image-name-is-a-digest-reference", ImageArchiveRefusal.NoImageName, AppliesTo: Oci,
            Model: EditIndex(root => SetAnnotations(root, ("io.containerd.image.name", "example.invalid/base@sha256:" + new string('c', 64))))),
        new("image-name-is-not-valid", ImageArchiveRefusal.InvalidTag, AppliesTo: Oci,
            Model: EditIndex(root => SetAnnotations(root, ("io.containerd.image.name", "Example/Base:V2")))),
        new("image-name-is-not-a-string", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => SetAnnotations(root, ("io.containerd.image.name", 7)))),
        new("annotations-are-not-an-object", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]![0]!["annotations"] = "none")),
        new("annotations-repeat-a-key-by-case", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"annotations\":\\{[^}]*\\}",
                "\"annotations\":{\"io.containerd.image.name\":\"example.invalid/base:v2\",\"IO.CONTAINERD.IMAGE.NAME\":\"example.invalid/base:v3\"}"))),
        new("two-images-in-the-index", ImageArchiveRefusal.SeveralImages, AppliesTo: Oci,
            Model: EditIndex(root => root["manifests"]!.AsArray().Add(new JsonObject
            {
                ["mediaType"] = "application/vnd.oci.image.manifest.v1+json",
                ["digest"] = "sha256:" + new string('9', 64),
                ["size"] = 10,
                ["annotations"] = new JsonObject { ["io.containerd.image.name"] = "example.invalid/other:v1" }
            }))),

        // The image manifest of an OCI layout, and the blobs that it names.
        new("image-manifest-is-missing", ImageArchiveRefusal.MissingMember, AppliesTo: Oci,
            Model: model => model.Members.Remove(model.ImageManifest!)),
        new("image-manifest-is-swapped", ImageArchiveRefusal.HashMismatch, AppliesTo: Oci,
            Model: model => model.ImageManifest!.Data = TestArchive.Utf8("{}")),
        new("image-manifest-has-another-size-in-its-descriptor", ImageArchiveRefusal.HashMismatch, AppliesTo: Oci,
            Model: EditDescriptorsOf(model => model.ImageManifest!, descriptor => descriptor["size"] = 1)),
        new("image-manifest-has-another-digest-in-its-descriptor", ImageArchiveRefusal.MissingMember, AppliesTo: Oci,
            Model: EditDescriptorsOf(model => model.ImageManifest!, descriptor => descriptor["digest"] = "sha256:" + new string('a', 64))),
        new("image-manifest-is-an-artifact", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: OciPodman,
            Model: EditDescriptorsOf(model => model.ImageManifest!,
                descriptor => descriptor["mediaType"] = "application/vnd.oci.artifact.manifest.v1+json")),
        new("image-manifest-has-another-schema-version", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditImageManifest(root => root["schemaVersion"] = 1)),
        new("image-manifest-says-it-is-an-index", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditImageManifest(root => root["mediaType"] = "application/vnd.oci.image.index.v1+json")),
        new("image-manifest-has-no-config", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditImageManifest(root => root.Remove("config"))),
        new("image-manifest-config-is-not-an-image-config", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci,
            Model: EditImageManifest(root => root["config"]!["mediaType"] = "application/vnd.cncf.helm.config.v1+json")),
        new("image-manifest-config-has-another-size", ImageArchiveRefusal.HashMismatch, AppliesTo: Oci,
            Model: EditImageManifest(root => root["config"]!["size"] = 1)),
        new("image-manifest-config-has-another-digest", ImageArchiveRefusal.MissingMember, AppliesTo: Oci,
            Model: EditImageManifest(root => root["config"]!["digest"] = "sha256:" + new string('b', 64))),
        new("image-manifest-has-no-layers", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditImageManifest(root => root["layers"] = new JsonArray())),
        new("image-manifest-layers-is-not-a-list", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditImageManifest(root => root["layers"] = "none")),
        new("image-manifest-layer-has-an-unknown-media-type", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Oci, Layer: 2,
            Model: EditImageManifest(root => root["layers"]![1]!["mediaType"] = "application/octet-stream")),
        new("image-manifest-layer-comes-from-a-url", ImageArchiveRefusal.ForeignLayer, AppliesTo: Oci, Layer: 2,
            Model: EditImageManifest(root => root["layers"]![1]!["urls"] = new JsonArray("https://example.invalid/layer"))),
        new("image-manifest-layer-has-another-size", ImageArchiveRefusal.HashMismatch, AppliesTo: Oci, Layer: 2,
            Model: EditImageManifest(root => root["layers"]![1]!["size"] = 1)),
        new("image-manifest-layer-has-another-digest", ImageArchiveRefusal.MissingMember, AppliesTo: Oci, Layer: 2,
            Model: EditImageManifest(root => root["layers"]![1]!["digest"] = "sha256:" + new string('b', 64))),
        new("image-manifest-has-a-twin-of-layers", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci,
            Model: EditImageManifest(root => root["layer\u017F"] = new JsonArray())),
        new("image-manifest-layer-has-a-twin-of-size", ImageArchiveRefusal.ManifestInvalid, AppliesTo: Oci, Layer: 2,
            Model: EditImageManifest(root => root["layers"]![1]!["\u017Fize"] = 1)),

        // The index of platforms of an OCI layout, as BuildKit writes it.
        new("platform-index-is-missing", ImageArchiveRefusal.MissingMember, AppliesTo: OciBuildx,
            Model: model => model.Members.Remove(model.ImageIndex!)),
        new("platform-index-is-swapped", ImageArchiveRefusal.HashMismatch, AppliesTo: OciBuildx,
            Model: model => model.ImageIndex!.Data = TestArchive.Utf8("{}")),
        new("platform-index-has-another-schema-version", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["schemaVersion"] = 1)),
        new("platform-index-says-it-is-a-manifest", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["mediaType"] = "application/vnd.oci.image.manifest.v1+json")),
        new("platform-index-has-no-list", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root.Remove("manifests"))),
        new("platform-index-lists-only-an-attestation", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["manifests"]!.AsArray().RemoveAt(0))),
        new("platform-index-lists-nothing", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["manifests"] = new JsonArray())),
        new("platform-index-has-no-image-for-this-pc", ImageArchiveRefusal.NoPlatformForThisPc, AppliesTo: OciBuildx,
            Detail: "linux/arm64, linux/s390x",
            Model: EditImageIndex(root =>
            {
                var entries = root["manifests"]!.AsArray();
                entries[0]!["platform"]!["architecture"] = "s390x";
                entries.Add(Entry("application/vnd.oci.image.manifest.v1+json", "arm64"));
            })),
        new("platform-index-has-two-images-for-this-pc", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["manifests"]!.AsArray().Add(Entry("application/vnd.oci.image.manifest.v1+json", "amd64")))),
        new("platform-index-lists-another-index", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["manifests"]!.AsArray().Add(Entry("application/vnd.oci.image.index.v1+json", "arm64")))),
        new("platform-has-a-name-that-is-not-plain", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["manifests"]![0]!["platform"]!["os"] = "Linux X")),
        new("platform-has-a-twin-of-os", ImageArchiveRefusal.ManifestInvalid, AppliesTo: OciBuildx,
            Model: EditImageIndex(root => root["manifests"]![0]!["platform"]!["o\u017F"] = "windows")),

        // The limits, lowered so that no test needs a big file.
        new("file-is-over-the-limit", ImageArchiveRefusal.FileTooLarge, Detail: "1000",
            Limits: _ => Lower(limits => limits with { MaxFileBytes = 1000 })),
        new("json-documents-are-over-the-total-that-is-held-in-memory", ImageArchiveRefusal.JsonTooLarge,
            Limits: _ => Lower(limits => limits with { MaxJsonBufferBytes = 100 })),
        new("tar-of-a-root-file-system", ImageArchiveRefusal.RootFilesystemExport,
            Bytes: _ => new RawTar()
                .Dir("bin").File("bin/busybox", [1, 2, 3]).Symlink("bin/sh", "busybox")
                .Dir("dev").CharDevice("dev/null").Fifo("dev/log")
                .Dir("etc").File("etc/passwd", TestArchive.Utf8("root:x:0:0\n"))
                .Dir("usr").Dir("usr/bin")
                .ToArray()),
        new("layers-are-over-the-limit", ImageArchiveRefusal.UnpackedTooLarge, Detail: Defect.AnyDetail,
            Limits: _ => Lower(limits => limits with { MaxUnpackedBytes = layers.Sum(layer => (long)layer.Length) - 1 })),
        new("layer-is-over-the-limit", ImageArchiveRefusal.LayerTooLarge, Layer: 1, Detail: Defect.AnyDetail,
            Limits: _ => Lower(limits => limits with { MaxLayerBytes = layers[0].Length - 1 })),
        new("too-many-layers", ImageArchiveRefusal.TooManyLayers, Detail: "2",
            Limits: _ => Lower(limits => limits with { MaxLayers = 2 })),
        new("manifest-lists-more-layers-than-the-limit-and-one-is-not-a-string", ImageArchiveRefusal.TooManyLayers,
            AppliesTo: ManifestJson, Detail: "2", Model: Manifest(text => text.Replace("\"Layers\":[", "\"Layers\":[7,")),
            Limits: _ => Lower(limits => limits with { MaxLayers = 2 })),
        new("config-lists-more-layers-than-the-limit-and-one-is-not-a-string", ImageArchiveRefusal.TooManyLayers, Detail: "2",
            Image: _ => PoisonedDiffIds(), Limits: _ => Lower(limits => limits with { MaxLayers = 2 })),
        new("index-lists-more-entries-than-the-archive-has-files-and-one-is-no-descriptor", ImageArchiveRefusal.TooManyMembers,
            AppliesTo: Oci, Detail: Defect.AnyDetail, Model: model => EditIndex(root => MoreEntriesThanFiles(root, model))(model),
            Limits: model => Lower(limits => limits with { MaxOuterMembers = model.Members.Count })),
        new("platform-index-lists-more-entries-than-the-archive-has-files-and-one-is-no-descriptor", ImageArchiveRefusal.TooManyMembers,
            AppliesTo: OciBuildx, Detail: Defect.AnyDetail, Model: model => EditImageIndex(root => MoreEntriesThanFiles(root, model))(model),
            Limits: model => Lower(limits => limits with { MaxOuterMembers = model.Members.Count })),
        new("too-many-entries", ImageArchiveRefusal.TooManyEntries, Detail: Defect.AnyDetail,
            Limits: _ => Lower(limits => limits with { MaxLayerEntries = 5 })),

        // An index of platforms: each image fits alone, and together they do not.
        new("several-platforms-have-too-many-entries-together", ImageArchiveRefusal.SeveralPlatformsTooLarge, AppliesTo: OciBuildx,
            Detail: "12", Image: FirstPlatform, Model: AddSecondPlatform,
            Limits: _ => Lower(limits => limits with { MaxLayerEntries = 12 })),
        new("several-platforms-are-over-the-unpacked-limit-together", ImageArchiveRefusal.SeveralPlatformsTooLarge, AppliesTo: OciBuildx,
            Detail: Defect.AnyDetail, Image: FirstPlatform, Model: AddSecondPlatform,
            Limits: _ => Lower(limits => limits with { MaxUnpackedBytes = layers[0].Length + layers[2].Length + 100 })),
    ];

    // The first platform has the first and the last layer, and the second has the one between them.
    private static TinyImage FirstPlatform(TinyImage _) => new() { Layers = [layers[0], layers[2]] };

    // An image of two layers whose config lists three entries for them, and the first of them is not a hash.
    private static TinyImage PoisonedDiffIds()
    {
        var image = new TinyImage { Layers = [layers[0], layers[1]] };
        return image with { ConfigOverride = ConfigWith(image, "\"diff_ids\":[", "\"diff_ids\":[7,") };
    }

    // A list of entries with more of them than the archive has members. The first is no descriptor, and the others are the entry
    // that was there.
    private static void MoreEntriesThanFiles(JsonObject index, ArchiveModel model)
    {
        var entries = index["manifests"]!.AsArray();
        entries.Insert(0, 7);
        while (entries.Count <= model.Members.Count)
            entries.Add(entries[1]!.DeepClone());
    }

    private static void AddSecondPlatform(ArchiveModel model) =>
        OciEdit.AddPlatform(model, new TinyImage { Architecture = "arm64", Variant = "v8", Layers = [layers[1]] });

    private static Defect Name(string name, string memberName, ImageArchiveRefusal expected) =>
        new(name, expected, Model: model => model.Members.Add(Member.File(memberName, [1])));

    private static void ReplaceWithLink(Member member, string target)
    {
        member.Type = '2';
        member.Link = target;
        member.Data = [];
    }

    // A layer that is another layer than its name says, in the form that the archive stores it in: still a good tar, and
    // still gzip when it was gzip.
    private static void Swap(Member layer)
    {
        var gzip = TestArchive.IsGzip(layer.Data);
        var bytes = gzip ? TestArchive.Gunzip(layer.Data) : layer.Data;
        byte[] swapped = [.. bytes[..^1024], .. new byte[2048]];
        layer.Data = gzip ? TestArchive.Gzip(swapped) : swapped;
    }

    private static void ReplaceWithHardLink(Member member, string target)
    {
        member.Type = '1';
        member.Link = target;
        member.Data = [];
    }

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var layout in ArchiveLayouts.All)
        foreach (var defect in Defects.Where(defect => defect.Applies(layout)))
            data.Add(layout, defect.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void AHostileArchiveIsRefusedWithItsOwnName(string layout, string name)
    {
        var defect = Defects.Single(item => item.Name == name);
        var (archive, limits) = defect.Build(layout);

        var refusal = ArchiveRun.Refusal(archive, limits);

        Assert.Equal(defect.Expected, refusal.Reason);
        Assert.Equal(defect.Layer, refusal.Layer);
        if (defect.Detail != Defect.AnyDetail)
            Assert.Equal(defect.Detail, refusal.Detail);
    }

    [Fact]
    public void EveryDefectHasOneUniqueName() =>
        Assert.Equal(Defects.Count, Defects.Select(defect => defect.Name).Distinct().Count());

    public static TheoryData<string> GzipLayerLayouts()
    {
        var data = new TheoryData<string>();
        foreach (var layout in ArchiveLayouts.All.Where(ArchiveLayouts.HasGzipLayers))
            data.Add(layout);
        return data;
    }

    [Theory]
    [MemberData(nameof(GzipLayerLayouts))]
    public void TheGzipLayersOfOneArchiveShareOneAllowanceForBlocksWithoutOutput(string layout)
    {
        // Every layer has four blocks, three of them without output, and the allowance is ten. No layer is over it alone, and the
        // third layer that the check reads is over it with the others. Each block over the allowance needs a mebibyte of output.
        var image = new TinyImage { StoreLayer = (_, unpacked) => WithEmptyBlocks(TestArchive.Gzip(unpacked), blocks: 3) };
        var archive = ArchiveLayouts.Build(layout, image);
        var shared = ImageArchiveLimits.Default with { GzipBlockAllowance = 10, GzipBytesPerBlock = 1 << 20 };

        var refusal = ArchiveRun.Refusal(archive, shared);

        Assert.Equal((ImageArchiveRefusal.GzipDamaged, "blocks"), (refusal.Reason, refusal.Detail));
        Assert.NotNull(refusal.Layer);
        // With room for the blocks of all the layers, the same archive is checked and copied.
        Assert.NotEmpty(ArchiveRun.Output(archive, shared with { GzipBlockAllowance = 100 }));
    }

    [Fact]
    public void EveryNamedRefusalHasAHostileFixture()
    {
        // SourceChanged is not a way to read one archive wrongly: it is what the copy says when the bytes of its second
        // reading differ from those of the first. The tests of the copy have it, with a source that changes.
        var covered = Defects.Select(defect => defect.Expected).ToHashSet();
        var missing = Enum.GetValues<ImageArchiveRefusal>()
            .Where(reason => reason is not (ImageArchiveRefusal.None or ImageArchiveRefusal.SourceChanged) && !covered.Contains(reason));
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryLimitIsLoweredByAHostileFixture()
    {
        // A limit that no fixture lowers could be changed to anything. These two are tried at their product values.
        var atProductValue = new Dictionary<string, string>
        {
            [nameof(ImageArchiveLimits.MaxTags)] = "nine-tags",
            [nameof(ImageArchiveLimits.MaxJsonDepth)] = "manifest-nests-too-deep"
        };
        var lowered = new HashSet<string>();
        foreach (var defect in Defects.Where(defect => defect.Limits is not null))
        {
            var layout = ArchiveLayouts.All.First(defect.Applies);
            var limits = defect.Build(layout).Limits;
            foreach (var property in typeof(ImageArchiveLimits).GetProperties())
            {
                if (property.Name != nameof(ImageArchiveLimits.Default) &&
                    !Equals(property.GetValue(limits), property.GetValue(ImageArchiveLimits.Default)))
                    lowered.Add(property.Name);
            }
        }

        var unlowered = typeof(ImageArchiveLimits).GetProperties()
            .Select(property => property.Name)
            .Where(name => name != nameof(ImageArchiveLimits.Default) && !lowered.Contains(name))
            .ToList();
        Assert.Equal(atProductValue.Keys.Order(), unlowered.Where(name => name != "EqualityContract").Order());
        foreach (var fixture in atProductValue.Values)
            Assert.Contains(Defects, defect => defect.Name == fixture);
    }

    [Fact]
    public void TheNamesOfAnOciImageAreCheckedOnlyUpToTheFirstOneOverTheLimit()
    {
        // The ninth different name is the first over the limit. A loop that goes on after it reads the one that throws.
        static IEnumerable<string> Names()
        {
            for (var i = 1; i <= 9; i++)
                yield return $"example.invalid/base:t{i}";
            throw new InvalidOperationException("The loop went on after the first name over the limit.");
        }

        var refusal = Assert.Throws<ImageArchiveRefusedException>(
            () => new ImageArchiveResolver(ImageArchiveLimits.Default, RuntimeArchitecture.X64).TagsOf(Names()));

        Assert.Equal((ImageArchiveRefusal.TooManyTags, "8"), (refusal.Reason, refusal.Detail));
    }

    [Fact]
    public void ATarOfAWholeRootFileSystemIsNamedAsSuch()
    {
        var rootfs = new RawTar()
            .Dir("bin").File("bin/busybox", [1, 2, 3]).Symlink("bin/sh", "busybox")
            .Dir("dev").CharDevice("dev/null").Fifo("dev/log")
            .Dir("etc").File("etc/passwd", TestArchive.Utf8("root:x:0:0\n"))
            .Dir("usr").Dir("usr/bin")
            .ToArray();
        Assert.Equal(ImageArchiveRefusal.RootFilesystemExport, ArchiveRun.Refusal(rootfs).Reason);
    }

    [Fact]
    public void ATarOfAFolderWithDotSlashNamesIsStillARootFileSystem()
    {
        var rootfs = new RawTar()
            .Dir("./").Dir("./bin").File("./bin/busybox", [1, 2, 3]).Dir("./etc").File("./etc/passwd", [1])
            .ToArray();
        Assert.Equal(ImageArchiveRefusal.RootFilesystemExport, ArchiveRun.Refusal(rootfs).Reason);
    }

    [Theory]
    // The way that tar writes a Debian root file system: the folders come before the files in them.
    [InlineData(true)]
    // The name alone is the first thing that tells what the tar is.
    [InlineData(false)]
    public void ARootFileSystemWithAColonInTheNameOfAFileIsStillARootFileSystem(bool foldersFirst)
    {
        // dpkg names its lists after the package and the architecture, so a name of an image archive cannot be this one.
        var tar = new RawTar().Dir("./");
        if (foldersFirst)
            tar.Dir("./var").Dir("./var/lib").Dir("./var/lib/dpkg").Dir("./var/lib/dpkg/info");
        var rootfs = tar.File("./var/lib/dpkg/info/libc6:amd64.list", TestArchive.Utf8("/lib/x86_64-linux-gnu/libc.so.6\n")).ToArray();

        Assert.Equal(ImageArchiveRefusal.RootFilesystemExport, ArchiveRun.Refusal(rootfs).Reason);
    }

    [Fact]
    public void AGreatManyMembersOfARootFileSystemAreNamedAsSuchAndNotAsTooMany()
    {
        var tar = new RawTar().Dir("etc");
        for (var i = 0; i < 20; i++)
            tar.File($"etc/file{i}", [1]);
        var limits = Lower(l => l with { MaxOuterMembers = 10 });
        Assert.Equal(ImageArchiveRefusal.RootFilesystemExport, ArchiveRun.Refusal(tar.ToArray(), limits).Reason);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public void TheLimitOnEntriesAllowsExactlyThatManyInAllLayersTogether(int limit, bool accepted)
    {
        // Two layers with three entries together.
        var counted = new TinyImage
        {
            Layers = [new RawTar().Dir("a").File("a/b", [1]).ToArray(), new RawTar().File("c", [2]).ToArray()]
        };
        var archive = ArchiveLayouts.Build("flat", counted);
        var limits = Lower(l => l with { MaxLayerEntries = limit });

        if (accepted)
            ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(counted), ArchiveRun.Output(archive, limits));
        else
            Assert.Equal(ImageArchiveRefusal.TooManyEntries, ArchiveRun.Refusal(archive, limits).Reason);
    }

    [Fact]
    public void ALayerThatNothingUsesAndThatFailsIsIgnoredButWhatItUnpackedCounts()
    {
        // Each of these is a gzip layer with more than the allowed zeros after its end marker. A manifest does not name it.
        // It is not an error of the archive, but its unpacked bytes are work that PodWin did, and they add up to the limit.
        var real = layers.Sum(layer => (long)layer.Length);
        var limits = Lower(l => l with { MaxUnpackedBytes = real + 300_000 });
        byte[] Archive(int unused)
        {
            var model = ImageArchiveBuilder.DockerBlobs(new TinyImage());
            for (var i = 0; i < unused; i++)
            {
                var layer = TestArchive.Gzip([.. layers[2][..^1024], .. new byte[100_000 + i]]);
                model.Members.Add(Member.File("blobs/sha256/" + TestArchive.Sha256(layer), layer));
            }
            return model.ToTar();
        }

        Assert.Equal(3, ArchiveRun.Plan(Archive(1), limits).Facts.LayerCount);
        Assert.Equal(ImageArchiveRefusal.UnpackedTooLarge, ArchiveRun.Refusal(Archive(10), limits).Reason);
    }

    [Fact]
    public void ABrokenManifestJsonIsNotReplacedByAGoodOciIndex()
    {
        // Docker's loader reads manifest.json when it is there, so PodWin must not fall back to another reader's choice.
        var model = ImageArchiveBuilder.OciPodman(new TinyImage());
        model.Members.Add(Member.File("manifest.json", TestArchive.Utf8("[]")));
        Assert.Equal(ImageArchiveRefusal.ManifestInvalid, ArchiveRun.Refusal(model.ToTar()).Reason);
    }

    [Fact]
    public void ATarWithoutAnImageIsNotAnImageArchive()
    {
        var other = new RawTar().File("notes.txt", TestArchive.Utf8("hello")).Dir("docs").ToArray();
        Assert.Equal(ImageArchiveRefusal.NotAnImageArchive, ArchiveRun.Refusal(other).Reason);
    }

    [Fact]
    public void AZeroTailOfAnOrdinaryBlockingFactorIsFine()
    {
        var model = ImageArchiveBuilder.Flat(new TinyImage());
        var tail = model.ToTar(endBlocks: 21);
        ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(new TinyImage()), ArchiveRun.Output(tail));
    }

    [Fact]
    public void ALinkPointingOutsideThatNothingUsesIsIgnoredEvenWhenItsNameLooksLikeALayer()
    {
        var model = ImageArchiveBuilder.Flat(new TinyImage());
        model.Members.Insert(0, Member.Symlink(new string('f', 64) + ".tar", "/etc/passwd"));
        model.Members.Insert(1, Member.Hardlink("hard", "../../x"));
        ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(new TinyImage()), ArchiveRun.Output(model.ToTar()));
    }

    [Fact]
    public void ALayerWithLinksDevicesAbsoluteNamesAndDotSlashNamesIsAccepted()
    {
        // Real layers hold all of these. A format check must not refuse them.
        var unusual = new RawTar()
            .File("/etc/absolute", [1]).File("./etc/dot-slash", [1]).File("etc//double", [1])
            .Symlink("lib64", "/usr/lib64").Symlink("up", "../../../outside").Hardlink("copy", "/etc/absolute")
            .CharDevice("dev/null").BlockDevice("dev/sda").Fifo("run/pipe")
            .File("a:b\\c", [1]).File("dir/with..dots/..hidden", [1])
            .ToArray();
        var image = new TinyImage { Layers = [unusual, TinyImage.DefaultLayers()[2]] };
        ImageArchiveFormatsTests.AssertSameBytes(
            ArchiveRun.Expected(image), ArchiveRun.Output(ImageArchiveBuilder.Flat(image).ToTar()));
    }
}
