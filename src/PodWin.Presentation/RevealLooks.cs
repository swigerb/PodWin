namespace PodWin.Presentation;

/// <summary>What one look at a scroll viewer saw while an element waits to be shown.</summary>
/// <param name="Offset">How far the viewer is scrolled.</param>
/// <param name="Viewport">The height that the viewer shows.</param>
/// <param name="Extent">The height of everything in the viewer.</param>
/// <param name="Scrollable">How far the viewer can scroll.</param>
/// <param name="Top">
/// Where the element starts in the content of the viewer, or null while it has no layout there: it is collapsed, is not
/// loaded or has no height yet.
/// </param>
/// <param name="Bottom">Where that element ends.</param>
/// <param name="WithTop">
/// Where what belongs with the element starts, such as the field that a message is for. It is shown too when both fit.
/// </param>
/// <param name="Focus">What has the focus. WinUI scrolls the viewer by itself when the focus moves.</param>
/// <param name="WithBottom">Where what belongs with the element ends. Nothing when it is not known.</param>
public readonly record struct RevealView(
    double Offset, double Viewport, double Extent, double Scrollable,
    double? Top, double? Bottom, double? WithTop, object? Focus, double? WithBottom = null);

/// <summary>What to do after a look: where to scroll to, if anywhere, and whether the looks are over.</summary>
public readonly record struct RevealStep(double? ScrollTo, bool IsOver);

/// <summary>
/// The looks that bring one message or result of a form into view. A message appears below its field and may land below
/// the edge of the form, and a message that has just become visible has no layout until the next layout pass, so one
/// look at the moment it appears can see nothing to show. The first look comes after that pass. A few more follow, a
/// tenth of a second apart, for the layout that settles late: a group that opens, a hint that wraps and a viewport that
/// shrinks with it. The looks end when the message is whole in view and the layout stayed as it was for
/// <see cref="QuietLooks"/> looks in a row, when somebody else moves the view or holds it where it was (a pan), or after
/// <see cref="Maximum"/> looks, or after <see cref="Limit"/> looks while the view follows what they ask for and a scroll is
/// still needed. They scroll, and never move the focus.
/// </summary>
/// <remarks>
/// A result bar looks for a while longer (<see cref="RevealWindow"/>) because its page changes for much longer around it.
/// WinUI scrolls the form too, for the caret and the focus of the field that a person types in. It does so after the
/// message and the hint under the form have appeared, which is a frame or two after the first look, and a scroll that it
/// worked out before can take the place of the one that the look asked for. So the first <see cref="EarlyLooks"/> looks excuse
/// a scroll that keeps that field in view or goes toward the message, and ask again. From the next look on, a scroll that
/// nothing explains, or a view that is where the last look found it although that look asked for a scroll, is a pan that
/// sends no key, click or wheel (a touchpad, a screen reader): the looks end and leave it alone, and do not scroll it back
/// at every look.
/// </remarks>
public sealed class RevealLooks
{
    /// <summary>The most looks of one reveal that found the view right, the first included.</summary>
    public const int Maximum = 6;

    /// <summary>
    /// The most looks of one reveal that go on while a scroll is still needed, in a layout that keeps changing or with a view that
    /// does what the looks ask. A view that does not is left from the look after <see cref="EarlyLooks"/>.
    /// </summary>
    public const int Limit = 20;

    /// <summary>
    /// The first looks of a reveal, which excuse a scroll that WinUI makes for the caret of the field that a person types in. That
    /// scroll comes a frame or two after the first look. A scroll that nothing explains after them is somebody else's.
    /// </summary>
    public const int EarlyLooks = 3;

    /// <summary>
    /// The looks in a row that need no scroll, in a layout that is as it was, before everything counts as settled. One is not
    /// enough: a scroll that WinUI makes for the caret can come after the look that found the view right.
    /// </summary>
    public const int QuietLooks = 2;

    /// <summary>The time between two looks.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private const double tolerance = 0.5;

    private readonly record struct LastLook(double Offset, double? Requested, RevealLayout Layout, object? Focus);

    private LastLook? last;
    private int quiet;

    /// <summary>The looks so far.</summary>
    public int Count { get; private set; }

    /// <summary>Why the looks are over, after the look that said so. <see cref="RevealEnd.None"/> until then.</summary>
    public RevealEnd Ended { get; private set; }

