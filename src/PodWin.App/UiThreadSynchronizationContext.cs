using Microsoft.UI.Dispatching;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The synchronization context of the UI thread. It is the one of WinUI, except that nothing else runs on the thread while it
/// waits for a lock (<see cref="QuietWait"/> says why). .NET asks the context of a thread to wait only when it wants to.
/// </summary>
internal sealed class UiThreadSynchronizationContext : DispatcherQueueSynchronizationContext
{
    private readonly DispatcherQueue queue;

    public UiThreadSynchronizationContext(DispatcherQueue queue) : base(queue)
    {
        this.queue = queue;
        SetWaitNotificationRequired();
    }

    public override SynchronizationContext CreateCopy() => new UiThreadSynchronizationContext(queue);

    public override int Wait(nint[] waitHandles, bool waitAll, int millisecondsTimeout) =>
        QuietWait.Run(waitHandles, waitAll, millisecondsTimeout, WaitHelper);
}
