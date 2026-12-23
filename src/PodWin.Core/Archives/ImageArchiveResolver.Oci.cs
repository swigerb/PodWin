using System.Text.Json;

namespace PodWin.Core.Archives;

// The OCI image layout: an index.json that names one image, and blobs that the descriptors in it point to.
internal sealed partial class ImageArchiveResolver
{
    private static readonly string[] manifestTypes =
    [
        "application/vnd.oci.image.manifest.v1+json",
        "application/vnd.docker.distribution.manifest.v2+json"
    ];

    private static readonly string[] indexTypes =
    [
        "application/vnd.oci.image.index.v1+json",
        "application/vnd.docker.distribution.manifest.list.v2+json"
    ];

    private static readonly string[] configTypes =
    [
        "application/vnd.oci.image.config.v1+json",
        "application/vnd.docker.container.image.v1+json"
    ];

    // The kind of compression is read from the bytes of a layer, not from its media type, so that a wrong media type
    // cannot make PodWin read a layer in another way than Docker does.
    private static readonly string[] layerTypes =
    [
        "application/vnd.oci.image.layer.v1.tar",
        "application/vnd.oci.image.layer.v1.tar+gzip",
        "application/vnd.oci.image.layer.v1.tar+zstd",
        "application/vnd.oci.image.layer.nondistributable.v1.tar",
        "application/vnd.oci.image.layer.nondistributable.v1.tar+gzip",
        "application/vnd.oci.image.layer.nondistributable.v1.tar+zstd",
        "application/vnd.docker.image.rootfs.diff.tar",
        "application/vnd.docker.image.rootfs.diff.tar.gzip",
        "application/vnd.docker.image.rootfs.foreign.diff.tar.gzip"
    ];

    private const string containerdImageName = "io.containerd.image.name";
    private const string refNameAnnotation = "org.opencontainers.image.ref.name";
    private const string attestationAnnotation = "vnd.docker.reference.type";
    private const int maxPlatformsListed = 16;

    /// <summary>What a descriptor says about a blob: its media type, the hash of its bytes and its size.</summary>
    private sealed record Descriptor(string MediaType, string Hex, long Size);

    private ImageArchivePlan ResolveOciLayout(ArchiveScan scan, OuterMember layout, OuterMember index, long sourceBytes)
    {
        RejectDevices(scan);
        RequireRegularFile(layout);
        RequireRegularFile(index);
        using (var layoutDocument = Parse(layout, ImageArchiveRefusal.UnsupportedLayout))
        {
            var root = layoutDocument.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(root) ||
                RequiredString(root, "imageLayoutVersion", ImageArchiveRefusal.UnsupportedLayout) != "1.0.0")
                throw Refuse(ImageArchiveRefusal.UnsupportedLayout);
        }

        using var indexDocument = Parse(index, ImageArchiveRefusal.ManifestInvalid);
        var entries = EntriesOf(indexDocument.RootElement, indexTypes);
        var all = new List<Descriptor>();
        var named = new List<(Descriptor Descriptor, IReadOnlyList<string> Names)>();
        foreach (var entry in entries.EnumerateArray())
        {
            var descriptor = ReadDescriptor(entry);
            all.Add(descriptor);
            if (NamesOf(entry) is { Count: > 0 } names)
                named.Add((descriptor, names));
        }

        // Only a named descriptor is an image of this archive. The others are content that something else points to.
        var images = (named.Count > 0 ? named.Select(item => item.Descriptor) : all).Select(item => item.Hex).Distinct().ToList();
        if (images.Count == 0)
            throw Refuse(ImageArchiveRefusal.NotAnImageArchive);
        if (images.Count > 1)
            throw Refuse(ImageArchiveRefusal.SeveralImages);
        if (named.Count == 0)
            throw Refuse(ImageArchiveRefusal.NoImageName);
        var tags = TagsOf(named.SelectMany(item => item.Names));

