using System.Collections.Immutable;

namespace PodWin.Core.RegistryLookup;

/// <summary>What a registry lookup can do. A call for something that it cannot do throws <see cref="NotSupportedException"/>.</summary>
/// <param name="CanSearch">Whether repositories can be found by name.</param>
/// <param name="CanFilterTags">
/// Whether a tag list can be narrowed by the text of a tag name. A registry that cannot do it still lists tags page by page,
/// and people look up an exact tag.
/// </param>
/// <param name="CanReadDigest">
/// Whether the images behind an earlier digest of a repository can be read without using up a pull.
/// </param>
public readonly record struct RegistryCapabilities(bool CanSearch, bool CanFilterTags, bool CanReadDigest = false);

/// <summary>At most <see cref="RegistryLookups.MaximumResults"/> items. <see cref="HasMore"/> says the registry has more.</summary>
public sealed record RegistryPage<T>(ImmutableArray<T> Items, bool HasMore);

/// <summary>A repository as its registry names it, for example <c>dotnet/aspnet</c>. The description is shown as text only.</summary>
public sealed record RegistryRepositoryResult(string Name, string? Description);

/// <summary>One image of a tag. A value that the registry does not give is null.</summary>
public sealed record RegistryPlatform(string Os, string Architecture, string? Variant, long? CompressedSize)
{
    /// <summary>The digest of this one image, where the registry gives it. The digest of its tag is another one.</summary>
    public string? Digest { get; init; }

    public string Name => Variant is null ? $"{Os}/{Architecture}" : $"{Os}/{Architecture}/{Variant}";

    /// <summary>Whether the image runs on this PC. Any ARM64 variant counts as ARM64.</summary>
    public bool Runs(RuntimeArchitecture host) =>
        ImagePlatform.For(host) is { } platform && $"{Os}/{Architecture}" == platform;
}

/// <summary>
/// What a registry says about a tag. Every value that the registry does not give is null or empty; none is guessed or
/// worked out from another value. <see cref="Digest"/> is what the tag resolves to, and a tag can move.
/// </summary>
public sealed record RegistryTagResult(
    string Name,
    string? Digest,
    ImmutableArray<RegistryPlatform> Platforms,
    long? CompressedSize,
    DateTimeOffset? LastUpdated)
{
    /// <summary>Unknown while the registry reports no platform for the tag.</summary>
    public ArchitectureSupport SupportFor(RuntimeArchitecture host)
    {
        if (ImagePlatform.For(host) is null || Platforms.IsDefaultOrEmpty)
            return ArchitectureSupport.Unknown;
        return Platforms.Any(platform => platform.Runs(host)) ? ArchitectureSupport.Supported : ArchitectureSupport.NotSupported;
    }
}

/// <summary>What Docker Hub reports about the anonymous pulls of this PC's address. A value it does not report is null.</summary>
public sealed record DockerHubPullAllowance(int? Limit, int? Remaining, TimeSpan? Window);
