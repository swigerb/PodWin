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

    /// <summary>The first tags of an exact repository, in the order the registry gives them.</summary>
    Task<RegistryPage<RegistryTagResult>> ListTagsAsync(string repository, CancellationToken cancellationToken);

    Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken);
}

/// <summary>Microsoft Artifact Registry (mcr.microsoft.com).</summary>
public interface IMcrRegistry : IRegistryLookup;

/// <summary>Docker Hub. Its published API has no search, so <see cref="IRegistryLookup.Capabilities"/> says no.</summary>
public interface IDockerHubRegistry : IRegistryLookup
{
    /// <summary>Reads the remaining anonymous pulls without using one up. Never cached.</summary>
    Task<DockerHubPullAllowance> GetPullAllowanceAsync(CancellationToken cancellationToken);
}

/// <summary>Quay.io.</summary>
public interface IQuayRegistry : IRegistryLookup;
