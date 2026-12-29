using System.Collections.Immutable;
using System.Text.Json;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// Microsoft Artifact Registry through the endpoints of the OCI distribution specification: the repository list of
/// <c>/v2/_catalog</c> and the tag list of <c>tags/list</c>, which MCR serves in one piece and which this class filters,
/// orders and pages on the PC, and <c>manifests</c>. The search text, the tag filter and the page never leave the PC. MCR
/// reports no size and no date for a tag, so those stay null.
/// </summary>
internal sealed class McrRegistry(RegistryHttp http, RegistryCache cache) : IMcrRegistry
{
    private const string accept =
        "application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, " +
        "application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json";

    private const string digestHeader = "Docker-Content-Digest";

    public RegistryCapabilities Capabilities => new(CanSearch: true, CanFilterTags: true, CanReadDigest: true);

    public async Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken)
    {
        var text = RegistryQuery.Normalize(query);
        RegistryQuery.ValidatePage(page);
        var repositories = await cache.GetOrAddAsync("mcr:catalog", () => http.RunAsync(ReadCatalogAsync, cancellationToken))
            .ConfigureAwait(false);

        // Every word has to be in the name. "dotnet runtime" is ranked like the name it most likely means, dotnet/runtime.
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var likely = string.Join('/', words);
        var matches = repositories
            .Where(name => words.All(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(name => Rank(name, likely))
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToArray();
        var skip = (page - 1) * RegistryLookups.MaximumResults;
        return new(
            [.. matches.Skip(skip).Take(RegistryLookups.MaximumResults).Select(name => new RegistryRepositoryResult(name, null))],
            matches.Length > skip + RegistryLookups.MaximumResults);
    }

    public async Task<RegistryPage<RegistryTagResult>> ListTagsAsync(
        string repository, string? filter, int page, CancellationToken cancellationToken)
    {
        RegistryQuery.Repository(repository);
        var text = RegistryQuery.TagFilter(filter);
        RegistryQuery.ValidatePage(page);
        var names = await cache.GetOrAddAsync($"mcr:tags:{repository}", () => http.RunAsync(scope => ReadTagsAsync(scope, repository), cancellationToken))
            .ConfigureAwait(false);

        var matches = McrTagOrder.Arrange(text is null ? names : names.Where(name => name.Contains(text, StringComparison.OrdinalIgnoreCase)));
        var skip = (page - 1) * RegistryLookups.MaximumResults;
        return new(
            [.. matches.Skip(skip).Take(RegistryLookups.MaximumResults).Select(name => new RegistryTagResult(name, null, [], null, null))],
            matches.Count > skip + RegistryLookups.MaximumResults);
    }

    public async Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken)
    {
        RegistryQuery.Repository(repository);
        RegistryQuery.Tag(tag);
        return await cache.GetOrAddAsync($"mcr:tag:{repository}:{tag}", () => http.RunAsync(async scope =>
        {
            var response = await scope.GetAsync(new Uri($"https://mcr.microsoft.com/v2/{repository}/manifests/{tag}"), accept, digestHeader)
                .ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            var root = RegistryJson.Root(document, JsonValueKind.Object);
            // An index lists its images; a single manifest has a config and layers but no platform.
            if (!root.TryGetProperty("manifests", out _) && !root.TryGetProperty("config", out _))
                throw RegistryJson.Malformed();
            response.Headers.TryGetValue(digestHeader, out var digest);
            return new RegistryTagResult(tag, RegistryJson.Digest(digest), RegistryJson.IndexPlatforms(root), null, null);
        }, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(
        string repository, string digest, CancellationToken cancellationToken)
    {
        RegistryQuery.Repository(repository);
        RegistryQuery.Digest(digest);
        var platforms = await cache.GetOrAddAsync($"mcr:digest:{repository}@{digest}", () => http.RunAsync(async scope =>
        {
            var response = await scope.GetAsync(new Uri($"https://mcr.microsoft.com/v2/{repository}/manifests/{digest}"), accept)
                .ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            return RegistryJson.IndexPlatforms(RegistryJson.Root(document, JsonValueKind.Object)).ToArray();
        }, cancellationToken)).ConfigureAwait(false);
        return [.. platforms];
    }

    private static async Task<string[]> ReadCatalogAsync(RegistryRequestScope scope)
    {
        var response = await scope.GetAsync(new Uri("https://mcr.microsoft.com/v2/_catalog"), "application/json").ConfigureAwait(false);
        using var document = RegistryJson.Parse(response.Body);
        var root = RegistryJson.Root(document, JsonValueKind.Object);
        if (RegistryJson.GetArray(root, "repositories") is not { } repositories)
            throw RegistryJson.Malformed();
        return [.. repositories.EnumerateArray().Select(RegistryJson.Text).Where(RegistryGrammar.IsRepository)];
    }

    // The names that match the grammar, in the order of the registry. A repository without tags answers null.
    private static async Task<string[]> ReadTagsAsync(RegistryRequestScope scope, string repository)
    {
        var response = await scope.GetAsync(new Uri($"https://mcr.microsoft.com/v2/{repository}/tags/list"), "application/json")
            .ConfigureAwait(false);
        using var document = RegistryJson.Parse(response.Body);
        var root = RegistryJson.Root(document, JsonValueKind.Object);
        if (RegistryJson.GetString(root, "name") != repository || !root.TryGetProperty("tags", out var tags))
            throw RegistryJson.Malformed();
        if (tags.ValueKind == JsonValueKind.Null)
            return [];
        if (tags.ValueKind != JsonValueKind.Array)
            throw RegistryJson.Malformed();
        return [.. tags.EnumerateArray().Select(RegistryJson.Text).Where(RegistryGrammar.IsTag)];
    }

    // An exact name first, then names that start with the text, then names with a path part that starts with it.
    private static int Rank(string name, string text) =>
        name.Equals(text, StringComparison.OrdinalIgnoreCase) ? 0
        : name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1
        : name.Contains("/" + text, StringComparison.OrdinalIgnoreCase) ? 2
        : 3;
}
