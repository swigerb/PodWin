using System.Net;
using System.Text;
using System.Text.Json;
using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

public sealed class McrRegistryTests
{
    private const string catalogUrl = "https://mcr.microsoft.com/v2/_catalog";
    private const string tagsUrl = "https://mcr.microsoft.com/v2/dotnet/aspnet/tags/list";
    private const string manifestUrl = "https://mcr.microsoft.com/v2/dotnet/aspnet/manifests/10.0";
    private const string digest = "sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4";

    // The shape of the answer of mcr.microsoft.com for dotnet/aspnet:10.0, with shortened digests.
    private const string manifestList = """
        {"schemaVersion":2,"mediaType":"application/vnd.docker.distribution.manifest.list.v2+json","manifests":[
          {"mediaType":"application/vnd.docker.distribution.manifest.v2+json","size":1580,"digest":"sha256:4244","platform":{"architecture":"amd64","os":"linux"}},
          {"mediaType":"application/vnd.docker.distribution.manifest.v2+json","size":1580,"digest":"sha256:fb5a","platform":{"architecture":"arm","os":"linux","variant":"v7"}},
          {"mediaType":"application/vnd.docker.distribution.manifest.v2+json","size":1580,"digest":"sha256:4377","platform":{"architecture":"arm64","os":"linux"}}]}
        """;

    [Fact]
    public async Task ASearchFiltersTheCatalogOnThePcRanksNamesAndDropsNamesThatBreakTheGrammar()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(catalogUrl, """
            {"repositories":["dotnet/sdk","dotnet/aspnet","azurelinux/base/core","Bad Name","UPPER/case","a//b","dotnet","mssql/server","windows/dotnet-ish"]}
            """);

        var dotnet = await fixture.Lookups.Mcr.SearchAsync("DOTNET", 1, CancellationToken.None);
        var dropped = await fixture.Lookups.Mcr.SearchAsync("name", 1, CancellationToken.None);
        var upper = await fixture.Lookups.Mcr.SearchAsync("upper", 1, CancellationToken.None);

        Assert.True(fixture.Lookups.Mcr.Capabilities.CanSearch);
        Assert.Equal(["dotnet", "dotnet/aspnet", "dotnet/sdk", "windows/dotnet-ish"], dotnet.Items.Select(item => item.Name));
        Assert.All(dotnet.Items, item => Assert.Null(item.Description));
        Assert.False(dotnet.HasMore);
        Assert.Empty(dropped.Items);
        Assert.Empty(upper.Items);
        Assert.Single(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData("dotnet runtime", "dotnet/runtime,dotnet/runtime-deps,dotnet/nightly/runtime,runtime/dotnet-old")]
    [InlineData("  Runtime   DOTNET ", "runtime/dotnet-old,dotnet/nightly/runtime,dotnet/runtime,dotnet/runtime-deps")]
    [InlineData("dotnet/runtime", "dotnet/runtime,dotnet/runtime-deps")]
    [InlineData("dotnet java", "")]
    public async Task EveryWordOfASearchHasToBeInTheNameAndTheLikelyNameComesFirst(string query, string expected)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(catalogUrl, """
            {"repositories":["dotnet/nightly/runtime","runtime/dotnet-old","dotnet/runtime-deps","dotnet/sdk","dotnet/runtime","java/runtime"]}
            """);

        var page = await fixture.Lookups.Mcr.SearchAsync(query, 1, CancellationToken.None);

