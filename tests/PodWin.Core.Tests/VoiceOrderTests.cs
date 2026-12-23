using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The one rule for who speaks. Every case here is a row of the table in the review report.
public sealed class VoiceOrderTests
{
    private static readonly RuntimeSession session = new(69, "UI smoke");

    [Theory]
    [InlineData("", true, false, true)]
    [InlineData(VoiceSubject.Read, true, false, true)]
    [InlineData(VoiceSubject.Count, true, false, true)]
    [InlineData("", true, true, false)]
    [InlineData("", false, false, false)]
    public void AnOpenDialogCoversEverythingBehindItAndNothingInsideIt(
        string subject, bool dialogIsOpen, bool lineIsInsideIt, bool expected) =>
        Assert.Equal(expected, VoiceOrder.IsCovered(subject, null, dialogIsOpen, lineIsInsideIt));

    [Fact]
    public void ReadLinesAreSilentWhileTheBannerSaysThatTheListNeedsARead()
    {
        var page = new FakePage();
        Assert.False(VoiceOrder.ReadLinesAreCovered(page));

        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Failed);
        page.IsListOutOfDate = true;

        Assert.True(page.Outcome.ReportsRead);
        Assert.True(page.Outcome.OffersRefresh);
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));
    }

    [Fact]
    public void ReadLinesAreSilentWhileTheBannerSaysThatTheListWasReadAgain()
    {
        var page = new FakePage { IsListCurrent = true };
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);

        Assert.False(page.Outcome.OffersRefresh);
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));
    }

    // The banner said its part. A later read that fails is new, and only the read line can say it.
    [Fact]
    public void AReadThatFailsAfterTheBannerConfirmedTheListIsNewsAgain()
    {
        var page = new FakePage { IsListCurrent = true };
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);

        page.IsListCurrent = false;
        page.IsListOutOfDate = true;

        Assert.False(VoiceOrder.ReadLinesAreCovered(page));
    }

    [Fact]
    public void ABannerThatCannotHaveChangedAnythingSaysNothingAboutTheRead()
    {
        var page = new FakePage();
        page.Outcome.Show(new(OperationResult.NotStarted, "Nothing to remove", NothingChanged: true), session);

        Assert.True(page.Outcome.IsOpen);
        Assert.False(page.Outcome.ReportsRead);
        Assert.False(VoiceOrder.ReadLinesAreCovered(page));
    }

    [Fact]
    public void ReadLinesAreSilentWhileATransferRunsAndSpeakAgainWhenItEnds()
    {
        var page = new FakePage { IsTransferRunning = true };
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));

        page.IsTransferRunning = false;
        Assert.False(VoiceOrder.ReadLinesAreCovered(page));
    }

    [Fact]
    public void AClosedBannerCoversNothing()
    {
        var page = new FakePage();
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Failed);
        page.Outcome.Dismiss();

        Assert.False(VoiceOrder.ReadLinesAreCovered(page));
    }

    [Fact]
    public void TheCountOfAListSpeaksOnlyWhileTheListIsCurrentAndNoBannerSpeaksForIt()
    {
        var page = new FakePage { IsListCurrent = false };
        Assert.True(VoiceOrder.IsCovered(VoiceSubject.Count, page, false, false));

        page.IsListCurrent = true;
        Assert.False(VoiceOrder.IsCovered(VoiceSubject.Count, page, false, false));

        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);
        Assert.True(VoiceOrder.IsCovered(VoiceSubject.Count, page, false, false));
    }

    // A banner that is still open reports the read it ended in, not a filter. The count that a filter changes is the page's
    // to say, unless a dialog is open or the list is out of date.
    [Theory]
    [InlineData(VoiceSubject.Read)]
    [InlineData(VoiceSubject.Count)]
    public void ACountThatFollowsTheFilterIsNotCoveredByAResultButStillByADialog(string subject)
    {
        var page = new FakePage { IsListCurrent = true };
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);
        Assert.True(VoiceOrder.IsCovered(subject, page, false, false));

        page.CountFollowsFilter = true;

        Assert.False(VoiceOrder.IsCovered(subject, page, false, false));
        Assert.True(VoiceOrder.IsCovered(subject, page, dialogIsOpen: true, lineIsInsideDialog: false));
    }

    [Fact]
    public void ACountThatFollowsTheFilterOfAnOutOfDateListStaysSilent()
    {
        var page = new FakePage { IsListCurrent = false, IsListOutOfDate = true, CountFollowsFilter = true };

        Assert.True(VoiceOrder.IsCovered(VoiceSubject.Count, page, false, false));
    }

    [Fact]
    public void ACountThatChangedWithTheSameSnapshotIsSaidByThePageAndANewSnapshotByTheFooter()
    {
        var snapshot = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

        Assert.True(VoiceOrder.PageSpeaksForCount(snapshot, snapshot));
        Assert.False(VoiceOrder.PageSpeaksForCount(snapshot, snapshot.AddMinutes(1)));
        Assert.False(VoiceOrder.PageSpeaksForCount(null, snapshot));
        Assert.True(VoiceOrder.PageSpeaksForCount(null, null));
    }

    [Fact]
    public void ALineWithoutASubjectIsCoveredOnlyByADialog()
    {
        var page = new FakePage { IsTransferRunning = true };
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Failed);

        Assert.False(VoiceOrder.IsCovered("", page, false, false));
        Assert.False(VoiceOrder.IsCovered("", null, false, false));
    }

    [Fact]
    public void TheFooterSpeaksOnlyWhenNoDialogAndNoPageSaysTheSameRead()
    {
        Assert.False(VoiceOrder.FooterIsCovered(null, dialogIsOpen: false));
        Assert.True(VoiceOrder.FooterIsCovered(null, dialogIsOpen: true));

        var page = new FakePage();
        Assert.False(VoiceOrder.FooterIsCovered(page, dialogIsOpen: false));

        page.IsReadLineShown = true;
        Assert.True(VoiceOrder.FooterIsCovered(page, dialogIsOpen: false));

        page.IsReadLineShown = false;
        page.IsTransferRunning = true;
        Assert.True(VoiceOrder.FooterIsCovered(page, dialogIsOpen: false));

        page.IsTransferRunning = false;
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);
        Assert.True(VoiceOrder.FooterIsCovered(page, dialogIsOpen: false));
    }

    // A page whose lines bind LiveText.Page hands that view model over as IPageVoices. A view model that does not
    // implement it would hand over nothing, and the lines would never be covered.
    [Fact]
    public void EveryPageThatItsLinesBindImplementsThePageContract()
    {
        foreach (var model in new[]
        {
            typeof(ImagesViewModel), typeof(VolumesViewModel), typeof(NetworksViewModel), typeof(ContainersViewModel)
        })
            Assert.True(typeof(IPageVoices).IsAssignableFrom(model), $"{model.Name} is not an IPageVoices.");
    }

    [Fact]
    public void OnlyTheContainersAndImagesPagesSpeakForTheFooter()
    {
        var model = new MainViewModel(
            new(new IdleRunner()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, new FakeRuntimePrerequisites());

        Assert.Same(model.Containers, model.PageThatSpeaksForFooter(NavigationDestination.Containers));
        Assert.Same(model.Images, model.PageThatSpeaksForFooter(NavigationDestination.Images));
        foreach (var other in Enum.GetValues<NavigationDestination>()
            .Where(destination => destination is not (NavigationDestination.Containers or NavigationDestination.Images)))
            Assert.Null(model.PageThatSpeaksForFooter(other));
    }

    private static OperationReport Succeeded(string title) => new(OperationResult.Succeeded, title);

    private sealed class IdleRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
    }

    private sealed class FakePage : IPageVoices
    {
        public OutcomeBannerViewModel Outcome { get; } = new(LocalizationTests.English);

        public bool IsTransferRunning { get; set; }

        public bool IsListCurrent { get; set; }

        public bool IsListOutOfDate { get; set; }

        public bool IsReadLineShown { get; set; }

        public bool CountFollowsFilter { get; set; }
    }
}
