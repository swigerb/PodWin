using PodWin.Core.Catalog;
using PodWin.Core.Tests.Catalog;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The link to the sandbox trial under a starter of the Pull image dialog: only for a starter that the catalog marks for the trial,
// whose image is already on this PC, while a trial is on for this PC. The picker starts nothing: it names the image, and the page
// starts the trial from it.
public sealed class ImagePickerTrialTests
{
    private const string alpine = "alpine-latest";

    private static ImageListItem Local(string repository, string tag, char digit = 'a') =>
        new(new ImageSummary("sha256:" + new string(digit, 64), repository, tag, "1 MB"), 0, "", "");

    private static ImagePickerTrial Trial(Func<bool>? available, params ImageListItem[] images) =>
        new(() => images, available ?? (() => true));

    [Theory]
    [InlineData("alpine")]
    [InlineData("library/alpine")]
    [InlineData("docker.io/library/alpine")]
    public async Task AStarterMarkedForTheTrialWhoseImageIsOnThisPcOffersTheLinkNamedAfterIt(string repository)
    {
        var image = Local(repository, "latest");

        var fixture = await PickerFixture.OpenAsync(trial: Trial(null, image));

        var row = fixture.Row(alpine);
        Assert.Equal(SandboxTrialOffer.Offered, row.TrialOffer);
        Assert.True(row.ShowsTrial);
        Assert.False(row.ShowsTrialNotice);
        Assert.Equal("Try in sandbox: Alpine Linux", row.TrialName);
        Assert.Equal("ImagePickerTrial_alpine-latest", row.TrialAutomationId);
        Assert.Same(image, fixture.Picker.TrialImageFor(row));
        // No other starter offers it: Ubuntu is marked for the trial but its image is not here, and nginx is not marked.
        Assert.Equal([alpine], fixture.Picker.Rows.Where(candidate => candidate.ShowsTrial).Select(candidate => candidate.IdSuffix));
    }

    [Theory]
    [InlineData("alpine", "3.20")]
    [InlineData("alpine", "<none>")]
    [InlineData("alpine-extra", "latest")]
    [InlineData("quay.io/library/alpine", "latest")]
    public async Task AnImageThatIsNotTheStartersOffersNothing(string repository, string tag)
    {
        var fixture = await PickerFixture.OpenAsync(trial: Trial(null, Local(repository, tag)));

        Assert.All(fixture.Picker.Rows, row => Assert.Equal(SandboxTrialOffer.NotOffered, row.TrialOffer));
        Assert.Null(fixture.Picker.TrialImageFor(fixture.Row(alpine)));
    }

    [Fact]
    public async Task AStarterThatTheCatalogDoesNotMarkOffersNothingEvenWhenItsImageIsHere()
    {
        var fixture = await PickerFixture.OpenAsync(trial: Trial(null, Local("nginx", "alpine"), Local("alpine", "latest", 'b')));

        Assert.Equal(SandboxTrialOffer.NotOffered, fixture.Row("nginx-alpine").TrialOffer);
        Assert.False(fixture.Row("nginx-alpine").ShowsTrial);
        Assert.Equal(SandboxTrialOffer.Offered, fixture.Row(alpine).TrialOffer);
    }

    [Fact]
    public async Task WhenAnImageIsOnThisPcMoreThanOnceTheTrialStartsFromTheFirstOne()
    {
        var first = Local("alpine", "latest", 'a');
        var second = Local("docker.io/library/alpine", "latest", 'b');

        var fixture = await PickerFixture.OpenAsync(trial: Trial(null, first, second));

        Assert.Same(first, fixture.Picker.TrialImageFor(fixture.Row(alpine)));
    }

    // Without a trial that is on for this PC, every such starter would offer something that can't start.
    [Fact]
    public async Task NoLinkIsOfferedWhileTheTrialIsOffOnThisPcAndItFollowsTheTrialOnTheNextRefresh()
    {
        var on = false;
        var fixture = await PickerFixture.OpenAsync(trial: Trial(() => on, Local("alpine", "latest")));

        Assert.All(fixture.Picker.Rows, row => Assert.False(row.ShowsTrial));
        Assert.Null(fixture.Picker.TrialImageFor(fixture.Row(alpine)));

        on = true;
        fixture.Picker.Filter = "alpine";

        Assert.True(fixture.Row(alpine).ShowsTrial);
        Assert.NotNull(fixture.Picker.TrialImageFor(fixture.Row(alpine)));
    }

