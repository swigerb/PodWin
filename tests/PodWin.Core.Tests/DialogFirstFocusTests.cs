using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The Pull image dialog gives its first focus to From, its first control, when its content is first laid out. Its own code runs a
// moment before or a moment after that, so it can't count on either order. These are the decisions that keep the person's start
// in the filter box without From ever having the focus, and that leave every later move of the focus to the person.
public sealed class DialogFirstFocusTests
{
    private static readonly bool[] bothWays = [false, true];

    [Fact]
    public void OnlyTheFirstMoveThatNobodyAskedForIsHandedOn()
    {
        var focus = new DialogFirstFocus();

        Assert.True(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
        Assert.False(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
    }

    [Fact]
    public void AMoveByTheKeyboardOrThePointerIsThePersonsAndLeavesTheFirstMoveToCome()
    {
        var focus = new DialogFirstFocus();

        Assert.False(focus.TakeHandOn(isProgrammatic: false, fromInsideFirstControl: false));
        Assert.False(focus.TakeHandOn(isProgrammatic: false, fromInsideFirstControl: true));
        Assert.True(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
    }

    [Fact]
    public void TheFocusThatTheFirstControlTakesBackWhenItsListClosesIsNotHandedOn()
    {
        var focus = new DialogFirstFocus();

        Assert.False(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: true));
        Assert.True(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterAKeyIsPressedNothingIsHandedOnWhateverTheMove(bool isProgrammatic)
    {
        foreach (var fromInside in bothWays)
        {
            var focus = new DialogFirstFocus();
            focus.Settle();

            Assert.False(focus.TakeHandOn(isProgrammatic, fromInside));
        }
    }

    [Fact]
    public void AKeyThatIsPressedAfterTheHandOnChangesNothing()
    {
        var focus = new DialogFirstFocus();

        Assert.True(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
        focus.Settle();

        Assert.False(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
    }

    // The dialog opens before the session runs: From and the filter box are hidden, and the dialog's own first focus goes elsewhere.
    // Nothing was handed on, so the first move to From after the session starts would be handed on and land in the filter box, though
    // a screen reader or UI Automation asked for From.
    [Fact]
    public void ADialogThatOpensWithoutAControlToStartInHandsNothingOnWhenFromShowsLater()
    {
        var focus = new DialogFirstFocus();

        focus.Opened(hasControlToStartIn: false);

        Assert.False(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
    }

    [Fact]
    public void ADialogThatOpensWithAControlToStartInStillHandsItsFirstFocusOn()
    {
        var focus = new DialogFirstFocus();

        focus.Opened(hasControlToStartIn: true);

        Assert.True(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
        Assert.False(focus.TakeHandOn(isProgrammatic: true, fromInsideFirstControl: false));
    }
}
