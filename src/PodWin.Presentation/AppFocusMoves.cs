namespace PodWin.Presentation;

/// <summary>
/// Tells the focus moves that the app makes itself from the ones that a person or assistive technology makes. WinUI raises
/// <c>GettingFocus</c> inside the <c>Focus()</c> call, so a handler that runs while the app moves the focus knows that this
/// move is the app's. Some of the app's own moves carry a keyboard or pointer state, such as the focus that comes back to the
/// button that opened a dialog, and those can't be told from a person's by the event alone. The app runs on one UI thread, so
/// a counter is enough.
/// </summary>
public sealed class AppFocusMoves
{
    private int depth;

    /// <summary>The app is inside one of its own focus moves right now.</summary>
    public bool IsMoving => depth > 0;

    /// <summary>
    /// Starts a move that the app makes. Dispose the scope when the move is over. A <c>using</c> ends it also when the
    /// move throws, so that a failed <c>Focus()</c> can't leave every later move looking like the app's.
    /// </summary>
    public IDisposable Begin()
    {
        depth++;
        return new Scope(this);
    }

    private sealed class Scope(AppFocusMoves owner) : IDisposable
    {
        private bool ended;

        public void Dispose()
        {
            if (ended)
                return;
            ended = true;
            owner.depth--;
        }
    }
}