    /// <summary>
    /// Decides what one look does. A look that finds no layout for the element scrolls nothing and says nothing about
    /// the layout, so the next look decides. A view that somebody else moved, or holds, ends the looks without a scroll
    /// (see <see cref="EarlyLooks"/> for what the first looks excuse). Otherwise the looks go on.
    /// </summary>
    public RevealStep Look(RevealView view)
    {
        Count++;
        if (view.Top is not { } top || view.Bottom is not { } bottom ||
            !double.IsFinite(top) || !double.IsFinite(bottom) || bottom <= top ||
            !double.IsFinite(view.Viewport) || view.Viewport <= 0)
            return Over(null, Count >= Maximum ? RevealEnd.Exhausted : RevealEnd.None);

        // The field that the element is for is shown with it, but only when both fit. When they don't, asking for the field would
        // put the element at the top of the view and scroll the lower part of the field away, where the caret of a person who
        // types is. Then the smallest scroll that shows the element is the one to make.
        var with = view.WithTop is { } above && bottom - above <= view.Viewport ? above : (double?)null;
        var layout = new RevealLayout(view.Extent, view.Viewport, top, bottom - top, with);
        if (last is { } before && IsTakeover(view, before, top, bottom, with))
            return Over(null, RevealEnd.ForeignScroll);

        var requested = ScrollRevealOffset.CalculateWhole(
            top, bottom, view.Offset, view.Viewport, view.Scrollable, with);
        // A look that needed no scroll, in a layout that is as it was at the look before, is a quiet one. Past the most looks, a view
        // that is right ends them unless it has just been quiet: that one needs a second quiet look to settle, and no more.
        quiet = requested is null && last is { } prior && prior.Layout.Matches(layout) ? quiet + 1 : 0;
        last = new(view.Offset, requested, layout, view.Focus);
        return Over(requested, quiet >= QuietLooks ? RevealEnd.Settled :
            Count >= Limit || (Count >= Maximum && requested is null && quiet == 0) ? RevealEnd.Exhausted : RevealEnd.None);
    }

    // Whether the view that this look found is the doing of somebody else. A layout or a focus that changed explains a view that
    // moved, and a view that is where the last look asked for it is the look's own. In the first looks, a scroll that WinUI makes
    // for the caret of the field that a person types in is excused as well: it keeps that field in view, toward the message or
    // back from it, and it can come after the look and take the place of what the look asked for. After them a view that moved
    // when nothing explains it is a pan, and so is a view that is where the last look found it although that look asked for a
    // scroll: something pulled it back, or holds it. Scrolling it back at every look would fight the person.
    private bool IsTakeover(RevealView view, LastLook before, double top, double bottom, double? with)
    {
        var pageChanged = Math.Abs(view.Extent - before.Layout.Extent) >= tolerance ||
            Math.Abs(view.Viewport - before.Layout.Viewport) >= tolerance;
        var focusMoved = !ReferenceEquals(view.Focus, before.Focus);
        var unexplained = ScrollRevealGuard.IsForeignScroll(
            view.Offset, before.Offset, before.Requested, pageChanged, focusMoved);
        if (Count > EarlyLooks)
            return unexplained || (!pageChanged && !focusMoved && IsPulledBack(view, before));
        if (!unexplained)
            return false;
        if (with is { } fieldTop && view.WithBottom is { } fieldBottom && double.IsFinite(fieldBottom) &&
            view.Offset <= fieldTop + tolerance && fieldBottom <= view.Offset + view.Viewport + tolerance)
            return false;
        var span = with ?? top;
        return Overhang(view.Offset, view.Viewport, span, bottom) >
            Overhang(before.Offset, view.Viewport, span, bottom) + ScrollRevealGuard.Tolerance;
    }

    // The last look asked for a scroll, and the view is where that look found it.
    private static bool IsPulledBack(RevealView view, LastLook before) =>
        before.Requested is not null && Math.Abs(view.Offset - before.Offset) < ScrollRevealGuard.Tolerance;

    private RevealStep Over(double? scrollTo, RevealEnd end)
    {
        Ended = end;
        return new(scrollTo, end != RevealEnd.None);
    }

    // How far a span is from being whole in a view: what hangs above it and what hangs below it.
    private static double Overhang(double offset, double viewport, double top, double bottom) =>
        Math.Max(0, offset - top) + Math.Max(0, bottom - (offset + viewport));
}
