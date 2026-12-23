namespace PodWin.Presentation;

/// <summary>
/// Work that a timer, the dispatcher queue or an event delivers late. When a window closes, WinUI may raise nothing on its
/// elements before they are gone, and the work that is still queued then runs on a closed tree. Whatever it touches
/// answers "The object has been closed", and that ends the process with an error.
/// </summary>
public static class LateWork
{
    /// <summary>
    /// Runs the work only while the window is open and the elements it touches are in it. Work that fails because the
    /// window began to close, or an element left it, in the meantime was ended by the close, and nothing is wrong. Any
    /// other failure is a fault and goes on.
    /// </summary>
    /// <param name="windowIsClosing">True from the moment that the window is closing for good.</param>
    /// <param name="isAlive">
    /// True while what the work touches is loaded and in the window. An element that can't say is not alive.
    /// </param>
    /// <param name="work">What the timer or the queue delivered.</param>
    /// <param name="whenClosing">
    /// Stops whatever keeps delivering work, such as a timer. It runs instead of the work when the window is closing, and
    /// never when the window is open.
    /// </param>
    public static void Run(Func<bool> windowIsClosing, Func<bool> isAlive, Action work, Action? whenClosing = null)
    {
        ArgumentNullException.ThrowIfNull(windowIsClosing);
        ArgumentNullException.ThrowIfNull(isAlive);
        ArgumentNullException.ThrowIfNull(work);
        if (IsClosing(windowIsClosing))
        {
            Stop(whenClosing);
            return;
        }
        if (!IsAlive(isAlive))
            return;
        try
        {
            work();
        }
        catch (Exception) when (IsClosing(windowIsClosing) || !IsAlive(isAlive))
        {
            // The close ended it: a timer tick that touched the window as it went, or an element that left the tree.
            if (IsClosing(windowIsClosing))
                Stop(whenClosing);
        }
    }

    private static bool IsClosing(Func<bool> windowIsClosing)
    {
        try { return windowIsClosing(); }
        catch (Exception) { return true; }
    }

    private static bool IsAlive(Func<bool> isAlive)
    {
        try { return isAlive(); }
        catch (Exception) { return false; }
    }

    private static void Stop(Action? whenClosing)
    {
        try { whenClosing?.Invoke(); }
        catch (Exception) { }
    }
}
