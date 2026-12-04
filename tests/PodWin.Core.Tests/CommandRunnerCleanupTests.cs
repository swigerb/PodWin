using PodWin.Core;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PodWin.Core.Tests;

// Harmless PowerShell children only. Every child is stopped by its exact process ID; the kill seam is
// an internal delegate, so these tests never touch a real runtime, WSL, WSLc or Docker.
public sealed class CommandRunnerCleanupTests
{
    public enum KillFault
    {
        Win32Exception,
        AggregateException,
        InvalidOperationWhileRunning,
        ProcessSurvives
    }

    public enum OriginalFailure
    {
        Timeout,
        OutputLimit,
        Cancellation
    }

    private const int standardInputHandle = -10;
    private static readonly TimeSpan startupBound = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan completionBound = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan hangBound = TimeSpan.FromSeconds(1);

    private static string PowerShell => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string[] Script(string script) => ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script];

    public static TheoryData<KillFault, OriginalFailure> CleanupFailureMatrix()
    {
        var data = new TheoryData<KillFault, OriginalFailure>();
        foreach (var fault in Enum.GetValues<KillFault>())
            foreach (var failure in Enum.GetValues<OriginalFailure>())
                data.Add(fault, failure);
        return data;
    }

    [Theory]
    [MemberData(nameof(CleanupFailureMatrix))]
    public async Task CleanupFailuresNeverReplaceTheOriginalFailureAndCompletionIsBounded(
        KillFault fault, OriginalFailure failure)
    {
        var tracker = new ChildTracker();
        using var cancellation = new CancellationTokenSource();
        var runner = new CommandRunner(
            PowerShell,
            failure == OriginalFailure.Timeout ? TimeSpan.FromMilliseconds(700) : TimeSpan.FromSeconds(60),
            failure == OriginalFailure.OutputLimit ? 100 : 2_000_000)
        {
            KillProcessTree = tracker.Track(InjectFault(fault))
        };
        if (failure == OriginalFailure.Cancellation)
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(700));
        var script = failure == OriginalFailure.OutputLimit
            ? "[Console]::Write(('x' * 200)); Start-Sleep -Seconds 30"
            : "Start-Sleep -Seconds 30";

        Task<CommandResult>? run = null;
        try
        {
            run = runner.RunAsync(Script(script), cancellation.Token);
            var cleanupAttempt = tracker.CleanupAttempted;
            Assert.True(await CompletesWithinAsync(cleanupAttempt, startupBound),
                $"The cleanup attempt was not observed within {startupBound.TotalSeconds:0} seconds.");

            Assert.True(await CompletesWithinAsync(run, completionBound),
                $"RunAsync did not complete within {completionBound.TotalSeconds:0} seconds after the cleanup failed.");

            var exception = await Record.ExceptionAsync(() => run);
            Assert.True(tracker.KillCalls >= 1, "The injected kill fault was never exercised.");
            switch (failure)
            {
                case OriginalFailure.Timeout:
                    var timeout = Assert.IsType<TimeoutException>(exception);
                    Assert.StartsWith("WSLc did not finish within", timeout.Message, StringComparison.Ordinal);
                    break;
                case OriginalFailure.OutputLimit:
                    var overflow = Assert.IsType<InvalidDataException>(exception);
                    Assert.Equal(
                        "WSLc output exceeded the 100-character safety limit. No partial result was applied.",
                        overflow.Message);
                    break;
                default:
                    Assert.IsAssignableFrom<OperationCanceledException>(exception);
                    Assert.True(cancellation.IsCancellationRequested);
                    break;
            }
        }
        finally
        {
            tracker.StopChild();
            await Settle(run);
        }
    }

    [Fact]
    public async Task TimeoutStillKillsTheChildAndKeepsItsMessage()
    {
        var tracker = new ChildTracker();
        var runner = new CommandRunner(PowerShell, TimeSpan.FromSeconds(1))
        {
            KillProcessTree = tracker.Track(static process => process.Kill(entireProcessTree: true))
        };
        Task<CommandResult>? run = null;
        try
        {
            run = runner.RunAsync(Script("Start-Sleep -Seconds 30"), CancellationToken.None);
            var exception = await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(completionBound));
            Assert.Equal("WSLc did not finish within 1 seconds.", exception.Message);
            Assert.Equal(1, tracker.KillCalls);
        }
        finally
        {
            tracker.StopChild();
            await Settle(run);
        }
    }

    [Fact]
    public void OpenRetainsHandleBeforeStartTimeValidation()
    {
        using var child = StartSleepingProcess();
        var handleWasRetained = false;
        using var identity = TestProcessIdentity.Open(
            child.Id,
            child.StartTime.ToUniversalTime(),
            child.ProcessName,
            processId => Process.GetProcessById(processId),
            process =>
            {
                var field = typeof(Process).GetField(
                    "_haveProcessHandle",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                handleWasRetained = field?.GetValue(process) as bool? == true;
            });

        Assert.True(handleWasRetained);
        Assert.NotNull(identity);
        Assert.True(identity.StopProcessTree());
        child.WaitForExit(5_000);
    }

    [Fact]
    public void ProcessIdentityKillsOnlyTheMatchingOwnedProcessAndRejectsStaleIdentity()
    {
        var start = new ProcessStartInfo(PowerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("Start-Sleep -Seconds 30");

        using var child = Process.Start(start) ?? throw new InvalidOperationException("The child did not start.");
        try
        {
            var actualStartTime = child.StartTime.ToUniversalTime();
            using var stale = TestProcessIdentity.Open(child.Id, actualStartTime.AddTicks(1), "powershell");
            using var current = TestProcessIdentity.Open(child.Id, actualStartTime, "powershell");
            Assert.Null(stale);
            Assert.NotNull(current);

            child.Refresh();
            Assert.False(child.HasExited);

            Assert.True(current.StopProcessTree());
            child.WaitForExit(5_000);
            Assert.False(current.StopProcessTree());
        }
        finally
        {
            child.Refresh();
            if (!child.HasExited)
                child.Kill(entireProcessTree: true);
            child.WaitForExit(5_000);
        }
    }

    [Fact]
    public void ExitedPidIdentityCannotBeAdoptedForALiveOwnedProcess()
    {
        using var first = StartSleepingProcess();
        try
        {
            var firstStartTime = first.StartTime.ToUniversalTime();
            using (var captured = TestProcessIdentity.Capture(first))
            {
                Assert.NotNull(captured);
            }

            first.Kill(entireProcessTree: true);
            first.WaitForExit(5_000);
            Assert.Null(TestProcessIdentity.Capture(first));

            using var replacement = StartSleepingProcess();
            var staleIdentityPath = Path.Combine(
                Path.GetTempPath(), $"PodWin-stale-{Guid.NewGuid():N}.pid");
            try
            {
                using var stale = TestProcessIdentity.Open(
                    replacement.Id, firstStartTime, replacement.ProcessName);
                Assert.Null(stale);
                File.WriteAllLines(staleIdentityPath,
                    [
                        replacement.Id.ToString(CultureInfo.InvariantCulture),
                        firstStartTime.Ticks.ToString(CultureInfo.InvariantCulture)
                    ]);
                using var staleFileIdentity = TestProcessIdentity.OpenFile(
                    staleIdentityPath, replacement.ProcessName);
                Assert.Null(staleFileIdentity);
                replacement.Refresh();
                Assert.False(replacement.HasExited);
            }
            finally
            {
                replacement.Refresh();
                if (!replacement.HasExited)
                    replacement.Kill(entireProcessTree: true);
                replacement.WaitForExit(5_000);
                File.Delete(staleIdentityPath);
            }
        }
        finally
        {
            first.Refresh();
            if (!first.HasExited)
                first.Kill(entireProcessTree: true);
            first.WaitForExit(5_000);
        }
    }

    private static Process StartSleepingProcess()
    {
        var start = new ProcessStartInfo(PowerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("Start-Sleep -Seconds 30");
        return Process.Start(start) ?? throw new InvalidOperationException("The child did not start.");
    }

    [Fact]
    public async Task OutputLimitStillKillsTheChildAndKeepsItsMessage()
    {
        var tracker = new ChildTracker();
        var runner = new CommandRunner(PowerShell, TimeSpan.FromSeconds(60), 100)
        {
            KillProcessTree = tracker.Track(static process => process.Kill(entireProcessTree: true))
        };
        Task<CommandResult>? run = null;
        try
        {
            run = runner.RunAsync(
                Script("[Console]::Write(('x' * 200)); Start-Sleep -Seconds 30"), CancellationToken.None);
            var cleanupAttempt = tracker.CleanupAttempted;
            await WaitForCompletionStateAsync(
                cleanupAttempt, run, startupBound,
                $"The output-limit cleanup attempt was not observed within {startupBound.TotalSeconds:0} seconds.",
                "RunAsync completed before the output-limit cleanup was attempted.");
            Assert.True(
                cleanupAttempt.IsCompletedSuccessfully,
                $"The output-limit cleanup attempt was not observed within {startupBound.TotalSeconds:0} seconds.");
            var exception = await Assert.ThrowsAsync<InvalidDataException>(() => run.WaitAsync(completionBound));
            Assert.Equal(
                "WSLc output exceeded the 100-character safety limit. No partial result was applied.",
                exception.Message);
            Assert.Equal(1, tracker.KillCalls);
        }
        finally
        {
            tracker.StopChild();
            await Settle(run);
        }
    }

    [Fact]
    public async Task StandardInputIsClosedSoAChildThatReadsToEndOfInputCompletes()
    {
        // The held-open pipe stands in for an inherited console or pipe: without redirection the child
        // would inherit it and block until the timeout.
        var childStartedName = $"PodWin-CommandRunner-{Guid.NewGuid():N}";
        using var childStarted = new EventWaitHandle(false, EventResetMode.ManualReset, childStartedName);
        using var heldOpenInput = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var original = GetStdHandle(standardInputHandle);
        Assert.True(SetStdHandle(standardInputHandle, heldOpenInput.ClientSafePipeHandle.DangerousGetHandle()));
        var tracker = new ChildTracker();
        using var cancellation = new CancellationTokenSource();
        Task<CommandResult>? run = null;
        try
        {
            var runner = StartupAwareRunner(tracker);
            run = runner.RunAsync(
                Script(
                    "Start-Sleep -Seconds 12; " +
                    $"$signal = [Threading.EventWaitHandle]::OpenExisting('{childStartedName}'); " +
                    "$null = $signal.Set(); $signal.Dispose(); " +
                    "[Console]::Out.Write('eof:' + [Console]::In.ReadToEnd().Length)"),
                cancellation.Token);
            var started = WaitOneAsync(childStarted, startupBound);
            await WaitForCompletionStateAsync(
                started, run, startupBound,
                $"The child startup signal was not observed within {startupBound.TotalSeconds:0} seconds.",
                "RunAsync completed before the child startup signal was observed.");
            Assert.True(
                started.IsCompletedSuccessfully && await started,
                $"The child startup signal was not observed within {startupBound.TotalSeconds:0} seconds.");
            var result = await AwaitWithinAsync(
                run, completionBound,
                $"RunAsync did not finish within {completionBound.TotalSeconds:0} seconds after the child started.");
            Assert.Equal(0, result.ExitCode);
            Assert.Equal("eof:0", result.StandardOutput);
            Assert.Equal(0, tracker.KillCalls);
        }
        finally
        {
            SetStdHandle(standardInputHandle, original);
            cancellation.Cancel();
            tracker.StopChild();
            await Settle(run);
        }
    }

    [Fact]
    public async Task StandardInputCloseWaitRejectsAnInjectedHangAfterTheChildStarts()
    {
        var childStartedName = $"PodWin-CommandRunner-{Guid.NewGuid():N}";
        using var childStarted = new EventWaitHandle(false, EventResetMode.ManualReset, childStartedName);
        using var heldOpenInput = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var original = GetStdHandle(standardInputHandle);
        Assert.True(SetStdHandle(standardInputHandle, heldOpenInput.ClientSafePipeHandle.DangerousGetHandle()));
        var tracker = new ChildTracker();
        using var cancellation = new CancellationTokenSource();
        Task<CommandResult>? run = null;
        try
        {
            var runner = StartupAwareRunner(tracker);
            run = runner.RunAsync(
                Script(
                    $"$signal = [Threading.EventWaitHandle]::OpenExisting('{childStartedName}'); " +
                    "$null = $signal.Set(); $signal.Dispose(); Start-Sleep -Seconds 30"),
                cancellation.Token);
            var started = WaitOneAsync(childStarted, startupBound);
            await WaitForCompletionStateAsync(
                started, run, startupBound,
                $"The injected child startup signal was not observed within {startupBound.TotalSeconds:0} seconds.",
                "RunAsync completed before the injected child startup signal was observed.");
            Assert.True(
                started.IsCompletedSuccessfully && await started,
                $"The injected child startup signal was not observed within {startupBound.TotalSeconds:0} seconds.");

            var timeoutMessage =
                $"RunAsync did not finish within {hangBound.TotalSeconds:0} seconds after the child started.";
            var error = await Assert.ThrowsAsync<TimeoutException>(
                () => AwaitWithinAsync(run, hangBound, timeoutMessage));
            Assert.Equal(timeoutMessage, error.Message);
        }
        finally
        {
            SetStdHandle(standardInputHandle, original);
            cancellation.Cancel();
            tracker.StopChild();
            await Settle(run);
        }
    }

    [Fact]
    public async Task ALateFailureOfAKillThatOutlivesTheCleanupBoundIsObserved()
    {
        var unobserved = new ConcurrentBag<string>();
        void Collect(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            foreach (var inner in e.Exception.Flatten().InnerExceptions)
                unobserved.Add(inner.Message);
        }

        using var lateFailureRaised = new ManualResetEventSlim(false);
        var tracker = new ChildTracker();
        TaskScheduler.UnobservedTaskException += Collect;
        Task<CommandResult>? run = null;
        try
        {
            var runner = new CommandRunner(PowerShell, TimeSpan.FromMilliseconds(700))
            {
                KillProcessTree = tracker.Track(_ =>
                {
                    try
                    {
                        Thread.Sleep(TimeSpan.FromSeconds(3));
                        throw new Win32Exception(5, "Injected late kill failure.");
                    }
                    finally
                    {
                        lateFailureRaised.Set();
                    }
                })
            };
            run = runner.RunAsync(Script("Start-Sleep -Seconds 30"), CancellationToken.None);
            Assert.True(await CompletesWithinAsync(run, completionBound),
                "RunAsync waited for a kill that never finished.");
            await Assert.ThrowsAsync<TimeoutException>(() => run);

            Assert.True(lateFailureRaised.Wait(completionBound), "The injected late kill failure never ran.");
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            ForceFinalization();
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            ForceFinalization();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Collect;
            tracker.StopChild();
            await Settle(run);
        }

        Assert.DoesNotContain("Injected late kill failure.", unobserved);
    }

    private static Action<Process> InjectFault(KillFault fault) => _ =>
    {
        switch (fault)
        {
            case KillFault.Win32Exception:
                throw new Win32Exception(5, "Injected: access denied.");
            case KillFault.AggregateException:
                throw new AggregateException(
                    "Injected: the process tree could not be stopped.", new IOException("Injected inner failure."));
            case KillFault.InvalidOperationWhileRunning:
                throw new InvalidOperationException("Injected: the process is still running.");
        }
    };

    private static void ForceFinalization()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static async Task Settle(Task? run)
    {
        if (run is null)
            return;
        try
        {
            await run.WaitAsync(completionBound);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Settling only observes the task so a failed assertion never leaks it.
        }
    }

    private static async Task<T> AwaitWithinAsync<T>(Task<T> task, TimeSpan bound, string timeoutMessage)
    {
        try
        {
            return await task.WaitAsync(bound);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private static CommandRunner StartupAwareRunner(ChildTracker tracker) =>
        new(PowerShell, startupBound + completionBound)
        {
            KillProcessTree = tracker.Track(static process => process.Kill(entireProcessTree: true))
        };

    private static async Task WaitForCompletionStateAsync(
        Task expected, Task operation, TimeSpan bound, string timeoutMessage, string earlyCompletionMessage)
    {
        try
        {
            await Task.WhenAny(expected, operation).WaitAsync(bound);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(timeoutMessage);
        }
        if (expected.IsCompleted)
        {
            await expected;
            return;
        }
        if (operation.IsCompleted)
            throw new TimeoutException(earlyCompletionMessage, operation.Exception?.GetBaseException());
        throw new TimeoutException(timeoutMessage);
    }

    private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan bound)
    {
        try
        {
            await task.WaitAsync(bound);
            return true;
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            return false;
        }
        catch (Exception) when (task.IsCompleted)
        {
            return true;
        }
    }

    [Fact]
    public async Task CompletionStateWaitReportsRunCompletionBeforeStartup()
    {
        var startup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        var operation = Task.CompletedTask;
        const string earlyMessage = "RunAsync completed before the child startup signal was observed.";

        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            WaitForCompletionStateAsync(
                startup, operation, startupBound,
                "The child startup signal was not observed within 60 seconds.",
                earlyMessage));

        Assert.Equal(earlyMessage, error.Message);
    }

    [Fact]
    public async Task CompletionStateWaitPreservesRunFailureBeforeStartup()
    {
        var startup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        var operation = Task.FromException(new TimeoutException("runner timeout"));
        const string earlyMessage = "RunAsync completed before the child startup signal was observed.";

        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            WaitForCompletionStateAsync(
                startup, operation, startupBound,
                "The child startup signal was not observed within 60 seconds.",
                earlyMessage));

        Assert.Equal(earlyMessage, error.Message);
        var inner = Assert.IsType<TimeoutException>(error.InnerException);
        Assert.Equal("runner timeout", inner.Message);
    }

    [Fact]
    public async Task CompletionStateWaitReportsCanceledRunBeforeStartup()
    {
        var startup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var operation = Task.FromCanceled(cancellation.Token);
        const string earlyMessage = "RunAsync completed before the child startup signal was observed.";

        var error = await Assert.ThrowsAsync<TimeoutException>(() =>
            WaitForCompletionStateAsync(
                startup, operation, startupBound,
                "The child startup signal was not observed within 60 seconds.",
                earlyMessage));

        Assert.Equal(earlyMessage, error.Message);
        Assert.Null(error.InnerException);
    }

    private static async Task<bool> WaitOneAsync(WaitHandle waitHandle, TimeSpan timeout)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(
            waitHandle,
            static (state, timedOut) => ((TaskCompletionSource<bool>)state!).TrySetResult(!timedOut),
            completion,
            timeout,
            executeOnlyOnce: true);
        try
        {
            return await completion.Task;
        }
        finally
        {
            registration.Unregister(null);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetStdHandle(int standardHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetStdHandle(int standardHandle, IntPtr handle);

    private sealed class ChildTracker
    {
        private TestProcessIdentity? identity;
        private int killCalls;
        private readonly TaskCompletionSource cleanupAttempted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int KillCalls => Volatile.Read(ref killCalls);
        public Task CleanupAttempted => cleanupAttempted.Task;

        public Action<Process> Track(Action<Process> kill) => process =>
        {
            var observed = TestProcessIdentity.Capture(process);
            Interlocked.Exchange(ref identity, observed)?.Dispose();
            Interlocked.Increment(ref killCalls);
            cleanupAttempted.TrySetResult();
            kill(process);
        };

        public void StopChild()
        {
            using var child = Interlocked.Exchange(ref identity, null);
            child?.StopProcessTree();
        }
    }
}
