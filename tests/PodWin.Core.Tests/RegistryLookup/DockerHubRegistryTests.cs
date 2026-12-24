using System.Net;
using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

public sealed class DockerHubRegistryTests
{
    private const string nginxTagsUrl = "https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags?page_size=100&page=1";
    private const string tokenUrl = "https://auth.docker.io/token?service=registry.docker.io&scope=repository:ratelimitpreview/test:pull";
    private const string previewUrl = "https://registry-1.docker.io/v2/ratelimitpreview/test/manifests/latest";
    private const string sourceAddress = "203.0.113.77";
    private const string tagDigest = "sha256:25a0ee122bb000ec1286aa01f6dd34c8e01fb1a2c730e723398c513093cdc2c8";

    // The shape of the answer of hub.docker.com for a multi-architecture tag: the size of the tag is that of its first image,
    // and the attestations are images of the unknown platform.
    private const string alpineTag = $$"""
        {"name":"alpine","digest":"{{tagDigest}}","last_updated":"2026-12-14T01:51:32.699048Z","full_size":28791893,"tag_status":"active","images":[
          {"architecture":"amd64","features":null,"variant":null,"digest":"sha256:fce2","os":"linux","size":28791893,"status":"active"},
          {"architecture":"arm64","features":null,"variant":"v8","digest":"sha256:a8fb","os":"linux","size":29017756,"status":"active"},
          {"architecture":"unknown","features":null,"variant":null,"digest":"sha256:5682","os":"unknown","size":888642,"status":"active"}]}
        """;

    private const string singleTag = """
        {"name":"single","digest":null,"last_updated":"2026-12-09T22:50:54.974882521Z","full_size":1000,
         "images":[{"architecture":"amd64","variant":null,"os":"linux","size":1000}]}
        """;

