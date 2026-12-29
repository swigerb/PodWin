using System.Collections.Immutable;
using PodWin.Core.RegistryLookup;
using PodWin.Presentation;

namespace PodWin.App;

// The registries of the live lookups in the NativeSmoke build. They answer from memory and have no network code: there is no
// HTTP client in this build, and nothing here can send a request. The text of a search or of a repository name picks what
// happens, so the harness can drive each answer: "slow" waits until it is canceled, "none" finds nothing, "limit" is rate
// limited, "offline" cannot reach the registry and "many" finds more than one page.
internal static class NativeSmokeRegistries
{
    internal const string SlowText = "slow";
    internal const string NoneText = "none";
    internal const string LimitText = "limit";
    internal const string OfflineText = "offline";
    internal const string ManyText = "many";

    internal static readonly TimeSpan LimitRetryAfter = TimeSpan.FromSeconds(90);

    private const string digest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    // The record callback adds a lookup:<registry>:<call>:<arguments> entry to the fake runtime's trace, which the harness reads
    // from the page. It is how a run proves that nothing asked a registry before the person allowed it.
    internal static ImageRegistries Create(Action<string>? record = null) =>
        new(new NativeSmokeSearchRegistry("mcr", record), new NativeSmokeDockerHub(record), new NativeSmokeSearchRegistry("quay", record));

    // The trace is comma and semicolon separated, so neither may appear in an entry.
    internal static void Record(Action<string>? record, string registry, string call, params string?[] arguments) =>
        record?.Invoke("lookup:" + registry + ":" + call + string.Concat(arguments.Select(argument =>
            ":" + string.Concat((argument ?? "").Select(character => character is ',' or ';' ? '_' : character)))));

    // The same four things that a real registry can do wrong, chosen by the text that the person typed.
    internal static async Task BehaveAsync(string text, CancellationToken cancellationToken)
    {
        switch (text)
        {
            case SlowText:
                // A registry that never answers. The person cancels, or closing the dialog does. The bound keeps a forgotten run finite.
                await Task.Delay(TimeSpan.FromMinutes(2), cancellationToken);
                throw new RegistryLookupException(RegistryFailure.TimedOut);
            case LimitText:
                throw new RegistryLookupException(RegistryFailure.RateLimited, LimitRetryAfter);
            case OfflineText:
                throw new RegistryLookupException(RegistryFailure.Offline);
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    internal static RegistryPage<T> Page<T>(IReadOnlyList<T> all, int page)
    {
        const int pageSize = 100;
        var skip = (page - 1) * pageSize;
        return new([.. all.Skip(skip).Take(pageSize)], all.Count > skip + pageSize);
    }

    internal static RegistryTagResult Tag(string name, params string[] platforms) => new(
        name,
        digest,
        [.. platforms.Select(platform => platform.Split('/')).Select(parts => new RegistryPlatform(parts[0], parts[1], null, 27_000_000))],
        27_000_000,
        new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

    internal static RegistryTagResult NotReportedTag(string name) => new(name, null, [], null, null);
}

// Microsoft Artifact Registry and Quay.io in the smoke build: both search, both filter tags, and a tag list reports only names.
internal sealed class NativeSmokeSearchRegistry(string registry, Action<string>? record) : IMcrRegistry, IQuayRegistry
{
    private static readonly string[] repositories = ["dotnet/aspnet", "dotnet/runtime", "dotnet/sdk", "mssql/server", "powershell"];
    private static readonly string[] dotnetTags = ["latest", "10.0", "9.0", "8.0", "6.0"];
    private static readonly string[] mssqlTags = ["2022-latest", "2019-latest"];

    public RegistryCapabilities Capabilities => new(CanSearch: true, CanFilterTags: true);

    public async Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, registry, "search", query, page.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await NativeSmokeRegistries.BehaveAsync(query, cancellationToken);
        IReadOnlyList<string> names = query switch
        {
            NativeSmokeRegistries.NoneText => [],
            NativeSmokeRegistries.ManyText => [.. Enumerable.Range(1, 120).Select(number => $"many/repo-{number:000}")],
            _ => [.. repositories.Where(name => name.Contains(query, StringComparison.OrdinalIgnoreCase))]
        };
        return NativeSmokeRegistries.Page<RegistryRepositoryResult>([.. names.Select(name => new RegistryRepositoryResult(name, null))], page);
    }

    public async Task<RegistryPage<RegistryTagResult>> ListTagsAsync(string repository, string? filter, int page, CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, registry, "tags", repository, filter, page.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await NativeSmokeRegistries.BehaveAsync(repository, cancellationToken);
        var names = TagsOf(repository);
        return NativeSmokeRegistries.Page<RegistryTagResult>(
            [.. names.Where(name => filter is null || name.Contains(filter, StringComparison.OrdinalIgnoreCase)).Select(NativeSmokeRegistries.NotReportedTag)],
            page);
    }

    public async Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, registry, "tag", repository, tag);
        await NativeSmokeRegistries.BehaveAsync(tag, cancellationToken);
        if (!TagsOf(repository).Contains(tag, StringComparer.Ordinal))
            throw new RegistryLookupException(RegistryFailure.NotFound);
        // SQL Server has no ARM64 image, which is what the harness needs to see the notice for a tag that the registry reported.
        return repository == "mssql/server"
            ? NativeSmokeRegistries.Tag(tag, "linux/amd64")
            : NativeSmokeRegistries.Tag(tag, "linux/amd64", "linux/arm64");
    }

