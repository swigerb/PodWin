namespace PodWin.Presentation;

/// <summary>
/// Tells a page's own scrolls from a person's. A result bar corrects the view for a moment while the page around it
/// settles. A person who pans with a touchpad, or assistive technology that scrolls, sends no key, click or wheel to
/// the viewer. The sign they leave is a view that moved when nothing on the page explains it.
/// </summary>
public static class ScrollRevealGuard
{
    public const double Tolerance = 0.75;

    /// <param name="offset">The scroll offset now.</param>
    /// <param name="leftAt">The offset at the bar's last look.</param>
    /// <param name="requested">The offset that the bar asked for at that look, which may not be applied yet.</param>
    /// <param name="pageChanged">
    /// The content or the viewport changed size since that look. That moves the offset by itself.
    /// </param>
    /// <param name="focusMoved">Focus moved since that look. WinUI scrolls the focused element into view.</param>
    public static bool IsForeignScroll(
        double offset, double leftAt, double? requested, bool pageChanged, bool focusMoved)
    {
        if (pageChanged || focusMoved || !double.IsFinite(offset) || !double.IsFinite(leftAt))
            return false;
        if (Math.Abs(offset - leftAt) < Tolerance)
            return false;
        return requested is not { } asked || !double.IsFinite(asked) || Math.Abs(offset - asked) >= Tolerance;
    }

    /// <summary>
    /// Whether a focus move into the viewer is a person's, who has taken over. WinUI scrolls the element that gets the focus
    /// into view, and the bar must not scroll it away again: Tab or Shift+Tab from outside the viewer, an access key, a
    /// click or a touch put the focus into it without a key or a click that the viewer sees. A move that the app makes with
    /// <c>Focus()</c> is not one, and neither is a programmatic move, which is also what UI Automation makes. Those report
    /// no input device, and nothing tells the app's own from the focus that Narrator or Voice Access moves, so they keep the
    /// reveal.
    /// </summary>
    /// <param name="hasInputDevice">The move reports an input device: keyboard, mouse, touch, pen or game controller.</param>
    /// <param name="isProgrammatic">The move asks for <c>FocusState.Programmatic</c>.</param>
    /// <param name="appIsMovingFocus">The app is inside one of its own focus moves (<see cref="AppFocusMoves"/>).</param>
    public static bool IsPersonsFocusMove(bool hasInputDevice, bool isProgrammatic, bool appIsMovingFocus) =>
        hasInputDevice && !isProgrammatic && !appIsMovingFocus;
}
