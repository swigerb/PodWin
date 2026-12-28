using System.Collections.Immutable;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// Reads public registry metadata. Every call is one explicit action by the person; nothing here runs on its own. A call
/// either returns what the registry said or throws <see cref="RegistryLookupException"/>.
/// </summary>
public interface IRegistryLookup
{
    RegistryCapabilities Capabilities { get; }

    /// <summary>Finds repositories by name. Throws <see cref="NotSupportedException"/> when <see cref="Capabilities"/> says no.</summary>
    /// <param name="page">1 for the first page. A page holds at most <see cref="RegistryLookups.MaximumResults"/> repositories.</param>
    Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken);

    /// <summary>
    /// One page of the tags of an exact repository. A page holds at most <see cref="RegistryLookups.MaximumResults"/> tags.
    /// </summary>
    /// <param name="filter">
    /// Text that a tag name must contain, ignoring letter case. Null, empty or blank means every tag. A text throws
    /// <see cref="NotSupportedException"/> when <see cref="Capabilities"/> says that the registry cannot filter tags.
    /// </param>
    /// <param name="page">
    /// 1 for the first page. The tags come in the order that the registry gives, except at Microsoft Artifact Registry,
    /// which lists them alphabetically: there <c>latest</c> comes first, then the tags of digits and dots only from newest
    /// to oldest, then the rest in the registry's order. Docker Hub serves an anonymous request only up to item 1,000: its
    /// page 10 never says that there are more, and a higher page throws <see cref="ArgumentOutOfRangeException"/> before any
    /// request, so the caller offers an exact tag instead.
    /// </param>
    Task<RegistryPage<RegistryTagResult>> ListTagsAsync(string repository, string? filter, int page, CancellationToken cancellationToken);

    Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken);

    /// <summary>
    /// The images behind a digest that a tag of the repository had, which may be an earlier one. It is empty when the digest is that of a
    /// single image. Throws <see cref="NotSupportedException"/> when <see cref="RegistryCapabilities.CanReadDigest"/> says no.
    /// </summary>
    Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(string repository, string digest, CancellationToken cancellationToken);
}

/// <summary>Microsoft Artifact Registry (mcr.microsoft.com).</summary>
public interface IMcrRegistry : IRegistryLookup;

/// <summary>
/// Docker Hub. Its published API has no search and no tag filter, so <see cref="IRegistryLookup.Capabilities"/> says no to
/// both. It pages tags up to page 10, the last page that an anonymous request can read, and people look up an exact tag.
/// </summary>
public interface IDockerHubRegistry : IRegistryLookup
{
    /// <summary>Reads the remaining anonymous pulls without using one up. Never cached.</summary>
    Task<DockerHubPullAllowance> GetPullAllowanceAsync(CancellationToken cancellationToken);
}

/// <summary>Quay.io.</summary>
public interface IQuayRegistry : IRegistryLookup;
