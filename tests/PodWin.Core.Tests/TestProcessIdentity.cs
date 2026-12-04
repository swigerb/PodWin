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
        try
        {
            var process = Process.GetProcessById(processId);
            if (process.HasExited)
            {
                process.Dispose();
                return null;
            }

            return new TestProcessIdentity(process, startTimeUtc, expectedProcessName);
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

    public static TestProcessIdentity? CaptureCurrent(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited)
                return null;

            return Open(
                processId,
                process.StartTime.ToUniversalTime(),
                process.ProcessName);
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

    public static TestProcessIdentity? Capture(Process process)
    {
        try
        {
            return Open(process.Id, process.StartTime.ToUniversalTime(), process.ProcessName);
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

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        process.Dispose();
    }
}
