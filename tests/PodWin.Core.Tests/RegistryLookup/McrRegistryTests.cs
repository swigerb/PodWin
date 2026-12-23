using System.Net;
using System.Text;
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

        var page = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", CancellationToken.None);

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
    public async Task ARepositoryWithoutTagsIsAnEmptyListAndMoreThanOneHundredTagsAreCut()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson(tagsUrl, """{"name":"dotnet/aspnet","tags":null}""");
        var many = string.Join(',', Enumerable.Range(1, 150).Select(number => $"\"{number}\""));
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/sdk/tags/list", $$"""{"name":"dotnet/sdk","tags":[{{many}}]}""");

        var none = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", CancellationToken.None);
        var cut = await fixture.Lookups.Mcr.ListTagsAsync("dotnet/sdk", CancellationToken.None);

        Assert.Empty(none.Items);
        Assert.False(none.HasMore);
        Assert.Equal(100, cut.Items.Length);
        Assert.True(cut.HasMore);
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

        var failure = await Assert.ThrowsAsync<RegistryLookupException>(() => fixture.Lookups.Mcr.ListTagsAsync("dotnet/aspnet", CancellationToken.None));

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

        var failure = await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.ListTagsAsync(repository, CancellationToken.None));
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
}
