using Microsoft.UI.Dispatching;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// The synchronization context of the UI thread. It is WinUI's context, except that nothing else runs on the thread during the
/// first second of a wait (<see cref="QuietWait"/> says why). .NET hands a thread's waits to its context only when the context
/// asks for that, as this constructor does.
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
