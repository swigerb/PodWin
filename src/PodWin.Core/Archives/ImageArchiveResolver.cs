using System.Text.Json;

namespace PodWin.Core.Archives;

/// <summary>Everything the second pass needs to write the private archive.</summary>
internal sealed class ImageArchivePlan
{
    public required ImageArchiveFacts Facts { get; init; }

    /// <summary>The exact bytes of the image config. They are copied unchanged.</summary>
    public required byte[] ConfigBytes { get; init; }

    public required string ConfigSha256 { get; init; }

    /// <summary>The layers in image order. A layer can appear more than once.</summary>
    public required IReadOnlyList<PlannedLayer> Layers { get; init; }
}

/// <param name="DiffId">The hash of the unpacked layer, 64 hex digits.</param>
/// <param name="SourceIndex">The number of the member of the outer archive that holds the layer, 0 for the first.</param>
internal sealed record PlannedLayer(
    string DiffId, long UnpackedBytes, int SourceIndex, string SourceName, long SourceSize, StoredCompression Compression);

/// <summary>
/// Reads what the first pass found and decides what image the archive holds. It accepts only one image, with a name,
/// for Linux, whose layers are all in the archive and match the hashes that the image config lists.
/// </summary>
internal sealed partial class ImageArchiveResolver(ImageArchiveLimits limits, RuntimeArchitecture host)
{
    /// <summary>The names that one layout of a <c>manifest.json</c> uses: the config decides which layout it is.</summary>
    private sealed record Layout(ImageArchiveFormat Format, NameForm[] Config, NameForm[] Layers);

    private static readonly Layout[] layouts =
    [
        new(ImageArchiveFormat.Flat, [NameForm.PrefixedHash, NameForm.BareHash, NameForm.ConfigJson],
            [NameForm.HashTar, NameForm.HashTarGz, NameForm.HashTarZst]),
        new(ImageArchiveFormat.DockerBlobs, [NameForm.BlobPath], [NameForm.BlobPath]),
        new(ImageArchiveFormat.DockerLegacy, [NameForm.HashJson], [NameForm.LegacyLayer, NameForm.HashTar])
    ];

    private readonly JsonDocumentOptions jsonOptions = new()
    {
        AllowDuplicateProperties = false,
        MaxDepth = limits.MaxJsonDepth
    };

    // A manifest.json is what the loader of Docker reads, and so it decides, also when an OCI index is next to it.
    public ImageArchivePlan Resolve(ArchiveScan scan, long sourceBytes)
    {
        if (scan.Tripped is { } tripped)
            throw TripReason(scan, tripped);
        if (scan.Find("manifest.json") is { } manifest)
            return ResolveManifestJson(scan, manifest, sourceBytes);
        if (scan.Find("oci-layout") is { } layout && scan.Find("index.json") is { } index)
            return ResolveOciLayout(scan, layout, index, sourceBytes);
        throw Refuse(scan.LooksLikeRootFilesystem ? ImageArchiveRefusal.RootFilesystemExport : ImageArchiveRefusal.NotAnImageArchive);
    }

    // The outer archive of an image holds regular files and folders, and links only where a layout allows them.
    private static void RejectDevices(ArchiveScan scan)
    {
        foreach (var member in scan.Members)
        {
            if (member.Kind is TarKind.CharDevice or TarKind.BlockDevice or TarKind.Fifo)
                throw Refuse(ImageArchiveRefusal.UnsupportedMemberType);
        }
    }

    private ImageArchivePlan ResolveManifestJson(ArchiveScan scan, OuterMember manifest, long sourceBytes)
    {
        RejectDevices(scan);
        RequireRegularFile(manifest);
        using var document = Parse(manifest, ImageArchiveRefusal.ManifestInvalid);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        if (root.GetArrayLength() > 1)
            throw Refuse(ImageArchiveRefusal.SeveralImages);
        var item = root[0];
        if (item.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(item))
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);

        var configPath = RequiredString(item, "Config", ImageArchiveRefusal.ManifestInvalid);
        var layerPaths = RequiredLayerList(item, "Layers", ImageArchiveRefusal.ManifestInvalid);
        if (layerPaths.Count == 0)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        RejectLayersFromUrls(item);
        var tags = ReadRepoTags(item);

        var layout = LayoutOf(configPath);
        var configMember = FindNamed(scan, configPath, layout.Config, out _, out var configHex, layer: null);
        RequireRegularFile(configMember);
        if (configHex.Length != 0 && configMember.StoredSha256 != configHex)
            throw Refuse(ImageArchiveRefusal.HashMismatch);
        var config = ReadConfig(configMember);

