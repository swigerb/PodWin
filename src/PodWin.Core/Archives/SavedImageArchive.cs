using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text.Json;

namespace PodWin.Core.Archives;

// The qualified Docker-save subset has three flat members. Never turn a tar or JSON name into a host path.
internal static class SavedImageArchive
{
    private const int blockSize = 512;
    private static readonly JsonDocumentOptions jsonOptions = new() { AllowDuplicateProperties = false, MaxDepth = 32 };

    internal static async Task<bool> IsSupportedAsync(Stream archive, CancellationToken token)
    {
        byte[]? manifest = null, config = null;
        string? configName = null, layerId = null;
        foreach (var entry in Entries(archive, 3, token))
        {
            if (entry.EntryType != TarEntryType.RegularFile || entry.DataStream is not { } data || entry.Length <= 0)
                return false;
            if (entry.Name == "manifest.json" && manifest is null && entry.Length <= 64 * 1024)
            {
                manifest = new byte[entry.Length];
                data.ReadExactly(manifest);
            }
            else if (entry.Name.StartsWith("sha256:", StringComparison.Ordinal) && config is null &&
                entry.Length <= 1024 * 1024)
            {
                config = new byte[entry.Length];
                data.ReadExactly(config);
                configName = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(config));
                if (entry.Name != configName)
                    return false;
            }
            else if (entry.Name.EndsWith(".tar", StringComparison.Ordinal) && layerId is null)
            {
                if (!IsPlainLayer(data, token))
                    return false;
                data.Position = 0;
                layerId = Convert.ToHexStringLower(await SHA256.HashDataAsync(data, token).ConfigureAwait(false));
                if (entry.Name != layerId + ".tar")
                    return false;
            }
            else
                return false;
        }
        token.ThrowIfCancellationRequested();
        if (manifest is null || config is null || configName is null || layerId is null)
            return false;

        using var index = JsonDocument.Parse(manifest, jsonOptions);
        using var image = JsonDocument.Parse(config, jsonOptions);
        var root = image.RootElement;
        if (index.RootElement.ValueKind != JsonValueKind.Array || index.RootElement.GetArrayLength() != 1 ||
            root.ValueKind != JsonValueKind.Object || !HasUniqueNames(root) || !HasString(root, "os", "linux") ||
            !HasString(root, "architecture", "amd64") || !root.TryGetProperty("rootfs", out var fs) ||
            fs.ValueKind != JsonValueKind.Object || fs.GetPropertyCount() != 2 || !HasString(fs, "type", "layers") ||
            SingleString(fs, "diff_ids") != "sha256:" + layerId)
            return false;

        var item = index.RootElement[0];
        return item.ValueKind == JsonValueKind.Object && item.GetPropertyCount() == 3 &&
            HasString(item, "Config", configName) && SingleString(item, "Layers") == layerId + ".tar" &&
            SingleString(item, "RepoTags") is { } tag && ImageReferenceValidator.IsValid(tag) &&
            !tag.Contains('@') && tag.LastIndexOf(':') > tag.LastIndexOf('/');
    }

    // An importer with case-insensitive field binding must see the same platform and layer list.
    private static bool HasUniqueNames(JsonElement obj)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return obj.EnumerateObject().All(property => names.Add(property.Name));
    }

    private static bool HasString(JsonElement obj, string name, string expected) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.ValueEquals(expected);

    private static string? SingleString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array &&
        array.GetArrayLength() == 1 && array[0].ValueKind == JsonValueKind.String ? array[0].GetString() : null;

    private static bool IsPlainLayer(Stream layer, CancellationToken token)
    {
        var hasFile = false;
        foreach (var member in Entries(layer, 32_768, token))
        {
            var name = member.EntryType == TarEntryType.Directory ? member.Name.TrimEnd('/') : member.Name;
            if (name.Contains('\\') || name.Contains(':') || name.Split('/').Any(part => part is "" or "." or ".."))
                return false;
            hasFile |= member.EntryType == TarEntryType.RegularFile;
        }
        return hasFile;
    }

    private static IEnumerable<TarEntry> Entries(Stream tar, int limit, CancellationToken token)
    {
        if (!tar.CanSeek || tar.Length % blockSize != 0)
            throw new InvalidDataException();
        using var reader = new TarReader(tar, leaveOpen: true);
        var header = new byte[blockSize];
        long offset = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (tar.Length - offset < 2 * blockSize)
                throw new InvalidDataException();
            tar.Position = offset;
            tar.ReadExactly(header);
            if (!header.AsSpan().ContainsAnyExcept((byte)0))
            {
                if (tar.Length - offset > 20 * blockSize)
                    throw new InvalidDataException();
                while (tar.Position < tar.Length)
                {
                    tar.ReadExactly(header);
                    if (header.AsSpan().ContainsAnyExcept((byte)0))
                        throw new InvalidDataException();
                }
                yield break;
            }

            // Reject extension records before TarReader can consume variable-size PAX or GNU metadata.
            if (--limit < 0 || header[156] is not ((byte)'0' or (byte)'5') ||
                !header.AsSpan(257, 6).SequenceEqual("ustar\0"u8) || !header.AsSpan(263, 2).SequenceEqual("00"u8))
                throw new InvalidDataException();
            tar.Position = offset;
            if (reader.GetNextEntry() is not UstarTarEntry entry || entry.Length is < 0 or >= 8L * 1024 * 1024 * 1024 ||
                entry.Length > tar.Length - offset - blockSize || entry.LinkName.Length != 0)
                throw new InvalidDataException();
            header.AsSpan(148, 8).Fill((byte)' ');
            if (entry.Checksum != header.Sum(value => (int)value))
                throw new InvalidDataException();
            offset += blockSize + (entry.Length + blockSize - 1) / blockSize * blockSize;
            yield return entry;
        }
    }
}
