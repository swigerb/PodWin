namespace PodWin.Presentation;

/// <summary>
/// The first button of a dialog with steps stays where it is when the step changes, and what it does changes with the step:
/// Review tag… is followed by Add local tag, and Check file by Load. A double click is two clicks, and the second one can land
/// on the button of the next step before the person has read it. So after each change of step the first button stays off for
/// the double-click time of Windows, and then turns on. The clock is the one that the person's clicks are measured with, and
/// a test moves it by hand. This type answers whether the hold lasts; whoever shows the button asks again when it ends.
/// </summary>
/// <remarks>
/// The hold is measured when the step changes and when a click is handled, and a thread that stood still handles a click late.
/// The second click of a double click can then be handled after the hold ran out, although the person pressed it during the hold.
/// So a click that a pointer made is also judged by when it was pressed (<see cref="NotePress"/> and <see cref="AcceptsClick"/>).
/// A click from the keyboard or from UI Automation has no press, and only the hold judges it.
/// </remarks>
public sealed class StepGuard
{
    /// <summary>
    /// The longest hold. Windows lets a person set a double-click time of up to five seconds, and a button that stays off for
    /// that long is broken, so the hold is at most this.
    /// </summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(1);

    /// <summary>The double-click time that Windows has until a person changes it.</summary>
    public static readonly TimeSpan WindowsDefault = TimeSpan.FromMilliseconds(500);

    // The longest stall of the thread that is believed. A press that was handled later than this after the press before it is
    // not brought back to the time that it happened: the PC slept in between, or the pointer reports another time.
    private static readonly TimeSpan longestStall = TimeSpan.FromSeconds(5);

    private const long notStarted = long.MinValue;

    // A timestamp of the clock, or notStarted while no step has changed yet. Reads and writes are atomic, so a late read from
    // another thread sees the old hold or the new one and never a torn value.
    private long startedAt = notStarted;
    private readonly TimeProvider clock;

    private readonly Lock pressGate = new();
    private (ulong Microseconds, long HandledAt)? previousPress;
    private (long HandledAt, TimeSpan Age)? press;

    /// <param name="clock">The clock that measures the hold.</param>
    /// <param name="hold">How long the first button stays off after a change of step, at most <see cref="Longest"/>.</param>
    public StepGuard(TimeProvider clock, TimeSpan hold)
    {
        ArgumentNullException.ThrowIfNull(clock);
        this.clock = clock;
        Hold = hold < TimeSpan.Zero ? TimeSpan.Zero : hold > Longest ? Longest : hold;
    }

    /// <summary>The hold that Windows gives for the double-click time that it reports, in milliseconds.</summary>
    public static StepGuard ForDoubleClickTime(TimeProvider clock, long milliseconds) =>
        new(clock, TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, 0, (long)Longest.TotalMilliseconds)));

    /// <summary>A hold of the double-click time that Windows has by default, on the system clock.</summary>
    public static StepGuard Standard() => new(TimeProvider.System, WindowsDefault);

    /// <summary>No hold at all. A test that does not look at the hold uses it, and no dialog of the app does.</summary>
    public static StepGuard Off() => new(TimeProvider.System, TimeSpan.Zero);

    public TimeSpan Hold { get; }

    /// <summary>The step changed: the hold begins now, and a hold that runs begins again.</summary>
    public void Start() => Volatile.Write(ref startedAt, clock.GetTimestamp());

    /// <summary>How much of the hold is left, or zero.</summary>
    public TimeSpan Remaining
    {
        get
        {
            var started = Volatile.Read(ref startedAt);
            if (started == notStarted)
                return TimeSpan.Zero;
            var left = Hold - clock.GetElapsedTime(started);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>The first button is off because a step has just changed.</summary>
    public bool IsHolding => Remaining > TimeSpan.Zero;

    /// <summary>
    /// The first button was pressed with a pointer, at the time that the pointer reports for the press (<c>PointerPoint.Timestamp</c>,
    /// in microseconds). That is when the person pressed, however late this thread handles the press. It is a time of the clock of
    /// the pointer, and nothing here relies on that being this clock: only the time between two presses is used, and that is the
    /// same on both. A press is put back from the moment that it is handled by how much longer this thread kept it than it kept the
    /// press before it, which is the time between the two handlings less the time between the two presses. A press after one that
    /// was handled at once is so put back to when it happened. After one that was handled late it is put back less, never to a time
    /// before it happened. A first press, and a press that comes after more than the longest stall, is judged by when it is
    /// handled, as without this.
    /// </summary>
    /// <param name="microseconds">The time of the press, as the pointer reports it.</param>
    public void NotePress(ulong microseconds)
    {
        var handledAt = clock.GetTimestamp();
        lock (pressGate)
        {
            var age = TimeSpan.Zero;
            if (previousPress is { } before && microseconds >= before.Microseconds &&
                microseconds - before.Microseconds <= (ulong)longestStall.TotalMicroseconds)
            {
                var kept = clock.GetElapsedTime(before.HandledAt, handledAt);
                var between = TimeSpan.FromTicks((long)(microseconds - before.Microseconds) * 10);
                if (kept <= longestStall && kept > between)
                    age = kept - between;
            }
            press = (handledAt, age);
            previousPress = (microseconds, handledAt);
        }
    }

    /// <summary>
    /// The press is over: the button was released, or the pointer was lost. A click that comes later, from the keyboard, has no
    /// press of its own, and does not take this one for its own.
    /// </summary>
    public void PressEnded()
    {
        lock (pressGate)
            press = null;
    }

    /// <summary>
    /// Whether the click that is handled now may act. A click that was pressed less than the hold after the step changed, or before
    /// it, was pressed on the button of the step that went, whenever it is handled. A click without a press, from the keyboard or
    /// from UI Automation, may: only the hold judges it. The press is used up by the click that it made.
    /// </summary>
    public bool AcceptsClick()
    {
        (long HandledAt, TimeSpan Age)? pressed;
        lock (pressGate)
        {
            pressed = press;
            press = null;
        }
        var started = Volatile.Read(ref startedAt);
        return pressed is not { } own || started == notStarted || Hold == TimeSpan.Zero ||
            clock.GetElapsedTime(started, own.HandledAt) - own.Age >= Hold;
    }
}
