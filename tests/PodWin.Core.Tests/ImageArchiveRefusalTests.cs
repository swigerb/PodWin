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
    Func<string, bool>? AppliesTo = null)
{
    /// <summary>For a refusal whose detail is a number that the test does not repeat.</summary>
    public const string AnyDetail = "*";

    public bool Applies(string layout) => AppliesTo?.Invoke(layout) ?? true;

    public (byte[] Archive, ImageArchiveLimits Limits) Build(string layout)
    {
        var image = Image?.Invoke(new TinyImage()) ?? new TinyImage();
        var model = ArchiveLayouts.Model(layout, image);
        Model?.Invoke(model);
        var bytes = model.ToTar();
        if (Bytes is not null)
            bytes = Bytes(bytes);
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

    private static Func<byte[], byte[]> Prefix(params byte[] head) => bytes => [.. head, .. bytes];

    private static Func<byte[], byte[]> Cut(int length) => bytes => bytes[..length];

    private static Func<byte[], byte[]> Drop(int length) => bytes => bytes[..^length];

    private static Func<byte[], byte[]> Append(params byte[] tail) => bytes => [.. bytes, .. tail];

    private static byte[] Fill(int length) => Enumerable.Repeat((byte)'x', length).ToArray();

    private static byte[] Hostile(Func<RawTar, RawTar> build) => build(new RawTar()).ToArray();

    private static ImageArchiveLimits Lower(Func<ImageArchiveLimits, ImageArchiveLimits> change) =>
        change(ImageArchiveLimits.Default);

    private static bool Flat(string layout) => layout.StartsWith("flat", StringComparison.Ordinal);

    private static bool Blobs(string layout) => layout == "docker-blobs";

    // The folders of Docker before 25, whose layer names are IDs of the old format and not hashes.
    private static bool Legacy(string layout) => layout == "docker-legacy";

    private static bool NotLegacy(string layout) => !Legacy(layout);

    // Layers in files that are named by the hash of their bytes.
    private static bool HashNamedFiles(string layout) => Flat(layout) || layout == "podman";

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
        new("one-empty-block", ImageArchiveRefusal.TarNoEndMarker, Bytes: Drop(512)),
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

        // Compression that PodWin does not read.
        new("zstd-file", ImageArchiveRefusal.UnsupportedCompression, Bytes: Prefix(0x28, 0xB5, 0x2F, 0xFD), Detail: "zstd"),
        new("bzip2-file", ImageArchiveRefusal.UnsupportedCompression, Bytes: Prefix((byte)'B', (byte)'Z', (byte)'h', (byte)'9'), Detail: "bzip2"),
        new("xz-file", ImageArchiveRefusal.UnsupportedCompression, Bytes: Prefix(0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00), Detail: "xz"),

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
        Name("starts-with-dot-slash", "./notes", ImageArchiveRefusal.UnsafeName),
        new("name-is-not-utf-8", ImageArchiveRefusal.UnsafeName,
            Model: model => model.Members.Insert(0, new Member { Name = "x", Data = [1], Patch = h => h[0] = 0xFF })),
        new("name-in-a-pax-record-has-a-parent", ImageArchiveRefusal.UnsafeName,
            Model: model => model.Members.Insert(0, Member.Bytes(Hostile(tar => tar.Pax(("path", "docs/../../evil")).File("notes", [1])).AsSpan(..^1024).ToArray()))),
        new("same-name-twice", ImageArchiveRefusal.DuplicateName, Model: model => model.Members.Add(Member.File("manifest.json", [1]))),
        new("same-name-by-case", ImageArchiveRefusal.DuplicateName, Model: model => model.Members.Add(Member.File("MANIFEST.json", [1]))),
        new("file-and-folder-with-one-name", ImageArchiveRefusal.DuplicateName,
            Model: model => { model.Members.Add(Member.File("docs", [1])); model.Members.Add(Member.Dir("docs")); }),
        new("too-many-members", ImageArchiveRefusal.TooManyMembers,
            Limits: model => Lower(limits => limits with { MaxOuterMembers = model.Members.Count - 1 }), Detail: Defect.AnyDetail),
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
        new("manifest-is-not-json", ImageArchiveRefusal.ManifestInvalid, Model: ManifestIs("this is not json")),
        new("manifest-is-not-an-array", ImageArchiveRefusal.ManifestInvalid, Model: ManifestIs("{}")),
        new("manifest-is-an-empty-array", ImageArchiveRefusal.ManifestInvalid, Model: ManifestIs("[]")),
        new("manifest-has-two-images", ImageArchiveRefusal.SeveralImages,
            Model: Manifest(text => "[" + text.TrimStart('[').TrimEnd(']') + "," + text.TrimStart('[').TrimEnd(']') + "]")),
        new("manifest-repeats-a-key", ImageArchiveRefusal.ManifestInvalid,
            Model: Manifest(text => text.Replace("\"RepoTags\"", "\"Config\":\"other\",\"RepoTags\""))),
        new("manifest-repeats-a-key-by-case", ImageArchiveRefusal.ManifestInvalid,
            Model: Manifest(text => text.Replace("\"RepoTags\"", "\"config\":\"other\",\"RepoTags\""))),
        new("manifest-has-no-config", ImageArchiveRefusal.ManifestInvalid,
            Model: Manifest(text => text.Replace("\"Config\"", "\"Konfig\""))),
        new("manifest-has-no-layers", ImageArchiveRefusal.ManifestInvalid,
            Model: Manifest(text => text[..text.IndexOf("\"Layers\"", StringComparison.Ordinal)] + "\"Layers\":[]}]")),
        new("manifest-layer-is-not-a-string", ImageArchiveRefusal.ManifestInvalid,
            Model: Manifest(text => text.Replace("\"Layers\":[", "\"Layers\":[7,"))),
        new("manifest-nests-too-deep", ImageArchiveRefusal.ManifestInvalid,
            Model: Manifest(text => text.Replace("\"Layers\"", "\"Extra\":" + new string('[', 40) + new string(']', 40) + ",\"Layers\""))),
        new("manifest-is-over-the-json-limit", ImageArchiveRefusal.JsonTooLarge,
            Limits: model => Lower(limits => limits with { MaxJsonBytes = model.Manifest.Data.Length - 1 })),
        new("config-is-over-the-json-limit", ImageArchiveRefusal.JsonTooLarge,
            Image: _ => new() { ConfigOverride = PaddedConfig(4096) },
            Limits: _ => Lower(limits => limits with { MaxJsonBytes = 3000 })),
        new("config-name-is-not-a-known-form", ImageArchiveRefusal.UnsupportedLayout,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"Config\":\"[^\"]*\"", "\"Config\":\"config.json\""))),
        new("layer-name-is-not-a-known-form", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: HashNamedFiles, Layer: 1,
            Model: Manifest(text => text.Replace(".tar\"", ".layer\""))),
        new("manifest-names-a-parent-folder", ImageArchiveRefusal.UnsafeName, Layer: 1,
            Model: Manifest(text => text.Replace("\"Layers\":[\"", "\"Layers\":[\"../"))),
        new("manifest-uses-a-layer-from-a-url", ImageArchiveRefusal.ForeignLayer,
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
        new("no-tags", ImageArchiveRefusal.NoImageName, Model: Manifest(text => text.Replace("\"RepoTags\":[", "\"RepoTags\":[],\"X\":["))),
        new("tags-are-null", ImageArchiveRefusal.NoImageName,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"RepoTags\":\\[[^\\]]*\\]", "\"RepoTags\":null"))),
        new("tag-has-upper-case", ImageArchiveRefusal.InvalidTag, Model: Manifest(text => text.Replace("base:v2", "Base:v2"))),
        new("tag-without-a-tag", ImageArchiveRefusal.InvalidTag, Model: Manifest(text => text.Replace("base:v2", "base"))),
        new("tag-is-a-digest", ImageArchiveRefusal.InvalidTag,
            Model: Manifest(text => text.Replace("example.invalid/base:v2", "example.invalid/base@sha256:" + new string('c', 64)))),
        new("nine-tags", ImageArchiveRefusal.TooManyTags, Detail: "8",
            Image: _ => new() { Tags = [.. Enumerable.Range(1, 9).Select(i => $"example.invalid/base:t{i}")] }),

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
        new("config-repeats-a-key", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"os\":", "\"os\":\"windows\",\"os\":")))),
        new("config-repeats-a-key-by-case", ImageArchiveRefusal.ConfigInvalid,
            Image: Config(image => TestArchive.Utf8(Encoding.UTF8.GetString(image.Config).Replace("\"os\":", "\"OS\":\"windows\",\"os\":")))),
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
            Model: model => model.Layers[1].Data = [.. model.Layers[1].Data[..^1024], .. new byte[2048]]),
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

        // Names in the layout of Docker 25, where every file is a blob named by its hash.
        new("blob-folder-has-another-hash-algorithm", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Blobs, Layer: 1,
            Model: EditItem(item =>
            {
                var layers = item["Layers"]!.AsArray();
                layers[0] = layers[0]!.GetValue<string>().Replace("sha256", "sha512", StringComparison.Ordinal);
            })),
        new("config-blob-is-in-another-folder", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Blobs,
            Model: EditItem(item => item["Config"] = item["Config"]!.GetValue<string>().Replace("blobs/sha256/", "images/", StringComparison.Ordinal))),
        new("layer-name-is-from-another-layout", ImageArchiveRefusal.UnsupportedLayout, Layer: 1,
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
        new("legacy-hard-link-leaves-the-archive", ImageArchiveRefusal.LinkOutsideArchive, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithHardLink(model.Layers[1], "../" + model.Layers[0].Name)),
        new("legacy-link-points-to-another-layer", ImageArchiveRefusal.DiffIdMismatch, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithLink(model.Layers[1], "../" + model.Layers[0].Name)),
        new("legacy-hard-link-points-to-another-layer", ImageArchiveRefusal.DiffIdMismatch, AppliesTo: Legacy, Layer: 2,
            Model: model => ReplaceWithHardLink(model.Layers[1], model.Layers[0].Name)),
        new("legacy-layer-is-swapped", ImageArchiveRefusal.DiffIdMismatch, AppliesTo: Legacy, Layer: 2,
            Model: model => model.Layers[1].Data = [.. model.Layers[1].Data[..^1024], .. new byte[2048]]),
        new("legacy-layer-name-is-not-a-hash-folder", ImageArchiveRefusal.UnsupportedLayout, AppliesTo: Legacy, Layer: 1,
            Model: Manifest(text => System.Text.RegularExpressions.Regex.Replace(text, "\"Layers\":\\[\"[0-9a-f]{64}/", "\"Layers\":[\"layer1/"))),

        // The limits, lowered so that no test needs a big file.
        new("file-is-over-the-limit", ImageArchiveRefusal.FileTooLarge, Detail: "1000",
            Limits: _ => Lower(limits => limits with { MaxFileBytes = 1000 })),
        new("layers-are-over-the-limit", ImageArchiveRefusal.UnpackedTooLarge, Detail: Defect.AnyDetail,
            Limits: _ => Lower(limits => limits with { MaxUnpackedBytes = layers.Sum(layer => (long)layer.Length) - 1 })),
        new("layer-is-over-the-limit", ImageArchiveRefusal.LayerTooLarge, Layer: 1, Detail: Defect.AnyDetail,
            Limits: _ => Lower(limits => limits with { MaxLayerBytes = layers[0].Length - 1 })),
        new("too-many-layers", ImageArchiveRefusal.TooManyLayers, Detail: "2",
            Limits: _ => Lower(limits => limits with { MaxLayers = 2 })),
        new("too-many-entries", ImageArchiveRefusal.TooManyEntries, Detail: Defect.AnyDetail,
            Limits: _ => Lower(limits => limits with { MaxLayerEntries = 5 })),
    ];

    private static Defect Name(string name, string memberName, ImageArchiveRefusal expected) =>
        new(name, expected, Model: model => model.Members.Add(Member.File(memberName, [1])));

    private static void ReplaceWithLink(Member member, string target)
    {
        member.Type = '2';
        member.Link = target;
        member.Data = [];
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

    [Fact]
    public void AGreatManyMembersOfARootFileSystemAreNamedAsSuchAndNotAsTooMany()
    {
        var tar = new RawTar().Dir("etc");
        for (var i = 0; i < 20; i++)
            tar.File($"etc/file{i}", [1]);
        var limits = Lower(l => l with { MaxOuterMembers = 10 });
        Assert.Equal(ImageArchiveRefusal.RootFilesystemExport, ArchiveRun.Refusal(tar.ToArray(), limits).Reason);
    }

    [Fact]
    public void ATarWithoutAnImageIsNotAnImageArchive()
    {
        var other = new RawTar().File("notes.txt", TestArchive.Utf8("hello")).Dir("docs").ToArray();
        Assert.Equal(ImageArchiveRefusal.NotAnImageArchive, ArchiveRun.Refusal(other).Reason);
    }

    [Fact]
    public void AFolderTarWithDotSlashNamesAndAManifestIsRefusedForTheNames()
    {
        var model = ImageArchiveBuilder.Flat(new TinyImage());
        foreach (var member in model.Members)
            member.Name = "./" + member.Name;
        Assert.Equal(ImageArchiveRefusal.UnsafeName, ArchiveRun.Refusal(model.ToTar()).Reason);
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
