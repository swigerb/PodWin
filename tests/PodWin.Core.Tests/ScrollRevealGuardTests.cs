using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ScrollRevealGuardTests
{
    // The bar looked at the view when it was at `leftAt` and asked for `requested`. Touchpad panning and assistive
    // technology send no key, click or wheel to the viewer, so a view that moved by itself is the only sign.
    [Theory]
    // Nothing moved, or less than a sub-pixel did.
    [InlineData(53.5, 53.5, null, false, false, false)]
    [InlineData(54, 53.5, null, false, false, false)]
    // The scroll that the bar asked for, whether or not it was applied yet, is its own.
    [InlineData(53.5, 0, 53.5, false, false, false)]
    [InlineData(0, 0, 53.5, false, false, false)]
    // A pan, or Narrator scrolling an element into view, moved it somewhere else.
    [InlineData(120, 53.5, null, false, false, true)]
    [InlineData(10, 53.5, null, false, false, true)]
    [InlineData(120, 0, 53.5, false, false, true)]
    // The page's own changes move the view: its content or viewport changed size, or focus scrolled into view.
    [InlineData(120, 53.5, null, true, false, false)]
    [InlineData(120, 53.5, null, false, true, false)]
    [InlineData(120, 53.5, 53.5, true, true, false)]
    public void OnlyAViewThatMovedWithoutTheBarOrThePageIsAForeignScroll(
        double offset, double leftAt, double? requested, bool pageChanged, bool focusMoved, bool expected) =>
        Assert.Equal(expected, ScrollRevealGuard.IsForeignScroll(offset, leftAt, requested, pageChanged, focusMoved));

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(120, double.NaN)]
    [InlineData(double.PositiveInfinity, 0)]
    public void AViewThatWasNotMeasuredIsNeverForeign(double offset, double leftAt) =>
        Assert.False(ScrollRevealGuard.IsForeignScroll(offset, leftAt, null, false, false));

    [Fact]
    public void ARequestThatWasNotMeasuredDoesNotExcuseAMove() =>
        Assert.True(ScrollRevealGuard.IsForeignScroll(120, 0, double.NaN, false, false));

    // WinUI scrolls the element that gets the focus into view, so a person who moves the focus into the viewer from outside
    // it, with Tab or an access key, has taken over although the viewer saw no key. The page's own focus moves are not that:
    // the ones that ask for a keyboard or pointer state report an input device too, and the app says that they are its own.
    [Theory]
    // Tab, Shift+Tab, an access key, a click or a touch: an input device, not programmatic, not the app's.
    [InlineData(true, false, false, true)]
    // Focus() with FocusState.Programmatic and UI Automation report no input device.
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, false)]
    // Programmatic is never a person's, whatever device WinUI reports for it.
    [InlineData(true, true, false, false)]
    // The app's own move with a keyboard or pointer state, such as the focus that returns to the opener of a dialog.
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, true, false)]
    public void OnlyAFocusMoveFromAnInputDeviceThatTheAppDidNotMakeIsThePersons(
        bool hasInputDevice, bool isProgrammatic, bool appIsMovingFocus, bool expected) =>
        Assert.Equal(expected, ScrollRevealGuard.IsPersonsFocusMove(hasInputDevice, isProgrammatic, appIsMovingFocus));
}
