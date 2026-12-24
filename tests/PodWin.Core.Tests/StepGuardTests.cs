using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class StepGuardTests
{
    private static readonly TimeSpan hold = TimeSpan.FromMilliseconds(500);

    // The pointer reports the time of a press in microseconds since the system started. That is the clock of the pointer and not the
    // clock of the guard, so the tests give it a start that has nothing to do with the clock that they move.
    private const ulong pointerStart = 7_000_000_000;

    private static ulong Pointer(double milliseconds, ulong start = pointerStart) => start + (ulong)(milliseconds * 1000);

    // The first click of a double click as the window handles it, with a thread that does not stand still: the press, the click 20 ms
    // after it, which changes the step, and the guard starting its hold.
    private static (ManualClock Clock, StepGuard Guard) AfterTheFirstClick(ulong start = pointerStart)
    {
        var clock = new ManualClock();
        var guard = new StepGuard(clock, hold);
        guard.NotePress(Pointer(0, start));
        clock.Advance(TimeSpan.FromMilliseconds(20));
        Assert.True(guard.AcceptsClick());
        guard.Start();
        return (clock, guard);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(7_000_000_000UL)]
    [InlineData(1_000_000_000_000_000UL)]
    public void TheSecondClickOfADoubleClickIsRefusedWhenAThreadThatStoodStillHandlesItAfterTheHold(ulong start)
    {
        var (clock, guard) = AfterTheFirstClick(start);

        // The thread stands still for 700 ms. The second press happened 120 ms after the first and 100 ms after the step changed. The
        // thread handles it at 720 ms, when the hold is over, and the hold alone would let the click through.
        clock.Advance(TimeSpan.FromMilliseconds(700));
        guard.NotePress(Pointer(120, start));

        Assert.False(guard.IsHolding);
        Assert.False(guard.AcceptsClick());
    }

    [Fact]
    public void AClickThatWasPressedAfterTheHoldActsWhenAThreadThatStoodStillHandlesItLater()
    {
        var (clock, guard) = AfterTheFirstClick();

        clock.Advance(TimeSpan.FromSeconds(3));
        guard.NotePress(Pointer(700));

        Assert.True(guard.AcceptsClick());
    }

    [Theory]
    [InlineData(519_999UL, false)]
    [InlineData(520_000UL, true)]
    [InlineData(520_001UL, true)]
    public void AClickActsFromExactlyTheHoldAfterTheStepChanged(ulong microsecondsAfterTheFirstPress, bool expected)
    {
        var (clock, guard) = AfterTheFirstClick();

        clock.Advance(TimeSpan.FromSeconds(1));
        guard.NotePress(pointerStart + microsecondsAfterTheFirstPress);

        Assert.Equal(expected, guard.AcceptsClick());
    }

    [Fact]
    public void AClickWithoutAPressIsLeftToTheHoldAndAPressIsUsedUpByItsClick()
    {
        var clock = new ManualClock();
        var guard = new StepGuard(clock, hold);
        guard.Start();

        // A click from the keyboard or from UI Automation has no press. The model asks the hold, and the guard does not.
        Assert.True(guard.IsHolding);
        Assert.True(guard.AcceptsClick());

        clock.Advance(TimeSpan.FromMilliseconds(100));
        guard.NotePress(Pointer(0));
        Assert.False(guard.AcceptsClick());
        Assert.True(guard.AcceptsClick());
    }

    [Fact]
    public void APressThatMadeNoClickIsNotTakenByAClickFromTheKeyboard()
    {
        var (clock, guard) = AfterTheFirstClick();

        // The pointer left the button during the hold, so there was no click, and the press ended.
        clock.Advance(TimeSpan.FromMilliseconds(100));
        guard.NotePress(Pointer(120));
        guard.PressEnded();
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.True(guard.AcceptsClick());
    }

    [Theory]
    [InlineData(499, false)]
    [InlineData(500, true)]
    public void APressWithNoPressBeforeItIsJudgedByWhenItIsHandled(int millisecondsAfterTheStepChanged, bool expected)
    {
        var clock = new ManualClock();
        var guard = new StepGuard(clock, hold);
        guard.Start();

        clock.Advance(TimeSpan.FromMilliseconds(millisecondsAfterTheStepChanged));
        guard.NotePress(Pointer(0));

        Assert.Equal(expected, guard.AcceptsClick());
    }

    [Fact]
    public void AClickPressedBeforeTheStepChangedBelongsToTheButtonOfTheStepThatWent()
    {
        var clock = new ManualClock();
        var guard = new StepGuard(clock, hold);
        guard.Start();
        clock.Advance(TimeSpan.FromSeconds(2));
        guard.NotePress(Pointer(0));

        // The step changes between the press and the click, as it does when the check ends.
        clock.Advance(TimeSpan.FromMilliseconds(50));
        guard.Start();

        Assert.False(guard.AcceptsClick());
    }

    [Theory]
    [InlineData(0.1, 3600.0)]
    [InlineData(3600.0, 1.0)]
    public void APressIsNotMovedWhenTheTwoClocksDisagreeByMoreThanAStallCouldBe(double pointerSeconds, double clockSeconds)
    {
        var (clock, guard) = AfterTheFirstClick();

        // The PC slept: one clock went on for an hour and the other did not. A person who pressed after the PC woke up is not
        // refused because the pointer says that the press came 100 ms after the first one.
        clock.Advance(TimeSpan.FromSeconds(clockSeconds));
        guard.NotePress(Pointer(pointerSeconds * 1000));

        Assert.True(guard.AcceptsClick());
    }

    [Fact]
    public void ADialogWithNoHoldAcceptsEveryClickEvenOneThatWasPressedBeforeTheStepChanged()
    {
        var clock = new ManualClock();
        var guard = new StepGuard(clock, TimeSpan.Zero);
        guard.NotePress(1);
        clock.Advance(TimeSpan.FromMilliseconds(50));
        guard.Start();

        Assert.True(guard.AcceptsClick());
    }

    private static string Code(params string[] segments) =>
        File.ReadAllText(Path.Combine([SourceTree.Root(), .. segments]));

    // The window and the guard never see a press that nothing tells them about, so the glue is pinned where a test can't run it.
    [Theory]
    [InlineData("ImageLoadDialog")]
    [InlineData("ImageTagDialog")]
    public void TheDialogAsksTheGuardFirstAndListensToTheFirstButtonFromItsOpeningToItsClosing(string name)
    {
        var code = Code("src", "PodWin.App", name + ".xaml.cs");

        Assert.Matches(
            @"void Dialog_PrimaryButtonClick\(ContentDialog sender, ContentDialogButtonClickEventArgs args\)\s*\{" +
            @"(?:\s*//[^\r\n]*)*\s*if \(!ViewModel\.Guard\.AcceptsClick\(\)\)\s*\{\s*args\.Cancel = true;\s*return;\s*\}",
            code);
        Assert.Contains("presses = new(ViewModel.Guard);", code, StringComparison.Ordinal);
        var opened = Regex.Match(
            code, @"void Dialog_Opened\([^)]*\)\s*\{(?<body>.*?)\r?\n    \}", RegexOptions.Singleline);
        Assert.True(opened.Success);
        Assert.Contains(
            "presses.Attach(GetTemplateChild(\"PrimaryButton\") as UIElement);", opened.Groups["body"].Value, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(code, @"presses\.Detach\(\);"));
    }

    [Fact]
    public void ThePressesOfTheFirstButtonReachTheGuardAlsoWhenTheButtonHasHandledThem()
    {
        var code = Code("src", "PodWin.App", "FirstButtonPresses.cs");

        foreach (var routed in new[] { "PointerPressedEvent", "PointerReleasedEvent", "PointerCanceledEvent", "PointerCaptureLostEvent" })
            Assert.Matches($@"AddHandler\(UIElement\.{routed}, \w+, handledEventsToo: true\)", code);
        Assert.DoesNotContain("handledEventsToo: false", code, StringComparison.Ordinal);
        Assert.Contains("guard.NotePress(args.GetCurrentPoint(null).Timestamp);", code, StringComparison.Ordinal);
        Assert.Contains("guard.PressEnded();", code, StringComparison.Ordinal);
    }
}
