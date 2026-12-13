using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    private static System.Diagnostics.Process StartHiddenPing()
    {
        var start = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"ping.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("-n");
        start.ArgumentList.Add("60");
        start.ArgumentList.Add("127.0.0.1");
        return System.Diagnostics.Process.Start(start)!;
    }

    private static System.Diagnostics.Process StartHiddenSentinel()
    {
        var start = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(
                Environment.SystemDirectory,
                @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            RedirectStandardInput = true
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("[Console]::In.ReadLine() | Out-Null; exit 0");
        return System.Diagnostics.Process.Start(start)!;
    }

    private static async Task ForceNaturalSentinelExitAsync(
        System.Diagnostics.Process sentinel)
    {
        sentinel.StandardInput.Close();
        await sentinel.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        sentinel.Refresh();
    }

    private static void AssertNaturalSentinelExit(
        System.Diagnostics.Process sentinel,
        string host,
        string mode,
        List<string> timeline)
    {
        sentinel.Refresh();
        Assert.True(
            sentinel.HasExited,
            $"{host} natural sentinel exit was not observed.\nHost: {host}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}");
        Assert.True(
            sentinel.ExitCode == 0,
            $"{host} NATURAL SENTINEL EXIT exitCode={sentinel.ExitCode}.\nHost: {host}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}");
    }

    private static void AssertSentinelWasNotKilled(
        System.Diagnostics.Process sentinel,
        string host,
        string mode,
        List<string> timeline)
    {
        sentinel.Refresh();
        if (!sentinel.HasExited)
        {
            return;
        }

        if (sentinel.ExitCode == 0)
        {
            Assert.Fail(
                $"{host} NATURAL SENTINEL EXIT exitCode=0; the sentinel exited independently of the watchdog.\nHost: {host}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}");
        }

        Assert.Fail(
            $"{host} watchdog killed the unrelated sentinel.\nHost: {host}; mode: {mode}; sentinelExitCode={sentinel.ExitCode}; timeline:\n{FormatTimeline(timeline)}");
    }

    private static async Task StopExactProcessAsync(System.Diagnostics.Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: false);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static string FormatTimeline(List<string> timeline)
    {
        return timeline.Count == 0
            ? "(none)"
            : string.Join(Environment.NewLine, timeline);
    }

    private static void AssertWatchdogExpiredWithinBound(
        string host,
        string combined,
        DateTime exitObservedUtc,
        TimeSpan bound)
    {
        var marker = Regex.Match(
            combined,
            @"(?m)^STEP after-start (?<time>\d{2}:\d{2}:\d{2}\.\d{3})\r?$",
            RegexOptions.CultureInvariant);
        Assert.True(marker.Success,
            $"Host: {host}; mode: Hang; the STEP after-start marker was missing.\n{combined}");

        Assert.True(
            TimeSpan.TryParseExact(
                marker.Groups["time"].Value,
                @"hh\:mm\:ss\.fff",
                System.Globalization.CultureInfo.InvariantCulture,
                out var markerTime),
            $"Host: {host}; mode: Hang; the STEP after-start marker was invalid: {marker.Groups["time"].Value}\n{combined}");

        var exitTime = exitObservedUtc.TimeOfDay;
        var elapsed = exitTime - markerTime;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed += TimeSpan.FromDays(1);
        }

        Assert.True(
            elapsed < bound,
            $"Host: {host}; mode: Hang; watchdog expiry exceeded {bound.TotalSeconds:0.###} seconds from the STEP after-start marker: {elapsed.TotalMilliseconds:0}ms.\n{combined}");
    }

    private static async Task<string> BuildTimeoutMessageAsync(
        string host,
        string mode,
        long elapsed,
        System.Diagnostics.Process process,
        Task<string> outputTask,
        Task<string> errorTask,
        List<string> timeline)
    {
        var hasExited = process.HasExited;
        var children = hasExited
            ? "(process already exited)"
            : ListDescendantProcesses(process.Id);
        if (!hasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }

        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        var stdout = await CaptureBoundedAsync(outputTask);
        var stderr = await CaptureBoundedAsync(errorTask);
        return
            $"Host: {host}; mode: {mode}; elapsed: {elapsed}ms; HasExited: {process.HasExited} " +
            $"(observed before kill: {hasExited}).\n" +
            $"Descendant processes: {children}\n" +
            $"Timeline:\n{FormatTimeline(timeline)}\n" +
            $"stdout (first 4000 chars):\n{Truncate(stdout, 4000)}\n" +
            $"stderr (first 4000 chars):\n{Truncate(stderr, 4000)}";
    }

    private static async Task<string> CaptureBoundedAsync(Task<string> task)
    {
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            return "(read timed out after 5 seconds)";
        }
        catch (Exception)
        {
            return "(read failed)";
        }
    }

    private static string Truncate(string value, int limit)
    {
        return value.Length <= limit ? value : value[..limit];
    }

    private static string ListDescendantProcesses(int rootProcessId)
    {
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
        {
            return "(Toolhelp32 snapshot unavailable)";
        }

        try
        {
            var entries = new List<(uint Id, uint ParentId, string Name)>();
            var entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32First(snapshot, ref entry))
            {
                return "(no process entries)";
            }

            do
            {
                entries.Add((entry.th32ProcessID, entry.th32ParentProcessID,
                    entry.szExeFile));
                entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            }
            while (Process32Next(snapshot, ref entry));

            var found = new List<string>();
            var pending = new Queue<uint>();
            var seen = new HashSet<uint>();
            pending.Enqueue((uint)rootProcessId);
            while (pending.Count != 0)
            {
                var parent = pending.Dequeue();
                foreach (var child in entries.Where(entry =>
                             entry.ParentId == parent && seen.Add(entry.Id)))
                {
                    found.Add($"{child.Name} (id={child.Id}, parent={child.ParentId})");
                    pending.Enqueue(child.Id);
                }
            }

            return found.Count == 0 ? "(none)" : string.Join(", ", found);
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    private static string? FindExecutableOnPath(string fileName)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static async Task WaitForFileAsync(
        string path, TimeSpan bound, string timeoutMessage, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(bound);
        try
        {
            while (!File.Exists(path) || new FileInfo(path).Length == 0)
                await Task.Delay(10, deadline.Token);
        }
        catch (OperationCanceledException) when (
            !cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }
}
