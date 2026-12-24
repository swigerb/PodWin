using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace PodWin.App;

/// <summary>
/// Turns the first button of a dialog on again when the hold of its step has run out. The dialog restarts it after every change of
/// step. The timer ends with the dialog and with the window: a tick that comes after the window began to close, or after the
/// element left the tree, does nothing (<see cref="AppShutdown"/>), so no late tick touches a closed window.
/// </summary>
internal sealed class PrimaryHoldTimer : IDisposable
{
    // The timer of the dispatcher can fire a little before the clock that measures the hold says that it ran out.
    private static readonly TimeSpan margin = TimeSpan.FromMilliseconds(30);

    private readonly DispatcherQueueTimer timer;
    private readonly FrameworkElement owner;
    private readonly Func<TimeSpan> remaining;
    private readonly Action ended;
    private bool disposed;

    /// <param name="queue">The queue of the thread of the dialog.</param>
    /// <param name="owner">An element of the dialog. A tick runs only while it is in the window.</param>
    /// <param name="remaining">How much of the hold is left.</param>
    /// <param name="ended">Asks the first button again whether it is on.</param>
    internal PrimaryHoldTimer(DispatcherQueue queue, FrameworkElement owner, Func<TimeSpan> remaining, Action ended)
    {
        this.owner = owner;
        this.remaining = remaining;
        this.ended = ended;
        timer = queue.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += Timer_Tick;
    }

    /// <summary>The step changed: waits for what is left of the hold, then asks the button again.</summary>
    internal void Restart()
    {
        if (disposed)
            return;
        timer.Stop();
        Arm();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        timer.Stop();
        timer.Tick -= Timer_Tick;
    }

    private void Arm()
    {
        var left = remaining();
        if (left <= TimeSpan.Zero)
            return;
        timer.Interval = left + margin;
        timer.Start();
    }

    private void Timer_Tick(DispatcherQueueTimer sender, object args) =>
        AppShutdown.Run(owner, () =>
        {
            sender.Stop();
            ended();
            // A tick that came early finds the hold still running, and waits for the rest of it.
            if (!disposed)
                Arm();
        }, sender.Stop);
}
