namespace PodWin.Presentation;

/// <summary>
/// Whether a result bar still owes its result a reveal. A result that opens, or turns into another one, owes one. A bar
/// that is away from the window, such as the bar of a cached page that was left, can't show it, so the debt waits for the
/// bar's return. Three things pay it: the window of checks ran to its end with the bar on screen, the person took over,
/// or the result closed. A person who already saw the result and went on is not brought back to it.
/// </summary>
/// <remarks>
/// A page that gives its result room that it changes later, as the Images page does with the cap of its controls, is
/// the exception: the layout that a window that ran out looked at is not the layout that the page has now. Such a bar shows
/// the result again when the room changes and when the page is back (<see cref="CanReframe"/>), for as long as the person
/// has not taken over. Taking over is the person's own key, click or wheel in the page, or a view that moved by itself.
/// A key or click from outside the page only pauses it until the page is back.
/// </remarks>
public sealed class PendingReveal
{
    private bool takenOver;
    private bool paused;

    /// <summary>The result has not been brought into view for good yet.</summary>
    public bool IsOwed { get; private set; }

    /// <summary>A result opened, or the open one turned into another one. The person has not taken over this result.</summary>
    public void Owe()
    {
        IsOwed = true;
        takenOver = false;
        paused = false;
    }

    /// <summary>The result closed, or the window ran out: nothing is left to show.</summary>
    public void Pay() => IsOwed = false;

    /// <summary>
    /// The person took over: nothing is left to show, and nothing brings the result back until another one opens.
    /// </summary>
    public void TakeOver()
    {
        IsOwed = false;
        takenOver = true;
    }

    /// <summary>
    /// A key or a click came from outside the page. It may take the person to another page, so it only holds back what
    /// shows the result again until the page is back (<see cref="Return"/>) or another result opens.
    /// </summary>
    public void Pause() => paused = true;

    /// <summary>The page is back, and what it paused is no longer held back.</summary>
    public void Return() => paused = false;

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

    /// <summary>
    /// A result that was shown once is shown again, because its room changed or its page is back. Only an open result that
    /// the person did not take over is, and not while a key or click from outside the page holds it back, or the window is
    /// closing.
    /// </summary>
    public bool CanReframe(bool resultIsOpen, bool windowIsClosing) =>
        resultIsOpen && !windowIsClosing && !takenOver && !paused;

    /// <summary>
    /// Whether the bar keeps listening for the person after its window of looks ended. A page that changes the room of its
    /// result brings the result back into view later (<see cref="CanReframe"/>), so a person who scrolls away afterwards must
    /// still be heard, for as long as the result is open and the bar is on screen. Once the person took over, nothing is left
    /// to hear until another result opens. A key or a click from outside the page only pauses, it is not a take over. A
    /// window that is closing is not asked: its elements may be gone, and the caller must not touch them to answer.
    /// </summary>
    public bool KeepsWatching(bool reframes, bool resultIsOpen, bool barIsLoaded) =>
        reframes && resultIsOpen && barIsLoaded && !takenOver;
}
