using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;
using PodWin.Core.Tests.RegistryLookup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Check for updates: what is compared, what is asked and what is shown. Every registry answer here is a saved one.
public sealed class ImageUpdatesTests
{
    private static readonly string oldDigest = Digest('a');
    private static readonly string newDigest = Digest('b');
    private static readonly string oldAmd64 = Digest('c');
    private static readonly string newAmd64 = Digest('d');
    private static readonly string arm64 = Digest('e');

    private static string Digest(char fill) => "sha256:" + new string(fill, 64);

    private static ImageSummary Image(string repository, string tag = "latest", char id = '1') =>
        new("sha256:" + new string(id, 64), repository, tag, "8 MB");

    private static ImageInspect Inspect(params string[] digests) => new()
    {
        Id = Digest('1'), RepoDigests = digests, Parent = "", Comment = "", Created = "", Author = "",
        Architecture = "amd64", Os = "linux", Size = 1
    };

    private static RegistryPlatform Platform(string architecture, string? digest) => new("linux", architecture, null, null) { Digest = digest };

    private static RegistryTagResult Tag(string? digest, params RegistryPlatform[] platforms) => new("latest", digest, [.. platforms], null, null);

    private static Task<ImageUpdateResult> CompareAsync(
        RegistryTagResult offered, Func<string, CancellationToken, Task<ImmutableArray<RegistryPlatform>>>? earlier = null,
        params string[] digests) =>
        ImageUpdateCheck.CompareAsync([.. digests], "linux", "amd64", offered, earlier, CancellationToken.None);

