using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core.Catalog;

public sealed record SafeStartersCatalog(
    string SchemaVersion,
    string CatalogRevision,
    ImmutableArray<StarterCategory> Categories,
    ImmutableArray<StarterImageItem> Items);

public sealed record StarterCategory(
    string Id,
    string LabelKey,
    string DefaultLabel);

public sealed record StarterImageItem(
    string Id,
    string DisplayName,
    string CategoryId,
    string Registry,
    string Repository,
    string DefaultTag,
    string PullReference,
    StarterTrustBadge TrustBadge,
    string Publisher,
    string Summary,
    ImmutableArray<string> Architectures,
    StarterLaunchKind LaunchKind,
    bool SandboxFriendly,
    StarterRunPreset RunPreset);

public sealed record StarterRunPreset(
    string DefaultContainerName,
    ImmutableArray<string> Args,
    ImmutableArray<StarterPortPreset> Ports,
    ImmutableArray<StarterEnvPreset> Environment,
    ImmutableArray<StarterMountPreset> Mounts);

public sealed record StarterPortPreset(
    int ContainerPort,
    int SuggestedHostPort,
    string Protocol,
    string Label,
    string? BrowserScheme = null);

/// <summary>
/// One environment variable of a preset. A secret never has a default value. An entry that carries a license has a
/// blank default, so PodWin never accepts a license for the person: the person chooses to accept it and
/// <see cref="AcceptedValue"/> is what the variable then holds.
/// </summary>
public sealed record StarterEnvPreset(
    string Name,
    string DefaultValue,
    bool Required,
    bool IsSecret,
    string Description,
    string? LicenseUrl = null,
    string? AcceptedValue = null);

/// <param name="Writable">The image keeps its data in this folder and can't run without changing it, for example a database.</param>
public sealed record StarterMountPreset(
    string ContainerPath,
    string Purpose,
    bool Writable = false);

/// <summary>Who stands behind the image, in the words the picker shows next to it.</summary>
[JsonConverter(typeof(StarterTrustBadgeConverter))]
public enum StarterTrustBadge
{
    /// <summary>Published by Microsoft on Microsoft Artifact Registry.</summary>
    MicrosoftOfficial,
    /// <summary>A Docker Official Image under <c>docker.io/library/</c>.</summary>
    DockerOfficial,
    /// <summary>An open-source image in the Docker-Sponsored Open Source program.</summary>
    DockerSponsored,
    /// <summary>Published by the named organization; the registry documents no endorsement program.</summary>
    Publisher
}

/// <summary>
/// What a starter does when PodWin runs it as it is. PodWin's Run has no terminal and no way to provide files or code
/// first.
/// </summary>
[JsonConverter(typeof(StarterLaunchKindConverter))]
public enum StarterLaunchKind
{
    /// <summary>Keeps running with the preset as it is.</summary>
    Service,
    /// <summary>Its default command is a shell or an interactive session, so it exits at once without a terminal.</summary>
    Shell,
    /// <summary>Has nothing to run until the person provides files or code.</summary>
    PullOnly
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(SafeStartersCatalog))]
internal sealed partial class SafeStartersJsonContext : JsonSerializerContext;

/// <summary>Reads exactly the names of the schema: no other letter case and no numbers.</summary>
internal abstract class StarterEnumConverter<T>(params (string Name, T Value)[] names) : JsonConverter<T>
    where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException();
        foreach (var (name, value) in names)
            if (reader.ValueTextEquals(name))
                return value;
        throw new JsonException();
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        foreach (var (name, candidate) in names)
        {
            if (EqualityComparer<T>.Default.Equals(candidate, value))
            {
                writer.WriteStringValue(name);
                return;
            }
        }
        throw new JsonException();
    }
}

internal sealed class StarterTrustBadgeConverter() : StarterEnumConverter<StarterTrustBadge>(
    ("microsoft-official", StarterTrustBadge.MicrosoftOfficial),
    ("docker-official", StarterTrustBadge.DockerOfficial),
    ("docker-sponsored", StarterTrustBadge.DockerSponsored),
    ("publisher", StarterTrustBadge.Publisher));

internal sealed class StarterLaunchKindConverter() : StarterEnumConverter<StarterLaunchKind>(
    ("service", StarterLaunchKind.Service),
    ("shell", StarterLaunchKind.Shell),
    ("pull-only", StarterLaunchKind.PullOnly));
