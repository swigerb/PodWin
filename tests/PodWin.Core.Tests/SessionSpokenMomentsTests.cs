using PodWin.Presentation;

namespace PodWin.Core.Tests;

// One voice per moment while PodWin sets up its session (#336). The setup card's line is a real LiveLine over the real
// FirstRunSetupViewModel, with the clock under the test's control, and the notice is a voice that the test lets speak
// when the shell's SetNotice does: it says the failure and tells the card's line that the failure was said. The title bar
// is a third voice: the real TitleBarStatusVoice decides over the real SessionStatusViewModel whether each new status
// speaks, with the card on screen and off screen. What a person hears is the list of who spoke and when. The wiring in
// MainWindow, which no test can run without WinUI, is pinned by LiveRegionContractTests and checked by the harness in the
// VM.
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

    // ---- The setup card is not on screen: another page is open, or PodWin is connected to another program's session ----

    // The title bar says each step on its way. A failure that ends the operation is the result, and the notice says it, so
    // the title bar keeps the new name quietly and the person hears the failure once. This is the case that said it twice.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailureThatEndsAnOperationWhileTheCardIsOffScreenIsSpokenOnceByTheNoticeAndNotByTheTitleBar(
        bool resultIsUnknown)
    {
        var screen = new Screen(FirstRunSessionSetupState.None, cardIsShown: false);
        var before = Status();
        var starting = Status(SessionStatusOperation.Starting);
        var ended = Status(unknown: resultIsUnknown, failed: !resultIsUnknown);
        screen.Apply(before);
        screen.Stage.Heard.Clear();

        screen.Apply(starting, operationRuns: true);
        screen.Apply(ended, operationRuns: true);
        screen.NoticeSaysFailure("PodWin could not confirm the outcome.");
        // The shell updates its controls when the operation is over. Nothing changed, so nothing is said.
        screen.Apply(ended);
        screen.Stage.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal([titleBarLine, "Notice"], screen.Stage.HeardLines);
        Assert.Equal(AutomationNameOf(starting), screen.Stage.Heard[0].Text);
        Assert.NotEqual(AutomationNameOf(ended), AutomationNameOf(starting));
    }

    // During every switch the card is gone, because PodWin is connected to another program's session. The title bar goes
    // back to that connection when the switch fails, and the notice says what failed and which connection is still open.
    [Fact]
    public void AFailedSwitchIsSpokenOnceByTheNoticeAndTheTitleBarStaysSilentAboutTheConnectionItGoesBackTo()
    {
        var screen = new Screen(FirstRunSessionSetupState.None, cardIsShown: false);
        var connection = Status(connectedTo: "UI smoke");
        var preparing = connection with { OwnedOperation = SessionStatusOperation.Starting, HasOwnedTarget = true };
        var failed = connection with { OwnedFlowFailed = true, HasOwnedTarget = true };
        screen.Apply(connection);
        screen.Stage.Heard.Clear();

        screen.Apply(preparing, operationRuns: true);
        screen.Apply(failed, operationRuns: true);
        screen.NoticeSaysFailure("Couldn't switch to the PodWin session. You are still connected to UI smoke.");
        screen.Apply(failed);

        Assert.Equal([titleBarLine, "Notice"], screen.Stage.HeardLines);
        Assert.Equal(AutomationNameOf(preparing), screen.Stage.Heard[0].Text);
        Assert.DoesNotContain(screen.Stage.Heard, heard => heard.Text == AutomationNameOf(failed));
    }

    // The notice that a failed discovery ends with is open before the status shows the failure, because the shell updates
    // its controls after the operation. It covers the title bar all the same.
    [Fact]
    public void AFailureThatTheOpenNoticeAlreadySaidIsNotSaidAgainByTheTitleBar()
    {
        var screen = new Screen(FirstRunSessionSetupState.None, cardIsShown: false);
        screen.Apply(Status());
        screen.Stage.Heard.Clear();

        screen.NoticeSaysFailure("PodWin could not check WSLc.");
        screen.Apply(Status(discoveryFailed: true));

        Assert.Equal(["Notice"], screen.Stage.HeardLines);
    }

    // A failure that no notice says, because the notice that came is only informational, is still news, and the title bar
    // says it.
    [Fact]
    public void AFailureThatNoNoticeSaysIsSpokenByTheTitleBar()
    {
        var screen = new Screen(FirstRunSessionSetupState.None, cardIsShown: false);
        screen.Apply(Status());
        screen.Stage.Heard.Clear();

        screen.Apply(Status(discoveryFailed: true));

        Assert.Equal([titleBarLine], screen.Stage.HeardLines);
    }

    // The title bar is the only voice of a success that comes without a notice, and says each step as before.
    [Fact]
    public void ASuccessThatComesWithoutANoticeIsSpokenByTheTitleBarWhileTheCardIsOffScreen()
    {
        var screen = new Screen(FirstRunSessionSetupState.None, cardIsShown: false);
        var steps = new[]
        {
            Status(SessionStatusOperation.Starting),
            Status(SessionStatusOperation.Checking),
            Status(connectedTo: "PodWin", owned: true, hasTarget: true, state: SessionState.Running)
        };
        screen.Apply(Status());
        screen.Stage.Heard.Clear();

        foreach (var step in steps)
            screen.Apply(step, operationRuns: true);
        screen.Apply(steps[^1]);

        Assert.Equal([titleBarLine, titleBarLine, titleBarLine], screen.Stage.HeardLines);
        Assert.Equal(steps.Select(AutomationNameOf), screen.Stage.Heard.Select(heard => heard.Text));
    }

    // A failure that stays behind in the session flow is old news. A connection to another session that comes later is a
    // success without a notice, so the title bar says it, also while that operation runs.
    [Fact]
    public void AFailureThatIsStillThereDoesNotSilenceTheNextConnection()
    {
        var screen = new Screen(FirstRunSessionSetupState.None, cardIsShown: false);
        var failed = Status(failed: true);
        screen.Apply(Status());
        screen.Apply(failed, operationRuns: true);
        screen.NoticeSaysFailure("PodWin session unavailable.");
        screen.Stage.Heard.Clear();

        var other = Status(connectedTo: "Other") with { OwnedFlowFailed = true };
        screen.Apply(other, operationRuns: true);

        Assert.Equal([titleBarLine], screen.Stage.HeardLines);
        Assert.Equal(AutomationNameOf(other), screen.Stage.Heard[0].Text);
    }

    // While the card is on screen it says the session, so the title bar stays silent, and a success has no second voice.
    [Fact]
    public void TheTitleBarSaysNothingWhileTheCardIsOnScreen()
    {
        var screen = new Screen(FirstRunSessionSetupState.None);
        screen.Apply(Status());

        screen.Apply(Status(SessionStatusOperation.Starting), operationRuns: true);
        screen.Apply(Status(SessionStatusOperation.Checking), operationRuns: true);
        screen.Apply(Status(failed: true), operationRuns: true);
        screen.NoticeSaysFailure();
        screen.Apply(Status(connectedTo: "UI smoke"));

        Assert.Equal(["Notice"], screen.Stage.HeardLines);
    }

    // What the title bar showed while the card was on screen counts as read, so it is not said again when the card is gone.
    [Fact]
    public void AStatusThatTheCardCoveredIsNotSaidAgainWhenTheCardIsGone()
    {
        var screen = new Screen(FirstRunSessionSetupState.None);
        screen.Apply(Status(SessionStatusOperation.Starting), operationRuns: true);

        screen.CardIsShown = false;
        screen.Apply(Status(SessionStatusOperation.Starting));

        Assert.Empty(screen.Stage.Heard);
    }

    private const string titleBarLine = "TitleBar";

    private static string AutomationNameOf(SessionStatusInput status) =>
        SessionStatusViewModel.Calculate(status, english).AutomationName;

    // What the shell knows about the session, as it hands it to the title-bar status. PodWin has no session and is
    // connected to nothing unless a test says otherwise.
    private static SessionStatusInput Status(
        SessionStatusOperation operation = SessionStatusOperation.None, string? connectedTo = null, bool owned = false,
        bool hasTarget = false, SessionState state = SessionState.Unknown, bool unknown = false, bool failed = false,
        bool discoveryFailed = false) =>
        new(connectedTo, owned, ContainerInventoryState.Ready, null, hasTarget, state, operation, unknown, failed,
            false, discoveryFailed, true, true, true);

    // The window: the card with its line, a clock, the title bar and the notice as voices.
    private sealed class Screen
    {
        private readonly FirstRunSetupViewModel card = new(english);
        private readonly StageLine line;
        private readonly TitleBarStatusVoice titleBar = new();
        private bool connected;
        private bool noticeIsOpen;

        public Screen(FirstRunSessionSetupState first, bool cardIsShown = true)
        {
            CardIsShown = cardIsShown;
            Update(first, SetupCheckReport.None, 0);
            // The line is visible while the card is, and the card is gone once PodWin is connected.
            line = Stage.Add(cardLine, () => card.SessionStatus, () => CardIsShown && !connected, phase: () => card.SessionPhase);
            Stage.Watch(card);
            Stage.Load();
        }

        public Stage Stage { get; } = new();

        /// <summary>The card is on screen. It is not when another page is open or PodWin is connected.</summary>
        public bool CardIsShown { get; set; }

        public void Show(
            FirstRunSessionSetupState state, SetupCheckReport report = SetupCheckReport.None, int serial = 0,
            bool connected = false)
        {
            this.connected = connected;
            Update(state, report, serial);
            Stage.Changed();
        }

        // What SetNotice does for a failure: the notice says it, and the card's line counts what it shows as said. The
        // notice stays open until the next result replaces it.
        public void NoticeSaysFailure(string? text = null)
        {
            noticeIsOpen = true;
            Stage.Heard.Add(new(Stage.Elapsed, "Notice", text ?? card.SessionStatus));
            if (CardIsShown)
                line.Line.Quiet(card.SessionStatus);
        }

        // What ApplySessionStatus does: the title bar says the new name unless the card or the notice does.
        public void Apply(SessionStatusInput status, bool operationRuns = false)
        {
            var summary = SessionStatusViewModel.Calculate(status, english);
            if (titleBar.Speaks(status, summary.AutomationName, CardIsShown, operationRuns, noticeIsOpen))
                Stage.Heard.Add(new(Stage.Elapsed, titleBarLine, summary.AutomationName));
        }

        private void Update(FirstRunSessionSetupState state, SetupCheckReport report, int serial) =>
            card.Update(new(
                FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, state, connected, false,
                SessionName: "PodWin", CheckReport: report, CheckSerial: serial));
    }
}