    [Fact]
    public async Task TheSameDigestIsUpToDateAndANewDigestAloneNeverSaysWhatChanged()
    {
        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(Tag(oldDigest), null, oldDigest));
        var notCompared = new ImageUpdateResult(ImageUpdateState.UpdateAvailable, ImageUpdateReason.PlatformNotCompared);
        Assert.Equal(notCompared, await CompareAsync(Tag(newDigest), null, oldDigest));
        Assert.Equal(notCompared, await CompareAsync(Tag(newDigest, Platform("amd64", newAmd64)), null, oldDigest));
        // Pulled twice: any digest that WSLc has for the repository counts.
        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(Tag(newDigest), null, oldDigest, newDigest));
    }

    [Fact]
    public async Task ATagOfSeveralPlatformsIsComparedForThePlatformOfTheLocalImage()
    {
        var offered = Tag(newDigest, Platform("amd64", newAmd64), Platform("arm64", arm64));

        // Only the ARM64 image behind the tag changed.
        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(offered, Earlier(newAmd64), oldDigest));
        Assert.Equal(new(ImageUpdateState.UpdateAvailable), await CompareAsync(offered, Earlier(oldAmd64), oldDigest));
        // Pulled by the digest of its platform.
        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(offered, null, newAmd64));
        // Docker Hub can't tell what an earlier digest held, and a registry may have deleted it.
        var notCompared = new ImageUpdateResult(ImageUpdateState.UpdateAvailable, ImageUpdateReason.PlatformNotCompared);
        Assert.Equal(notCompared, await CompareAsync(offered, null, oldDigest));
        Assert.Equal(notCompared, await CompareAsync(offered,
            (_, _) => throw new RegistryLookupException(RegistryFailure.NotFound), oldDigest));
        Assert.Equal(notCompared, await CompareAsync(
            Tag(newDigest, Platform("amd64", null), Platform("arm64", null)), Earlier(oldAmd64), oldDigest));

        static Func<string, CancellationToken, Task<ImmutableArray<RegistryPlatform>>> Earlier(string amd64) => (digest, _) =>
        {
            Assert.Equal(oldDigest, digest);
            return Task.FromResult<ImmutableArray<RegistryPlatform>>([Platform("amd64", amd64), Platform("arm64", Digest('f'))]);
        };
    }

    // A publisher can add an attestation or drop a platform. The tag then has a new digest, and this image is still the same.
    [Fact]
    public async Task ATagWithThisPlatformAloneIsComparedToo()
    {
        var offered = Tag(newDigest, Platform("amd64", newAmd64));

        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(offered,
            (_, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([Platform("amd64", newAmd64)]), oldDigest));
        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(offered,
            (_, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([Platform("amd64", newAmd64), Platform("arm64", arm64)]), oldDigest));
        Assert.Equal(new(ImageUpdateState.UpdateAvailable), await CompareAsync(offered,
            (_, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([Platform("amd64", oldAmd64)]), oldDigest));
    }

    // quay.io/almalinuxorg/almalinux lists amd64 and amd64/v2. The local image doesn't say which of them it is.
    [Fact]
    public async Task AChangeOfAnotherVariantIsNeverAnUpdateWithoutAReservation()
    {
        var plain = Platform("amd64", oldAmd64);
        var variant = Platform("amd64", Digest('1')) with { Variant = "v2" };
        var rebuilt = Platform("amd64", Digest('2')) with { Variant = "v2" };

        Assert.Equal(new(ImageUpdateState.UpToDate), await CompareAsync(Tag(newDigest, plain, variant),
            (_, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([plain]), oldDigest));
        Assert.Equal(new(ImageUpdateState.UpdateAvailable, ImageUpdateReason.PlatformNotCompared),
            await CompareAsync(Tag(newDigest, plain, rebuilt),
                (_, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([plain, variant]), oldDigest));
        Assert.Equal(new(ImageUpdateState.UpdateAvailable), await CompareAsync(Tag(newDigest, Platform("amd64", newAmd64), rebuilt),
            (_, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([plain, variant]), oldDigest));
    }

    [Fact]
    public async Task ClosingWhileAReadFailsOnlyEndsTheCheck()
    {
        using var closed = new CancellationTokenSource();
        var fixture = new Fixture { Local = { ["quay.io/team/one"] = Inspect("quay.io/team/one@" + oldDigest) } };
        fixture.Quay.OnTag = (_, _, _) =>
        {
            closed.Cancel();
            throw new IOException("Synthetic failure.");
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Open(Image("quay.io/team/one")).CheckAsync(closed.Token));
    }

    [Theory]
    [InlineData(RegistryFailure.RateLimited, 1)]
    [InlineData(RegistryFailure.Offline, 1)]
    [InlineData(RegistryFailure.TimedOut, 1)]
    [InlineData(RegistryFailure.NotFound, 4)]
    public async Task ARegistryThatStopsAnsweringAboutEarlierDigestsIsNotAskedAgain(RegistryFailure failure, int reads)
    {
        var fixture = new Fixture
        {
            Local =
            {
                ["quay.io/team/one"] = Inspect("quay.io/team/one@" + oldDigest, "quay.io/team/one@" + arm64),
                ["quay.io/team/two"] = Inspect("quay.io/team/two@" + oldDigest, "quay.io/team/two@" + arm64)
            }
        };
        fixture.Quay.OnTag = (_, _, _) => Task.FromResult(Tag(newDigest, Platform("amd64", newAmd64), Platform("arm64", Digest('f'))));
        fixture.Quay.OnPlatforms = (_, _, _) => throw new RegistryLookupException(failure);
        var check = fixture.Open(Image("quay.io/team/one"), Image("quay.io/team/two"));

        await check.CheckAsync(CancellationToken.None);

        Assert.Equal(reads, fixture.Quay.Calls.Count(call => call.StartsWith("platforms:", StringComparison.Ordinal)));
        Assert.Equal(reads == 1 ? 1 : 2, fixture.Quay.Calls.Count(call => call.StartsWith("tag:", StringComparison.Ordinal)));
        Assert.Equal("Quay.io changed this tag. PodWin can't tell whether the image for this processor type changed.", check.Rows[0].Detail);
        Assert.Equal(reads == 1, check.Rows[1].IsUnknown);
    }

    [Fact]
    public async Task WithoutADigestOrThePlatformTheAnswerIsNotKnown()
    {
        Assert.Equal(ImageUpdateResult.CannotTell(ImageUpdateReason.LocalImage), await CompareAsync(Tag(newDigest)));
        Assert.Equal(ImageUpdateResult.CannotTell(ImageUpdateReason.NoDigest), await CompareAsync(Tag(null), null, oldDigest));
        Assert.Equal(ImageUpdateResult.CannotTell(ImageUpdateReason.NoPlatform),
            await CompareAsync(Tag(newDigest, Platform("arm64", arm64)), null, oldDigest));
    }

    [Fact]
    public void OnlyTheDigestsOfTheRepositoryOfTheRowCount()
    {
        var source = ImageUpdateSource.From(Image("alpine"))!;

        Assert.Equal(new("docker.io", "library/alpine", "latest"), source);
        Assert.Equal<string>([oldDigest, newDigest], source.DigestsOf(Inspect(
            "alpine@" + oldDigest, "docker.io/library/alpine@" + newDigest, "alpine@" + oldDigest,
            "quay.io/library/alpine@" + arm64, "alpine@sha256:short", "@" + arm64, "alpine")));
        Assert.Null(ImageUpdateSource.From(Image("<none>", "<none>")));
        Assert.Equal("mcr.microsoft.com", ImageUpdateSource.From(Image("mcr.microsoft.com/dotnet/sdk", "10.0"))!.Server);
    }

    [Theory]
    [InlineData(RegistryFailure.Offline, ImageUpdateReason.Offline)]
    [InlineData(RegistryFailure.TimedOut, ImageUpdateReason.TimedOut)]
    [InlineData(RegistryFailure.RateLimited, ImageUpdateReason.RateLimited)]
    [InlineData(RegistryFailure.NotFound, ImageUpdateReason.NotFound)]
    [InlineData(RegistryFailure.Refused, ImageUpdateReason.Refused)]
    [InlineData(RegistryFailure.Redirected, ImageUpdateReason.Failed)]
    [InlineData(RegistryFailure.TooLarge, ImageUpdateReason.Failed)]
    [InlineData(RegistryFailure.Malformed, ImageUpdateReason.Failed)]
    public void AFailureOfTheRegistryNeverCountsAsUpToDate(RegistryFailure failure, ImageUpdateReason reason) =>
        Assert.Equal(ImageUpdateResult.CannotTell(reason), ImageUpdateResult.From(new(failure)));

    // The dialog.

    private sealed class Fixture
    {
        public FakeRegistry Mcr { get; } = new(new(CanSearch: true, CanFilterTags: true, CanReadDigest: true));
        public FakeRegistry Hub { get; } = new(new(CanSearch: false, CanFilterTags: false));
        public FakeRegistry Quay { get; } = new(new(CanSearch: true, CanFilterTags: true, CanReadDigest: true));
        public Dictionary<string, ImageInspect> Local { get; } = [];
        public List<string> Inspected { get; } = [];
        public WslPolicySnapshot Policy { get; set; } = new WslPolicyReader(new FakePolicyRegistry(_ => null)).Read();

        public Task<ImageInspect> InspectAsync(ImageSummary image, CancellationToken cancellationToken)
        {
            Inspected.Add(image.Repository);
            return Local.TryGetValue(image.Repository, out var found)
                ? Task.FromResult(found)
                : Task.FromException<ImageInspect>(new InvalidOperationException());
        }

        public ImagesViewModel Page(params ImageSummary[] images)
        {
            var page = new ImagesViewModel(LocalizationTests.English, picker: new ImagePickerServices(
                new ImageShortListsKeeper(new FakeShortListsStore()), _ => throw new InvalidOperationException(),
                () => Policy, RuntimeArchitecture.X64, () => new ImageRegistries(Mcr, Hub, Quay)));
            page.Apply(images, []);
            page.CanRefresh = true;
            return page;
        }

        public ImageUpdatesViewModel Open(params ImageSummary[] images) => Page(images).CreateUpdateCheck(InspectAsync, canPull: true);

        public int Requests => Mcr.Calls.Count + Hub.Calls.Count + Quay.Calls.Count;
    }

    [Fact]
    public void OpeningAndRefreshingImagesAndOpeningTheDialogAskNoRegistryAndReadNoImage()
    {
        var fixture = new Fixture();
        var page = fixture.Page(Image("alpine"));
        page.Apply([Image("alpine"), Image("quay.io/prometheus/prometheus", id: '2')], []);
        page.CanRefresh = false;
        page.CanRefresh = true;
        Assert.True(page.CanCheckForUpdates);

        var check = page.CreateUpdateCheck(fixture.InspectAsync, canPull: true);

        Assert.True(check.IsAsk);
        Assert.Equal(["Docker Hub (hub.docker.com): 1 image", "Quay.io (quay.io): 1 image"], check.RegistryLines);
        Assert.Equal("", check.SkippedText);
        Assert.Equal(0, fixture.Requests);
        Assert.Empty(fixture.Inspected);
    }

    [Fact]
    public void TheButtonIsOffWithoutAnImageOrWhileTheListIsNotCurrent()
    {
        var fixture = new Fixture();
        Assert.False(fixture.Page().CanCheckForUpdates);
        var page = fixture.Page(Image("alpine"));
        var changes = 0;
        page.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(ImagesViewModel.CanCheckForUpdates) ? 1 : 0;
        page.CanRefresh = false;
        Assert.False(page.CanCheckForUpdates);
        Assert.Equal(1, changes);
        Assert.False(new ImagesViewModel(LocalizationTests.English).CanCheckForUpdates);
    }

    [Fact]
    public async Task EveryImageGetsAnAnswerAndTheOnesWithAnUpdateComeFirst()
    {
        var fixture = new Fixture
        {
            Local =
            {
                ["alpine"] = Inspect("alpine@" + oldDigest),
                ["nginx"] = Inspect("nginx@" + oldDigest),
                ["mcr.microsoft.com/dotnet/sdk"] = Inspect("mcr.microsoft.com/dotnet/sdk@" + oldDigest),
                ["mine"] = Inspect()
            }
        };
        fixture.Hub.OnTag = (repository, _, _) => Task.FromResult(repository == "library/alpine"
            ? Tag(oldDigest)
            : Tag(newDigest, Platform("amd64", newAmd64), Platform("arm64", arm64)));
        fixture.Mcr.OnTag = (_, _, _) => Task.FromResult(Tag(newDigest, Platform("amd64", newAmd64), Platform("arm64", arm64)));
        fixture.Mcr.OnPlatforms = (_, _, _) => Task.FromResult<ImmutableArray<RegistryPlatform>>([Platform("amd64", oldAmd64)]);
        var check = fixture.Open(
            Image("alpine"), Image("nginx"), Image("mcr.microsoft.com/dotnet/sdk"), Image("mine"), Image("ghcr.io/team/app"), Image("<none>", "<none>"));
        Assert.Equal("2 images can't be checked. The results say why.", check.SkippedText);

        await check.CheckAsync(CancellationToken.None);

        Assert.True(check.IsResults);
        Assert.True(check.ShowsPullNote);
        Assert.Equal("Updates available: 2. Up to date: 1. Can't tell: 3.", check.Status);
        Assert.Equal(6, check.Progress);
        Assert.Equal(
            [
                ("nginx:latest", "Update available", "Docker Hub changed this tag. PodWin can't tell whether the image for this processor type changed.", true),
                ("mcr.microsoft.com/dotnet/sdk:latest", "Update available", "", true),
                ("mine:latest", "Can't tell", "This image was built, loaded or tagged on this PC, so there is nothing to compare it with.", false),
                ("ghcr.io/team/app:latest", "Can't tell", "PodWin can't ask ghcr.io about updates.", false),
                (ImageIdText.Shorten(Digest('1')), "Can't tell", "This image has no tag to ask for.", false),
                ("alpine:latest", "Up to date", "", false)
            ],
            check.Rows.Select(row => (row.Name, row.StateText, row.Detail, row.CanPull)));
        Assert.StartsWith("Pull… ", check.Rows[0].PullName, StringComparison.Ordinal);
        Assert.Equal(6, check.Rows.Select(row => row.PullAutomationId).Distinct().Count());
        // The registry never hears of an image that did not come from it, and no image is asked about twice.
        Assert.Equal(["tag:library/alpine:latest", "tag:library/nginx:latest"], fixture.Hub.Calls);
        Assert.Equal(["tag:dotnet/sdk:latest", "platforms:dotnet/sdk:" + oldDigest], fixture.Mcr.Calls);
        Assert.Empty(fixture.Quay.Calls);

        await check.CheckAsync(CancellationToken.None);
        Assert.Equal(4, fixture.Requests);
    }

    [Theory]
    [InlineData(RegistryFailure.Offline, "PodWin couldn't reach Docker Hub. Check your network connection, then try again.", 1)]
    [InlineData(RegistryFailure.RateLimited, "Docker Hub is limiting requests. Try again later.", 1)]
    [InlineData(RegistryFailure.TimedOut, "Docker Hub didn't answer in time. Try again in a moment.", 1)]
    [InlineData(RegistryFailure.NotFound, "Docker Hub has no such public image or tag.", 2)]
    [InlineData(RegistryFailure.Refused, "Docker Hub refused the request, or it has a problem. The image may also be private or removed. Try again later.", 2)]
    public async Task ARegistryThatCannotAnswerIsNotAskedAgainAndNothingIsUpToDate(RegistryFailure failure, string reason, int requests)
    {
        var fixture = new Fixture { Local = { ["alpine"] = Inspect("alpine@" + oldDigest), ["nginx"] = Inspect("nginx@" + oldDigest) } };
        fixture.Hub.OnTag = (_, _, _) => throw new RegistryLookupException(failure);
        var check = fixture.Open(Image("alpine"), Image("nginx"));

        await check.CheckAsync(CancellationToken.None);

        Assert.Equal([reason, reason], check.Rows.Select(row => row.Detail));
        Assert.All(check.Rows, row => Assert.True(row.IsUnknown));
        Assert.False(check.ShowsPullNote);
        Assert.Equal(requests, fixture.Hub.Calls.Count);
    }

    [Fact]
    public async Task ARateLimitNamesTheTimeToTryAgain()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
        var fixture = new Fixture { Local = { ["alpine"] = Inspect("alpine@" + oldDigest) } };
        fixture.Hub.OnTag = (_, _, _) => throw new RegistryLookupException(RegistryFailure.RateLimited, TimeSpan.FromMinutes(5));
        var check = fixture.Page(Image("alpine")).CreateUpdateCheck(fixture.InspectAsync, canPull: true, clock);

        await check.CheckAsync(CancellationToken.None);

        Assert.Contains(clock.GetLocalNow().AddMinutes(5).ToString("t", CultureInfo.CurrentCulture), check.Rows.Single().Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARegistryThatTheOrganizationBlocksIsNeverAsked()
    {
        var fixture = new Fixture
        {
            Policy = new(new(WslPolicyState.Allowed), new(WslPolicyState.Allowed),
                new(RegistryAllowlistState.Configured, [new("mcr.microsoft.com", NeedsExpansion: false)])),
            Local = { ["alpine"] = Inspect("alpine@" + oldDigest), ["mcr.microsoft.com/dotnet/sdk"] = Inspect("mcr.microsoft.com/dotnet/sdk@" + oldDigest) }
        };
        fixture.Mcr.OnTag = (_, _, _) => Task.FromResult(Tag(oldDigest));
        var check = fixture.Open(Image("alpine"), Image("mcr.microsoft.com/dotnet/sdk"));
        Assert.Equal(["Microsoft Artifact Registry (mcr.microsoft.com): 1 image"], check.RegistryLines);

        await check.CheckAsync(CancellationToken.None);

        Assert.Empty(fixture.Hub.Calls);
        Assert.DoesNotContain("alpine", fixture.Inspected);
        Assert.Equal("Your organization blocks images from Docker Hub.", check.Rows[0].Detail);

        // With nothing left to ask, Check is off and nothing runs.
        var none = fixture.Open(Image("alpine"));
        Assert.False(none.CanCheck);
        await none.CheckAsync(CancellationToken.None);
        Assert.True(none.IsAsk);
    }

    [Fact]
    public async Task AnImageThatCannotBeReadAndAnUnexpectedFaultLeaveTheOtherAnswers()
    {
        var fixture = new Fixture { Local = { ["nginx"] = Inspect("nginx@" + oldDigest), ["redis"] = Inspect("redis@" + oldDigest) } };
        fixture.Hub.OnTag = (repository, _, _) => repository == "library/nginx" ? throw new ArgumentException("x") : Task.FromResult(Tag(oldDigest));
        var check = fixture.Open(Image("gone"), Image("nginx"), Image("redis"));

        await check.CheckAsync(CancellationToken.None);

        Assert.Equal(
            [
                "PodWin couldn't read this image. Refresh the list, then check again.",
                "Docker Hub sent an answer that PodWin can't use. Try again later.", ""
            ],
            check.Rows.Select(row => row.Detail));
        Assert.True(check.Rows[2].IsUpToDate);
    }

    [Fact]
    public async Task ClosingTheDialogStopsTheCheckAndShowsNothing()
    {
        using var cancellation = new CancellationTokenSource();
        var fixture = new Fixture { Local = { ["alpine"] = Inspect("alpine@" + oldDigest), ["nginx"] = Inspect("nginx@" + oldDigest) } };
        fixture.Hub.OnTag = async (_, _, token) =>
        {
            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Tag(oldDigest);
        };
        var check = fixture.Open(Image("alpine"), Image("nginx"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.CheckAsync(cancellation.Token));

        Assert.Single(fixture.Hub.Calls);
        Assert.Empty(check.Rows);
        Assert.False(check.IsResults);
    }

    [Fact]
    public async Task ThePlatformsOfAnEarlierDigestAreReadFromMcrAndNeverFromDockerHub()
    {
        using var fixture = new LookupFixture();
        fixture.Handler.OnJson("https://mcr.microsoft.com/v2/dotnet/sdk/manifests/" + oldDigest,
            $$$"""{"manifests":[{"digest":"{{{oldAmd64}}}","platform":{"architecture":"amd64","os":"linux"}}]}""");

        var platforms = await fixture.Lookups.Mcr.GetPlatformsAsync("dotnet/sdk", oldDigest, CancellationToken.None);

        Assert.Equal(Platform("amd64", oldAmd64), Assert.Single(platforms));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Lookups.Mcr.GetPlatformsAsync("dotnet/sdk", "latest", CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => fixture.Lookups.DockerHub.GetPlatformsAsync("alpine", oldDigest, CancellationToken.None));
        Assert.False(fixture.Lookups.DockerHub.Capabilities.CanReadDigest);
        Assert.Single(fixture.Handler.Requests);
    }

    [Fact]
    public async Task ThePlatformsOfAnEarlierDigestAreReadFromQuay()
    {
        using var fixture = new LookupFixture();
        var index = $$$"""{"manifests":[{"digest":"{{{oldAmd64}}}","platform":{"architecture":"amd64","os":"linux"}}]}""";
        fixture.Handler.OnJson("https://quay.io/api/v1/repository/prometheus/prometheus/manifest/" + oldDigest,
            System.Text.Json.JsonSerializer.Serialize(new { manifest_data = index }));

        var platforms = await fixture.Lookups.Quay.GetPlatformsAsync("prometheus/prometheus", oldDigest, CancellationToken.None);

        Assert.Equal(Platform("amd64", oldAmd64), Assert.Single(platforms));
    }

    [Fact]
    public void ThePageOffersThePullWithItsReviewAndTheDialogPullsNothing()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        var dialog = SourceTree.Read(@"src\PodWin.App\ImageUpdatesDialog.xaml.cs");
        var markup = SourceTree.Read(@"src\PodWin.App\ImageUpdatesDialog.xaml");

        Assert.Contains("ViewModel.Pull.Reference = image.Reference;", page, StringComparison.Ordinal);
        Assert.Contains("await pages.PullImageAsync();", page, StringComparison.Ordinal);
        Assert.DoesNotContain("PullImageAsync", dialog, StringComparison.Ordinal);
        Assert.Contains("DefaultButton=\"Close\"", markup, StringComparison.Ordinal);
        // Check starts from the button of the dialog and from nowhere else.
        Assert.Equal(2, dialog.Split("CheckAsync(").Length);
    }
}