    [Fact]
    public async Task HubHasNoSearchAndAsksNothingWhenSearchIsCalled()
    {
        using var fixture = new LookupFixture();

        Assert.False(fixture.Lookups.DockerHub.Capabilities.CanSearch);
        await Assert.ThrowsAsync<NotSupportedException>(() => fixture.Lookups.DockerHub.SearchAsync("nginx", 1, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    private static async Task<RegistryPage<RegistryTagResult>> ReadTagListAsync()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(nginxTagsUrl, $$"""
            {"count":1465,"next":"https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags?page=2&page_size=100","previous":null,
             "results":[{{alpineTag}},{{singleTag}},{"name":"-bad name","images":[]}]}
            """);

        return await fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 1, CancellationToken.None);
    }

    // Docker's specification documents page and page_size for the tag list and no filter by name.
    [Fact]
    public async Task APageIsAskedForByNumberAndAFilterThatHubDoesNotDocumentIsNotSupported()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(
            "https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags?page_size=100&page=3",
            """{"count":250,"next":null,"previous":"https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags?page=2&page_size=100","results":[{"name":"1.0","images":[]}]}""");

        var page = await fixture.Lookups.DockerHub.ListTagsAsync("nginx", "   ", 3, CancellationToken.None);
        await Assert.ThrowsAsync<NotSupportedException>(() => fixture.Lookups.DockerHub.ListTagsAsync("nginx", "alpine", 1, CancellationToken.None));

        Assert.False(fixture.Lookups.DockerHub.Capabilities.CanFilterTags);
        Assert.Equal(["1.0"], page.Items.Select(tag => tag.Name));
        Assert.False(page.HasMore);
        Assert.Single(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task ATagPageOutsideOneToOneThousandIsRefusedBeforeAnyRequest(int page)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, page, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    // From item 1,000 on, Docker Hub answers an anonymous request with 403 ("pagination offset too large for anonymous
    // requests"). Page 10 of library/nginx, which has 1,465 tags, still links to a next page, so page 10 is the last page and
    // it never says that there are more.
    [Fact]
    public async Task PageTenIsTheLastAnonymousPageAndNeverSaysThereAreMoreEvenWhenHubLinksANextOne()
    {
        using var fixture = new LookupFixture();
        const string tags = "https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags";
        fixture.Handler.OnJson(
            $"{tags}?page_size=100&page=9",
            $$"""{"count":1465,"next":"{{tags}}?page=10&page_size=100","previous":"{{tags}}?page=8&page_size=100","results":[{"name":"t9","images":[]}]}""");
        fixture.Handler.OnJson(
            $"{tags}?page_size=100&page=10",
            $$"""{"count":1465,"next":"{{tags}}?page=11&page_size=100","previous":"{{tags}}?page=9&page_size=100","results":[{"name":"t10","images":[]}]}""");

        var ninth = await fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 9, CancellationToken.None);
        var tenth = await fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 10, CancellationToken.None);

        Assert.True(ninth.HasMore);
        Assert.Equal(["t10"], tenth.Items.Select(tag => tag.Name));
        Assert.False(tenth.HasMore);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(1000)]
    public async Task APageBeyondTheLastAnonymousPageIsRefusedBeforeAnyRequest(int page)
    {
        using var fixture = new LookupFixture();

        var failure = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, page, CancellationToken.None));

        Assert.Equal("page", failure.ParamName);
        Assert.Empty(fixture.Handler.Requests);
    }

    [Fact]
    public async Task ATagListSaysThereAreMoreWhenHubGivesANextPageAndDropsTagNamesThatBreakTheGrammar()
    {
        var page = await ReadTagListAsync();

        Assert.True(page.HasMore);
        Assert.Equal(["alpine", "single"], page.Items.Select(tag => tag.Name));
    }

    [Fact]
    public async Task ATagReadsItsDigestAndItsTimeEvenWithNineDigitsOfASecond()
    {
        var page = await ReadTagListAsync();

        Assert.Equal(tagDigest, page.Items[0].Digest);
        Assert.Null(page.Items[1].Digest);
        Assert.InRange(page.Items[0].LastUpdated!.Value, new DateTimeOffset(2026, 12, 14, 1, 51, 32, 699, TimeSpan.Zero), new DateTimeOffset(2026, 12, 14, 1, 51, 32, 700, TimeSpan.Zero));
        Assert.InRange(page.Items[1].LastUpdated!.Value, new DateTimeOffset(2026, 12, 9, 22, 50, 54, 974, TimeSpan.Zero), new DateTimeOffset(2026, 12, 9, 22, 50, 54, 975, TimeSpan.Zero));
    }

    [Fact]
    public async Task ThePlatformsOfATagAreItsImagesWithoutAttestationsAndWithTheirOwnSizes()
    {
        var page = await ReadTagListAsync();

        var alpine = page.Items[0];
        Assert.Equal(["linux/amd64", "linux/arm64/v8"], alpine.Platforms.Select(platform => platform.Name));
        Assert.Equal([28791893L, 29017756L], alpine.Platforms.Select(platform => platform.CompressedSize));
        Assert.Equal(ArchitectureSupport.Supported, alpine.SupportFor(RuntimeArchitecture.Arm64));
        Assert.Equal(ArchitectureSupport.NotSupported, page.Items[1].SupportFor(RuntimeArchitecture.Arm64));
    }

    // The size of a tag is the size of its first image, so it speaks for the tag only when the tag has one image.
    [Fact]
    public async Task ATagWithSeveralImagesHasNoSizeOfItsOwn()
    {
        var page = await ReadTagListAsync();

        Assert.Null(page.Items[0].CompressedSize);
        Assert.Equal(1000, page.Items[1].CompressedSize);
    }

    [Fact]
    public async Task ANameAloneIsAnOfficialImageAndANamespaceAndNameIsUsedAsGiven()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags/alpine", alpineTag);
        fixture.Handler.OnJson("https://hub.docker.com/v2/namespaces/valkey/repositories/valkey/tags/alpine", alpineTag);

        await fixture.Lookups.DockerHub.GetTagAsync("nginx", "alpine", CancellationToken.None);
        await fixture.Lookups.DockerHub.GetTagAsync("library/nginx", "alpine", CancellationToken.None);
        await fixture.Lookups.DockerHub.GetTagAsync("valkey/valkey", "alpine", CancellationToken.None);

        Assert.Equal(2, fixture.Handler.Requests.Count);
    }

    [Theory]
    [InlineData("a/b/c")]
    [InlineData("Upper")]
    [InlineData("")]
    public async Task ARepositoryThatIsNotOnDockerHubIsRefusedBeforeAnyRequest(string repository)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.DockerHub.ListTagsAsync(repository, null, 1, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.DockerHub.GetTagAsync(repository, "1", CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Fact]
    public async Task ATagThatTheRegistryDoesNotGiveAValueForHasNullInsteadOfAGuess()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags/bare", """
            {"name":"bare","digest":"not-a-digest","last_updated":null,"full_size":null,"images":null}
            """);

        var tag = await fixture.Lookups.DockerHub.GetTagAsync("nginx", "bare", CancellationToken.None);

        Assert.Null(tag.Digest);
        Assert.Empty(tag.Platforms);
        Assert.Null(tag.CompressedSize);
        Assert.Null(tag.LastUpdated);
    }

    [Theory]
    [InlineData("""{"name":"another","images":[]}""")]
    [InlineData("""{"images":[]}""")]
    [InlineData("""{"name":"alpine","images":{}}""")]
    [InlineData("""{"name":"alpine","images":[1]}""")]
    [InlineData("""{"name":"alpine","full_size":"big","images":[]}""")]
    [InlineData("""{"name":"alpine","full_size":-1,"images":[]}""")]
    [InlineData("""{"name":"alpine","last_updated":"yesterday","images":[]}""")]
    [InlineData("[]")]
    [InlineData("nothing")]
    public async Task ATagAnswerThatBreaksTheContractIsMalformed(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags/alpine", body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.GetTagAsync("nginx", "alpine", CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Fact]
    public async Task AMissingTagIsNotFoundAndARateLimitCarriesTheTimeToTryAgain()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On("https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags/none", () => Replies.Status(HttpStatusCode.NotFound));
        fixture.Handler.On(nginxTagsUrl, () => Replies.Status(HttpStatusCode.TooManyRequests, ("Retry-After", "30")));

        var missing = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.GetTagAsync("nginx", "none", CancellationToken.None));
        var limited = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.NotFound, missing.Failure);
        Assert.Equal(RegistryFailure.RateLimited, limited.Failure);
        Assert.Equal(TimeSpan.FromSeconds(30), limited.RetryAfter);
    }

    [Fact]
    public async Task ARepositoryWithoutTagsIsAnEmptyPageAndNotAFailure()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(nginxTagsUrl, """{"count":0,"next":null,"previous":null,"results":[]}""");

        var page = await fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 1, CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.False(page.HasMore);
    }

    [Theory]
    [InlineData("""{"count":0}""")]
    [InlineData("""{"results":"x"}""")]
    [InlineData("""{"results":[7]}""")]
    [InlineData("[]")]
    public async Task ATagListThatBreaksTheContractIsMalformed(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(nginxTagsUrl, body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Fact]
    public async Task MoreThanOneHundredTagsAreCutAndSayThereAreMore()
    {
        using var fixture = new LookupFixture();
        var tags = string.Join(',', Enumerable.Range(1, 120).Select(number => $$"""{"name":"t{{number}}","images":[]}"""));
        fixture.Handler.OnJson(nginxTagsUrl, $$"""{"count":120,"next":null,"previous":null,"results":[{{tags}}]}""");

        var page = await fixture.Lookups.DockerHub.ListTagsAsync("nginx", null, 1, CancellationToken.None);

        Assert.Equal(100, page.Items.Length);
        Assert.True(page.HasMore);
    }

    [Fact]
    public async Task TheRemainingAnonymousPullsComeFromTheDocumentedHeadRequestAndNeverShowTheSourceAddress()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tokenUrl, """{"token":"abc.def-ghi_jkl","access_token":"abc.def-ghi_jkl","expires_in":300}""");
        fixture.Handler.On(previewUrl, () => Replies.Json("", HttpStatusCode.OK,
            ("ratelimit-limit", "100;w=3600"), ("ratelimit-remaining", "76;w=3600"), ("docker-ratelimit-source", sourceAddress)));

        var allowance = await fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None);

        Assert.Equal(new DockerHubPullAllowance(100, 76, TimeSpan.FromSeconds(3600)), allowance);
        var head = fixture.Handler.Requests[1];
        Assert.Equal(HttpMethod.Head, head.Method);
        Assert.Equal("Bearer abc.def-ghi_jkl", head.Authorization);
        Assert.Null(fixture.Handler.Requests[0].Authorization);
        Assert.DoesNotContain(sourceAddress, allowance.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRemainingPullsAreNotCachedBecauseTheyChangeWithEveryPull()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tokenUrl, """{"token":"abc"}""");
        fixture.Handler.On(previewUrl, () => Replies.Json("", HttpStatusCode.OK, ("ratelimit-limit", "100;w=3600"), ("ratelimit-remaining", "76;w=3600")));

        await fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None);
        await fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None);

        Assert.Equal(4, fixture.Handler.Requests.Count);
    }

    [Fact]
    public async Task WithoutLimitHeadersEverythingIsNullBecauseTheAddressMayBeUnlimited()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tokenUrl, """{"token":"abc"}""");
        fixture.Handler.On(previewUrl, () => Replies.Json("", HttpStatusCode.OK));

        var allowance = await fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None);

        Assert.Equal(new DockerHubPullAllowance(null, null, null), allowance);
    }

    [Theory]
    [InlineData("many")]
    [InlineData("-5;w=3600")]
    [InlineData("100;x=3600")]
    [InlineData("100;w=")]
    [InlineData("100;w=3600;extra=1")]
    [InlineData("99999999999;w=3600")]
    public async Task ALimitHeaderThatIsNotInTheDocumentedFormIsMalformed(string header)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tokenUrl, """{"token":"abc"}""");
        fixture.Handler.On(previewUrl, () => Replies.Json("", HttpStatusCode.OK, ("ratelimit-limit", header)));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Theory]
    [InlineData("""{"token":"has space"}""")]
    [InlineData("""{"token":"line\r\nbreak"}""")]
    [InlineData("""{"token":""}""")]
    [InlineData("""{"other":"abc"}""")]
    [InlineData("""{"token":7}""")]
    public async Task ATokenThatCouldNotBeAHeaderValueIsRefusedAndNoHeadIsSent(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tokenUrl, body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
        Assert.Single(fixture.Handler.Requests);
    }

    [Fact]
    public async Task ARefusedTokenRequestIsATypedFailure()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(tokenUrl, () => Replies.Status(HttpStatusCode.TooManyRequests, ("Retry-After", "60")));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.DockerHub.GetPullAllowanceAsync(CancellationToken.None));

        Assert.Equal(RegistryFailure.RateLimited, failure.Failure);
        Assert.Equal(TimeSpan.FromSeconds(60), failure.RetryAfter);
    }
}
