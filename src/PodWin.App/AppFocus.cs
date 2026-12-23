using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The focus moves that the app makes itself. A move that asks for a keyboard or pointer state, such as the focus that
/// comes back to the button that opened a dialog, reports an input device like a person's Tab does. A result bar that
/// ends its reveal for a person's focus move asks <see cref="IsMoving"/> to leave the app's own alone.
/// </summary>
internal static class AppFocus
{
    private static readonly AppFocusMoves moves = new();

    public static bool IsMoving => moves.IsMoving;

    /// <summary>Wraps one call of <c>Focus()</c>: <c>using var moving = AppFocus.Moving();</c></summary>
    public static IDisposable Moving() => moves.Begin();
}
