using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class StatusLineAnnouncementTests
{
    private static readonly TimeSpan pause = StatusLineAnnouncement.Pause;

    [Fact]
    public void NewTextIsReadOnceThePauseEnds()
    {
        var (line, clock) = Open();

        Assert.True(line.Change("Copied", "", isShown: true));
        Assert.Equal(StatusLineStep.Wait, line.Settle(isShown: true, hasHeight: true, out var wait));
        Assert.Equal(pause, wait);

        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, line.Settle(isShown: true, hasHeight: true, out _));
    }

    [Fact]
    public void TheSameTextIsNotReadAgain()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        Assert.True(line.Change("Copied", "", isShown: true));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));
    }

    [Fact]
    public void ClearedTextIsNeverReadAndMakesTheNextTextNewAgain()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        Assert.False(line.Change("", "", isShown: true));
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));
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

        Assert.Equal(StatusLineStep.Announce, line.Settle(isShown: true, hasHeight: true, out _));
    }

    [Fact]
    public void ALineThatIsHiddenIsNeverReadAndIsReadAgainWhenItAppearsWithTheSameText()
    {
        var (line, clock) = Open();
        Read(line, clock, "Copied");

        Assert.False(line.Change("Copied", "", isShown: false));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));

        Read(line, clock, "Copied");
    }

    [Fact]
    public void TextThatWasThereWhenTheLineOpenedIsNotRead()
    {
        var clock = new ManualTimeProvider();
        var line = new StatusLineAnnouncement(clock);
        line.Open("Ready", "", isShown: true);

        Assert.True(line.Change("Ready", "", isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));

        line.Change("Reading", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, line.Settle(isShown: true, hasHeight: true, out _));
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
        Assert.Equal(StatusLineStep.Wait, line.Settle(isShown: true, hasHeight: true, out var wait));
        Assert.Equal(TimeSpan.FromMilliseconds(250), wait);

        clock.Advance(wait);
        Assert.Equal(StatusLineStep.Announce, line.Settle(isShown: true, hasHeight: true, out _));
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));

        line.Change("Loading", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, line.Settle(isShown: true, hasHeight: true, out _));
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
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: false, hasHeight: true, out _));

        Read(line, clock, "Ready");
    }

    [Fact]
    public void ALineWithoutAHeightIsNotRead()
    {
        var (line, clock) = Open();

        line.Change("Ready", "", isShown: true);
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: false, out _));
        Read(line, clock, "Ready");
    }

    [Fact]
    public void TheWaitNeverExceedsThePauseWhenTheClockGoesBackward()
    {
        var (line, clock) = Open();
        line.Change("Ready", "", isShown: true);

        clock.Advance(TimeSpan.FromHours(-1));

        Assert.Equal(StatusLineStep.Wait, line.Settle(isShown: true, hasHeight: true, out var wait));
        Assert.Equal(pause, wait);
    }

    [Fact]
    public void AClosedLineReadsNothingUntilItOpensAgain()
    {
        var (line, clock) = Open();
        line.Change("Ready", "", isShown: true);

        line.Close();
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));

        line.Open("Ready", "", isShown: true);
        line.Change("Ready", "", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));
    }

    [Fact]
    public void AMovingNumberInsideOneStepIsNotReadButANewStepIs()
    {
        var (line, clock) = Open();

        Read(line, clock, "Copying 1 MB", phase: "Copying");

        line.Change("Copying 40 MB", "Copying", isShown: true);
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));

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

        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));
    }

    [Fact]
    public void AStepWithoutTextIsNotRead()
    {
        var (line, clock) = Open();

        Assert.False(line.Change("", "Copying", isShown: true));
        clock.Advance(pause);

        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));
    }

    private static (StatusLineAnnouncement Line, ManualTimeProvider Clock) Open()
    {
        var clock = new ManualTimeProvider();
        var line = new StatusLineAnnouncement(clock);
        line.Open("", "", isShown: true);
        return (line, clock);
    }

    // The text changes and stays for the whole pause, then it is read exactly once.
    private static void Read(
        StatusLineAnnouncement line, ManualTimeProvider clock, string text, string phase = "")
    {
        Assert.True(line.Change(text, phase, isShown: true));
        clock.Advance(pause);
        Assert.Equal(StatusLineStep.Announce, line.Settle(isShown: true, hasHeight: true, out _));
        Assert.Equal(StatusLineStep.Idle, line.Settle(isShown: true, hasHeight: true, out _));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan amount) => now += amount;
    }
}
