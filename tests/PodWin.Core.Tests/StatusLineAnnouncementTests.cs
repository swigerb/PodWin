using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class StatusLineAnnouncementTests
{
    private static readonly TimeSpan pause = StatusLineAnnouncement.Pause;

    [Fact]
    public void NewTextIsReadOnceThePauseEnds()
    {
        var (line, clock) = Open();

        Assert.Equal(StatusLineWait.Start, line.Change("Copied", "", isShown: true));
        Assert.Equal(StatusLineStep.Wait, line.Settle(isShown: true, hasHeight: true, isCovered: false, out var wait));
        Assert.Equal(pause, wait);

        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    [Fact]
    public void TheSameTextIsNotReadAgain()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        Assert.Equal(StatusLineWait.Stop, line.Change("Copied", "", isShown: true));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void ClearedTextIsNeverReadAndMakesTheNextTextNewAgain()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        Assert.Equal(StatusLineWait.Stop, line.Change("", "", isShown: true));
        Assert.Equal(StatusLineStep.Idle, Settle(line));
        Read(line, clock, "Copied");
    }

    [Fact]
    public void AClearInsideThePauseStillMakesTheSameTextNewAgain()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        line.Change("", "", isShown: true);
        clock.Advance(TimeSpan.FromMilliseconds(10));
        line.Change("Copied", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    [Fact]
    public void ALineThatIsHiddenIsNeverReadAndIsReadAgainWhenItAppearsWithTheSameText()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        Assert.Equal(StatusLineWait.Stop, line.Change("Copied", "", isShown: false));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        Read(line, clock, "Copied");
    }

    [Fact]
    public void TextThatWasThereWhenTheLineOpenedIsNotRead()
    {
        var clock = new ManualTimeProvider();
        var line = new StatusLineAnnouncement(clock);
        line.Open("Ready", "", isShown: true);

        Assert.Equal(StatusLineWait.Stop, line.Change("Ready", "", isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        line.Change("Reading", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    [Fact]
    public void TextOfALineThatWasHiddenWhenItOpenedIsReadWhenItAppears()
    {
        var clock = new ManualTimeProvider();
        var line = new StatusLineAnnouncement(clock);
        line.Open("Copied", "", isShown: false);

        Read(line, clock, "Copied");
    }

    [Fact]
    public void SeveralChangesInsideThePauseAreReadOnceAsTheLastOne()
    {
        var (line, clock) = Open();

        line.Change("Loading", "", isShown: true);
        clock.Advance(TimeSpan.FromMilliseconds(250));
        line.Change("Ready", "", isShown: true);

        clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.Equal(StatusLineStep.Wait, line.Settle(isShown: true, hasHeight: true, isCovered: false, out var wait));
        Assert.Equal(TimeSpan.FromMilliseconds(250), wait);

        clock.Advance(wait);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        line.Change("Loading", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    [Fact]
    public void TextThatLastsLongerThanThePauseIsReadBeforeTheNextOne()
    {
        var (line, clock) = Open();

        Read(line, clock, "Loading");
        Read(line, clock, "Ready");
    }

    [Fact]
    public void ALineThatIsNotOnScreenWhenThePauseEndsForgetsItsText()
    {
        var (line, clock) = Open();
        Read(line, clock, "Ready");

        line.Change("Reading", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line, isShown: false));

        Read(line, clock, "Ready");
    }

    [Fact]
    public void ALineWithoutAHeightIsNotRead()
    {
        var (line, clock) = Open();

        line.Change("Ready", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, Settle(line, hasHeight: false));
        Read(line, clock, "Ready");
    }

    [Fact]
    public void TheWaitNeverExceedsThePauseWhenTheClockGoesBackward()
    {
        var (line, clock) = Open();
        line.Change("Ready", "", isShown: true);

        clock.Advance(TimeSpan.FromHours(-1));

        Assert.Equal(StatusLineStep.Wait, line.Settle(isShown: true, hasHeight: true, isCovered: false, out var wait));
        Assert.Equal(pause, wait);
    }

    [Fact]
    public void AClosedLineReadsNothingUntilItOpensAgain()
    {
        var (line, clock) = Open();
        line.Change("Ready", "", isShown: true);

        line.Close();
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        line.Open("Ready", "", isShown: true);
        line.Change("Ready", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void AMovingNumberInsideOneStepIsNotReadButANewStepIs()
    {
        var (line, clock) = Open();

        Read(line, clock, "Copying 1 MB", phase: "Copying");

        line.Change("Copying 40 MB", "Copying", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        Read(line, clock, "Loading images", phase: "Loading");
    }

    [Fact]
    public void AStepThatWasThereWhenTheLineOpenedIsNotRead()
    {
        var clock = new ManualTimeProvider();
        var line = new StatusLineAnnouncement(clock);
        line.Open("Copying 1 MB", "Copying", isShown: true);

        line.Change("Copying 9 MB", "Copying", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void AStepWithoutTextIsNotRead()
    {
        var (line, clock) = Open();

        Assert.Equal(StatusLineWait.Stop, line.Change("", "Copying", isShown: true));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    // The progress of a transfer arrives every 200 ms and carries a new number each time. The number never moves the
    // pause, so a step is read once, 400 ms after it began, and the numbers are never read on their own.
    [Fact]
    public void ANumberThatChangesEvery200MsForAMinuteNeverPostponesTheStep()
    {
        var (line, clock) = Open();
        var heard = new List<(TimeSpan At, string Step)>();
        var started = clock.GetUtcNow();
        var step = "";
        var waitUntil = DateTimeOffset.MinValue;

        void Change(string text, string phase)
        {
            step = phase;
            switch (line.Change(text, phase, isShown: true))
            {
                case StatusLineWait.Start:
                    waitUntil = clock.GetUtcNow() + pause;
                    break;
                case StatusLineWait.Stop:
                    waitUntil = DateTimeOffset.MinValue;
                    break;
            }
        }

        void Advance(TimeSpan span)
        {
            var end = clock.GetUtcNow() + span;
            while (waitUntil != DateTimeOffset.MinValue && waitUntil <= end)
            {
                clock.Advance(waitUntil - clock.GetUtcNow());
                waitUntil = DateTimeOffset.MinValue;
                if (line.Settle(isShown: true, hasHeight: true, isCovered: false, out var wait) == StatusLineStep.Announce)
                    heard.Add((clock.GetUtcNow() - started, step));
                else if (wait > TimeSpan.Zero)
                    waitUntil = clock.GetUtcNow() + wait;
            }
            clock.Advance(end - clock.GetUtcNow());
        }

        Change("Starting", "Starting");
        Advance(TimeSpan.FromMilliseconds(1000));
        for (var update = 1; update <= 300; update++)
        {
            Change($"Downloading: latest layer {update} MB / 300 MB", "Pulling");
            Advance(TimeSpan.FromMilliseconds(200));
        }

        Assert.Equal(
            [(TimeSpan.FromMilliseconds(400), "Starting"), (TimeSpan.FromMilliseconds(1400), "Pulling")],
            heard);
    }

    [Fact]
    public void ANewStepStartsItsOwnPauseAndTheNumbersInsideItDoNotMoveIt()
    {
        var (line, clock) = Open();

        line.Change("Starting", "Starting", isShown: true);
        clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(StatusLineWait.Start, line.Change("Downloading 1 MB", "Pulling", isShown: true));
        clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(StatusLineWait.Keep, line.Change("Downloading 2 MB", "Pulling", isShown: true));

        clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    [Fact]
    public void AnotherVoiceThatSpokeForTheLineKeepsItSilentNowAndWhenThatVoiceIsGone()
    {
        var (line, clock) = Open();

        line.Change("Snapshot A", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line, isCovered: true));

        Assert.Equal(StatusLineWait.Stop, line.Change("Snapshot A", "", isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        Read(line, clock, "Snapshot B");
    }

    [Fact]
    public void ATextThatIsShownQuietlyIsNotReadButTheNextOneIs()
    {
        var (line, clock) = Open();

        line.Quiet("Trial finished");
        line.Change("Trial finished", "", isShown: false);
        line.Change("Trial finished", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        Read(line, clock, "Trial failed");
    }

    // A dialog that hides the line says nothing, so what the line shows is news when the dialog closes. The line keeps it
    // and asks again after each pause.
    [Fact]
    public void ATextBehindADialogWaitsAndIsReadOnceWhenTheDialogCloses()
    {
        var (line, clock) = Open();
        line.Change("Snapshot A", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out var wait));
        Assert.Equal(pause, wait);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out wait));
        Assert.Equal(pause, wait);

        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void ATextBehindADialogThatChangesAgainIsReadOnceAsTheNewestOne()
    {
        var (line, clock) = Open();
        line.Change("Loading", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out _));

        Assert.Equal(StatusLineWait.Start, line.Change("Ready", "", isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out _));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Announce, Settle(line));
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void ADialogThatGivesTheResultMakesTheTextCountAsReadAndItDoesNotComeBack()
    {
        var (line, clock) = Open();
        line.Change("Snapshot A", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, line.Settle(true, true, StatusLineCover.Said, out _));
        Assert.Equal(StatusLineWait.Stop, line.Change("Snapshot A", "", isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void ATextThatWasShownQuietlyIsNotHeldBackByADialog()
    {
        var (line, clock) = Open();
        line.Quiet("Trial finished");
        line.Change("Trial finished", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, line.Settle(true, true, StatusLineCover.Dialog, out _));
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void ATextThatIsAlreadyReadIsNotHeldBackByADialog()
    {
        var (line, clock) = Open();
        Read(line, clock, "Ready");

        line.Change("Loading", "", isShown: true);
        line.Change("Ready", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, line.Settle(true, true, StatusLineCover.Dialog, out _));
    }

    // The person asked for what the line reports, so the next text that it settles on is read, also when it is the same as
    // the one that was read last. It is read once, and only for that one request.
    [Fact]
    public void AConfirmedLineReadsTheSameTextAgainOnceAndOnlyForThatRequest()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");

        line.ConfirmNext();
        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
        Assert.Equal(StatusLineStep.Idle, Settle(line));

        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void AConfirmationWaitsForADialogToCloseAndIsNotUsedUpByASilentLook()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();
        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out _));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    // Another voice said the read that the person asked for, so the line has nothing left to confirm.
    [Fact]
    public void AVoiceThatSaidTheReadUsesUpTheConfirmation()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();
        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, line.Settle(true, true, StatusLineCover.Said, out _));

        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void AConfirmationThatNothingFollowsDoesNotMakeALineSpeakByItself()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();

        Assert.Equal(StatusLineWait.Stop, line.Change("Snapshot 9:00", "", isShown: true));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    // The request ended and no read ran: it was refused, canceled, or blocked by something else that was running. Nothing
    // used the confirmation, so a read that nobody pressed and that looks the same says nothing.
    [Fact]
    public void AConfirmationThatNoReadUsedIsDroppedWhenTheRequestEnds()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();

        line.EndConfirm();

        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    // The request returns when the read is done, and the pause that says the result is still running then. The pause
    // carries the confirmation, so ending the request does not take it away.
    [Fact]
    public void AConfirmationThatAPauseCarriesSurvivesTheEndOfTheRequest()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();
        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);

        line.EndConfirm();

        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    [Fact]
    public void AConfirmationThatWaitsBehindADialogSurvivesTheEndOfTheRequest()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();
        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out _));

        line.EndConfirm();

        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
    }

    // A line that loads starts without the confirmation that was asked for before it was in the tree.
    [Fact]
    public void ALineThatOpensStartsWithoutAConfirmation()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();

        line.Open("Snapshot 9:00", "", isShown: true);

        line.Change("Refreshing", "", isShown: true);
        line.Change("Snapshot 9:00", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    // The confirmation belongs to the text that the person asked about. It goes wherever the line stops being that: it opens
    // again, it closes, it leaves the screen while its pause runs, another voice said what it shows, or it was read. Some of
    // these show in no step that Settle returns, because the text that the line forgets goes with it, so the confirmation
    // itself is what is checked.
    [Theory]
    [InlineData("open")]
    [InlineData("close")]
    [InlineData("left the screen")]
    [InlineData("said by another voice")]
    [InlineData("read")]
    public void TheConfirmationGoesWhereverTheLineStopsBeingWhatThePersonAskedAbout(string how)
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();
        Assert.True(line.IsConfirming);
        line.Change("Refreshing", "", isShown: true);
        clock.Advance(pause);

        switch (how)
        {
            case "open":
                line.Open("Refreshing", "", isShown: true);
                break;
            case "close":
                line.Close();
                break;
            case "left the screen":
                Assert.Equal(StatusLineStep.Idle, Settle(line, isShown: false));
                break;
            case "said by another voice":
                Assert.Equal(StatusLineStep.Idle, line.Settle(true, true, StatusLineCover.Said, out _));
                break;
            default:
                Assert.Equal(StatusLineStep.Announce, Settle(line));
                break;
        }

        Assert.False(line.IsConfirming);
    }

    // A pause that waits behind a dialog, and a pause that is still running, carry the confirmation.
    [Fact]
    public void TheConfirmationStaysWhereTheLineStillWaitsToSpeak()
    {
        var (line, clock) = Open();
        Read(line, clock, "Snapshot 9:00");
        line.ConfirmNext();
        line.Change("Refreshing", "", isShown: true);

        Assert.Equal(StatusLineStep.Wait, Settle(line));
        Assert.True(line.IsConfirming);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Wait, line.Settle(true, true, StatusLineCover.Dialog, out _));
        Assert.True(line.IsConfirming);
    }

    [Fact]
    public void AQuietMarkForOneTextDoesNotSilenceAnotherText()
    {
        var (line, clock) = Open();

        line.Quiet("Trial finished");
        Read(line, clock, "Trial failed");
    }

    private static (StatusLineAnnouncement Line, ManualTimeProvider Clock) Open()
    {
        var clock = new ManualTimeProvider();
        var line = new StatusLineAnnouncement(clock);
        line.Open("", "", isShown: true);
        return (line, clock);
    }

    private static StatusLineStep Settle(
        StatusLineAnnouncement line, bool isShown = true, bool hasHeight = true, bool isCovered = false) =>
        line.Settle(isShown, hasHeight, isCovered, out _);

    // The text changes and stays for the whole pause, then it is read exactly once.
    private static void Read(
        StatusLineAnnouncement line, ManualTimeProvider clock, string text, string phase = "")
    {
        Assert.Equal(StatusLineWait.Start, line.Change(text, phase, isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, Settle(line));
        Assert.Equal(StatusLineStep.Idle, Settle(line));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan amount) => now += amount;
    }
}