    [Fact]
    public async Task WithoutTheTrialSourceThePickerOffersNoTrial()
    {
        var fixture = await PickerFixture.OpenAsync();

        Assert.All(fixture.Picker.Rows, row => Assert.Equal(SandboxTrialOffer.NotOffered, row.TrialOffer));
        Assert.Null(fixture.Picker.TrialImageFor(fixture.Row(alpine)));
    }

    // A row that does not show the link can never name an image to start from, however it was reached.
    [Fact]
    public async Task OnlyARowThatShowsTheLinkNamesAnImage()
    {
        var fixture = await PickerFixture.OpenAsync(trial: Trial(null, Local("alpine", "latest")));
        var other = fixture.Row("ubuntu-24-04");

        Assert.Null(fixture.Picker.TrialImageFor(other));
        Assert.Throws<ArgumentNullException>(() => fixture.Picker.TrialImageFor(null!));
    }

    [Fact]
    public async Task AnImageWithoutABuildForThisPcShowsTheNoticeInsteadOfTheLinkAndNoTrial()
    {
        var shipped = ShippedSafeStartersCatalogTests.Shipped().Catalog!;
        var x64Only = shipped with
        {
            Items = [.. shipped.Items.Select(item => item.Id == alpine ? item with { Architectures = ["linux/amd64"] } : item)]
        };

        var fixture = await PickerFixture.OpenAsync(
            host: RuntimeArchitecture.Arm64, trial: Trial(null, Local("alpine", "latest")), catalog: CatalogLoadResult.Loaded(x64Only));

        var row = fixture.Row(alpine);
        Assert.Equal(SandboxTrialOffer.ArchitectureNotice, row.TrialOffer);
        Assert.False(row.ShowsTrial);
        Assert.True(row.ShowsTrialNotice);
        Assert.Equal("x64 only. This PC uses ARM64, so it may not run. PodWin doesn't offer a sandbox trial for it.", row.TrialNotice);
        Assert.Equal("", row.TrialName);
        Assert.Null(fixture.Picker.TrialImageFor(row));
    }

    // A recent or a pinned reference that the catalog lists is the same row as its starter, so it offers the same link.
    [Fact]
    public async Task APinnedReferenceThatTheCatalogListsOffersTheLinkOfItsStarter()
    {
        var fixture = await PickerFixture.OpenAsync(
            lists: new(ImageShortLists.Empty.Pin("docker.io/library/alpine:latest")), trial: Trial(null, Local("alpine", "latest")));

        fixture.Picker.SelectPill(fixture.Pill("pinned"));

        var row = Assert.Single(fixture.Picker.Rows);
        Assert.True(row.ShowsTrial);
        Assert.NotNull(fixture.Picker.TrialImageFor(row));
    }

    [Fact]
    public async Task ARecentReferenceThatTheCatalogDoesNotListOffersNoTrial()
    {
        var fixture = await PickerFixture.OpenAsync(
            lists: new(ImageShortLists.Empty.AddRecent("alpine:latest", new(2026, 12, 22, 1, 0, 0, TimeSpan.Zero))),
            trial: Trial(null, Local("alpine", "latest")));

        fixture.Picker.SelectPill(fixture.Pill("recent"));

        var row = Assert.Single(fixture.Picker.Rows);
        Assert.False(row.ShowsTrial);
        Assert.Null(fixture.Picker.TrialImageFor(row));
    }

    // Choosing a row still only fills in the reference: the link is a separate control, and the row's own click starts nothing.
    [Fact]
    public async Task ChoosingTheRowOfAStarterWithTheLinkStillOnlyFillsInTheReference()
    {
        var fixture = await PickerFixture.OpenAsync(trial: Trial(null, Local("alpine", "latest")));

        Assert.True(fixture.Picker.Choose(fixture.Row(alpine)));

        Assert.Equal("docker.io/library/alpine:latest", fixture.Pull.Reference);
        Assert.Empty(fixture.Store.Saved);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheLinkAndTheNoticeNeverShowTogether(bool x64Only, bool expectLink)
    {
        var shipped = ShippedSafeStartersCatalogTests.Shipped().Catalog!;
        var catalog = x64Only
            ? shipped with
            {
                Items = [.. shipped.Items.Select(item => item.Id == alpine ? item with { Architectures = ["linux/amd64"] } : item)]
            }
            : shipped;

        var fixture = await PickerFixture.OpenAsync(
            host: RuntimeArchitecture.Arm64, trial: Trial(null, Local("alpine", "latest")), catalog: CatalogLoadResult.Loaded(catalog));

        var row = fixture.Row(alpine);
        Assert.Equal(expectLink, row.ShowsTrial);
        Assert.Equal(!expectLink, row.ShowsTrialNotice);
    }
}