    public async Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(string repository, string digest, CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, registry, "platforms", repository);
        await NativeSmokeRegistries.BehaveAsync(repository, cancellationToken);
        return [];
    }

    private static ImmutableArray<string> TagsOf(string repository) => repository switch
    {
        "mssql/server" => [.. mssqlTags],
        _ when repository.StartsWith("dotnet/", StringComparison.Ordinal) => [.. dotnetTags],
        _ when repository.StartsWith("many/", StringComparison.Ordinal) => ["1", "2", "3"],
        "powershell" => ["latest"],
        _ => throw new RegistryLookupException(RegistryFailure.NotFound)
    };
}

// Docker Hub in the smoke build: no search and no tag filter, an exact repository, and the pull limit that it reports.
internal sealed class NativeSmokeDockerHub(Action<string>? record) : IDockerHubRegistry
{
    public RegistryCapabilities Capabilities => new(CanSearch: false, CanFilterTags: false);

    public Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken) =>
        Task.FromException<RegistryPage<RegistryRepositoryResult>>(new NotSupportedException());

    public async Task<RegistryPage<RegistryTagResult>> ListTagsAsync(string repository, string? filter, int page, CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, "hub", "tags", repository, filter, page.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await NativeSmokeRegistries.BehaveAsync(repository, cancellationToken);
        if (repository is not ("nginx" or "library/nginx" or "bitnami/redis"))
            throw new RegistryLookupException(RegistryFailure.NotFound);
        return NativeSmokeRegistries.Page<RegistryTagResult>(
        [
            NativeSmokeRegistries.Tag("alpine", "linux/amd64", "linux/arm64"),
            NativeSmokeRegistries.Tag("latest", "linux/amd64", "linux/arm64"),
            NativeSmokeRegistries.Tag("legacy-amd64", "linux/amd64")
        ], page);
    }

    public async Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, "hub", "tag", repository, tag);
        await NativeSmokeRegistries.BehaveAsync(tag, cancellationToken);
        // The one image that this PC has from Docker Hub. Its digest there is another one, so Check for updates finds an update.
        if (repository == "library/alpine" && tag == "latest")
            return NativeSmokeRegistries.Tag(tag, "linux/amd64", "linux/arm64");
        return tag == "alpine"
            ? NativeSmokeRegistries.Tag(tag, "linux/amd64", "linux/arm64")
            : throw new RegistryLookupException(RegistryFailure.NotFound);
    }

    public Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(string repository, string digest, CancellationToken cancellationToken) =>
        Task.FromException<ImmutableArray<RegistryPlatform>>(new NotSupportedException());

    public Task<DockerHubPullAllowance> GetPullAllowanceAsync(CancellationToken cancellationToken)
    {
        NativeSmokeRegistries.Record(record, "hub", "allowance");
        return Task.FromResult(new DockerHubPullAllowance(100, 87, TimeSpan.FromHours(6)));
    }
}
