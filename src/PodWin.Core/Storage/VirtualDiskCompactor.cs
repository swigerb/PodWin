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
///
/// Windows writes into the OVERLAPPED block of the operation until the operation has ended, and its documentation says that
/// the block must not be freed before then. PodWin frees it, and closes the disk, only after Windows has reported a final
/// status. When Windows can't report the progress, PodWin can't tell how the compaction ends: it asks Windows to end it and
/// waits for the operation itself. If the operation doesn't end, PodWin keeps the block, the event, the disk handle and the
/// file open on purpose until it closes, and the result says that PodWin couldn't tell whether Windows finished.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class VirtualDiskCompactor : IVirtualDiskCompactor
{
    private const uint errorIoPending = 997;
    private static readonly TimeSpan pollInterval = TimeSpan.FromMilliseconds(250);

    // How long PodWin waits for Windows to end an operation that it asked to cancel because the progress couldn't be read.
    private static readonly TimeSpan endAfterCancel = TimeSpan.FromSeconds(30);

    // Files that PodWin keeps open on purpose, because Windows may still work on the disk behind them. They close with PodWin.
    private static readonly List<SafeFileHandle> keptOpen = [];

    private readonly IVirtualDiskNative native;
    private readonly TimeSpan waitForEnd;
    private readonly Action<SafeFileHandle> keepOpen;
    private readonly Action? beforePin;

    public VirtualDiskCompactor() : this(new NativeVirtualDisk(), endAfterCancel, KeepOpenUntilPodWinCloses)
    {
    }

    /// <param name="native">The calls to Windows. A test stands in for them and records their order.</param>
    /// <param name="waitForEnd">How long to wait for an operation that was canceled because its progress couldn't be read.</param>
    /// <param name="keepOpen">Takes a file that has to stay open because Windows may still work on the disk.</param>
    /// <param name="beforePin">Runs after the exclusive check has closed and before the pin opens. A test replaces the file here.</param>
    internal VirtualDiskCompactor(
        IVirtualDiskNative native, TimeSpan waitForEnd, Action<SafeFileHandle> keepOpen, Action? beforePin = null)
    {
        this.native = native;
        this.waitForEnd = waitForEnd;
        this.keepOpen = keepOpen;
        this.beforePin = beforePin;
    }

    public Task<VirtualDiskCompactionResult> CompactAsync(
        DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(disk);
        return Task.Run(() => Compact(disk, percent, token), CancellationToken.None);
    }

    private static void KeepOpenUntilPodWinCloses(SafeFileHandle file)
    {
        lock (keptOpen)
            keptOpen.Add(file);
    }

    private VirtualDiskCompactionResult Compact(DiskCompactionDisk disk, IProgress<int>? percent, CancellationToken token)
    {
        var before = disk.AllocatedBytes;
        SafeFileHandle? pin = null;
        var keepPin = false;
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

            beforePin?.Invoke();

            // Reads and writes stay shared, deletes don't: the file can't be replaced while Windows works on it.
            pin = DiskFileProbe.Open(disk.Path, DiskFileProbe.ReadData, FileShare.ReadWrite, out var pinError);
            if (pin is null)
                return OpenFailure(pinError, before);
            var pinned = DiskFileProbe.Describe(pin);
            var pinRefusal = Verify(pinned, disk);
            if (pinRefusal != DiskCompactionRefusal.None)
                return Refused(pinRefusal, before);
            before = pinned.AllocatedBytes;
            if (token.IsCancellationRequested)
                return Result(VirtualDiskCompactionOutcome.Canceled, before, before);

            var end = Run(disk.Path, percent, token);
            if (end.Kind == NativeEndKind.NotStarted)
                return NotStarted(end.Status, before);
            if (end.Kind == NativeEndKind.Unknown)
            {
                // Windows may still work on the disk, so the file stays open as well, and the sizes say nothing.
                keepPin = end.MayStillRun;
                return Result(VirtualDiskCompactionOutcome.Unknown, before, before);
            }
            var after = SizeOf(pin, before);
            if (end.Kind == NativeEndKind.Finished && end.Status == 0)
                return Result(VirtualDiskCompactionOutcome.Completed, before, after);
            // A compaction that stops after a cancel was canceled, whatever code Windows gives for it.
            if (token.IsCancellationRequested)
                return Result(VirtualDiskCompactionOutcome.Canceled, before, after);
            return Failure(DiskFileProbe.HResult(end.Status), before, after);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return Failure(DiskFileProbe.HResult(ex), before, before);
        }
        finally
        {
            if (pin is not null)
            {
                if (keepPin)
                    keepOpen(pin);
                else
                    pin.Dispose();
            }
        }
    }

    // How the native part ended: the call never started, Windows gave a final status, or PodWin lost the thread.
    private NativeEnd Run(string path, IProgress<int>? percent, CancellationToken token)
    {
        var opened = native.Open(path, out var disk);
        if (opened != 0)
            return NativeEnd.NotStarted(opened);
        IVirtualDiskOperation? operation = null;
        // Nothing that Windows may still write to is freed until the operation is known to have ended.
        var ended = false;
        try
        {
            var started = native.Start(disk, out operation);
            if (operation is null)
            {
                ended = true;
                return started == 0 ? NativeEnd.Finished(0) : NativeEnd.NotStarted(started);
            }
            using var cancel = token.Register(operation.Cancel);
            while (true)
            {
                var read = operation.Progress(out var progress);
                if (read != 0)
                {
                    // The result of a failed progress read is undefined, so PodWin can't tell how the compaction ends. It
                    // asks Windows to end the operation and waits for the operation itself, and only then lets go.
                    operation.Cancel();
                    ended = operation.WaitForEnd(waitForEnd);
                    return NativeEnd.Lost(mayStillRun: !ended);
                }
                if (progress.OperationStatus != errorIoPending)
                {
                    // The status of the progress is the indicator that the operation is complete.
                    ended = true;
                    return NativeEnd.Finished(progress.OperationStatus);
                }
                if (progress.CompletionValue > 0)
                    percent?.Report((int)Math.Min(100UL, progress.CurrentValue * 100 / progress.CompletionValue));
                // A signaled event stays signaled, so a status that is still pending then is polled at a calm pace.
                if (operation.WaitForEnd(pollInterval))
                    Thread.Sleep(10);
            }
        }
        finally
        {
            // An operation that never started has nothing that Windows could still write to.
            if (ended || operation is null)
            {
                operation?.Release();
                native.Close(disk);
            }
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

    // Windows refused to start, so nothing ran and the disk is as it was. A sharing or lock violation means that something
    // opened the disk after the exclusive check: the disk is in use, and a compaction that didn't finish would be untrue.
    private static VirtualDiskCompactionResult NotStarted(uint status, long bytes) => status is 32 or 33
        ? Refused(DiskCompactionRefusal.InUse, bytes)
        : Failure(DiskFileProbe.HResult(status), bytes, bytes);

    private static VirtualDiskCompactionResult Result(VirtualDiskCompactionOutcome outcome, long before, long after) =>
        new(outcome, DiskCompactionRefusal.None, before, after, null);

    private static VirtualDiskCompactionResult Refused(DiskCompactionRefusal refusal, long bytes) =>
        new(VirtualDiskCompactionOutcome.Refused, refusal, bytes, bytes, null);

    private static VirtualDiskCompactionResult Failure(int errorCode, long before, long after) =>
        new(VirtualDiskCompactionOutcome.Failed, DiskCompactionRefusal.None, before, after, errorCode);

    private enum NativeEndKind { NotStarted, Finished, Unknown }

    /// <param name="Status">The Windows error code, or 0 for a compaction that finished.</param>
    /// <param name="MayStillRun">PodWin couldn't confirm that the operation ended, so Windows may still work on the disk.</param>
    private readonly record struct NativeEnd(NativeEndKind Kind, uint Status, bool MayStillRun = false)
    {
        public static NativeEnd NotStarted(uint status) => new(NativeEndKind.NotStarted, status);
        public static NativeEnd Finished(uint status) => new(NativeEndKind.Finished, status);
        public static NativeEnd Lost(bool mayStillRun) => new(NativeEndKind.Unknown, 0, mayStillRun);
    }
}

/// <summary>What Windows reports about a running operation.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct VirtualDiskProgress
{
    public uint OperationStatus;
    public ulong CurrentValue, CompletionValue;
}

/// <summary>
/// The calls to Windows that one compaction makes. <see cref="NativeVirtualDisk"/> makes them for real. A test stands in for
/// it, so that the order of the calls and the memory that they hand out can be proven without a disk.
/// </summary>
internal interface IVirtualDiskNative
{
    /// <summary>Opens the disk for its metadata and for compaction, without attaching it. Returns 0 or the Windows error.</summary>
    uint Open(string path, out IntPtr disk);

    /// <summary>
    /// Asks Windows to compact the disk. A call that leaves the operation pending returns ERROR_IO_PENDING and the operation.
    /// Anything else is the final status of a call that ended at once, with no operation to wait for.
    /// </summary>
    uint Start(IntPtr disk, out IVirtualDiskOperation? operation);

    void Close(IntPtr disk);
}

/// <summary>One compaction that Windows runs. Its memory belongs to Windows until the operation has ended.</summary>
internal interface IVirtualDiskOperation
{
    /// <summary>Returns 0 or the Windows error. After an error, the progress is undefined.</summary>
    uint Progress(out VirtualDiskProgress progress);

    /// <summary>Asks Windows to end the operation. It ends on its own and reports its status.</summary>
    void Cancel();

    /// <summary>Waits for the operation itself. Returns true only when it ended within the time.</summary>
    bool WaitForEnd(TimeSpan timeout);

    /// <summary>Frees the memory and the event of the operation. Only an operation that ended may be released.</summary>
    void Release();
}

[SupportedOSPlatform("windows")]
internal sealed class NativeVirtualDisk : IVirtualDiskNative
{
    private const uint getInfo = 0x00080000, metaOps = 0x00200000;
    private const uint vhdxDevice = 3;
    private const uint errorIoPending = 997;

    // OPEN_VIRTUAL_DISK_FLAG_SUPPORT_ENCRYPTED_FILES lets Windows open a disk that lies in an EFS-encrypted folder.
    private const uint supportEncryptedFiles = 0x00000800;

    // Windows 11 23H2 (build 22631) and later take the flag. Older builds reject it even for a disk that isn't encrypted, and
    // WSL passes it under the same condition.
    private const int firstBuildWithEncryptedFiles = 22631;

    private static readonly Guid microsoftVendor = new("EC984AEC-A0F9-47e9-901F-71415A66345B");

    // Operations that were handed over and not released. One that Windows may still write to stays reachable here, so the
    // garbage collector can't close its event handle while Windows might still signal it.
    private static readonly List<NativeOperation> unreleased = [];

    internal static uint OpenFlags(int windowsBuild) =>
        windowsBuild >= firstBuildWithEncryptedFiles ? supportEncryptedFiles : 0;

    public uint Open(string path, out IntPtr disk)
    {
        var type = new VirtualStorageType { DeviceId = vhdxDevice, VendorId = microsoftVendor };
        return OpenVirtualDisk(ref type, path, getInfo | metaOps, OpenFlags(Environment.OSVersion.Version.Build),
            IntPtr.Zero, out disk);
    }

    public uint Start(IntPtr disk, out IVirtualDiskOperation? operation)
    {
        operation = null;
        var finished = new ManualResetEvent(false);
        var overlapped = IntPtr.Zero;
        var handedOver = false;
        try
        {
            overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            Marshal.StructureToPtr(
                new NativeOverlapped { EventHandle = finished.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);
            var started = CompactVirtualDisk(disk, 0, IntPtr.Zero, overlapped);
            if (started == errorIoPending)
            {
                var pending = new NativeOperation(disk, overlapped, finished);
                lock (unreleased)
                    unreleased.Add(pending);
                operation = pending;
                handedOver = true;
            }
            return started;
        }
        finally
        {
            // A call that didn't leave an operation pending has nothing that Windows could write to later.
            if (!handedOver)
            {
                finished.Dispose();
                if (overlapped != IntPtr.Zero)
                    Marshal.FreeHGlobal(overlapped);
            }
        }
    }

    public void Close(IntPtr disk) => CloseHandle(disk);

    private sealed class NativeOperation(IntPtr disk, IntPtr overlapped, ManualResetEvent finished) : IVirtualDiskOperation
    {
        public uint Progress(out VirtualDiskProgress progress) =>
            GetVirtualDiskOperationProgress(disk, overlapped, out progress);

        public void Cancel()
        {
            try { CancelIoEx(disk, overlapped); }
            catch (Exception) { /* The operation ends on its own and reports its status. */ }
        }

        public bool WaitForEnd(TimeSpan timeout)
        {
            try { return finished.WaitOne(timeout); }
            catch (Exception) { return false; }
        }

        public void Release()
        {
            lock (unreleased)
                unreleased.Remove(this);
            finished.Dispose();
            Marshal.FreeHGlobal(overlapped);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VirtualStorageType
    {
        public uint DeviceId;
        public Guid VendorId;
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
