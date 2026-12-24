using System.Diagnostics;

namespace PodWin.Presentation;

/// <summary>
/// What a result bar saw of the layout around it at one look: how much the viewer holds and shows, where the bar starts
/// and how tall it is, and where the line with the buttons that made it starts.
/// </summary>
public readonly record struct RevealLayout(
    double Extent, double Viewport, double BarTop, double BarHeight, double? ButtonsTop)
{
    /// <summary>Whether nothing that shows the result moved since the other look, within a sub-pixel.</summary>
    public bool Matches(RevealLayout other) =>
        Close(Extent, other.Extent) && Close(Viewport, other.Viewport) && Close(BarTop, other.BarTop) &&
        Close(BarHeight, other.BarHeight) && Close(ButtonsTop, other.ButtonsTop);

    private static bool Close(double first, double second) =>
        first.Equals(second) || Math.Abs(first - second) < 0.5;

    private static bool Close(double? first, double? second) =>
        first is { } a && second is { } b ? Close(a, b) : first is null && second is null;
}

/// <summary>
/// How long a result bar keeps looking at the view of its page. A result opens while the page around it still changes:
/// panels close, the viewport gets its cap, the toolbar wraps and focus returns. The bar looks every few frames and
/// corrects the place of the result, for at least <see cref="Minimum"/>. A PC that is busy lays the page out late, and
/// then the layout is still changing when that time is over: the window goes on until the layout has been quiet for
/// <see cref="Quiet"/>, but never past <see cref="Limit"/>.
/// </summary>
public sealed class RevealWindow
{
    public static readonly TimeSpan Minimum = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long after the window began, and after a look that found the focus elsewhere, the scroll of a focus move may still
    /// come. WinUI scrolls the element that gets the focus into view when its layout next runs, which can be after the look
    /// that first saw the focus there, and a focus can move just before a result opens: the button that made it is disabled
    /// while the page reads, and WinUI puts the focus somewhere else. A busy PC needs most of a second for that.
    /// </summary>
    public static readonly TimeSpan FocusSettle = TimeSpan.FromSeconds(1);

    private readonly Func<TimeSpan> elapsed;
    private RevealLayout? last;
    private TimeSpan changedAt;
    private TimeSpan focusMovedAt;

    /// <summary>A window that begins now, by the clock that keeps running while the thread is busy.</summary>
    public RevealWindow()
    {
        var clock = Stopwatch.StartNew();
        elapsed = () => clock.Elapsed;
    }

    /// <param name="elapsed">The time since the window began.</param>
    public RevealWindow(Func<TimeSpan> elapsed) => this.elapsed = elapsed;

    /// <summary>
    /// Takes what the layout looked like at this look. A look that could measure nothing, because the bar is not on
    /// screen, is no sign that the layout changed or that it is quiet, and is not taken.
    /// </summary>
    /// <param name="layout">What the look saw.</param>
    /// <param name="scrolled">
    /// The look had to correct the view. Such a scroll can be late or lost on a busy PC, so the view is not known to be
    /// right until a look that needed no correction has been followed by the quiet time.
    /// </param>
    public void Saw(RevealLayout layout, bool scrolled)
    {
        if (scrolled || last is not { } before || !layout.Matches(before))
            changedAt = elapsed();
        last = layout;
    }

    /// <summary>
    /// Whether the bar can stop looking: the minimum time is over and nothing changed for the quiet time, or the limit is.
    /// </summary>
    public bool IsOver()
    {
        var now = elapsed();
        return now >= Limit || now >= Minimum && now - changedAt >= Quiet;
    }

    /// <summary>A look found the focus somewhere else than at the look before.</summary>
    public void FocusMoved() => focusMovedAt = elapsed();

    /// <summary>
    /// Whether a scroll that nothing else explains may still be the one of a focus move (<see cref="FocusSettle"/>): the
    /// view moved, the page did not change size, and the person did not press a key or click.
    /// </summary>
    public bool FocusScrollMayStillCome() => elapsed() - focusMovedAt < FocusSettle;
}
