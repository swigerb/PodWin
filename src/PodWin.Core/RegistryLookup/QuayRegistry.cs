using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// Quay.io through its documented API (https://quay.io/api/v1/, with the published method list at
/// https://quay.io/api/v1/discovery): <c>find/repositories</c> for search and <c>repository/{name}/tag/</c> and
/// <c>repository/{name}/manifest/{digest}</c> for tags. The tag list pages and filters on the server, through its documented
/// <c>page</c>, <c>limit</c> and <c>filter_tag_name</c> parameters. A tag list gives no platforms, so only a single tag lookup
/// reads the manifest list.
/// </summary>
internal sealed class QuayRegistry(RegistryHttp http, RegistryCache cache) : IQuayRegistry
{
    private const int maximumDescriptionRunes = 200;

    public RegistryCapabilities Capabilities => new(CanSearch: true, CanFilterTags: true, CanReadDigest: true);

    public async Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken)
    {
        var text = RegistryQuery.Normalize(query);
        RegistryQuery.ValidatePage(page);
        return await cache.GetOrAddAsync($"quay:search:{page}:{text}", () => http.RunAsync(async scope =>
        {
            var uri = new Uri($"https://quay.io/api/v1/find/repositories?query={Uri.EscapeDataString(text)}&page={page}");
            var response = await scope.GetAsync(uri, "application/json").ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            var root = RegistryJson.Root(document, JsonValueKind.Object);
            if (RegistryJson.GetArray(root, "results") is not { } results)
                throw RegistryJson.Malformed();

            var items = ImmutableArray.CreateBuilder<RegistryRepositoryResult>();
            foreach (var result in results.EnumerateArray())
            {
                if (result.ValueKind != JsonValueKind.Object)
                    throw RegistryJson.Malformed();
                var owner = RegistryJson.GetObject(result, "namespace") is { } organization ? RegistryJson.GetString(organization, "name") : null;
                var name = $"{owner}/{RegistryJson.GetString(result, "name")}";
                if (RegistryJson.GetString(result, "kind") != "repository" || RegistryJson.GetBool(result, "is_public") == false ||
                    !RegistryGrammar.IsRepository(name))
                    continue;
                items.Add(new RegistryRepositoryResult(
                    name, RegistryDescription.ToLine(RegistryJson.GetString(result, "description"), maximumDescriptionRunes)));
            }
            var hasMore = RegistryJson.GetBool(root, "has_additional") == true || items.Count > RegistryLookups.MaximumResults;
            return new RegistryPage<RegistryRepositoryResult>([.. items.Take(RegistryLookups.MaximumResults)], hasMore);
        }, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<RegistryPage<RegistryTagResult>> ListTagsAsync(
        string repository, string? filter, int page, CancellationToken cancellationToken)
    {
        RegistryQuery.Repository(repository);
        var text = RegistryQuery.TagFilter(filter);
        RegistryQuery.ValidatePage(page);
        return await cache.GetOrAddAsync($"quay:tags:{repository}:{page}:{text}", () => http.RunAsync(async scope =>
        {
            // The documented filter_tag_name parameter, in the form like:text, which matches tag names that contain the text.
            var tagFilter = text is null ? "" : $"&filter_tag_name={Uri.EscapeDataString("like:" + text)}";
            var uri = new Uri(
                $"https://quay.io/api/v1/repository/{repository}/tag/?limit={RegistryLookups.MaximumResults}&page={page}&onlyActiveTags=true{tagFilter}");
            var response = await scope.GetAsync(uri, "application/json").ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            var root = RegistryJson.Root(document, JsonValueKind.Object);
            var tags = ReadTags(root);
            return new RegistryPage<RegistryTagResult>(
                [.. tags.Take(RegistryLookups.MaximumResults).Select(tag => tag.Result)],
                RegistryJson.GetBool(root, "has_additional") == true || tags.Length > RegistryLookups.MaximumResults);
        }, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken)
    {
        RegistryQuery.Repository(repository);
        RegistryQuery.Tag(tag);
        return await cache.GetOrAddAsync($"quay:tag:{repository}:{tag}", () => http.RunAsync(async scope =>
        {
            var uri = new Uri($"https://quay.io/api/v1/repository/{repository}/tag/?specificTag={tag}&onlyActiveTags=true");
            var response = await scope.GetAsync(uri, "application/json").ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            var found = ReadTags(RegistryJson.Root(document, JsonValueKind.Object))
                .Where(candidate => candidate.Result.Name == tag)
                .Select(candidate => (QuayTag?)candidate)
                .FirstOrDefault() ?? throw new RegistryLookupException(RegistryFailure.NotFound);
            if (!found.IsManifestList || found.Result.Digest is not { } digest)
                return found.Result;

            return found.Result with { Platforms = await ReadPlatformsAsync(scope, repository, digest).ConfigureAwait(false) };
        }, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(
        string repository, string digest, CancellationToken cancellationToken)
    {
        RegistryQuery.Repository(repository);
        RegistryQuery.Digest(digest);
        var platforms = await cache.GetOrAddAsync($"quay:digest:{repository}@{digest}", () => http.RunAsync(async scope =>
            (await ReadPlatformsAsync(scope, repository, digest).ConfigureAwait(false)).ToArray(), cancellationToken)).ConfigureAwait(false);
        return [.. platforms];
    }

    private static async Task<ImmutableArray<RegistryPlatform>> ReadPlatformsAsync(
        RegistryRequestScope scope, string repository, string digest)
    {
        var manifest = await scope.GetAsync(
            new Uri($"https://quay.io/api/v1/repository/{repository}/manifest/{digest}"), "application/json").ConfigureAwait(false);
        using var manifestDocument = RegistryJson.Parse(manifest.Body);
        // The manifest list comes inside the response as a JSON string.
        var data = RegistryJson.GetString(RegistryJson.Root(manifestDocument, JsonValueKind.Object), "manifest_data")
            ?? throw RegistryJson.Malformed();
        using var index = RegistryJson.Parse(Encoding.UTF8.GetBytes(data));
        return RegistryJson.IndexPlatforms(RegistryJson.Root(index, JsonValueKind.Object));
    }

    private static ImmutableArray<QuayTag> ReadTags(JsonElement root)
    {
        if (RegistryJson.GetArray(root, "tags") is not { } tags)
            throw RegistryJson.Malformed();
        var result = ImmutableArray.CreateBuilder<QuayTag>();
        foreach (var tag in tags.EnumerateArray())
        {
            if (tag.ValueKind != JsonValueKind.Object)
                throw RegistryJson.Malformed();
            var name = RegistryJson.GetString(tag, "name");
            if (!RegistryGrammar.IsTag(name))
                continue;
            result.Add(new QuayTag(
                new RegistryTagResult(
                    name!,
                    RegistryJson.Digest(RegistryJson.GetString(tag, "manifest_digest")),
                    [],
                    RegistryJson.GetSize(tag, "size"),
                    RegistryJson.GetUnixTime(tag, "start_ts")),
                RegistryJson.GetBool(tag, "is_manifest_list") == true));
        }
        return result.ToImmutable();
    }

    private readonly record struct QuayTag(RegistryTagResult Result, bool IsManifestList);
}
