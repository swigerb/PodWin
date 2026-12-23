using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The answers that only ask whether a voice above covers a line, whatever the cover is.
internal static class Voices
{
    public static bool IsCovered(string subject, IPageVoices? page, bool dialogIsOpen, bool lineIsInsideDialog) =>
        VoiceOrder.Cover(subject, page, dialogIsOpen, dialogGivesResult: false, lineIsInsideDialog) !=
        StatusLineCover.None;

    public static bool FooterIsCovered(IPageVoices? page, bool dialogIsOpen) =>
        VoiceOrder.FooterCover(page, dialogIsOpen, dialogGivesResult: false) != StatusLineCover.None;
}

// The one rule for who speaks. Every case here is a row of the table in the review report.
public sealed class VoiceOrderTests
{
    private static readonly RuntimeSession session = new(69, "UI smoke");

    // The title-bar status and the setup card both say the PodWin session. While the card is on screen it is the status
    // line, and the title bar sits below it. When the card is gone, the title bar speaks, except for a new failure that
    // the notice says: while an operation runs, the notice is still to come, and once it is open it has said it. All 16
    // combinations are here, so a rule that drops one of the three reasons fails.
    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(false, false, false, false, true)]
    [InlineData(false, false, false, true, true)]
    [InlineData(false, false, true, false, true)]
    [InlineData(false, false, true, true, true)]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, true, false, true, false)]
    [InlineData(false, true, true, false, false)]
    [InlineData(false, true, true, true, false)]
    public void TheTitleBarSpeaksTheSessionStatusUnlessTheCardIsOnScreenOrTheNoticeSaysTheNewFailure(
        bool cardIsShown, bool failureIsNew, bool operationRuns, bool noticeSaysFailure, bool speaks) =>
        Assert.Equal(
            speaks, VoiceOrder.TitleBarSessionStatusSpeaks(cardIsShown, failureIsNew, operationRuns, noticeSaysFailure));

    // The statuses that a notice reports at the end of an operation. Each fact alone is enough, and a plain status is none.
    [Fact]
    public void AStatusShowsAFailureWhenTheFlowFailedEndedUnknownOrDiscoveryFailed()
    {
        var plain = new SessionStatusInput(
            "UI smoke", false, ContainerInventoryState.Ready, null, false, SessionState.Unknown,
            SessionStatusOperation.None, false, false, false, false, true, true, true);

        Assert.False(VoiceOrder.StatusShowsAFailure(plain));
        Assert.True(VoiceOrder.StatusShowsAFailure(plain with { OwnedFlowFailed = true }));
        Assert.True(VoiceOrder.StatusShowsAFailure(plain with { OwnedOutcomeUnknown = true }));
        Assert.True(VoiceOrder.StatusShowsAFailure(plain with { DiscoveryFailed = true }));
        Assert.False(VoiceOrder.StatusShowsAFailure(plain with { OwnedState = SessionState.Stopped }));
        Assert.False(VoiceOrder.StatusShowsAFailure(plain with { OwnedOperation = SessionStatusOperation.Starting }));
    }

    // An open dialog hides every line behind it and says nothing, so what changed behind it waits for the dialog to
    // close. A dialog that gives the result of what finished behind it says what the page shows for it. The lines inside
    // a dialog speak for it.
    [Theory]
    [InlineData("", true, false, false, StatusLineCover.Dialog)]
    [InlineData(VoiceSubject.Read, true, false, false, StatusLineCover.Dialog)]
    [InlineData(VoiceSubject.Count, true, false, false, StatusLineCover.Dialog)]
    [InlineData("", true, true, false, StatusLineCover.Said)]
    [InlineData(VoiceSubject.Read, true, true, false, StatusLineCover.Said)]
    [InlineData(VoiceSubject.Count, true, true, false, StatusLineCover.Said)]
    [InlineData("", true, false, true, StatusLineCover.None)]
    [InlineData(VoiceSubject.Read, true, true, true, StatusLineCover.None)]
    [InlineData("", false, false, false, StatusLineCover.None)]
    [InlineData("", false, true, false, StatusLineCover.None)]
    public void AnOpenDialogHidesEverythingBehindItAndTheLinesInsideItSpeak(
        string subject, bool dialogIsOpen, bool dialogGivesResult, bool lineIsInsideIt, StatusLineCover expected) =>
        Assert.Equal(expected, VoiceOrder.Cover(subject, null, dialogIsOpen, dialogGivesResult, lineIsInsideIt));

    // A result on the page already says the read, so what the line shows counts as said, whatever a dialog does.
    [Fact]
    public void AResultThatReportsTheReadSaysItAlsoBehindADialogThatDoesNotReportIt()
    {
        var page = new FakePage { IsListCurrent = true };
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);

        Assert.Equal(
            StatusLineCover.Said, VoiceOrder.Cover(VoiceSubject.Read, page, true, false, lineIsInsideDialog: false));
        Assert.Equal(
            StatusLineCover.Dialog, VoiceOrder.Cover("", page, true, false, lineIsInsideDialog: false));
    }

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

    // An error or a warning stays open after the read that it reported. A read that is newer than that one is news: the
    // result has said what it had to say, so the lines of the page and the footer speak for it, and a pressed Refresh is
    // confirmed. The next result speaks for the reads again.
    [Theory]
    [InlineData(OperationResult.Failed)]
    [InlineData(OperationResult.Unknown)]
    public void AReadThatIsNewerThanTheOneAnErrorOrWarningReportedIsNewsAgain(OperationResult result)
    {
        var page = new FakePage { IsListCurrent = true };
        page.Outcome.Show(new(result, "Volume could not be removed"), session, InventoryRefresh.Succeeded);
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));
        Assert.True(Voices.FooterIsCovered(page, dialogIsOpen: false));

        page.Outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddSeconds(5));

        Assert.True(page.Outcome.IsOpen);
        Assert.False(page.Outcome.ReportsRead);
        Assert.False(VoiceOrder.ReadLinesAreCovered(page));
        Assert.False(Voices.FooterIsCovered(page, dialogIsOpen: false));

        page.Outcome.Show(new(result, "Volume could not be removed"), session, InventoryRefresh.Succeeded);
        Assert.True(page.Outcome.ReportsRead);
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));
    }

    [Fact]
    public void AReadThatIsOlderOrOfAnotherSessionLeavesAnOpenErrorSpeakingForTheRead()
    {
        var page = new FakePage { IsListCurrent = true };
        page.Outcome.Show(new(OperationResult.Failed, "Volume could not be removed"), session, InventoryRefresh.Succeeded);

        page.Outcome.NoteRefreshed(new RuntimeSession(70, "Other"), DateTimeOffset.UtcNow.AddSeconds(5));
        page.Outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddMinutes(-5));
        page.Outcome.NoteRefreshed(null, DateTimeOffset.UtcNow.AddSeconds(5));
        page.Outcome.NoteRefreshed(session, null);

        Assert.True(page.Outcome.ReportsRead);
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));
    }

    // A result that needed the read says the first read that it gets, and the lines stay silent for it. Every read after
    // that is news.
    [Fact]
    public void AResultThatNeededTheReadSaysTheFirstReadItselfAndTheNextOneIsNews()
    {
        var page = new FakePage { IsListCurrent = false, IsListOutOfDate = true };
        var said = 0;
        page.Outcome.OpenResultChanged += (_, _) => said++;
        page.Outcome.Show(new(OperationResult.Failed, "Volume could not be removed"), session, InventoryRefresh.Failed);
        Assert.True(page.Outcome.OffersRefresh);
        page.IsListCurrent = true;
        page.IsListOutOfDate = false;

        page.Outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddSeconds(5));

        Assert.Equal(1, said);
        Assert.False(page.Outcome.OffersRefresh);
        Assert.True(page.Outcome.ReportsRead);
        Assert.True(VoiceOrder.ReadLinesAreCovered(page));

        page.Outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddSeconds(10));

        Assert.Equal(1, said);
        Assert.False(page.Outcome.ReportsRead);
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
        Assert.True(Voices.IsCovered(VoiceSubject.Count, page, false, false));

        page.IsListCurrent = true;
        Assert.False(Voices.IsCovered(VoiceSubject.Count, page, false, false));

        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);
        Assert.True(Voices.IsCovered(VoiceSubject.Count, page, false, false));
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
        Assert.True(Voices.IsCovered(subject, page, false, false));

        page.CountFollowsFilter = true;

        Assert.False(Voices.IsCovered(subject, page, false, false));
        Assert.True(Voices.IsCovered(subject, page, dialogIsOpen: true, lineIsInsideDialog: false));
    }

    [Fact]
    public void ACountThatFollowsTheFilterOfAnOutOfDateListStaysSilent()
    {
        var page = new FakePage { IsListCurrent = false, IsListOutOfDate = true, CountFollowsFilter = true };

        Assert.True(Voices.IsCovered(VoiceSubject.Count, page, false, false));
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

        Assert.False(Voices.IsCovered("", page, false, false));
        Assert.False(Voices.IsCovered("", null, false, false));
    }

    [Fact]
    public void TheFooterSpeaksOnlyWhenNoDialogAndNoPageSaysTheSameRead()
    {
        Assert.False(Voices.FooterIsCovered(null, dialogIsOpen: false));
        Assert.True(Voices.FooterIsCovered(null, dialogIsOpen: true));

        var page = new FakePage();
        Assert.False(Voices.FooterIsCovered(page, dialogIsOpen: false));

        page.IsReadLineShown = true;
        Assert.True(Voices.FooterIsCovered(page, dialogIsOpen: false));

        page.IsReadLineShown = false;
        page.IsTransferRunning = true;
        Assert.True(Voices.FooterIsCovered(page, dialogIsOpen: false));

        page.IsTransferRunning = false;
        page.Outcome.Show(Succeeded("Volume deleted"), session, InventoryRefresh.Succeeded);
        Assert.True(Voices.FooterIsCovered(page, dialogIsOpen: false));
    }

    // The footer is the last voice. A dialog hides it, so it waits for the dialog to close, unless that dialog gives the
    // result. What the page says with a line, a transfer or a result is said whatever a dialog does.
    [Fact]
    public void TheFooterWaitsForADialogThatDoesNotGiveTheResultAndIsSaidByOneThatDoes()
    {
        Assert.Equal(StatusLineCover.None, VoiceOrder.FooterCover(null, dialogIsOpen: false, dialogGivesResult: false));
        Assert.Equal(StatusLineCover.Dialog, VoiceOrder.FooterCover(null, dialogIsOpen: true, dialogGivesResult: false));
        Assert.Equal(StatusLineCover.Said, VoiceOrder.FooterCover(null, dialogIsOpen: true, dialogGivesResult: true));

        var page = new FakePage { IsReadLineShown = true };
        Assert.Equal(StatusLineCover.Said, VoiceOrder.FooterCover(page, dialogIsOpen: true, dialogGivesResult: false));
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
