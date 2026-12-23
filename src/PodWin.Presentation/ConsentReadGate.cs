namespace PodWin.Presentation;

/// <summary>
/// Decides when a person has seen the end of a consent text, so that a dialog can keep its primary button off until then.
/// The decision has no WinUI in it. The dialog feeds it the scroll position after each layout and each scroll, and it
/// never keeps Cancel off. Once the end has been seen the gate stays open, even if the person scrolls back.
/// </summary>
public sealed class ConsentReadGate
{
    // A scroll position can stop a fraction of a device-independent pixel short of the end.
    public const double EndTolerance = 1;

    public bool IsOpen { get; private set; }

    /// <summary>
    /// Feeds one measurement and returns whether the gate is open. A viewport or an extent of zero means that the text
    /// has not been laid out yet, which is never the end.
    /// </summary>
    public bool Update(double verticalOffset, double viewportHeight, double extentHeight)
    {
        if (IsOpen)
            return true;
        if (!(viewportHeight > 0) || !(extentHeight > 0) || double.IsNaN(verticalOffset))
            return false;
        IsOpen = extentHeight <= viewportHeight + EndTolerance ||
            verticalOffset + viewportHeight >= extentHeight - EndTolerance;
        return IsOpen;
    }
}
