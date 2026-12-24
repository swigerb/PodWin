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
public readonly record struct RevealView(
    double Offset, double Viewport, double Extent, double Scrollable,
    double? Top, double? Bottom, double? WithTop, object? Focus);

/// <summary>What to do after a look: where to scroll to, if anywhere, and whether the looks are over.</summary>
public readonly record struct RevealStep(double? ScrollTo, bool IsOver);

/// <summary>
/// The looks that bring one message or result of a form into view. A message appears below its field and may land below
/// the edge of the form, and a message that has just become visible has no layout until the next layout pass, so one
/// look at the moment it appears can see nothing to show. The first look comes after that pass. A few more follow, a
/// tenth of a second apart, for the layout that settles late: a group that opens, a hint that wraps and a viewport that
/// shrinks with it. The looks end when the message is whole in view and nothing moved since the look before, when the
/// person scrolls, or after <see cref="Maximum"/> looks. They scroll, and never move the focus.
/// </summary>
/// <remarks>
/// A result bar looks for a while longer (<see cref="RevealWindow"/>) because its page changes for much longer around it.
/// </remarks>
public sealed class RevealLooks
{
    /// <summary>The most looks of one reveal, the first included.</summary>
    public const int Maximum = 6;

    /// <summary>The time between two looks.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private const double tolerance = 0.5;

    private readonly record struct LastLook(double Offset, double? Requested, RevealLayout Layout, object? Focus);

    private LastLook? last;

    /// <summary>The looks so far.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Decides what one look does. A look that finds no layout for the element scrolls nothing and says nothing about
    /// the layout, so the next look decides. A view that moved without the layout or the focus moving is the person's, and
    /// ends the looks without a scroll.
    /// </summary>
    public RevealStep Look(RevealView view)
    {
        Count++;
        var exhausted = Count >= Maximum;
        if (view.Top is not { } top || view.Bottom is not { } bottom ||
            !double.IsFinite(top) || !double.IsFinite(bottom) || bottom <= top ||
            !double.IsFinite(view.Viewport) || view.Viewport <= 0)
            return new(null, exhausted);

        // The field that the element is for is shown with it, but only when both fit. When they don't, asking for the field would
        // put the element at the top of the view and scroll the lower part of the field away, where the caret of a person who
        // types is. Then the smallest scroll that shows the element is the one to make.
        var with = view.WithTop is { } above && bottom - above <= view.Viewport ? above : (double?)null;
        var layout = new RevealLayout(view.Extent, view.Viewport, top, bottom - top, with);
        if (last is { } before && ScrollRevealGuard.IsForeignScroll(
                view.Offset, before.Offset, before.Requested,
                pageChanged: Math.Abs(view.Extent - before.Layout.Extent) >= tolerance ||
                    Math.Abs(view.Viewport - before.Layout.Viewport) >= tolerance,
                focusMoved: !ReferenceEquals(view.Focus, before.Focus)))
            return new(null, true);

        var requested = ScrollRevealOffset.CalculateWhole(
            top, bottom, view.Offset, view.Viewport, view.Scrollable, with);
        // A look that needed no scroll, in a layout that is as it was at the look before, found everything settled.
        var settled = requested is null && last is { } prior && prior.Layout.Matches(layout);
        last = new(view.Offset, requested, layout, view.Focus);
        return new(requested, settled || exhausted);
    }
}
