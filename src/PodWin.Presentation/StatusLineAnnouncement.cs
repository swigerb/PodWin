namespace PodWin.Presentation;

public enum StatusLineStep
{
    /// <summary>Nothing is waiting to be read.</summary>
    Idle,

    /// <summary>The line changed too recently. Ask again after the returned wait.</summary>
    Wait,

    /// <summary>Read the line now.</summary>
    Announce
}

public enum StatusLineWait
{
    /// <summary>Nothing is waiting to be read. Stop the timer.</summary>
    Stop,

    /// <summary>The line says something new. Start the pause.</summary>
    Start,

    /// <summary>The line already waits for this step. Leave the timer running, so the pause does not move.</summary>
    Keep
}

/// <summary>
/// Decides when a status line is read aloud. A line is read once it has been still for a short pause, so "Loading"
/// followed by "Ready" is read once, as "Ready". It is read only while it is on screen and only when it says something
/// that was not read before. What a line already shows when it opens is not read. Clearing or hiding a line makes its
/// next text new again, so the same copy result can be read again later.
/// </summary>
/// <remarks>
/// A line whose text carries a moving number, such as a byte count, names the step it is in instead. It is then read
/// when the step changes and not when the number does, and the number never moves the pause: a transfer that updates
/// every 200 ms is still read once per step. A line that another voice already spoke for stays silent, and what it
/// shows then counts as read.
/// </remarks>
public sealed class StatusLineAnnouncement(TimeProvider clock)
{
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    private string announced = "";
    private string latest = "";
    private string quiet = "";
    private DateTimeOffset changedAt;
    private bool pending;

    /// <summary>The line opened. What is on screen now is not news.</summary>
    public void Open(string text, string phase, bool isShown)
    {
        pending = false;
        quiet = "";
        announced = isShown ? Identity(text, phase) : "";
        latest = announced;
    }

    /// <summary>The line closed. Nothing is read until it opens again.</summary>
    public void Close()
    {
        pending = false;
        quiet = "";
        announced = "";
        latest = "";
    }

    /// <summary>
    /// The line is about to show a text that another voice has just said, such as a result that a dialog gave. It
    /// shows the text and does not read it.
    /// </summary>
    public void Quiet(string text, string phase = "") => quiet = Identity(text, phase);

    /// <summary>
    /// The text, the step or the visibility changed. Tells the caller what to do with its timer, and the caller then
    /// calls <see cref="Settle"/> when the timer ends.
    /// </summary>
    public StatusLineWait Change(string text, string phase, bool isShown)
    {
        var identity = isShown ? Identity(text, phase) : "";
        if (identity.Length == 0)
        {
            announced = "";
            latest = "";
            pending = false;
            // A line that is only hidden may show the text that it was told to show quietly when it appears.
            if (text.Length == 0)
                quiet = "";
            return StatusLineWait.Stop;
        }
        if (identity == latest)
        {
            // Same step, new number. The pause that is running keeps its end.
            if (pending)
                return StatusLineWait.Keep;
            if (latest == announced)
                return StatusLineWait.Stop;
        }
        if (identity != quiet)
            quiet = "";
        latest = identity;
        changedAt = clock.GetUtcNow();
        pending = true;
        return StatusLineWait.Start;
    }

    /// <summary>
    /// The caller's wait ended. <paramref name="isShown"/> says whether the line is loaded and every parent shows it,
    /// <paramref name="hasHeight"/> whether it has a size on screen, and <paramref name="isCovered"/> whether a voice
    /// above this line speaks for what it says.
    /// </summary>
    public StatusLineStep Settle(bool isShown, bool hasHeight, bool isCovered, out TimeSpan wait)
    {
        wait = TimeSpan.Zero;
        if (!pending)
            return StatusLineStep.Idle;
        var remaining = Pause - (clock.GetUtcNow() - changedAt);
        if (remaining > TimeSpan.Zero)
        {
            wait = remaining < Pause ? remaining : Pause;
            return StatusLineStep.Wait;
        }
        pending = false;
        if (!isShown || !hasHeight)
        {
            announced = "";
            return StatusLineStep.Idle;
        }
        if (isCovered || latest == quiet)
        {
            // It is on screen and already said, so it must not come back when the other voice is done.
            announced = latest;
            quiet = "";
            return StatusLineStep.Idle;
        }
        if (latest == announced)
            return StatusLineStep.Idle;
        announced = latest;
        return StatusLineStep.Announce;
    }

    private static string Identity(string text, string phase) =>
        text.Length == 0 ? "" : phase.Length > 0 ? phase : text;
}
