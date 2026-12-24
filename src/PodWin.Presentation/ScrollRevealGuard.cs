namespace PodWin.Presentation;

/// <summary>
/// Tells a page's own scrolls from a person's. A result bar corrects the view for a moment while the page around it
/// settles. A person who pans with a touchpad, or assistive technology that scrolls, sends no key, click or wheel to
/// the viewer. The sign they leave is a view that moved when nothing on the page explains it.
/// </summary>
public static class ScrollRevealGuard
{
    public const double Tolerance = 0.75;

    /// <summary>The size that a content or a viewport has to change by to count as changed.</summary>
    public const double LayoutTolerance = 0.5;

    /// <summary>
    /// Whether the content or the viewport changed size between two looks. A page that got shorter has its view clamped, and one
    /// that got longer can move it, so a view that moved then says nothing about the person.
    /// </summary>
    public static bool PageChanged(double extentBefore, double extentNow, double viewportBefore, double viewportNow) =>
        Math.Abs(extentNow - extentBefore) >= LayoutTolerance || Math.Abs(viewportNow - viewportBefore) >= LayoutTolerance;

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
}