        Assert.Equal(expected, string.Join(',', page.Items.Select(item => item.Name)));
    }

    [Fact]
    public async Task ASearchWithoutAMatchIsAnEmptyPageAndNotAFailure()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(catalogUrl, """{"repositories":[]}""");

        var page = await fixture.Lookups.Mcr.SearchAsync("anything", 1, CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.False(page.HasMore);
    }

    [Fact]
    public async Task AtMostOneHundredResultsComeBackAtOnceAndTheRestAreOnLaterPages()
    {
        using var fixture = new LookupFixture();
        var names = string.Join(',', Enumerable.Range(1, 250).Select(number => $"\"repo{number:000}\""));
        fixture.Handler.OnJson(catalogUrl, $$"""{"repositories":[{{names}}]}""");

        var first = await fixture.Lookups.Mcr.SearchAsync("repo", 1, CancellationToken.None);
        var third = await fixture.Lookups.Mcr.SearchAsync("repo", 3, CancellationToken.None);
        var fourth = await fixture.Lookups.Mcr.SearchAsync("repo", 4, CancellationToken.None);

        Assert.Equal(100, first.Items.Length);
        Assert.True(first.HasMore);
        Assert.Equal("repo001", first.Items[0].Name);
        Assert.Equal(50, third.Items.Length);
        Assert.False(third.HasMore);
        Assert.Empty(fourth.Items);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"repositories":"dotnet"}""")]
    [InlineData("""{"repositories":null}""")]
    [InlineData("""{"repositories":[1]}""")]
    [InlineData("""{"repositories":["a\ud800"]}""")]
    public async Task AnAnswerThatIsNotARepositoryListIsMalformed(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(catalogUrl, body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("a", 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Fact]
    public async Task AFailedSearchIsNotCached()
    {
        using var fixture = new LookupFixture();
        var answers = new Queue<Func<HttpResponseMessage>>([
            () => Replies.Status(HttpStatusCode.InternalServerError),
            () => Replies.Json("""{"repositories":["dotnet/sdk"]}""")]);
        fixture.Handler.On(catalogUrl, () => answers.Dequeue()());

        await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.SearchAsync("dotnet", 1, CancellationToken.None));
        var page = await fixture.Lookups.Mcr.SearchAsync("dotnet", 1, CancellationToken.None);

        Assert.Equal(["dotnet/sdk"], page.Items.Select(item => item.Name));
        Assert.Equal(2, fixture.Handler.Requests.Count);
    }

    [Fact]
    public async Task ATagListHasNamesOnlyBecauseMcrReportsNothingElseInIt()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, $$"""
            {"name":"dotnet/aspnet","tags":["10.0","10.0-alpine","-bad","a b","UPPER_Ok","{{new string('x', 129)}}"]}
            """);

        var page = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, 1, CancellationToken.None);

        Assert.Equal(["10.0", "10.0-alpine", "UPPER_Ok"], page.Items.Select(tag => tag.Name));
        Assert.All(page.Items, tag =>
        {
            Assert.Null(tag.Digest);
            Assert.Empty(tag.Platforms);
            Assert.Null(tag.CompressedSize);
            Assert.Null(tag.LastUpdated);
        });
        Assert.False(page.HasMore);
    }

    [Fact]
    public async Task ARepositoryWithoutTagsIsAnEmptyPageForEveryPageAndFilter()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, """{"name":"dotnet/aspnet","tags":null}""");

        var none = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, 1, CancellationToken.None);
        var filtered = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "10", 3, CancellationToken.None);

        Assert.Empty(none.Items);
        Assert.False(none.HasMore);
        Assert.Empty(filtered.Items);
        Assert.False(filtered.HasMore);
    }

    // MCR gives every tag in one piece, in alphabetical order. A repository with more than one hundred tags is read
    // once, and the pages are cut on the PC.
    [Fact]
    public async Task APageHoldsAtMostOneHundredTagsAndTheRestAreOnLaterPagesFromOneRequest()
    {
        using var fixture = new LookupFixture();
        var many = string.Join(',', Enumerable.Range(1, 250).Select(number => $"\"tag-{number:000}\""));
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/sdk/tags/list", $$"""{"name":"dotnet/sdk","tags":[{{many}}]}""");

        var first = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/sdk", null, 1, CancellationToken.None);
        var third = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/sdk", null, 3, CancellationToken.None);
        var fourth = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/sdk", null, 4, CancellationToken.None);

        Assert.Equal(100, first.Items.Length);
        Assert.True(first.HasMore);
        Assert.Equal("tag-001", first.Items[0].Name);
        Assert.Equal(50, third.Items.Length);
        Assert.False(third.HasMore);
        Assert.Equal("tag-201", third.Items[0].Name);
        Assert.Empty(fourth.Items);
        Assert.False(fourth.HasMore);
        Assert.Single(fixture.Handler.Requests);
    }

    // The order of the review: dotnet/sdk has 7,229 tags, alphabetical, and its first hundred all start with 10.0. latest
    // is the last tag and 8.0 is far down.
    [Fact]
    public async Task LatestComesFirstThenVersionsFromNewestToOldestThenTheRestInTheOrderOfTheRegistry()
    {
        using var fixture = new LookupFixture();
        var alphabetical = new List<string> { "10.0", "10.0-alpine", "10.0.100", "10.0.99", "10.0.100-bookworm-slim", "11.0.100", "11.0", "2.1", "8.0", "8.0.100", "9.0", "9.0.0-rc.1", "nightly", "latest" };
        alphabetical.AddRange(Enumerable.Range(1, 120).Select(number => $"a-{number:000}"));
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/sdk/tags/list", Tags("dotnet/sdk", alphabetical));

        var page = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/sdk", null, 1, CancellationToken.None);

        Assert.Equal(
            ["latest", "11.0.100", "11.0", "10.0.100", "10.0.99", "10.0", "9.0", "8.0.100", "8.0", "2.1",
                "10.0-alpine", "10.0.100-bookworm-slim", "9.0.0-rc.1", "nightly", "a-001"],
            page.Items.Take(15).Select(tag => tag.Name));
        Assert.True(page.HasMore);
    }

    // The numbers are compared as numbers, not as text, however long they are. Versions that are equal keep the order of
    // the registry.
    [Fact]
    public async Task VersionsAreComparedAsNumbersOfAnyLengthAndEqualOnesKeepTheRegistryOrder()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/sdk/tags/list", Tags("dotnet/sdk",
        [
            "1.99999999999999999999", "1.100000000000000000000", "1.9", "1.10", "08", "8", "8.0", "8.0.0", "007", "7", "1", "1.0", "10", "9"
        ]));

        var page = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/sdk", null, 1, CancellationToken.None);

        Assert.Equal(
            ["10", "9", "08", "8", "8.0", "8.0.0", "007", "7", "1.100000000000000000000", "1.99999999999999999999", "1.10", "1.9", "1", "1.0"],
            page.Items.Select(tag => tag.Name));
    }

    // The filter text and the page are never sent: only the plain tag list is scripted, and any other address fails the test.
    [Fact]
    public async Task AFilterTextIgnoresLetterCaseKeepsTheOrderAndNeverLeavesThePc()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, Tags("dotnet/aspnet", ["10.0", "10.0-alpine", "10.0-Alpine-amd64", "8.0", "8.0-alpine", "latest", "9.0", "alpine"]));

        var alpine = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "ALPINE", 1, CancellationToken.None);
        var version = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "8.0", 1, CancellationToken.None);
        var latest = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", " lat ", 1, CancellationToken.None);
        var none = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "no-such-tag", 2, CancellationToken.None);

        Assert.Equal(["10.0-alpine", "10.0-Alpine-amd64", "8.0-alpine", "alpine"], alpine.Items.Select(tag => tag.Name));
        Assert.Equal(["8.0", "8.0-alpine"], version.Items.Select(tag => tag.Name));
        Assert.Equal(["latest"], latest.Items.Select(tag => tag.Name));
        Assert.Empty(none.Items);
        Assert.False(none.HasMore);
        var request = Assert.Single(fixture.Handler.Requests);
        Assert.Equal(tagsUrl, request.Uri.AbsoluteUri);
        Assert.Equal("", request.Uri.Query);
    }

    [Fact]
    public async Task AFilterAppliesBeforeTheOrderAndThePages()
    {
        using var fixture = new LookupFixture();
        var names = Enumerable.Range(1, 120).Select(number => $"a-{number:000}").Concat(["1.0", "2.0", "latest"]);
        fixture.Handler.OnJson(tagsUrl, Tags("dotnet/aspnet", [.. names]));

        var first = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "A", 1, CancellationToken.None);
        var second = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "a", 2, CancellationToken.None);
        var versions = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", ".", 1, CancellationToken.None);

        // 121 tags hold an a, and latest is one of them, so it comes first and the pages are cut after the filter.
        Assert.Equal(["latest", "a-001", "a-002"], first.Items.Take(3).Select(tag => tag.Name));
        Assert.Equal(100, first.Items.Length);
        Assert.True(first.HasMore);
        Assert.Equal(21, second.Items.Length);
        Assert.False(second.HasMore);
        Assert.Equal(["2.0", "1.0"], versions.Items.Select(tag => tag.Name));
        Assert.False(versions.HasMore);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task ATagPageOutsideOneToOneThousandIsRefusedBeforeAnyRequest(int page)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, page, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData("tab\there")]
    [InlineData("bell\u0007")]
    public async Task AFilterWithControlCharactersIsRefusedBeforeAnyRequestWithoutRepeatingIt(string filter)
    {
        using var fixture = new LookupFixture();

        var failure = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", filter, 1, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
        Assert.DoesNotContain("tab", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("bell", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFilterOfMoreThanOneHundredTwentyEightCharactersIsRefusedAndABlankOneIsNoFilter()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, Tags("dotnet/aspnet", ["1", "2"]));

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", new string('x', 129), 1, CancellationToken.None));
        var longest = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", new string('x', 128), 1, CancellationToken.None);
        var blank = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "   ", 1, CancellationToken.None);

        Assert.Empty(longest.Items);
        Assert.Equal(["2", "1"], blank.Items.Select(tag => tag.Name));
    }

    [Fact]
    public async Task ATagListIsCachedWhatEverTheFilterAndThePageAndAFailureIsNot()
    {
        using var fixture = new LookupFixture();
        var answers = new Queue<Func<HttpResponseMessage>>([
            () => Replies.Status(HttpStatusCode.InternalServerError),
            () => Replies.Json(Tags("dotnet/aspnet", ["1", "2"])),
            () => Replies.Json(Tags("dotnet/aspnet", ["1", "2"]))]);
        fixture.Handler.On(tagsUrl, () => answers.Dequeue()());

        await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, 1, CancellationToken.None));
        await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, 1, CancellationToken.None);
        await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "1", 1, CancellationToken.None);
        await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, 2, CancellationToken.None);
        Assert.Equal(2, fixture.Handler.Requests.Count);

        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", "2", 1, CancellationToken.None);
        Assert.Equal(3, fixture.Handler.Requests.Count);
    }

    [Theory]
    [InlineData("""{"name":"another/repository","tags":["1"]}""")]
    [InlineData("""{"name":"dotnet/aspnet"}""")]
    [InlineData("""{"name":"dotnet/aspnet","tags":"1"}""")]
    [InlineData("""{"name":"dotnet/aspnet","tags":[1]}""")]
    public async Task ATagListThatIsNotForTheRepositoryOrNotAListIsMalformed(string body)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, body);

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", null, 1, CancellationToken.None));

        Assert.Equal(RegistryFailure.Malformed, failure.Failure);
    }

    [Fact]
    public async Task AManifestListGivesItsPlatformsAndTheDigestWithoutASizeOrADate()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(manifestUrl, manifestList, ("Docker-Content-Digest", digest));

        var tag = await fixture.Lookups.Mcr.GetTagAsync("dotnet/aspnet", "10.0", CancellationToken.None);

        Assert.Equal("10.0", tag.Name);
        Assert.Equal(digest, tag.Digest);
        Assert.Equal(["linux/amd64", "linux/arm/v7", "linux/arm64"], tag.Platforms.Select(platform => platform.Name));
        // The size of an entry in a manifest list is the size of its manifest, never of the image.
        Assert.All(tag.Platforms, platform => Assert.Null(platform.CompressedSize));
        Assert.Null(tag.CompressedSize);
        Assert.Null(tag.LastUpdated);
        var request = Assert.Single(fixture.Handler.Requests);
        Assert.Contains("application/vnd.oci.image.index.v1+json", request.Accept, StringComparison.Ordinal);
        Assert.Contains("application/vnd.docker.distribution.manifest.list.v2+json", request.Accept, StringComparison.Ordinal);
        Assert.Contains("application/vnd.oci.image.manifest.v1+json", request.Accept, StringComparison.Ordinal);
        Assert.Contains("application/vnd.docker.distribution.manifest.v2+json", request.Accept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAttestationIsNotAPlatformAndAnEntryWithoutAPlatformIsSkipped()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(manifestUrl, """
            {"manifests":[
              {"digest":"sha256:1","platform":{"architecture":"amd64","os":"linux"}},
              {"digest":"sha256:2","platform":{"architecture":"unknown","os":"unknown"}},
              {"digest":"sha256:3"},
              {"digest":"sha256:4","platform":{"architecture":"Bad Arch","os":"linux"}},
              {"digest":"sha256:5","platform":{"architecture":"arm64","os":"linux","variant":"v8"}},
              {"digest":"sha256:6","platform":{"architecture":"amd64","os":"linux"}}]}
            """);

        var tag = await fixture.Lookups.Mcr.GetTagAsync("dotnet/aspnet", "10.0", CancellationToken.None);

        Assert.Equal(["linux/amd64", "linux/arm64/v8"], tag.Platforms.Select(platform => platform.Name));
        Assert.Null(tag.Digest);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("sha256:xyz")]
    [InlineData("sha512:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4")]
    [InlineData("SHA256:48D998547A4ABABD526E52F9D11420393CA8671648025978813EC7F46FEAE8B4")]
    public async Task ADigestThatIsMissingOrNotWellFormedIsNull(string? header)
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(manifestUrl, () => header is null
            ? Replies.Json(manifestList)
            : Replies.Json(manifestList, HttpStatusCode.OK, ("Docker-Content-Digest", header)));

        var tag = await fixture.Lookups.Mcr.GetTagAsync("dotnet/aspnet", "10.0", CancellationToken.None);

        Assert.Null(tag.Digest);
        Assert.Equal(3, tag.Platforms.Length);
    }

    [Fact]
    public async Task ASingleManifestHasNoPlatformsAndSoNothingCanBeSaidAboutTheArchitecture()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/mssql/server/manifests/2022-latest", """
            {"schemaVersion":2,"mediaType":"application/vnd.oci.image.manifest.v1+json","config":{"digest":"sha256:99b1"},"layers":[{"size":10}]}
            """, ("Docker-Content-Digest", digest));

        var tag = await fixture.Lookups.Mcr.GetTagAsync("mssql/server", "2022-latest", CancellationToken.None);

        Assert.Equal(digest, tag.Digest);
        Assert.Empty(tag.Platforms);
        Assert.Equal(ArchitectureSupport.Unknown, tag.SupportFor(RuntimeArchitecture.Arm64));
        Assert.Null(tag.CompressedSize);
    }

    [Fact]
    public async Task AnUnknownTagIsNotFoundAndAnAnswerThatIsNoManifestIsMalformed()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.On(manifestUrl, () => Replies.Status(HttpStatusCode.NotFound));
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/sdk/manifests/10.0", """{"errors":[{"code":"X"}]}""");

        var missing = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.GetTagAsync("dotnet/aspnet", "10.0", CancellationToken.None));
        var odd = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.GetTagAsync("dotnet/sdk", "10.0", CancellationToken.None));

        Assert.Equal(RegistryFailure.NotFound, missing.Failure);
        Assert.Equal(RegistryFailure.Malformed, odd.Failure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Upper")]
    [InlineData("a//b")]
    [InlineData("dotnet/aspnet:10.0")]
    [InlineData("../etc")]
    [InlineData("a b")]
    public async Task ARepositoryThatBreaksTheGrammarIsRefusedBeforeAnyRequest(string repository)
    {
        using var fixture = new LookupFixture();

        var failure = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.ListTagsAsync(repository, null, 1, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.GetTagAsync(repository, "1", CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
        if (repository.Length > 0)
            Assert.DoesNotContain(repository, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("a b")]
    [InlineData("a/b")]
    public async Task ATagThatBreaksTheGrammarIsRefusedBeforeAnyRequest(string tag)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.GetTagAsync("dotnet/aspnet", tag, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tab\there")]
    public async Task SearchTextThatIsEmptyOrHasControlCharactersIsRefusedBeforeAnyRequest(string query)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.SearchAsync(query, 1, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Fact]
    public async Task SearchTextOfMoreThanOneHundredCharactersIsRefusedBeforeAnyRequest()
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.SearchAsync(new string('q', 101), 1, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task APageOutsideOneToOneThousandIsRefusedBeforeAnyRequest(int page)
    {
        using var fixture = new LookupFixture();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Lookups.Mcr.SearchAsync("a", page, CancellationToken.None));

        Assert.Empty(fixture.Handler.Requests);
    }

    [Fact]
    public void ATagResultSaysWhetherItRunsOnThisPcAndNeverGuessesWhenItDoesNotKnow()
    {
        var both = Tag(("linux", "amd64", null), ("linux", "arm64", "v8"), ("windows", "amd64", null));
        var windowsOnly = Tag(("windows", "amd64", null));

        Assert.Equal(ArchitectureSupport.Supported, both.SupportFor(RuntimeArchitecture.X64));
        Assert.Equal(ArchitectureSupport.Supported, both.SupportFor(RuntimeArchitecture.Arm64));
        Assert.Equal(ArchitectureSupport.NotSupported, windowsOnly.SupportFor(RuntimeArchitecture.X64));
        Assert.Equal(ArchitectureSupport.Unknown, both.SupportFor(RuntimeArchitecture.Unknown));
        Assert.Equal(ArchitectureSupport.Unknown, Tag().SupportFor(RuntimeArchitecture.X64));
    }

    private static RegistryTagResult Tag(params (string Os, string Architecture, string? Variant)[] platforms) =>
        new("1", null, [.. platforms.Select(platform => new RegistryPlatform(platform.Os, platform.Architecture, platform.Variant, null))], null, null);

    private static string Tags(string repository, IEnumerable<string> names) =>
        JsonSerializer.Serialize(new { name = repository, tags = names });
}
