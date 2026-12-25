using System.Net;
using PodWin.Core.Tests.RegistryLookup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The first-use notice of each registry says what that registry receives. These tests drive the real lookups through the
// dialog's view model, with a transport that answers only what a test scripted and records every request, and hold the words
// of the notice against the requests that were sent: the hosts, and whether the search text, a tag filter and a name were in
// them.
public sealed class ImagePickerNoticeTests
{
    private static readonly string digest = "sha256:" + new string('b', 64);
    private static readonly string[] allHosts = ["mcr.microsoft.com", "hub.docker.com", "auth.docker.io", "registry-1.docker.io", "quay.io"];

    private static async Task<PickerFixture> OpenAsync(LookupFixture lookups) => await PickerFixture.OpenAsync(
        registries: new(lookups.Lookups.Mcr, lookups.Lookups.DockerHub, lookups.Lookups.Quay), time: lookups.Clock);

    private static void Select(ImagePickerViewModel picker, ImagePickerSource source) =>
        picker.SourceIndex = picker.SourceOptions.ToList().FindIndex(option => option.Source == source);

    [Fact]
    public async Task TheNoticeOfMicrosoftArtifactRegistryNamesTheHostAndSaysThatNoSearchTextAndNoTagFilterIsSent()
    {
        using var lookups = new LookupFixture();
        lookups.Handler.OnJson("https://mcr.microsoft.com/v2/_catalog", """{"repositories":["dotnet/aspnet","dotnet/sdk"]}""");
        lookups.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/aspnet/tags/list", """{"name":"dotnet/aspnet","tags":["10.0","latest"]}""");
        lookups.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/aspnet/manifests/10.0", """{"manifests":[]}""", ("Docker-Content-Digest", digest));
        var picker = (await OpenAsync(lookups)).Picker;
        Select(picker, ImagePickerSource.MicrosoftArtifactRegistry);
        picker.LiveQuery = "NET/ASP";

        await picker.SearchAsync();
        var notice = picker.Live.FirstUseBody;
        Assert.Empty(lookups.Handler.Requests);
        await picker.AllowAndSearchAsync();
        await picker.OpenRepositoryAsync(Assert.Single(picker.Live.Repositories));
        picker.TagFilter = "LATE";
        await picker.ApplyTagFilterAsync();
        picker.ExactTag = "10.0";
        await picker.LookUpTagAsync();

        var urls = lookups.Handler.Requests.Select(request => request.Uri.AbsoluteUri).ToArray();
        Assert.Equal(3, urls.Length);
        Assert.Equal(["mcr.microsoft.com"], lookups.Handler.Requests.Select(request => request.Uri.Host).Distinct());
        Assert.All(lookups.Handler.Requests, request =>
        {
            Assert.Null(request.Authorization);
            Assert.False(request.HasCookie);
        });
        Assert.DoesNotContain(urls, url => url.Contains("NET", StringComparison.Ordinal) || url.Contains("ASP", StringComparison.Ordinal));
        Assert.DoesNotContain(urls, url => url.Contains("LATE", StringComparison.Ordinal));
        Assert.Contains("(mcr.microsoft.com)", notice, StringComparison.Ordinal);
        Assert.Contains("so the registry receives no search text and no tag filter", notice, StringComparison.Ordinal);
        Assert.Contains("the name of a repository when you open it, and the name of a tag when you look one up", notice, StringComparison.Ordinal);
        Assert.Contains("this PC's IP address", notice, StringComparison.Ordinal);
        Assert.Contains("PodWin sends no account and no identifier.", notice, StringComparison.Ordinal);
        Assert.All(allHosts.Where(host => host != "mcr.microsoft.com"), host => Assert.DoesNotContain(host, notice, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheNoticeOfQuayNamesTheHostAndSaysThatTheSearchTextTheRepositoryTheTagFilterAndTheTagAreSent()
    {
        using var lookups = new LookupFixture();
        const string repository = "https://quay.io/api/v1/repository/prometheus/prometheus/tag/";
        lookups.Handler.OnJson(
            "https://quay.io/api/v1/find/repositories?query=PROM&page=1",
            """{"results":[{"kind":"repository","name":"prometheus","namespace":{"name":"prometheus"},"is_public":true,"description":"d"}],"has_additional":false}""");
        lookups.Handler.OnJson(repository + "?limit=100&page=1&onlyActiveTags=true", """{"tags":[{"name":"v1"},{"name":"v2"}],"has_additional":false}""");
        lookups.Handler.OnJson(repository + "?limit=100&page=1&onlyActiveTags=true&filter_tag_name=like%3AVER", """{"tags":[{"name":"v1"}],"has_additional":false}""");
        lookups.Handler.OnJson(
            repository + "?specificTag=v1&onlyActiveTags=true",
            $$"""{"tags":[{"name":"v1","manifest_digest":"{{digest}}","size":5,"start_ts":1767225600,"is_manifest_list":false}]}""");
        var picker = (await OpenAsync(lookups)).Picker;
        Select(picker, ImagePickerSource.Quay);
        picker.LiveQuery = "PROM";

        await picker.SearchAsync();
        var notice = picker.Live.FirstUseBody;
        Assert.Empty(lookups.Handler.Requests);
        await picker.AllowAndSearchAsync();
        await picker.OpenRepositoryAsync(Assert.Single(picker.Live.Repositories));
        picker.TagFilter = "VER";
        await picker.ApplyTagFilterAsync();
        picker.ExactTag = "v1";
        await picker.LookUpTagAsync();

        var urls = lookups.Handler.Requests.Select(request => request.Uri.AbsoluteUri).ToArray();
        Assert.Equal(["quay.io"], lookups.Handler.Requests.Select(request => request.Uri.Host).Distinct());
        Assert.All(lookups.Handler.Requests, request =>
        {
            Assert.Null(request.Authorization);
            Assert.False(request.HasCookie);
        });
        Assert.Contains(urls, url => url.Contains("query=PROM", StringComparison.Ordinal));
        Assert.Contains(urls, url => url.Contains("like%3AVER", StringComparison.Ordinal));
        Assert.Contains(urls, url => url.Contains("specificTag=v1", StringComparison.Ordinal));
        Assert.Contains("(quay.io)", notice, StringComparison.Ordinal);
        Assert.Contains("receives the text that you search for, the name of a repository when you open it, and the tag filter or tag name that you enter", notice, StringComparison.Ordinal);
        Assert.Contains("this PC's IP address", notice, StringComparison.Ordinal);
        Assert.Contains("PodWin sends no account and no identifier.", notice, StringComparison.Ordinal);
        Assert.All(allHosts.Where(host => host != "quay.io"), host => Assert.DoesNotContain(host, notice, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheNoticeOfDockerHubNamesTheThreeHostsOfTheLookAndThePullLimitAndSaysThatTheLimitHostsGetNoNameOfTheirOwn()
    {
        using var lookups = new LookupFixture();
        const string tagJson = """
            {"name":"alpine","digest":null,"last_updated":"2026-12-09T22:50:54Z","full_size":1000,
             "images":[{"architecture":"amd64","variant":null,"os":"linux","size":1000}]}
            """;
        lookups.Handler.OnJson(
            "https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags?page_size=100&page=1",
            $$"""{"count":1,"next":null,"previous":null,"results":[{{tagJson}}]}""");
        lookups.Handler.OnJson("https://hub.docker.com/v2/namespaces/library/repositories/nginx/tags/alpine", tagJson);
        lookups.Handler.OnJson("https://auth.docker.io/token?service=registry.docker.io&scope=repository:ratelimitpreview/test:pull", """{"token":"abc.def"}""");
        lookups.Handler.On(
            "https://registry-1.docker.io/v2/ratelimitpreview/test/manifests/latest",
            () => Replies.Json("", HttpStatusCode.OK, ("ratelimit-limit", "100;w=21600"), ("ratelimit-remaining", "87;w=21600")));
        var picker = (await OpenAsync(lookups)).Picker;
        Select(picker, ImagePickerSource.DockerHub);
        picker.LiveQuery = "nginx";

        await picker.SearchAsync();
        var notice = picker.Live.FirstUseBody;
        Assert.Empty(lookups.Handler.Requests);
        await picker.AllowAndSearchAsync();
        picker.ExactTag = "alpine";
        await picker.LookUpTagAsync();

        var requests = lookups.Handler.Requests;
        Assert.Equal(["hub.docker.com", "auth.docker.io", "registry-1.docker.io"], requests.Select(request => request.Uri.Host).Distinct());
        Assert.All(requests.Where(request => request.Uri.Host != "hub.docker.com"),
            request => Assert.DoesNotContain("nginx", request.Uri.AbsoluteUri, StringComparison.Ordinal));
        Assert.All(requests.Where(request => request.Uri.Host == "hub.docker.com"),
            request => Assert.Contains("/library/repositories/nginx/tags", request.Uri.AbsoluteUri, StringComparison.Ordinal));
        Assert.Equal(
            "Docker Hub reports 87 of 100 anonymous pulls left for your internet address per 6 hours. Others on your network share them.",
            picker.Live.AllowanceText);
        // The only token is the anonymous one that auth.docker.io issued, and it goes to registry-1.docker.io alone. No cookie is
        // sent, and the program name is all that tells the host who asks.
        Assert.Equal(["registry-1.docker.io"], requests.Where(request => request.Authorization is not null).Select(request => request.Uri.Host));
        Assert.Equal("Bearer abc.def", Assert.Single(requests, request => request.Authorization is not null).Authorization);
        Assert.All(requests, request =>
        {
            Assert.False(request.HasCookie);
            Assert.Equal("PodWin", request.UserAgent);
        });
        Assert.Contains("Docker Hub (hub.docker.com) receives the exact repository name that you look up, and the name of a tag when you look one up", notice, StringComparison.Ordinal);
        Assert.Contains("also contacts auth.docker.io and registry-1.docker.io", notice, StringComparison.Ordinal);
        Assert.Contains("They receive only a fixed test name and no text of yours.", notice, StringComparison.Ordinal);
        Assert.Contains("auth.docker.io gives PodWin an anonymous token, and PodWin hands it only to registry-1.docker.io.", notice, StringComparison.Ordinal);
        Assert.Contains("this PC's IP address", notice, StringComparison.Ordinal);
        Assert.Contains("PodWin sends no account and no identifier.", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("quay.io", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("mcr.microsoft.com", notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegistryThatNeverAnswersEndsInTheTimeoutMessageAfterFifteenSecondsWithOneRequestAndTheDialogIsNotStuck()
    {
        using var lookups = new LookupFixture();
        var arrived = new TaskCompletionSource();
        lookups.Handler.OnSilence("https://quay.io/api/v1/find/repositories?query=SLOW&page=1", arrived);
        lookups.Handler.OnJson(
            "https://quay.io/api/v1/find/repositories?query=FAST&page=1",
            """{"results":[{"kind":"repository","name":"prometheus","namespace":{"name":"prometheus"},"is_public":true,"description":"d"}],"has_additional":false}""");
        var picker = (await OpenAsync(lookups)).Picker;
        Select(picker, ImagePickerSource.Quay);
        picker.LiveQuery = "SLOW";
        await picker.SearchAsync();

        var waiting = picker.AllowAndSearchAsync();
        await LookupFixture.WaitUntilAskedAsync(arrived, waiting);

        Assert.True(picker.Live.IsWorking);
        Assert.Equal("Searching Quay.io…", picker.Live.Status);
        lookups.Clock.Advance(TimeSpan.FromSeconds(14));
        Assert.False(waiting.IsCompleted);

        lookups.Clock.Advance(TimeSpan.FromSeconds(1));
        await waiting;

        Assert.False(picker.Live.IsWorking);
        Assert.True(picker.Live.IsError);
        Assert.Equal("Quay.io didn't answer in time. Try again in a moment.", picker.Live.Status);
        Assert.Single(lookups.Handler.Requests);

        // The person is not stuck: another search works at once, and nothing was repeated by itself.
        picker.LiveQuery = "FAST";
        await picker.SearchAsync();

        Assert.False(picker.Live.IsError);
        Assert.Equal("Repositories found: 1.", picker.Live.Status);
        Assert.Equal(2, lookups.Handler.Requests.Count);
    }

    // Every way that the real transport can fail, with the real lookups in the dialog: one request, never repeated, one plain
    // message that says what to do, and none of the words of the response.
    [Theory]
    [InlineData("offline", "PodWin couldn't reach Quay.io. Check your network connection, then try again.")]
    [InlineData("429", "Quay.io is limiting requests. Try again later.")]
    [InlineData("403", "Quay.io refused the request. Try again later, or choose Type a reference in From.")]
    [InlineData("302", "Quay.io sent PodWin to another address. PodWin doesn't follow redirects. Try again later, or choose Type a reference in From.")]
    [InlineData("404", "Quay.io sent an answer that PodWin can't use. Try again later, or choose Type a reference in From.")]
    [InlineData("garbage", "Quay.io sent an answer that PodWin can't use. Try again later, or choose Type a reference in From.")]
    public async Task EachFailureOfTheRealTransportEndsInItsOwnMessageWithOneRequestAndNoneOfTheWordsOfTheResponse(string failure, string expected)
    {
        using var lookups = new LookupFixture();
        const string url = "https://quay.io/api/v1/find/repositories?query=PROM&page=1";
        switch (failure)
        {
            case "offline":
                lookups.Handler.On(url, () => throw new HttpRequestException("no network"));
                break;
            case "garbage":
                lookups.Handler.OnJson(url, "response text that must not reach an error message");
                break;
            default:
                lookups.Handler.On(url, () => Replies.Status(Enum.Parse<HttpStatusCode>(failure)));
                break;
        }
        var picker = (await OpenAsync(lookups)).Picker;
        Select(picker, ImagePickerSource.Quay);
        picker.LiveQuery = "PROM";
        await picker.SearchAsync();

        await picker.AllowAndSearchAsync();

        Assert.Equal(expected, picker.Live.Status);
        Assert.True(picker.Live.IsError);
        Assert.False(picker.Live.IsWorking);
        Assert.Empty(picker.Live.Repositories);
        Assert.Single(lookups.Handler.Requests);
        Assert.DoesNotContain("response text", picker.Live.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("response text", picker.LiveAnnouncement, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARateLimitedAnswerWithATimeSaysWhenToTryAgainThroughTheRealTransport()
    {
        using var lookups = new LookupFixture();
        lookups.Handler.On(
            "https://quay.io/api/v1/find/repositories?query=PROM&page=1",
            () => Replies.Status(HttpStatusCode.TooManyRequests, ("Retry-After", "90")));
        var picker = (await OpenAsync(lookups)).Picker;
        Select(picker, ImagePickerSource.Quay);
        picker.LiveQuery = "PROM";
        await picker.SearchAsync();

        await picker.AllowAndSearchAsync();

        var at = lookups.Clock.GetLocalNow().AddSeconds(90).ToString("t", System.Globalization.CultureInfo.CurrentCulture);
        Assert.Equal($"Quay.io is limiting requests. Try again after {at}.", picker.Live.Status);
        Assert.Single(lookups.Handler.Requests);
    }

    [Fact]
    public void EveryNoticeIsTranslatedAndKeepsTheHostsThatItNamesInEveryLanguage()
    {
        var strings = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings");
        var hostsByKey = new Dictionary<string, string[]>
        {
            ["ImagePickerFirstUseMcr"] = ["mcr.microsoft.com"],
            ["ImagePickerFirstUseDockerHub"] = ["hub.docker.com", "auth.docker.io", "registry-1.docker.io"],
            ["ImagePickerFirstUseQuay"] = ["quay.io"]
        };
        foreach (var language in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var resources = System.Xml.Linq.XDocument.Load(Path.Combine(strings, language, "Resources.resw")).Root!.Elements("data")
                .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
            foreach (var (key, hosts) in hostsByKey)
            {
                Assert.All(hosts, host => Assert.Contains(host, resources[key], StringComparison.Ordinal));
                Assert.All(allHosts.Except(hosts), host => Assert.DoesNotContain(host, resources[key], StringComparison.Ordinal));
            }
        }
    }
}
