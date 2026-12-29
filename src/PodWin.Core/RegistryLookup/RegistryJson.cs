using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// Reads registry JSON defensively. A value that is missing or null reads as null; a value of the wrong type is a malformed
/// response, never a guess.
/// </summary>
internal static class RegistryJson
{
    public static RegistryLookupException Malformed() => new(RegistryFailure.Malformed);

    public static JsonDocument Parse(ReadOnlyMemory<byte> body)
    {
        try
        {
            return JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = RegistryHttp.MaximumJsonDepth });
        }
        catch (JsonException)
        {
            throw Malformed();
        }
    }

    public static JsonElement Root(JsonDocument document, JsonValueKind kind) =>
        document.RootElement.ValueKind == kind ? document.RootElement : throw Malformed();

    /// <summary>Whether the property is there and not null.</summary>
    public static bool TryGet(JsonElement owner, string name, out JsonElement value) =>
        owner.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;

    public static string? GetString(JsonElement owner, string name) =>
        TryGet(owner, name, out var value) ? Text(value) : null;

    public static string Text(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw Malformed();
        try
        {
            return value.GetString() ?? throw Malformed();
        }
        catch (InvalidOperationException)
        {
            // The text holds an invalid surrogate.
            throw Malformed();
        }
    }

    public static bool? GetBool(JsonElement owner, string name)
    {
        if (!TryGet(owner, name, out var value))
            return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Malformed()
        };
    }

    public static long? GetSize(JsonElement owner, string name)
    {
        if (!TryGet(owner, name, out var value))
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var size) || size < 0)
            throw Malformed();
        return size;
    }

    public static JsonElement? GetArray(JsonElement owner, string name)
    {
        if (!TryGet(owner, name, out var value))
            return null;
        return value.ValueKind == JsonValueKind.Array ? value : throw Malformed();
    }

    public static JsonElement? GetObject(JsonElement owner, string name)
    {
        if (!TryGet(owner, name, out var value))
            return null;
        return value.ValueKind == JsonValueKind.Object ? value : throw Malformed();
    }

    /// <summary>A time in ISO 8601, as Docker Hub reports it. No offset means UTC.</summary>
    public static DateTimeOffset? GetIsoTime(JsonElement owner, string name)
    {
        if (GetString(owner, name) is not { } text)
            return null;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            ? time
            : throw Malformed();
    }

    /// <summary>A time in seconds since 1970, as Quay.io reports it.</summary>
    public static DateTimeOffset? GetUnixTime(JsonElement owner, string name)
    {
        if (!TryGet(owner, name, out var value))
            return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var seconds) ||
            seconds is < 0 or > 253402300799)
            throw Malformed();
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    /// <summary>A digest that the registry gives, or null when it is not a well-formed SHA-256 digest.</summary>
    public static string? Digest(string? value) => RegistryGrammar.IsDigest(value) ? value : null;

    /// <summary>
    /// The images of an OCI image index or a Docker manifest list. An entry without a platform, or with the unknown
    /// platform of an attestation, is not an image to run. Sizes in an index are sizes of manifests, not of images, so none is
    /// taken from it.
    /// </summary>
    public static ImmutableArray<RegistryPlatform> IndexPlatforms(JsonElement index)
    {
        if (GetArray(index, "manifests") is not { } manifests)
            return [];
        var platforms = ImmutableArray.CreateBuilder<RegistryPlatform>();
        foreach (var entry in manifests.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw Malformed();
            if (GetObject(entry, "platform") is not { } platform)
                continue;
            AddPlatform(platforms, GetString(platform, "os"), GetString(platform, "architecture"), GetString(platform, "variant"), null,
                Digest(GetString(entry, "digest")));
        }
        return platforms.ToImmutable();
    }

    /// <summary>Adds an image unless its names are unknown or not well formed, or it is there already.</summary>
    public static void AddPlatform(
        ImmutableArray<RegistryPlatform>.Builder platforms, string? os, string? architecture, string? variant, long? size,
        string? digest = null)
    {
        if (os is null or "unknown" || architecture is null or "unknown" ||
            !RegistryGrammar.IsPlatformName(os) || !RegistryGrammar.IsPlatformName(architecture) ||
            (variant is not null && !RegistryGrammar.IsPlatformName(variant)))
            return;
        var platform = new RegistryPlatform(os, architecture, variant, size) { Digest = digest };
        if (!platforms.Any(existing => existing.Name == platform.Name))
            platforms.Add(platform);
    }
}
