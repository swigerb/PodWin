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

/// <summary>How a dialog for a consent text is gated.</summary>
public enum ConsentReadGateMode
{
    /// <summary>The text does not ask to be read to its end.</summary>
    NotRequired,

    /// <summary>The primary button is off until the end of the text is measured in view.</summary>
    Measured,

    /// <summary>The text asks to be read, but there is no end to measure: the primary button stays off.</summary>
    Closed
}

public static class ConsentReadGating
{
    /// <summary>
    /// A text that asks to be read to its end but whose end cannot be measured must not turn into a dialog without a gate.
    /// It keeps its primary button off, so that only Cancel is left.
    /// </summary>
    public static ConsentReadGateMode Decide(ConsentContent content, bool endCanBeMeasured)
    {
        ArgumentNullException.ThrowIfNull(content);
        return !content.RequiresReadingToEnd
            ? ConsentReadGateMode.NotRequired
            : endCanBeMeasured ? ConsentReadGateMode.Measured : ConsentReadGateMode.Closed;
    }
}
