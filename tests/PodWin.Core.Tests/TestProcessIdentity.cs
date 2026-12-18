using System.ComponentModel;
using System.Diagnostics;

namespace PodWin.Core.Tests;

internal sealed class TestProcessIdentity : IDisposable
{
    private readonly Process process;
    private bool disposed;

    private TestProcessIdentity(
        Process process, DateTime startTimeUtc, string? expectedProcessName)
    {
        this.process = process;
        StartTimeUtc = startTimeUtc;
        ExpectedProcessName = expectedProcessName;
    }

    public int ProcessId => process.Id;
    public DateTime StartTimeUtc { get; }
    public string? ExpectedProcessName { get; }

    public static TestProcessIdentity? Open(
        int processId, DateTime startTimeUtc, string? expectedProcessName = null)
    {
        return Open(
            processId,
            startTimeUtc,
            expectedProcessName,
            null,
            null);
    }

    internal static TestProcessIdentity? Open(
        int processId,
        DateTime startTimeUtc,
        string? expectedProcessName,
        Func<int, Process>? processProvider,
        Action<Process>? beforeValidation)
    {
        Process? process = null;
        try
        {
            process = processProvider?.Invoke(processId) ?? Process.GetProcessById(processId);
            // Accessing SafeHandle opens and retains an OS handle in the Process instance.
            // From this point until disposal, Windows cannot reuse the process ID.
            _ = process.SafeHandle;
            beforeValidation?.Invoke(process);
            if (process.HasExited)
            {
                process.Dispose();
                return null;
            }

            if (process.StartTime.ToUniversalTime() != startTimeUtc ||
                (expectedProcessName is not null &&
                 !string.Equals(process.ProcessName, expectedProcessName, StringComparison.OrdinalIgnoreCase)))
            {
                process.Dispose();
                return null;
            }

            return new TestProcessIdentity(process, startTimeUtc, expectedProcessName);
        }
        catch (ArgumentException)
        {
            process?.Dispose();
            return null;
        }
        catch (InvalidOperationException)
        {
            process?.Dispose();
            return null;
        }
        catch (Win32Exception)
        {
            process?.Dispose();
            return null;
        }
    }

    public static TestProcessIdentity? OpenFile(string path, string? expectedProcessName = null)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var values = File.ReadAllLines(path);
            if (values.Length < 2 ||
                !int.TryParse(values[0], out var processId) ||
                !long.TryParse(values[1], out var startTimeTicks))
            {
                return null;
            }

            return Open(processId, new DateTime(startTimeTicks, DateTimeKind.Utc), expectedProcessName);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static TestProcessIdentity? Capture(Process process)
    {
        try
        {
            // The caller supplies a Process it started, whose handle proves ownership.
            var processId = process.Id;
            var startTimeUtc = process.StartTime.ToUniversalTime();
            var processName = process.ProcessName;
            return Open(processId, startTimeUtc, processName);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    public bool StopProcessTree()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        try
        {
            if (process.HasExited ||
                process.StartTime.ToUniversalTime() != StartTimeUtc ||
                (ExpectedProcessName is not null &&
                 !string.Equals(process.ProcessName, ExpectedProcessName, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            process.Kill(entireProcessTree: true);
            process.WaitForExit(5_000);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    public bool IsRunning()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        try
        {
            return !process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    public (bool HasExited, int? ExitCode) ReadState()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        try
        {
            bool hasExited = process.HasExited;
            return (hasExited, hasExited ? process.ExitCode : null);
        }
        catch (InvalidOperationException)
        {
            return (true, null);
        }
        catch (Win32Exception)
        {
            return (true, null);
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        process.Dispose();
    }
}
