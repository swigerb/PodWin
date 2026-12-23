using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core;

/// <summary>
/// Asks Windows to compact one VHDX disk. This is the only class in PodWin that calls CompactVirtualDisk. It never attaches
/// the disk and never needs administrator rights: it opens the disk for its metadata and asks Windows to give back the blocks
/// that are entirely zero (the file-system-agnostic compaction, which is what WSL itself runs on a detached disk; WSLc
/// mounts its disks with discard, so the blocks of deleted files are zero already).
/// </summary>
/// <remarks>
/// Before the call the disk has to pass two checks. An exclusive open succeeds only when nothing else has the file open, and
/// the file has to be the one that PodWin reviewed (the volume and index, not a link). An open that shares reads and writes
/// but not deletes then keeps anyone from deleting or renaming the file until the compaction ends, so the file that Windows
/// compacts is the one that was checked. Windows says that a compaction can be interrupted safely and run again, so
/// canceling asks Windows to end it (CancelIoEx on the operation) and never ends a thread.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class VirtualDiskCompactor : IVirtualDiskCompactor
{
    private const uint getInfo = 0x00080000, metaOps = 0x00200000;
    private const uint vhdxDevice = 3;
    private const uint errorIoPending = 997;
    private static readonly Guid microsoftVendor = new("EC984AEC-A0F9-47e9-901F-71415A66345B");
    private static readonly TimeSpan pollInterval = TimeSpan.FromMilliseconds(250);

    public Task<VirtualDiskCompactionResult> CompactAsync(
        DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(disk);
        return Task.Run(() => Compact(disk, percent, token), CancellationToken.None);
    }

    private static VirtualDiskCompactionResult Compact(
        DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token)
    {
        var before = disk.AllocatedBytes;
        try
        {
            if (token.IsCancellationRequested)
                return Result(VirtualDiskCompactionOutcome.Canceled, before, before);

            // The last check before the call: nothing else has the file open, and it is the file that was reviewed.
            using (var probe = DiskFileProbe.Open(disk.Path, DiskFileProbe.ReadWrite, FileShare.None, out var error))
            {
                if (probe is null)
                    return OpenFailure(error, before);
                var state = DiskFileProbe.Describe(probe);
                var exclusiveRefusal = Verify(state, disk);
                if (exclusiveRefusal != DiskCompactionRefusal.None)
                    return Refused(exclusiveRefusal, before);
                before = state.AllocatedBytes;
            }

            // Reads and writes stay shared, deletes don't: the file can't be replaced while Windows works on it.
            using var pin = DiskFileProbe.Open(disk.Path, DiskFileProbe.ReadData, FileShare.ReadWrite, out var pinError);
            if (pin is null)
                return OpenFailure(pinError, before);
            var pinned = DiskFileProbe.Describe(pin);
            var pinRefusal = Verify(pinned, disk);
            if (pinRefusal != DiskCompactionRefusal.None)
                return Refused(pinRefusal, before);
            before = pinned.AllocatedBytes;
            if (token.IsCancellationRequested)
                return Result(VirtualDiskCompactionOutcome.Canceled, before, before);

            var status = Run(disk.Path, percent, token);
            var after = SizeOf(pin, before);
            if (status == 0)
                return Result(VirtualDiskCompactionOutcome.Completed, before, after);
            // A compaction that stops after a cancel was canceled, whatever code Windows gives for it.
            if (token.IsCancellationRequested)
                return Result(VirtualDiskCompactionOutcome.Canceled, before, after);
            return Failure(DiskFileProbe.HResult(status), before, after);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return Failure(ex.HResult, before, before);
        }
    }

    // The status that Windows gave: 0 when the compaction finished.
    private static uint Run(string path, IProgress<int>? percent, CancellationToken token)
    {
        var type = new VirtualStorageType { DeviceId = vhdxDevice, VendorId = microsoftVendor };
        var opened = OpenVirtualDisk(ref type, path, getInfo | metaOps, 0, IntPtr.Zero, out var disk);
        if (opened != 0)
            return opened;
        ManualResetEvent? finished = null;
        var overlapped = IntPtr.Zero;
        try
        {
            finished = new(false);
            overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            Marshal.StructureToPtr(
                new NativeOverlapped { EventHandle = finished.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);
            var started = CompactVirtualDisk(disk, 0, IntPtr.Zero, overlapped);
            if (started != errorIoPending)
                return started;
            var operation = overlapped;
            using var cancel = token.Register(() =>
            {
                try { CancelIoEx(disk, operation); }
                catch (Exception) { /* The operation ends on its own and reports its status. */ }
            });
            while (true)
            {
                var read = GetVirtualDiskOperationProgress(disk, overlapped, out var progress);
                if (read != 0)
                    return read;
                if (progress.OperationStatus != errorIoPending)
                    return progress.OperationStatus;
                if (progress.CompletionValue > 0)
                    percent?.Report((int)Math.Min(100UL, progress.CurrentValue * 100 / progress.CompletionValue));
                // A signaled event stays signaled, so a status that is still pending then is polled at a calm pace.
                if (finished.WaitOne(pollInterval))
                    Thread.Sleep(10);
            }
        }
        finally
        {
            // The disk handle goes first: an operation that is still running can't outlive it, and so it never signals
            // an event that is gone or writes into memory that is freed.
            CloseHandle(disk);
            finished?.Dispose();
            if (overlapped != IntPtr.Zero)
                Marshal.FreeHGlobal(overlapped);
        }
    }

    private static DiskCompactionRefusal Verify(DiskFileState state, DiskCompactionDisk disk)
    {
        if (state.IsDirectory || state.DeletePending)
            return DiskCompactionRefusal.Changed;
        if (state.IsLink)
            return DiskCompactionRefusal.Unverifiable;
        return state.VolumeSerial != disk.VolumeSerial || state.FileIndex != disk.FileIndex
            ? DiskCompactionRefusal.Changed
            : DiskCompactionRefusal.None;
    }

    private static long SizeOf(SafeFileHandle pin, long fallback)
    {
        try { return DiskFileProbe.Describe(pin).AllocatedBytes; }
        catch (Win32Exception) { return fallback; }
    }

    private static VirtualDiskCompactionResult OpenFailure(int error, long bytes) => error switch
    {
        2 or 3 => Refused(DiskCompactionRefusal.NotFound, bytes),
        32 or 33 => Refused(DiskCompactionRefusal.InUse, bytes),
        _ => Failure(DiskFileProbe.HResult((uint)error), bytes, bytes)
    };

    private static VirtualDiskCompactionResult Result(VirtualDiskCompactionOutcome outcome, long before, long after) =>
        new(outcome, DiskCompactionRefusal.None, before, after, null);

    private static VirtualDiskCompactionResult Refused(DiskCompactionRefusal refusal, long bytes) =>
        new(VirtualDiskCompactionOutcome.Refused, refusal, bytes, bytes, null);

    private static VirtualDiskCompactionResult Failure(int errorCode, long before, long after) =>
        new(VirtualDiskCompactionOutcome.Failed, DiskCompactionRefusal.None, before, after, errorCode);

    [StructLayout(LayoutKind.Sequential)]
    private struct VirtualStorageType
    {
        public uint DeviceId;
        public Guid VendorId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VirtualDiskProgress
    {
        public uint OperationStatus;
        public ulong CurrentValue, CompletionValue;
    }

    [DllImport("virtdisk.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint OpenVirtualDisk(
        ref VirtualStorageType storageType, string path, uint access, uint flags, IntPtr parameters, out IntPtr handle);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint CompactVirtualDisk(IntPtr handle, uint flags, IntPtr parameters, IntPtr overlapped);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetVirtualDiskOperationProgress(
        IntPtr handle, IntPtr overlapped, out VirtualDiskProgress progress);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(IntPtr handle, IntPtr overlapped);
}