        var chosen = named[0].Descriptor;
        if (indexTypes.Contains(chosen.MediaType))
            chosen = SelectPlatform(scan, chosen);
        return ReadImage(scan, chosen, tags, sourceBytes);
    }

    // The entries of an OCI index, after the checks that an index and an image manifest list share. An index cannot name more
    // images than the archive has files, so a list that is longer is refused before one entry is read, and the loops that read
    // the entries have at most that many to go through.
    private JsonElement EntriesOf(JsonElement root, string[] mediaTypes, string? expectedMediaType = null)
    {
        if (root.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(root) || !IsSchemaTwo(root) ||
            !MediaTypeFits(root, mediaTypes, expectedMediaType) ||
            !root.TryGetProperty("manifests", out var list) || list.ValueKind != JsonValueKind.Array)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        if (list.GetArrayLength() > limits.MaxOuterMembers)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyMembers, detail: ScanBudget.Digits(limits.MaxOuterMembers));
        return list;
    }

    private static bool IsSchemaTwo(JsonElement root) =>
        root.TryGetProperty("schemaVersion", out var version) && version.ValueKind == JsonValueKind.Number &&
        version.TryGetInt32(out var number) && number == 2;

    // A document may name its own media type. When it does, the name must be one that fits what it is used as.
    private static bool MediaTypeFits(JsonElement root, string[] mediaTypes, string? expected)
    {
        if (!root.TryGetProperty("mediaType", out var value))
            return true;
        return value.ValueKind == JsonValueKind.String && Array.IndexOf(mediaTypes, value.GetString()) >= 0 &&
            (expected is null || value.GetString() == expected);
    }

    private static Descriptor ReadDescriptor(JsonElement element, int? layer = null)
    {
        var invalid = new ImageArchiveRefusedException(ImageArchiveRefusal.ManifestInvalid, layer);
        if (element.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(element))
            throw invalid;
        if (!TryString(element, "mediaType", out var mediaType) || !TryString(element, "digest", out var digest) ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || !ImageArchiveNames.IsHex64(digest.AsSpan(7)))
            throw invalid;
        if (!element.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number ||
            !size.TryGetInt64(out var bytes) || bytes < 0)
            throw invalid;
        return new(mediaType, digest[7..], bytes);
    }

    private static bool TryString(JsonElement obj, string name, out string value)
    {
        value = "";
        if (!obj.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
            return false;
        value = element.GetString()!;
        return true;
    }

    // The names of an image come from containerd's annotation first, and from the reference name of the OCI layout when
    // that is a full reference with a tag. A name with a digest and no tag, as for an untagged image, is no name.
    private static IReadOnlyList<string> NamesOf(JsonElement descriptor)
    {
        if (!descriptor.TryGetProperty("annotations", out var annotations) || annotations.ValueKind == JsonValueKind.Null)
            return [];
        if (annotations.ValueKind != JsonValueKind.Object || !HasUniqueNames(annotations))
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        if (annotations.TryGetProperty(containerdImageName, out var containerd))
        {
            if (containerd.ValueKind != JsonValueKind.String)
                throw Refuse(ImageArchiveRefusal.ManifestInvalid);
            var name = containerd.GetString()!;
            if (name.Contains('@'))
                return [];
            return IsTagReference(name) ? [name] : throw Refuse(ImageArchiveRefusal.InvalidTag);
        }
        if (annotations.TryGetProperty(refNameAnnotation, out var reference) && reference.ValueKind == JsonValueKind.String &&
            IsTagReference(reference.GetString()!))
            return [reference.GetString()!];
        return [];
    }

    // The tags of the names that an OCI layout gives its image. Test seam: the loop stops at the first name over the limit.
    internal string[] TagsOf(IEnumerable<string> names)
    {
        // The loop stops at the first name over the limit and does not go through the rest.
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            tags.Add(name);
            if (tags.Count > limits.MaxTags)
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyTags, detail: ScanBudget.Digits(limits.MaxTags));
        }
        if (tags.Count == 0)
            throw Refuse(ImageArchiveRefusal.NoImageName);
        return tags.ToArray();
    }

    // An index of platforms. Attestations do not count. One image is that image; several images give the one for this PC.
    private Descriptor SelectPlatform(ArchiveScan scan, Descriptor indexDescriptor)
    {
        var member = BlobFor(scan, indexDescriptor, null);
        using var document = Parse(member, ImageArchiveRefusal.ManifestInvalid);
        var candidates = PlatformCandidates(EntriesOf(document.RootElement, indexTypes, indexDescriptor.MediaType));
        if (candidates.Count == 0)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        if (candidates.Count == 1)
            return candidates[0].Descriptor;
        var mine = candidates.Where(item => IsThisPc(item.Platform)).ToList();
        if (mine.Count > 1)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        if (mine.Count == 1)
            return mine[0].Descriptor;
        var found = candidates.Select(item => item.Platform).Distinct().Order(StringComparer.Ordinal).Take(maxPlatformsListed);
        throw new ImageArchiveRefusedException(ImageArchiveRefusal.NoPlatformForThisPc, detail: string.Join(", ", found));
    }

    // The images of an index of platforms, each with its platform. An attestation is not one, and neither is anything that is
    // not an image manifest.
    private static List<(Descriptor Descriptor, string Platform)> PlatformCandidates(JsonElement entries)
    {
        var candidates = new List<(Descriptor Descriptor, string Platform)>();
        foreach (var entry in entries.EnumerateArray())
        {
            var descriptor = ReadDescriptor(entry);
            if (indexTypes.Contains(descriptor.MediaType))
                throw Refuse(ImageArchiveRefusal.UnsupportedLayout);
            // Something else than an image, such as a signature. It is not read.
            if (!manifestTypes.Contains(descriptor.MediaType))
                continue;
            var platform = PlatformOf(entry);
            if (platform == "unknown/unknown" || entry.TryGetProperty("annotations", out var annotations) &&
                annotations.ValueKind == JsonValueKind.Object && annotations.TryGetProperty(attestationAnnotation, out _))
                continue;
            candidates.Add((descriptor, platform));
        }
        return candidates;
    }

    // The scan stopped at a limit that all layers share. When the archive holds an index with images for several platforms,
    // the reason says so: the person picked one image, and the limit counted all of them. A document that cannot be read is
    // not the reason that the scan stopped, so the limit is told as it is.
    private ImageArchiveRefusedException TripReason(ArchiveScan scan, ImageArchiveRefusalInfo tripped)
    {
        try
        {
            if (scan.Find("manifest.json") is null && scan.Find("index.json") is { Kind: TarKind.Regular } index &&
                PlatformsInArchive(scan, index) > 1)
                return new(ImageArchiveRefusal.SeveralPlatformsTooLarge, tripped.Layer, tripped.Detail);
        }
        catch (ImageArchiveRefusedException)
        {
        }
        return new(tripped.Reason, tripped.Layer, tripped.Detail);
    }

    // How many platforms the first index of platforms of the archive has an image manifest for in the archive.
    private int PlatformsInArchive(ArchiveScan scan, OuterMember index)
    {
        using var indexDocument = Parse(index, ImageArchiveRefusal.ManifestInvalid);
        foreach (var entry in EntriesOf(indexDocument.RootElement, indexTypes).EnumerateArray())
        {
            var descriptor = ReadDescriptor(entry);
            if (!indexTypes.Contains(descriptor.MediaType) || scan.Find("blobs/sha256/" + descriptor.Hex) is not { Kind: TarKind.Regular } blob)
                continue;
            using var document = Parse(blob, ImageArchiveRefusal.ManifestInvalid);
            return PlatformCandidates(EntriesOf(document.RootElement, indexTypes, descriptor.MediaType))
                .Where(item => scan.Find("blobs/sha256/" + item.Descriptor.Hex) is not null)
                .Select(item => item.Platform)
                .Distinct()
                .Count();
        }
        return 0;
    }

    // "linux/arm64" or "linux/arm64/v8", or "unknown" when the entry says nothing about its platform.
    private static string PlatformOf(JsonElement entry)
    {
        if (!entry.TryGetProperty("platform", out var platform) || platform.ValueKind == JsonValueKind.Null)
            return "unknown";
        if (platform.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(platform) ||
            !TryString(platform, "os", out var system) || !IsToken(system, 16) ||
            !TryString(platform, "architecture", out var architecture) || !IsToken(architecture, 32))
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        var text = system + "/" + architecture;
        if (platform.TryGetProperty("variant", out var variant))
        {
            if (variant.ValueKind != JsonValueKind.String || !IsToken(variant.GetString()!, 16))
                throw Refuse(ImageArchiveRefusal.ManifestInvalid);
            text += "/" + variant.GetString();
        }
        return text;
    }

    private bool IsThisPc(string platform)
    {
        var own = ImagePlatform.For(host);
        // The default variant of 64-bit ARM is the same platform as no variant at all.
        return own is not null && (platform == own || own == "linux/arm64" && platform == "linux/arm64/v8");
    }

    private ImageArchivePlan ReadImage(ArchiveScan scan, Descriptor manifestDescriptor, IReadOnlyList<string> tags, long sourceBytes)
    {
        if (!manifestTypes.Contains(manifestDescriptor.MediaType))
            throw Refuse(ImageArchiveRefusal.UnsupportedLayout);
        var manifestMember = BlobFor(scan, manifestDescriptor, null);
        using var document = Parse(manifestMember, ImageArchiveRefusal.ManifestInvalid);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(root) || !IsSchemaTwo(root) ||
            !MediaTypeFits(root, manifestTypes, manifestDescriptor.MediaType) ||
            !root.TryGetProperty("config", out var configElement) ||
            !root.TryGetProperty("layers", out var layerList) || layerList.ValueKind != JsonValueKind.Array)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);

        var configDescriptor = ReadDescriptor(configElement);
        if (!configTypes.Contains(configDescriptor.MediaType))
            throw Refuse(ImageArchiveRefusal.UnsupportedLayout);
        if (layerList.GetArrayLength() == 0)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        if (layerList.GetArrayLength() > limits.MaxLayers)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyLayers, detail: ScanBudget.Digits(limits.MaxLayers));
        var layerDescriptors = new List<Descriptor>(layerList.GetArrayLength());
        foreach (var element in layerList.EnumerateArray())
        {
            var layerNumber = layerDescriptors.Count + 1;
            var descriptor = ReadDescriptor(element, layerNumber);
            if (!layerTypes.Contains(descriptor.MediaType))
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnsupportedLayout, layerNumber);
            // A layer with URLs is fetched from there, and is not in the archive.
            if (element.TryGetProperty("urls", out var urls) && urls.ValueKind == JsonValueKind.Array && urls.GetArrayLength() > 0)
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.ForeignLayer, layerNumber);
            layerDescriptors.Add(descriptor);
        }

        var configMember = BlobFor(scan, configDescriptor, null);
        var config = ReadConfig(configMember);
        var planned = new List<PlannedLayer>(layerDescriptors.Count);
        for (var i = 0; i < layerDescriptors.Count; i++)
        {
            var layerNumber = i + 1;
            var member = BlobFor(scan, layerDescriptors[i], layerNumber);
            planned.Add(PlanLayer(member, layerDescriptors[i].Hex, layerNumber));
        }
        return Build(scan, ImageArchiveFormat.OciLayout, config, configMember, tags, planned, sourceBytes);
    }

    // The blob that a descriptor names: a regular file with the size that the descriptor says and the hash that its name and
    // the descriptor say. A layer that is damaged was not hashed; the reason it is damaged is what is reported for it.
    private static OuterMember BlobFor(ArchiveScan scan, Descriptor descriptor, int? layer)
    {
        var member = scan.Find("blobs/sha256/" + descriptor.Hex) ??
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.MissingMember, layer);
        if (member.Kind != TarKind.Regular)
            throw LinkOrOther(member, layer);
        if (member.Size != descriptor.Size || member.StoredSha256 is { } hash && hash != descriptor.Hex)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.HashMismatch, layer);
        return member;
    }
}
