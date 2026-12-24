namespace PodWin.Core.Archives;

/// <summary>The shapes of file names that the layouts of image archives use.</summary>
internal enum NameForm
{
    None,

    /// <summary><c>sha256:</c> and 64 hex digits.</summary>
    PrefixedHash,

    /// <summary>64 hex digits.</summary>
    BareHash,

    /// <summary>64 hex digits and <c>.json</c>.</summary>
    HashJson,

    /// <summary><c>blobs/sha256/</c> and 64 hex digits.</summary>
    BlobPath,

    /// <summary>64 hex digits, a slash and <c>layer.tar</c>.</summary>
    LegacyLayer,

    /// <summary>64 hex digits and <c>.tar</c>.</summary>
    HashTar,

    /// <summary>64 hex digits and <c>.tar.gz</c>.</summary>
    HashTarGz,

    /// <summary>64 hex digits and <c>.tar.zst</c>. PodWin does not read zstd, but it names the reason.</summary>
    HashTarZst,

    /// <summary>The name <c>config.json</c>, which Jib gives to the config. It has no hash to check.</summary>
    ConfigJson
}

internal static class ImageArchiveNames
{
    private const string blobPrefix = "blobs/sha256/";

    public static bool IsHex64(ReadOnlySpan<char> value)
    {
        if (value.Length != 64)
            return false;
        foreach (var character in value)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
                return false;
        }
        return true;
    }

    public static bool IsPrefixedHash(string name) =>
        name.Length == 71 && name.StartsWith("sha256:", StringComparison.Ordinal) && IsHex64(name.AsSpan(7));

    /// <summary>
    /// Tells which layout a name belongs to. <paramref name="hex"/> is the hash of the bytes that the name claims, and is
    /// empty when the name has none: the folder of a legacy layer is an ID of the old format, not a hash of its content.
    /// </summary>
    public static NameForm Classify(string name, out string hex)
    {
        hex = "";
        if (IsPrefixedHash(name))
        {
            hex = name[7..];
            return NameForm.PrefixedHash;
        }
        if (name.StartsWith(blobPrefix, StringComparison.Ordinal) && IsHex64(name.AsSpan(blobPrefix.Length)))
        {
            hex = name[blobPrefix.Length..];
            return NameForm.BlobPath;
        }
        if (name == "config.json")
            return NameForm.ConfigJson;
        if (name.Length >= 64 && IsHex64(name.AsSpan(0, 64)))
        {
            var rest = name.AsSpan(64);
            var form = rest switch
            {
                "" => NameForm.BareHash,
                ".json" => NameForm.HashJson,
                ".tar" => NameForm.HashTar,
                ".tar.gz" => NameForm.HashTarGz,
                ".tar.zst" => NameForm.HashTarZst,
                "/layer.tar" => NameForm.LegacyLayer,
                _ => NameForm.None
            };
            if (form is not (NameForm.None or NameForm.LegacyLayer))
                hex = name[..64];
            return form;
        }
        return NameForm.None;
    }

    /// <summary>A member whose name makes it worth reading as a layer, before any manifest says which members are layers.</summary>
    public static bool IsLayerCandidate(string name) =>
        Classify(name, out _) is NameForm.HashTar or NameForm.HashTarGz or NameForm.HashTarZst or NameForm.BlobPath or NameForm.LegacyLayer;
}
