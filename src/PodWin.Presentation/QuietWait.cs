using System.Runtime.InteropServices;

namespace PodWin.Presentation;

/// <summary>
/// Waits on the UI thread for up to one second without letting anything else run on it, and then waits as .NET does. The locks
/// of .NET's table of WinRT objects are held for microseconds, or for some milliseconds when the thread that holds one loses the
/// processor, so the quiet second covers a wait for them.
/// </summary>
/// <remarks>
/// While a thread of a single-threaded apartment waits, .NET delivers COM calls and some window messages to it. A timer or an
/// event of WinUI then runs in the middle of the code that waits. .NET 11 keeps its table of WinRT objects behind a
/// ReaderWriterLockSlim, and that froze the window for good: the UI thread waited to write into the table, a timer ran during
/// the wait and had to read it, and a new reader has to wait while a writer is waiting. Both were the same thread. .NET 10 used
/// a lock that lets nothing in. WPF waits quietly too, while it lays out a window. The quiet second applies to every lock that
/// the UI thread waits for, not only to the one of that table.
/// </remarks>
public static class QuietWait
{
    /// <summary>
    /// After this time the wait is probably not for a short lock, and the other thread may need an answer from this one. So .NET
    /// goes on with the wait and lets messages in, as it always did.
    /// </summary>
    public const int QuietMilliseconds = 1000;

    private const int maximumHandles = 63;
    private const uint timedOut = 0x102;
    private const uint failed = 0xFFFFFFFF;

    /// <param name="waitHandles">The handles to wait for.</param>
    /// <param name="waitAll">Whether all of them have to be set.</param>
    /// <param name="millisecondsTimeout">How long to wait, or <see cref="Timeout.Infinite"/>.</param>
    /// <param name="wait">.NET's wait, which lets messages in. It gets what is left of the time.</param>
    /// <returns>What the wait returned: the index of the handle, or 258 when the time ran out.</returns>
    public static int Run(nint[] waitHandles, bool waitAll, int millisecondsTimeout, Func<nint[], bool, int, int> wait)
    {
        // .NET refuses these waits on the UI thread, and it still has to do so at once.
        if (waitHandles.Length > maximumHandles || (waitAll && waitHandles.Length > 1))
            return wait(waitHandles, waitAll, millisecondsTimeout);

        var quiet = millisecondsTimeout is Timeout.Infinite or > QuietMilliseconds ? QuietMilliseconds : millisecondsTimeout;
        var result = WaitForMultipleObjectsEx((uint)waitHandles.Length, waitHandles, waitAll, (uint)quiet, alertable: false);
        // .NET knows how to report a wait that failed.
        if (result == failed)
            return wait(waitHandles, waitAll, millisecondsTimeout);
        if (result != timedOut || quiet == millisecondsTimeout)
            return (int)result;
        return wait(waitHandles, waitAll,
            millisecondsTimeout == Timeout.Infinite ? Timeout.Infinite : millisecondsTimeout - quiet);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint WaitForMultipleObjectsEx(
        uint count, nint[] handles, [MarshalAs(UnmanagedType.Bool)] bool waitAll, uint milliseconds,
        [MarshalAs(UnmanagedType.Bool)] bool alertable);
}
