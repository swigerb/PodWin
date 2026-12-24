using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The UI thread waits for a lock without running anything else. .NET 11 froze the window for good when a timer ran in the middle
// of such a wait and needed the same lock (hosted run 51562588921).
[SupportedOSPlatform("windows")]
public sealed class QuietWaitTests
{
    private const int timedOut = 0x102;

    [Fact]
    public void AHandleThatIsSetEndsTheWaitWithoutTheWaitOfDotNet()
    {
        using var unset = new ManualResetEvent(false);
        using var set = new ManualResetEvent(true);

        Assert.Equal(1, QuietWait.Run(Handles(unset, set), false, Timeout.Infinite, NoWait));
        Assert.Equal(0, QuietWait.Run(Handles(set), false, 5, NoWait));
    }

    [Fact]
    public void AShortWaitThatRunsOutNeverLetsMessagesIn()
    {
        using var unset = new ManualResetEvent(false);

        Assert.Equal(timedOut, QuietWait.Run(Handles(unset), false, 0, NoWait));
        Assert.Equal(timedOut, QuietWait.Run(Handles(unset), false, 30, NoWait));
    }

    [Theory]
    [InlineData(Timeout.Infinite, Timeout.Infinite)]
    [InlineData(QuietWait.QuietMilliseconds + 250, 250)]
    public void ALongWaitGoesOnAsDotNetWaits(int asked, int left)
    {
        using var unset = new ManualResetEvent(false);
        var handles = Handles(unset);

        var result = QuietWait.Run(handles, false, asked, (waited, all, milliseconds) =>
        {
            Assert.Same(handles, waited);
            Assert.False(all);
            Assert.Equal(left, milliseconds);
            return 7;
        });

        Assert.Equal(7, result);
    }

    [Fact]
    public void AWaitThatWindowsRefusesIsReportedByDotNet()
    {
        var result = QuietWait.Run([nint.Zero], false, 5000, (_, _, milliseconds) => milliseconds);

        Assert.Equal(5000, result);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(64, false)]
    public void AWaitThatDotNetRefusesOnTheUiThreadGoesStraightToDotNet(int count, bool waitAll)
    {
        var events = Enumerable.Range(0, count).Select(_ => new ManualResetEvent(true)).ToArray();
        try
        {
            Assert.Equal(5000, QuietWait.Run(Handles(events), waitAll, 5000, (_, _, milliseconds) => milliseconds));
        }
        finally
        {
            foreach (var item in events)
                item.Dispose();
        }
    }