        var planned = new List<PlannedLayer>(layerPaths.Count);
        for (var i = 0; i < layerPaths.Count; i++)
        {
            var layerNumber = i + 1;
            var member = FindNamed(scan, layerPaths[i], layout.Layers, out var form, out var hex, layerNumber);
            if (member.Kind is TarKind.Symlink or TarKind.Hardlink && form == NameForm.LegacyLayer)
                member = FollowLayerLink(scan, member, layerNumber);
            else if (member.Kind != TarKind.Regular)
                throw LinkOrOther(member, layerNumber);
            planned.Add(PlanLayer(member, hex, layerNumber));
        }

        return Build(scan, layout.Format, config, configMember, tags, planned, sourceBytes);
    }

    // Docker before version 25 saves a layer that it saved already as a link to the layer file of the other folder.
    // The link must point, in one step, to a regular layer file of this archive.
    private static OuterMember FollowLayerLink(ArchiveScan scan, OuterMember link, int layerNumber)
    {
        if (LinkTarget(link) is { } name && scan.Find(name) is { Kind: TarKind.Regular } target &&
            ImageArchiveNames.Classify(name, out _) is NameForm.LegacyLayer or NameForm.HashTar)
            return target;
        throw new ImageArchiveRefusedException(ImageArchiveRefusal.LinkOutsideArchive, layerNumber);
    }

    // The member that a link names, as an archive path, or null when the link leaves the archive or is not plain.
    private static string? LinkTarget(OuterMember link)
    {
        var text = link.LinkName;
        if (string.IsNullOrEmpty(text) || text.Length > 4096 || text[0] == '/')
            return null;
        foreach (var character in text)
        {
            if (character < ' ' || character == '\u007f' || character == '\\' || character == ':')
                return null;
        }

        // A symbolic link is relative to its own folder, a hard link to the root of the archive.
        var parts = new List<string>();
        if (link.Kind == TarKind.Symlink && link.Name.LastIndexOf('/') is var slash and >= 0)
            parts.AddRange(link.Name[..slash].Split('/'));
        foreach (var part in text.Split('/'))
        {
            switch (part)
            {
                case "":
                    return null;
                case ".":
                    break;
                case "..":
                    if (parts.Count == 0)
                        return null;
                    parts.RemoveAt(parts.Count - 1);
                    break;
                default:
                    parts.Add(part);
                    break;
            }
        }
        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    // The config names the layout. A name that no layout uses is not an image that PodWin can read.
    private static Layout LayoutOf(string configPath)
    {
        if (!ImageArchiveScanner.IsSafeOuterName(configPath, directory: false))
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnsafeName);
        var form = ImageArchiveNames.Classify(configPath, out _);
        return layouts.FirstOrDefault(layout => Array.IndexOf(layout.Config, form) >= 0) ??
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnsupportedLayout);
    }

    private ImageArchivePlan Build(
        ArchiveScan scan, ImageArchiveFormat format, ImageConfig config, OuterMember configMember, IReadOnlyList<string> tags,
        List<PlannedLayer> layers, long sourceBytes)
    {
        if (config.DiffIds.Count != layers.Count)
            throw Refuse(ImageArchiveRefusal.LayerCountMismatch);
        long unpacked = 0;
        for (var i = 0; i < layers.Count; i++)
        {
            if (config.DiffIds[i] != layers[i].DiffId)
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.DiffIdMismatch, i + 1);
            unpacked += layers[i].UnpackedBytes;
            if (unpacked > limits.MaxUnpackedBytes)
                throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnpackedTooLarge, detail: ScanBudget.Digits(limits.MaxUnpackedBytes));
        }

        var compression = ImageArchiveCompression.None;
        if (scan.OuterGzip)
            compression |= ImageArchiveCompression.Archive;
        if (layers.Any(layer => layer.Compression == StoredCompression.Gzip))
            compression |= ImageArchiveCompression.Layers;
        var facts = new ImageArchiveFacts(
            format, compression, tags, "linux", config.Architecture, config.Variant, ThisPc(config.Architecture),
            layers.Count, unpacked, sourceBytes);
        return new()
        {
            Facts = facts,
            ConfigBytes = configMember.Json!,
            ConfigSha256 = configMember.StoredSha256!,
            Layers = layers
        };
    }

    private static PlannedLayer PlanLayer(OuterMember member, string hex, int layerNumber)
    {
        if (member.Layer is not { } layer)
        {
            if (member.LayerFailure is { } failure)
                throw new ImageArchiveRefusedException(failure.Reason, layerNumber, failure.Detail);
            if (member.Compression is StoredCompression.Zstd or StoredCompression.Bzip2 or StoredCompression.Xz)
                throw ImageArchiveInput.Unsupported(member.Compression, layerNumber);
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.NotAnArchive, layerNumber);
        }
        if (hex.Length != 0 && member.StoredSha256 != hex)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.HashMismatch, layerNumber);
        return new(layer.DiffId, layer.UnpackedBytes, member.Index, member.Name, member.Size, layer.Compression);
    }

    private static OuterMember FindNamed(
        ArchiveScan scan, string path, NameForm[] allowed, out NameForm form, out string hex, int? layer)
    {
        if (!ImageArchiveScanner.IsSafeOuterName(path, directory: false))
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnsafeName, layer);
        form = ImageArchiveNames.Classify(path, out hex);
        if (Array.IndexOf(allowed, form) < 0)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.UnsupportedLayout, layer);
        return scan.Find(path) ?? throw new ImageArchiveRefusedException(ImageArchiveRefusal.MissingMember, layer);
    }

    private static void RequireRegularFile(OuterMember member)
    {
        if (member.Kind != TarKind.Regular)
            throw LinkOrOther(member, null);
    }

    private static ImageArchiveRefusedException LinkOrOther(OuterMember member, int? layer) =>
        new(member.Kind is TarKind.Symlink or TarKind.Hardlink
            ? ImageArchiveRefusal.LinkNotAllowed
            : ImageArchiveRefusal.UnsupportedMemberType, layer);

    private ImageConfig ReadConfig(OuterMember member)
    {
        using var document = Parse(member, ImageArchiveRefusal.ConfigInvalid);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !HasUniqueAsciiNames(root))
            throw Refuse(ImageArchiveRefusal.ConfigInvalid);
        var system = RequiredString(root, "os", ImageArchiveRefusal.ConfigInvalid);
        var architecture = RequiredString(root, "architecture", ImageArchiveRefusal.ConfigInvalid);
        if (!IsToken(architecture, 32))
            throw Refuse(ImageArchiveRefusal.ConfigInvalid);
        string? variant = null;
        if (root.TryGetProperty("variant", out var variantElement))
        {
            if (variantElement.ValueKind != JsonValueKind.String)
                throw Refuse(ImageArchiveRefusal.ConfigInvalid);
            variant = variantElement.GetString();
            if (!string.IsNullOrEmpty(variant) && !IsToken(variant, 16))
                throw Refuse(ImageArchiveRefusal.ConfigInvalid);
            if (string.IsNullOrEmpty(variant))
                variant = null;
        }
        if (!root.TryGetProperty("rootfs", out var rootfs) || rootfs.ValueKind != JsonValueKind.Object ||
            !HasUniqueAsciiNames(rootfs) || RequiredString(rootfs, "type", ImageArchiveRefusal.ConfigInvalid) != "layers")
            throw Refuse(ImageArchiveRefusal.ConfigInvalid);
        var diffIds = new List<string>();
        foreach (var text in RequiredLayerList(rootfs, "diff_ids", ImageArchiveRefusal.ConfigInvalid))
        {
            if (!text.StartsWith("sha256:", StringComparison.Ordinal) || !ImageArchiveNames.IsHex64(text.AsSpan(7)))
                throw Refuse(ImageArchiveRefusal.ConfigInvalid);
            diffIds.Add(text[7..]);
        }
        if (diffIds.Count == 0)
            throw Refuse(ImageArchiveRefusal.ConfigInvalid);
        if (system == "windows")
            throw Refuse(ImageArchiveRefusal.WindowsImage);
        if (system != "linux")
            throw Refuse(ImageArchiveRefusal.UnsupportedSystem);
        return new(architecture, variant, diffIds);
    }

    private string[] ReadRepoTags(JsonElement item)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        if (item.TryGetProperty("RepoTags", out var list) && list.ValueKind != JsonValueKind.Null)
        {
            if (list.ValueKind != JsonValueKind.Array)
                throw Refuse(ImageArchiveRefusal.ManifestInvalid);
            foreach (var element in list.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String)
                    throw Refuse(ImageArchiveRefusal.ManifestInvalid);
                var tag = element.GetString()!;
                if (!IsTagReference(tag))
                    throw Refuse(ImageArchiveRefusal.InvalidTag);
                tags.Add(tag);
                // A list may repeat a tag, so its length says nothing about how many tags there are. The set does, and the loop
                // stops at the first one over the limit and does not check or keep the rest.
                if (tags.Count > limits.MaxTags)
                    throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyTags, detail: ScanBudget.Digits(limits.MaxTags));
            }
        }
        if (tags.Count == 0)
            throw Refuse(ImageArchiveRefusal.NoImageName);
        return tags.ToArray();
    }

    // A layer with a list of URLs is fetched from there. It is not in the archive.
    private static void RejectLayersFromUrls(JsonElement item)
    {
        if (!item.TryGetProperty("LayerSources", out var sources) || sources.ValueKind == JsonValueKind.Null)
            return;
        if (sources.ValueKind != JsonValueKind.Object)
            throw Refuse(ImageArchiveRefusal.ManifestInvalid);
        foreach (var source in sources.EnumerateObject())
        {
            if (source.Value.ValueKind == JsonValueKind.Object && source.Value.TryGetProperty("urls", out var urls) &&
                urls.ValueKind == JsonValueKind.Array && urls.GetArrayLength() > 0)
                throw Refuse(ImageArchiveRefusal.ForeignLayer);
        }
    }

    internal static bool IsTagReference(string value) =>
        ImageReferenceValidator.IsValid(value) && !value.Contains('@') && value.LastIndexOf(':') > value.LastIndexOf('/');

    private ArchitectureSupport ThisPc(string architecture) =>
        ImagePlatform.For(host) is not { } platform
            ? ArchitectureSupport.Unknown
            : platform == "linux/" + architecture ? ArchitectureSupport.Supported : ArchitectureSupport.NotSupported;

    private JsonDocument Parse(OuterMember member, ImageArchiveRefusal invalid)
    {
        if (member.Json is not { } json)
            throw Refuse(member.JsonSkipped || member.Size > limits.MaxJsonBytes ? ImageArchiveRefusal.JsonTooLarge : invalid);
        JsonDocument document;
        try { document = JsonDocument.Parse(json, jsonOptions); }
        catch (JsonException) { throw Refuse(invalid); }
        if (!CanReadEveryString(document.RootElement))
        {
            document.Dispose();
            throw Refuse(invalid);
        }
        return document;
    }

    // The parser turns a string into UTF-16 only when it is asked for one, and then it throws for bytes that are not UTF-8 and
    // for a lone surrogate. Asking for every name and string once, here, keeps that exception out of the rest of the reader.
    private static bool CanReadEveryString(JsonElement element)
    {
        try
        {
            Touch(element);
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    private static void Touch(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                _ = element.GetString();
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    Touch(item);
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    _ = property.Name;
                    Touch(property.Value);
                }
                break;
        }
    }

    // A reader that matches names without regard to case must see the same value as PodWin does. Go also folds U+017F (the long
    // s) to s and U+212A (the Kelvin sign) to k, which the comparison here does not, so "diff_idſ" is "diff_ids" for Docker and
    // another name for PodWin. A name that PodWin reads from an object therefore may not have a character outside ASCII.
    private static bool HasUniqueAsciiNames(JsonElement obj)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return obj.EnumerateObject().All(property => System.Text.Ascii.IsValid(property.Name) && names.Add(property.Name));
    }

    // The names of a map, such as the annotations of a descriptor. Go reads a map by the exact name, so only a repeat that
    // differs by case is refused.
    private static bool HasUniqueNames(JsonElement obj)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return obj.EnumerateObject().All(property => names.Add(property.Name));
    }

    private static string RequiredString(JsonElement obj, string name, ImageArchiveRefusal invalid) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw Refuse(invalid);

    // The names of the layers in one list, as the manifest.json and the config of an image list them. The parser knows how long an
    // array is before it reads one element of it, so a list over the limit is refused without one name being read or kept.
    private List<string> RequiredLayerList(JsonElement obj, string name, ImageArchiveRefusal invalid)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            throw Refuse(invalid);
        if (value.GetArrayLength() > limits.MaxLayers)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.TooManyLayers, detail: ScanBudget.Digits(limits.MaxLayers));
        var result = new List<string>(value.GetArrayLength());
        foreach (var element in value.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
                throw Refuse(invalid);
            result.Add(element.GetString()!);
        }
        return result;
    }

    private static bool IsToken(string value, int maxLength) =>
        value.Length is > 0 && value.Length <= maxLength &&
        value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9');

    private static ImageArchiveRefusedException Refuse(ImageArchiveRefusal reason) => new(reason);

    private sealed record ImageConfig(string Architecture, string? Variant, IReadOnlyList<string> DiffIds);
}
