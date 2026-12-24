using System.Net;
using System.Text.Json;
using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

public sealed class QuayRegistryTests
{
    private const string listDigest = "sha256:6f3b8b7ead4fb2d146b89503b5d244ee51dfa58316badee0fabbbca78c141438";
    private const string singleDigest = "sha256:1416b9d0bb6fe0cfb8f68ca2c30aa490639290f36a4cbc81a0e3a9afcad2528c";
    private const string tagsUrl = "https://quay.io/api/v1/repository/prometheus/prometheus/tag/?limit=100&page=1&onlyActiveTags=true";
    private const string latestUrl = "https://quay.io/api/v1/repository/prometheus/prometheus/tag/?specificTag=latest&onlyActiveTags=true";
    private const string manifestUrl = $"https://quay.io/api/v1/repository/prometheus/prometheus/manifest/{listDigest}";

    // The shape of the answers of quay.io for prometheus/prometheus, with shortened child lists.
    private const string latestTag = $$"""
        {"name":"latest","reversion":false,"start_ts":1796980213,"manifest_digest":"{{listDigest}}","is_manifest_list":true,
         "size":null,"last_modified":"Fri, 11 Dec 2026 09:10:13 -0000","is_sparse":false,"child_manifest_count":2}
        """;

    private static readonly string indexJson = """
        {"schemaVersion":2,"mediaType":"application/vnd.oci.image.index.v1+json","manifests":[
          {"digest":"sha256:d186","size":1999,"platform":{"architecture":"amd64","os":"linux"}},
          {"digest":"sha256:1416","size":564,"annotations":{"vnd.docker.reference.type":"attestation-manifest"},"platform":{"architecture":"unknown","os":"unknown"}},
          {"digest":"sha256:edf1","size":1999,"platform":{"architecture":"arm64","os":"linux"}}]}
        """;