    // The freeze itself, with a message in the place of the timer: the UI thread waits to write, and what the message runs has to
    // read under the same lock. With .NET's wait it runs inside the wait, and a new reader has to wait while a writer is waiting.
    // The read has a time limit here, so that the test can tell. If the second case fails, .NET's wait no longer lets messages
    // in. .NET can also mend its table without that: .squad\decisions.md says when PodWin no longer needs QuietWait.
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, false)]
    public void AMessageThatNeedsTheSameLockStaysOutOfTheWaitForIt(bool quiet, bool? readInsideTheWait)
    {
        bool? read = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { read = ReadInsideAWaitToWrite(quiet); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The thread waits for itself.");
        Assert.Null(failure);
        Assert.Equal(readInsideTheWait, read);
    }

    // Without one of these lines the freeze comes back, and no journey would show it: it happened once in about 75 runs.
    [Fact]
    public void TheUiThreadWaitsQuietly()
    {
        var program = Source("Program.cs");
        var context = Source("UiThreadSynchronizationContext.cs");

        Assert.Contains("new UiThreadSynchronizationContext(DispatcherQueue.GetForCurrentThread())", program, StringComparison.Ordinal);
        Assert.DoesNotContain("new DispatcherQueueSynchronizationContext(", program, StringComparison.Ordinal);
        Assert.Matches(@"\{\s*this\.queue = queue;\s*SetWaitNotificationRequired\(\);\s*\}", context);
        Assert.Matches(@"override SynchronizationContext CreateCopy\(\) =>\s*new UiThreadSynchronizationContext\(queue\);", context);
        Assert.Matches(
            @"override int Wait\(nint\[\] waitHandles, bool waitAll, int millisecondsTimeout\) =>\s*" +
            @"QuietWait\.Run\(waitHandles, waitAll, millisecondsTimeout, WaitHelper\);", context);

        static string Source(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", file));
    }

    // Null when nothing ran inside the wait, or else whether what ran there could read.
    private static bool? ReadInsideAWaitToWrite(bool quiet)
    {
        using var table = new ReaderWriterLockSlim();
        using var held = new ManualResetEvent(false);
        using var waiting = new ManualResetEvent(false);
        using var answered = new ManualResetEvent(false);
        bool? read = null;
        WindowProcedure procedure = (window, message, wide, extra) =>
        {
            if (message != ddeTerminate)
                return DefWindowProcW(window, message, wide, extra);
            read = table.TryEnterReadLock(200);
            if (read == true)
                table.ExitReadLock();
            answered.Set();
            return 0;
        };
        var name = $"PodWinQuietWait{Guid.NewGuid():N}";
        var windowClass = new WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(procedure), Name = name };
        Assert.NotEqual(0, RegisterClassW(ref windowClass));
        var window = CreateWindowExW(0, name, name, 0, 0, 0, 0, 0, messageOnly, 0, 0, 0);
        Assert.NotEqual(0, window);
        try
        {
            // .NET's finalizer thread is most likely the other thread in the app. This one holds the lock until the message was
            // answered inside the wait, or for as long as it takes to see that nothing answers.
            var holder = new Thread(() =>
            {
                table.EnterWriteLock();
                held.Set();
                waiting.WaitOne();
                PostMessageW(window, ddeTerminate, 0, 0);
                answered.WaitOne(quiet ? 100 : 10_000);
                table.ExitWriteLock();
            })
            { Priority = ThreadPriority.Highest };
            holder.Start();
            held.WaitOne();
            var context = new WaitContext(quiet, waiting);
            SynchronizationContext.SetSynchronizationContext(context);
            table.EnterWriteLock();
            var inside = read;
            table.ExitWriteLock();
            holder.Join();
            Assert.True(context.LetMessagesIn != quiet,
                quiet ? "The other thread got no processor time and held the lock for a second." : "The thread never waited.");
            return inside;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(null);
            DestroyWindow(window);
            UnregisterClassW(name, 0);
            GC.KeepAlive(procedure);
        }
    }

    private static nint[] Handles(params WaitHandle[] handles) =>
        [.. handles.Select(handle => handle.SafeWaitHandle.DangerousGetHandle())];

    private static int NoWait(nint[] handles, bool waitAll, int milliseconds) =>
        throw new InvalidOperationException("The wait let messages in.");

    // Says when the thread begins to wait, and then waits as the app does or as .NET does.
    private sealed class WaitContext : SynchronizationContext
    {
        private readonly bool quiet;
        private readonly ManualResetEvent waiting;

        public WaitContext(bool quiet, ManualResetEvent waiting)
        {
            this.quiet = quiet;
            this.waiting = waiting;
            SetWaitNotificationRequired();
        }

        public bool LetMessagesIn { get; private set; }

        public override int Wait(nint[] waitHandles, bool waitAll, int millisecondsTimeout)
        {
            waiting.Set();
            return quiet
                ? QuietWait.Run(waitHandles, waitAll, millisecondsTimeout, WaitWithMessages)
                : WaitWithMessages(waitHandles, waitAll, millisecondsTimeout);
        }

        private int WaitWithMessages(nint[] waitHandles, bool waitAll, int millisecondsTimeout)
        {
            LetMessagesIn = true;
            return WaitHelper(waitHandles, waitAll, millisecondsTimeout);
        }
    }

    // COM delivers the messages of DDE while it waits.
    private const uint ddeTerminate = 0x3E1;
    private const nint messageOnly = -3;

    private delegate nint WindowProcedure(nint window, uint message, nint wide, nint extra);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public nint Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public string? Menu;
        public string Name;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassW(ref WindowClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string name, nint instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint extendedStyle, string className, string windowName, uint style, int x, int y, int width, int height, nint parent,
        nint menu, nint instance, nint parameter);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProcW(nint window, uint message, nint wide, nint extra);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint window, uint message, nint wide, nint extra);
}
