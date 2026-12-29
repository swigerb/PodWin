using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.RegistryLookup;

/// <summary>
/// Docker Hub through its published API for an exact repository and its tags, with the documented <c>page</c> and
/// <c>page_size</c> parameters. That API documents no search and no tag filter, so this class has no call for either. An
/// anonymous request can read the tags only up to item 1,000, which is page 10, so nothing is asked beyond it. The
/// remaining anonymous pulls come from the documented <c>HEAD</c> request on <c>ratelimitpreview/test</c>, which does not
/// use up a pull; the address header of that response is never read.
/// </summary>
internal sealed class DockerHubRegistry(RegistryHttp http, RegistryCache cache) : IDockerHubRegistry
{
    private const int maximumTokenLength = 8192;

    // Docker Hub answers 403 ("pagination offset too large for anonymous requests") from item 1,000 on, although page 10 of a
    // long list still links to a next page. With 100 tags to a page, page 10 is the last that an anonymous request can read.
    private const int lastAnonymousTagPage = 10;

    private static readonly Regex tokenPattern = new(
        @"\A[A-Za-z0-9._~+/=-]+\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Docker's published API documents only the page and page_size parameters for a tag list, and no filter by name. So this
    // registry cannot filter tags, and people look up an exact tag instead.
    public RegistryCapabilities Capabilities => new(CanSearch: false, CanFilterTags: false);

    public Task<RegistryPage<RegistryRepositoryResult>> SearchAsync(string query, int page, CancellationToken cancellationToken) =>
        Task.FromException<RegistryPage<RegistryRepositoryResult>>(
            new NotSupportedException("The published Docker Hub API has no search endpoint."));

    public async Task<RegistryPage<RegistryTagResult>> ListTagsAsync(
        string repository, string? filter, int page, CancellationToken cancellationToken)
    {
        var (owner, name) = Split(repository);
        if (RegistryQuery.TagFilter(filter) is not null)
            throw new NotSupportedException("The published Docker Hub API has no tag filter.");
        RegistryQuery.ValidatePage(page);
        if (page > lastAnonymousTagPage)
            throw new ArgumentOutOfRangeException(nameof(page), "Docker Hub serves anonymous requests only up to page 10 of the tags.");
        return await cache.GetOrAddAsync($"hub:tags:{owner}/{name}:{page}", () => http.RunAsync(async scope =>
        {
            var uri = new Uri(
                $"https://hub.docker.com/v2/namespaces/{owner}/repositories/{name}/tags?page_size={RegistryLookups.MaximumResults}&page={page}");
            var response = await scope.GetAsync(uri, "application/json").ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            var root = RegistryJson.Root(document, JsonValueKind.Object);
            if (RegistryJson.GetArray(root, "results") is not { } results)
                throw RegistryJson.Malformed();

            var tags = results.EnumerateArray().Select(ReadTag).OfType<RegistryTagResult>().ToArray();
            var hasMore = page < lastAnonymousTagPage &&
                (RegistryJson.GetString(root, "next") is not null || results.GetArrayLength() > RegistryLookups.MaximumResults);
            return new RegistryPage<RegistryTagResult>([.. tags.Take(RegistryLookups.MaximumResults)], hasMore);
        }, cancellationToken)).ConfigureAwait(false);
    }

    public async Task<RegistryTagResult> GetTagAsync(string repository, string tag, CancellationToken cancellationToken)
    {
        var (owner, name) = Split(repository);
        RegistryQuery.Tag(tag);
        return await cache.GetOrAddAsync($"hub:tag:{owner}/{name}:{tag}", () => http.RunAsync(async scope =>
        {
            var response = await scope.GetAsync(
                new Uri($"https://hub.docker.com/v2/namespaces/{owner}/repositories/{name}/tags/{tag}"), "application/json")
                .ConfigureAwait(false);
            using var document = RegistryJson.Parse(response.Body);
            var result = ReadTag(RegistryJson.Root(document, JsonValueKind.Object));
            return result is not null && result.Name == tag ? result : throw RegistryJson.Malformed();
        }, cancellationToken)).ConfigureAwait(false);
    }

    // Only the registry of Docker Hub itself can read an earlier digest, and reading a manifest there uses up a pull.
    public Task<ImmutableArray<RegistryPlatform>> GetPlatformsAsync(string repository, string digest, CancellationToken cancellationToken) =>
        Task.FromException<ImmutableArray<RegistryPlatform>>(
            new NotSupportedException("Reading a digest from Docker Hub would use up a pull."));

    public Task<DockerHubPullAllowance> GetPullAllowanceAsync(CancellationToken cancellationToken) =>
        http.RunAsync(async scope =>
        {
            var tokenResponse = await scope.GetAsync(
                new Uri("https://auth.docker.io/token?service=registry.docker.io&scope=repository:ratelimitpreview/test:pull"),
                "application/json").ConfigureAwait(false);
            string token;
            using (var document = RegistryJson.Parse(tokenResponse.Body))
                token = RegistryJson.GetString(RegistryJson.Root(document, JsonValueKind.Object), "token") ?? throw RegistryJson.Malformed();
            if (token.Length > maximumTokenLength || !tokenPattern.IsMatch(token))
                throw RegistryJson.Malformed();

            var head = await scope.HeadAsync(
                new Uri("https://registry-1.docker.io/v2/ratelimitpreview/test/manifests/latest"), token,
                "ratelimit-limit", "ratelimit-remaining").ConfigureAwait(false);
            var limit = ReadLimit(head.Headers.GetValueOrDefault("ratelimit-limit"));
            var remaining = ReadLimit(head.Headers.GetValueOrDefault("ratelimit-remaining"));
            return new DockerHubPullAllowance(limit?.Value, remaining?.Value, limit?.Window ?? remaining?.Window);
        }, cancellationToken);

    // A name alone is an official image, which lives in the library namespace.
    private static (string Owner, string Name) Split(string repository)
    {
        RegistryQuery.Repository(repository);
        var parts = repository.Split('/');
        return parts.Length switch
        {
            1 => ("library", parts[0]),
            2 => (parts[0], parts[1]),
            _ => throw new ArgumentException("A Docker Hub repository is a name, or a namespace and a name.", nameof(repository))
        };
    }

    private static RegistryTagResult? ReadTag(JsonElement tag)
    {
        if (tag.ValueKind != JsonValueKind.Object)
            throw RegistryJson.Malformed();
        var name = RegistryJson.GetString(tag, "name");
        if (!RegistryGrammar.IsTag(name))
            return null;

        var platforms = ImmutableArray.CreateBuilder<RegistryPlatform>();
        if (RegistryJson.GetArray(tag, "images") is { } images)
        {
            foreach (var image in images.EnumerateArray())
            {
                if (image.ValueKind != JsonValueKind.Object)
                    throw RegistryJson.Malformed();
                RegistryJson.AddPlatform(
                    platforms,
                    RegistryJson.GetString(image, "os"),
                    RegistryJson.GetString(image, "architecture"),
                    RegistryJson.GetString(image, "variant"),
                    RegistryJson.GetSize(image, "size"),
                    RegistryJson.Digest(RegistryJson.GetString(image, "digest")));
            }
        }
        var list = platforms.ToImmutable();
        // The size of the tag is that of its first image, so it speaks for the tag only when the tag has one image.
        var size = list.Length <= 1 ? RegistryJson.GetSize(tag, "full_size") : null;
        return new RegistryTagResult(
            name!, RegistryJson.Digest(RegistryJson.GetString(tag, "digest")), list, size, RegistryJson.GetIsoTime(tag, "last_updated"));
    }

    // "100;w=21600": the number, and the seconds of the window that it counts in.
    private static (int Value, TimeSpan? Window)? ReadLimit(string? text)
    {
        if (text is null)
            return null;
        var parts = text.Split(';');
        if (parts.Length is not (1 or 2) || !TryNumber(parts[0], out var value))
            throw RegistryJson.Malformed();
        if (parts.Length == 1)
            return (value, null);
        if (!parts[1].StartsWith("w=", StringComparison.Ordinal) || !TryNumber(parts[1][2..], out var seconds))
            throw RegistryJson.Malformed();
        return (value, TimeSpan.FromSeconds(seconds));
    }

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
