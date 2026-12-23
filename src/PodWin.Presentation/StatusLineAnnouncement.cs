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

/// <summary>
/// Decides when a status line is read aloud. A line is read once it has been still for a short pause, so "Loading"
/// followed by "Ready" is read once, as "Ready". It is read only while it is on screen and only when it says something
/// that was not read before. What a line already shows when it opens is not read. Clearing or hiding a line makes its
/// next text new again, so the same copy result can be read again later.
/// </summary>
/// <remarks>
/// A line whose text carries a moving number, such as a byte count, names the step it is in instead. It is then read
/// when the step changes and not when the number does.
/// </remarks>
public sealed class StatusLineAnnouncement(TimeProvider clock)
{
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    private string announced = "";
    private string latest = "";
    private DateTimeOffset changedAt;
    private bool pending;

    /// <summary>The line opened. What is on screen now is not news.</summary>
    public void Open(string text, string phase, bool isShown)
    {
        pending = false;
        announced = isShown ? Identity(text, phase) : "";
        latest = announced;
    }

    /// <summary>The line closed. Nothing is read until it opens again.</summary>
    public void Close()
    {
        pending = false;
        announced = "";
        latest = "";
    }

    /// <summary>
    /// The text, the step or the visibility changed. Returns true when the caller should wait for the pause to end and
    /// then call <see cref="Settle"/>.
    /// </summary>
    public bool Change(string text, string phase, bool isShown)
    {
        var identity = isShown ? Identity(text, phase) : "";
        if (identity.Length == 0)
        {
            announced = "";
            latest = "";
            pending = false;
            return false;
        }
        latest = identity;
        changedAt = clock.GetUtcNow();
        pending = true;
        return true;
    }

    /// <summary>
    /// The caller's wait ended. <paramref name="isShown"/> says whether the line is loaded and every parent shows it,
    /// and <paramref name="hasHeight"/> whether it has a size on screen.
    /// </summary>
    public StatusLineStep Settle(bool isShown, bool hasHeight, out TimeSpan wait)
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
        if (latest == announced)
            return StatusLineStep.Idle;
        announced = latest;
        return StatusLineStep.Announce;
    }

    private static string Identity(string text, string phase) =>
        text.Length == 0 ? "" : phase.Length > 0 ? phase : text;
}
