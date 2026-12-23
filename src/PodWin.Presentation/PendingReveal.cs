namespace PodWin.Presentation;

/// <summary>
/// Whether a result bar still owes its result a reveal. A result that opens, or turns into another one, owes one. A bar
/// that is away from the window, such as the bar of a cached page that was left, can't show it, so the debt waits for the
/// bar's return. Three things pay it: the window of checks ran to its end with the bar on screen, the person took over,
/// or the result closed. A person who already saw the result and went on is not brought back to it.
/// </summary>
public sealed class PendingReveal
{
    /// <summary>The result has not been brought into view for good yet.</summary>
    public bool IsOwed { get; private set; }

    /// <summary>A result opened, or the open one turned into another one.</summary>
    public void Owe() => IsOwed = true;

    /// <summary>The person took over, or the result closed: nothing is left to show.</summary>
    public void Pay() => IsOwed = false;

    /// <summary>
    /// The window of checks ran to its end. It paid only if the bar was on screen for it: a window that ran out while the
    /// bar was away showed nothing.
    /// </summary>
    public void WindowRanOut(bool barIsOnScreen)
    {
        if (barIsOnScreen)
            Pay();
    }

    /// <summary>
    /// The bar is back in the window. The reveal that it owes starts now, unless the result went in the meantime or the
    /// window is closing.
    /// </summary>
    public bool StartsOnReturn(bool resultIsOpen, bool windowIsClosing) => IsOwed && resultIsOpen && !windowIsClosing;
}
