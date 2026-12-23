using PodWin.Presentation;

namespace PodWin.Core.Tests;

// One voice per moment while PodWin sets up its session (#336). The setup card's line is a real LiveLine over the real
// FirstRunSetupViewModel, with the clock under the test's control, and the notice is a voice that the test lets speak
// when the shell's SetNotice does: it says the failure and tells the card's line that the failure was said. What a
// person hears is the list of who spoke and when. The wiring in MainWindow, which no test can run without WinUI, is
// pinned by LiveRegionContractTests and checked by the harness in the VM.
public sealed class SessionSpokenMomentsTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly TimeSpan longStep = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan quickStep = TimeSpan.FromMilliseconds(100);

    private const string cardLine = "FirstRunSessionStatus";

    // Each step lasts long enough to be read, and each is read once, in order, as it settles.
    [Fact]
    public void EachStepIsReadOnceAsItSettlesAndTheFinishedSessionIsNotReadAgain()
    {
        var screen = new Screen(FirstRunSessionSetupState.None);

        screen.Show(FirstRunSessionSetupState.AwaitingConsent);
        screen.Show(FirstRunSessionSetupState.StartingSession);
        screen.Stage.Advance(longStep);
        screen.Show(FirstRunSessionSetupState.VerifyingSession);
        screen.Stage.Advance(longStep);
        screen.Show(FirstRunSessionSetupState.ReadingLists);
        screen.Stage.Advance(longStep);
        screen.Stage.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal([cardLine, cardLine, cardLine], screen.Stage.HeardLines);
        Assert.Equal(
            [english.GetString("FirstRunSessionStep1"), english.GetString("FirstRunSessionStep2"),
                english.GetString("FirstRunSessionStep3")],
            screen.Stage.Heard.Select(heard => heard.Text));
    }

    // A step that is over within the pause is not read. The one that follows is.
    [Fact]
    public void AStepThatPassesQuicklyIsNotReadAndTheNextOneIs()
    {
        var screen = new Screen(FirstRunSessionSetupState.None);

        screen.Show(FirstRunSessionSetupState.StartingSession);
        screen.Stage.Advance(quickStep);
        screen.Show(FirstRunSessionSetupState.VerifyingSession);
        screen.Stage.Advance(longStep);

        Assert.Equal([english.GetString("FirstRunSessionStep2")], screen.Stage.Heard.Select(heard => heard.Text));
    }

    // The notice is the voice of the failure that ends the operation. The card's line shows the same failure in its own
    // words and stays silent, whether the steps before it were read or passed too quickly to be.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailureThatEndsAnOperationIsSpokenOnceByTheNoticeAndNeverByTheCard(bool stepsWereRead)
    {
        var screen = new Screen(FirstRunSessionSetupState.None);
        var pause = stepsWereRead ? longStep : quickStep;

        screen.Show(FirstRunSessionSetupState.StartingSession);
        screen.Stage.Advance(pause);
        screen.Show(FirstRunSessionSetupState.VerifyingSession);
        screen.Stage.Advance(pause);
        screen.Show(FirstRunSessionSetupState.VerifyFailed);
        screen.NoticeSaysFailure();
        screen.Stage.Advance(TimeSpan.FromSeconds(2));

        Assert.Single(screen.Stage.Heard, heard => heard.Line == "Notice");
        Assert.DoesNotContain(screen.Stage.Heard, heard =>
            heard.Line == cardLine && heard.Text == english.GetString("FirstRunSessionVerifyFailed"));
        Assert.Equal(stepsWereRead ? 2 : 0, screen.Stage.Heard.Count(heard => heard.Line == cardLine));
    }

    // A second failed Check & connect: the card is in the same failure as before, so its line has nothing new to say, and
    // the notice, which stays open, says the new result through its peer.
    [Fact]
    public void ASecondFailedCheckIsSpokenByTheNoticeAgainAndNotByTheCard()
    {
        var screen = new Screen(FirstRunSessionSetupState.VerifyFailed);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            screen.Show(FirstRunSessionSetupState.VerifyingSession);
            screen.Stage.Advance(quickStep);
            screen.Show(FirstRunSessionSetupState.VerifyFailed);
            screen.NoticeSaysFailure();
            screen.Stage.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(["Notice", "Notice"], screen.Stage.HeardLines);
    }

    // A check that finds the same again is still news to the person who pressed Check again, so the card says it again,
    // each time once.
    [Fact]
    public void EachPressOfCheckAgainIsAnsweredOnceEvenWhenItFindsTheSame()
    {
        var screen = new Screen(FirstRunSessionSetupState.ResultUnknownHeld);

        screen.Show(FirstRunSessionSetupState.ResultUnknownHeld, SetupCheckReport.NothingChanged, 1);
        screen.Stage.Advance(TimeSpan.FromSeconds(1));
        screen.Show(FirstRunSessionSetupState.ResultUnknownHeld, SetupCheckReport.NothingChanged, 2);
        screen.Stage.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal([cardLine, cardLine], screen.Stage.HeardLines);
        Assert.All(screen.Stage.Heard, heard => Assert.StartsWith(
            english.GetString("SessionCheckNothingChanged"), heard.Text, StringComparison.Ordinal));
    }

    // A state that only offers something, such as the failed read of the kept folder or the folder that PodWin can't
    // reuse, is read when it appears, because the title bar stays silent while the card shows. Nothing is lost.
    [Theory]
    [InlineData(FirstRunSessionSetupState.CheckFailed, "FirstRunSessionCheckFailed")]
    [InlineData(FirstRunSessionSetupState.Unusable, "FirstRunSessionUnusable")]
    [InlineData(FirstRunSessionSetupState.Retained, "FirstRunSessionRetained")]
    public void AStateThatOffersSomethingIsReadWhenItAppears(FirstRunSessionSetupState state, string key)
    {
        var screen = new Screen(FirstRunSessionSetupState.Checking);

        screen.Show(state);
        screen.Stage.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal([cardLine], screen.Stage.HeardLines);
        Assert.Equal(english.GetString(key), screen.Stage.Heard[0].Text);
    }

    // What the card shows when the window opens is not news.
    [Fact]
    public void WhatTheCardShowsWhenItOpensIsNotRead()
    {
        var screen = new Screen(FirstRunSessionSetupState.Retained);

        screen.Stage.Advance(TimeSpan.FromSeconds(2));

        Assert.Empty(screen.Stage.Heard);
    }

    // The consent dialog speaks first. A line behind it waits and says what the card shows when the dialog has closed.
    [Fact]
    public void TheCardWaitsForTheConsentDialogAndThenSaysWhatItShows()
    {
        var screen = new Screen(FirstRunSessionSetupState.Retained);
        screen.Stage.DialogIsOpen = true;

        screen.Show(FirstRunSessionSetupState.AwaitingConsent);
        screen.Stage.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(screen.Stage.Heard);

        screen.Show(FirstRunSessionSetupState.StartingSession);
        screen.Stage.DialogIsOpen = false;
        screen.Stage.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal([cardLine], screen.Stage.HeardLines);
        Assert.Equal(english.GetString("FirstRunSessionStep1"), screen.Stage.Heard[0].Text);
    }

    // The card is gone once PodWin is connected, so its last step is not read in a window that no longer shows it.
    [Fact]
    public void AStepThatIsOverBecausePodWinConnectedIsNotRead()
    {
        var screen = new Screen(FirstRunSessionSetupState.None);

        screen.Show(FirstRunSessionSetupState.ReadingLists);
        screen.Stage.Advance(quickStep);
        screen.Show(FirstRunSessionSetupState.Connected, connected: true);
        screen.Stage.Advance(TimeSpan.FromSeconds(2));

        Assert.Empty(screen.Stage.Heard);
    }

    // The window: the card with its line, a clock, and the notice as a voice.
    private sealed class Screen
    {
        private readonly FirstRunSetupViewModel card = new(english);
        private readonly StageLine line;
        private bool connected;

        public Screen(FirstRunSessionSetupState first)
        {
            Update(first, SetupCheckReport.None, 0);
            // The line is visible while the card is, and the card is gone once PodWin is connected.
            line = Stage.Add(cardLine, () => card.SessionStatus, () => !connected, phase: () => card.SessionPhase);
            Stage.Watch(card);
            Stage.Load();
        }

        public Stage Stage { get; } = new();

        public void Show(
            FirstRunSessionSetupState state, SetupCheckReport report = SetupCheckReport.None, int serial = 0,
            bool connected = false)
        {
            this.connected = connected;
            Update(state, report, serial);
            Stage.Changed();
        }

        // What SetNotice does for a failure: the notice says it, and the card's line counts what it shows as said.
        public void NoticeSaysFailure()
        {
            Stage.Heard.Add(new(Stage.Elapsed, "Notice", card.SessionStatus));
            line.Line.Quiet(card.SessionStatus);
        }

        private void Update(FirstRunSessionSetupState state, SetupCheckReport report, int serial) =>
            card.Update(new(
                FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, state, connected, false,
                SessionName: "PodWin", CheckReport: report, CheckSerial: serial));
    }
}
