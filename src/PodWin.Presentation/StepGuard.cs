namespace PodWin.Presentation;

/// <summary>
/// The first button of a dialog with steps stays where it is when the step changes, and what it does changes with the step:
/// Review tag… is followed by Add local tag, and Check file by Load. A double click is two clicks, and the second one can land
/// on the button of the next step before the person has read it. So after each change of step the first button stays off for
/// the double-click time of Windows, and then turns on. The clock is the one that the person's clicks are measured with, and
/// a test moves it by hand. This type only answers whether the hold lasts; whoever shows the button asks again when it ends.
/// </summary>
public sealed class StepGuard
{
    /// <summary>
    /// The longest hold. Windows lets a person set a double-click time of up to five seconds, and a button that stays off for
    /// that long is broken, so the hold is at most this.
    /// </summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(1);

    /// <summary>The double-click time that Windows has until a person changes it.</summary>
    public static readonly TimeSpan WindowsDefault = TimeSpan.FromMilliseconds(500);

    private const long notStarted = long.MinValue;

    // A timestamp of the clock, or notStarted while no step has changed yet. Reads and writes are atomic, so a late read from
    // another thread sees the old hold or the new one and never a torn value.
    private long startedAt = notStarted;
    private readonly TimeProvider clock;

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
}