    [Fact]
    public async Task ASearchKeepsPublicRepositoriesOnlyAndSaysWhenThereAreMore()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/find/repositories?query=prometheus%20operator&page=2", JsonSerializer.Serialize(new
        {
            results = new object[]
            {
                Result("prometheus-operator", "prometheus-config-reloader", null),
                Result("someone", "private", "x", isPublic: false),
                Result("user", "profile", "x", kind: "user"),
                Result("UPPER", "case", "x"),
                Result("good", "plain", "A plain description.")
            },
            has_additional = true,
            page = 2,
            page_size = 10
        }));

        var page = await fixture.Lookups.Quay.SearchAsync("prometheus operator", 2, CancellationToken.None);

        Assert.True(fixture.Lookups.Quay.Capabilities.CanSearch);
        Assert.True(page.HasMore);
        Assert.Equal(["prometheus-operator/prometheus-config-reloader", "good/plain"], page.Items.Select(item => item.Name));
        Assert.Null(page.Items[0].Description);
        Assert.Equal("A plain description.", page.Items[1].Description);
    }

    [Fact]
    public async Task SearchTextIsEscapedSoItCannotAddAParameterOrAFragment()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/find/repositories?query=a%26page%3D9%23x%20y%2Fz%C3%A9&page=1", """{"results":[],"has_additional":false}""");

        var page = await fixture.Lookups.Quay.SearchAsync("a&page=9#x y/zé", 1, CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Single(fixture.Handler.Requests);
    }

    [Fact]
    public async Task ADescriptionIsCutAtTwoHundredCharacters()
    {
        var description = await DescribeAsync(new string('x', 300));

        Assert.Equal(new string('x', 200), description);
    }

    [Fact]
    public async Task HiddenCharactersInADescriptionAreShownAsVisibleCodes()
    {
        var description = await DescribeAsync("Line one\nLine two \u202eend");

        Assert.Equal(@"Line one\u000aLine two \u202eend", description);
    }

    private static async Task<string?> DescribeAsync(string text)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/find/repositories?query=a&page=1", JsonSerializer.Serialize(new
        {
            results = new object[] { Result("owner", "name", text) },
            has_additional = false
        }));

        return (await fixture.Lookups.Quay.SearchAsync("a", 1, CancellationToken.None)).Items.Single().Description;
    }

    [Fact]
    public async Task ATagListReadsDigestSizeAndTimeAndHasNoPlatformsBecauseQuayGivesNoneInTheList()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, $$"""
            {"tags":[{{latestTag}},
              {"name":"v1","start_ts":1796980000,"manifest_digest":"{{singleDigest}}","is_manifest_list":false,"size":12345},
              {"name":"-bad","start_ts":1,"manifest_digest":"{{singleDigest}}","is_manifest_list":false,"size":1},
              {"name":"no-values"}],
             "page":1,"has_additional":true}
            """);

        var page = await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None);

        Assert.True(page.HasMore);
        Assert.Equal(["latest", "v1", "no-values"], page.Items.Select(tag => tag.Name));
        Assert.Equal(listDigest, page.Items[0].Digest);
        Assert.Null(page.Items[0].CompressedSize);
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 9, 10, 13, TimeSpan.Zero), page.Items[0].LastUpdated);
        Assert.Equal(12345, page.Items[1].CompressedSize);
        Assert.All(page.Items, tag => Assert.Empty(tag.Platforms));
        Assert.Null(page.Items[2].Digest);
        Assert.Null(page.Items[2].LastUpdated);
    }

    // Quay.io documents filter_tag_name in the form <op>:<name>, where like matches the tag names that contain the name.
    [Fact]
    public async Task AFilterIsSentAsTheDocumentedLikeFilterAndAPageAsItsNumber()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(
            "https://quay.io/api/v1/repository/prometheus/prometheus/tag/?limit=100&page=2&onlyActiveTags=true&filter_tag_name=like%3Av3.1",
            """{"tags":[{"name":"v3.17.0"},{"name":"v3.13.7"}],"page":2,"has_additional":true}""");

        var page = await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", "v3.1", 2, CancellationToken.None);

        Assert.True(fixture.Lookups.Quay.Capabilities.CanFilterTags);
        Assert.Equal(["v3.17.0", "v3.13.7"], page.Items.Select(tag => tag.Name));
        Assert.True(page.HasMore);
    }

    [Fact]
    public async Task FilterTextIsEscapedSoItCannotAddAParameterOrAFragmentAndBlankTextIsNoFilter()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(
            "https://quay.io/api/v1/repository/prometheus/prometheus/tag/?limit=100&page=1&onlyActiveTags=true&filter_tag_name=like%3Aa%26page%3D9%23x%20y%2Fz%C3%A9",
            """{"tags":[]}""");
        fixture.Handler.OnJson(tagsUrl, """{"tags":[]}""");

        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", " a&page=9#x y/zé ", 1, CancellationToken.None);
        await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", "   ", 1, CancellationToken.None);

        Assert.Equal(2, fixture.Handler.Requests.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task ATagPageOutsideOneToOneThousandIsRefusedBeforeAnyRequest(int page)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, page, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", "ta\tb", 1, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Fact]
    public async Task ALookupOfAManifestListReadsItsPlatformsFromTheManifestOfTheTag()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(latestUrl, $$"""{"tags":[{{latestTag}}],"page":1,"has_additional":false}""");
        fixture.Handler.OnJson(manifestUrl, JsonSerializer.Serialize(new
        {
            digest = listDigest,
            is_manifest_list = true,
            manifest_data = indexJson,
            layers_compressed_size = 0
        }));

        var tag = await fixture.Lookups.Quay.GetTagAsync("prometheus/prometheus", "latest", CancellationToken.None);

        Assert.Equal(listDigest, tag.Digest);
        Assert.Equal(["linux/amd64", "linux/arm64"], tag.Platforms.Select(platform => platform.Name));
        Assert.All(tag.Platforms, platform => Assert.Null(platform.CompressedSize));
        Assert.Null(tag.CompressedSize);
        Assert.Equal(2, fixture.Handler.Requests.Count);
        Assert.Equal(ArchitectureSupport.Supported, tag.SupportFor(RuntimeArchitecture.Arm64));
    }

    [Fact]
    public async Task ALookupOfASingleManifestAsksOnceAndSaysNothingAboutPlatforms()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/repository/prometheus/prometheus/tag/?specificTag=v1&onlyActiveTags=true", $$"""
            {"tags":[{"name":"v1","start_ts":1796980000,"manifest_digest":"{{singleDigest}}","is_manifest_list":false,"size":12345}],"page":1,"has_additional":false}
            """);

        var tag = await fixture.Lookups.Quay.GetTagAsync("prometheus/prometheus", "v1", CancellationToken.None);

        Assert.Equal(12345, tag.CompressedSize);
        Assert.Empty(tag.Platforms);
        Assert.Single(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData("""{"tags":[],"page":1,"has_additional":false}""")]
    [InlineData("""{"tags":[{"name":"other","manifest_digest":null}],"page":1,"has_additional":false}""")]
    public async Task ATagThatIsNotThereIsNotFound(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(latestUrl, body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.GetTagAsync("prometheus/prometheus", "latest", CancellationToken.None));

        Assert.Equal(RegistryFailure.NotFound, failure.Failure);
    }

    [Theory]
    [InlineData("""{"digest":"x","is_manifest_list":true}""")]
    [InlineData("""{"manifest_data":"not json"}""")]
    [InlineData("""{"manifest_data":"[]"}""")]
    [InlineData("""{"manifest_data":7}""")]
    public async Task AManifestListThatIsMissingOrNotJsonIsMalformed(string manifest)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(latestUrl, $$"""{"tags":[{{latestTag}}]}""");
        fixture.Handler.OnJson(manifestUrl, manifest);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.GetTagAsync("prometheus/prometheus", "latest", CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Fact]
    public async Task AManifestListNestedDeeperThanTheBoundIsMalformedToo()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(latestUrl, $$"""{"tags":[{{latestTag}}]}""");
        fixture.Handler.OnJson(manifestUrl, JsonSerializer.Serialize(new { manifest_data = "{\"manifests\":[],\"deep\":" + new string('[', 16) + new string(']', 16) + "}" }));

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.GetTagAsync("prometheus/prometheus", "latest", CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"results":"x"}""")]
    [InlineData("""{"results":[3]}""")]
    [InlineData("""{"results":[{"kind":"repository","name":7}]}""")]
    [InlineData("""{"results":[{"kind":"repository","name":"a","is_public":"yes"}]}""")]
    public async Task ASearchAnswerThatBreaksTheContractIsMalformed(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/find/repositories?query=a&page=1", body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Theory]
    [InlineData("""{"tags":"x"}""")]
    [InlineData("""{}""")]
    [InlineData("""{"tags":[{"name":"a","size":"big"}]}""")]
    [InlineData("""{"tags":[{"name":"a","start_ts":"soon"}]}""")]
    [InlineData("""{"tags":[{"name":"a","start_ts":-1}]}""")]
    [InlineData("""{"tags":[5]}""")]
    public async Task ATagAnswerThatBreaksTheContractIsMalformed(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Fact]
    public async Task ASearchWithoutResultsAndARepositoryWithoutTagsAreEmptyPagesAndNotFailures()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://quay.io/api/v1/find/repositories?query=nothing&page=1", """{"results":[],"has_additional":false,"page":1,"page_size":10}""");
        fixture.Handler.OnJson(tagsUrl, """{"tags":[],"page":1,"has_additional":false}""");

        var found = await fixture.Lookups.Quay.SearchAsync("nothing", 1, CancellationToken.None);
        var tags = await fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None);

        Assert.Empty(found.Items);
        Assert.False(found.HasMore);
        Assert.Empty(tags.Items);
        Assert.False(tags.HasMore);
    }

    [Fact]
    public async Task AMissingRepositoryIsNotFoundAndARateLimitCarriesTheTimeToTryAgain()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(tagsUrl, () => Replies.Status(HttpStatusCode.NotFound));
        fixture.Handler.On(latestUrl, () => Replies.Status(HttpStatusCode.TooManyRequests, ("Retry-After", "45")));

        var missing = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.ListTagsAsync("prometheus/prometheus", null, 1, CancellationToken.None));
        var limited = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Quay.GetTagAsync("prometheus/prometheus", "latest", CancellationToken.None));

        Assert.Equal(RegistryFailure.NotFound, missing.Failure);
        Assert.Equal(RegistryFailure.RateLimited, limited.Failure);
        Assert.Equal(TimeSpan.FromSeconds(45), limited.RetryAfter);
    }

    private static object Result(string owner, string name, string? description, bool isPublic = true, string kind = "repository") => new
    {
        kind,
        title = "repo",
        @namespace = new { title = "org", kind = "organization", name = owner },
        name,
        description,
        is_public = isPublic,
        score = 4
    };
}
