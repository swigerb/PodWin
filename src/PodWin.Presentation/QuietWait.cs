using System.Runtime.InteropServices;

namespace PodWin.Presentation;

/// <summary>
/// Waits on the UI thread without letting anything else run on it. A lock is held for microseconds, or for some milliseconds
/// when the thread that holds it lost the processor, so the quiet part of a wait covers every wait for a lock.
/// </summary>
/// <remarks>
/// While a thread of a single-threaded apartment waits, .NET delivers COM calls and some window messages to it. A timer or an
/// event of WinUI then runs in the middle of the code that waits. .NET 11 keeps its table of WinRT objects behind a
/// ReaderWriterLockSlim, and that froze the window for good: the UI thread waited to write into the table, a timer ran during
/// the wait and had to read it, and a reader waits for as long as a writer does. Both were the same thread. .NET 10 used a lock
/// that lets nothing in. WPF waits quietly too, while it lays out a window.
/// </remarks>
public static class QuietWait
{
    /// <summary>
    /// After this time the wait is not for a lock, and the other thread may need an answer of this one. So .NET goes on with the
    /// wait, and lets messages in as it always did.
    /// </summary>
    public const int QuietMilliseconds = 1000;

    private const uint timedOut = 0x102;
    private const uint failed = 0xFFFFFFFF;

    /// <param name="waitHandles">The handles to wait for.</param>
    /// <param name="waitAll">Whether all of them have to be set.</param>
    /// <param name="millisecondsTimeout">How long to wait, or <see cref="Timeout.Infinite"/>.</param>
    /// <param name="wait">The wait of .NET, which lets messages in. It gets what is left of the time.</param>
    /// <returns>What the wait of Windows returned: the index of the handle, or 258 when the time ran out.</returns>
    public static int Run(nint[] waitHandles, bool waitAll, int millisecondsTimeout, Func<nint[], bool, int, int> wait)
    {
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
