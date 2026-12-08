using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentDialogInitialFocusPolicyTests
{
    [Theory]
    [InlineData(ConsentDialogFocus.None)]
    [InlineData(ConsentDialogFocus.Dialog)]
    [InlineData(ConsentDialogFocus.Content)]
    public void MovesWhileTheOpenedDialogStillHasInitialFocus(ConsentDialogFocus focus)
    {
        Assert.True(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false, focus));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    public void DoesNotMoveOutsideAnActivePresentation(
        bool opened, bool closing, bool closed, bool canceled)
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened, closing, closed, canceled, ConsentDialogFocus.Content));
    }

    [Fact]
    public void DoesNotStealFocusTheUserMovedElsewhere()
    {
        Assert.False(ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
            opened: true, closing: false, closed: false, canceled: false,
            ConsentDialogFocus.Elsewhere));
    }
}
