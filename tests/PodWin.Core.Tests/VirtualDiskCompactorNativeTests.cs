using System.ComponentModel;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.Tests;

// The compaction call with Windows replaced by a script: no virtual disk is opened, so the order of the calls and the memory
// that Windows may still write to can be proven. Windows documents that the memory of an operation must not be freed before
// the operation has ended, so each test names what happens to it. The "disk" is an ordinary file in a temporary folder.
[SupportedOSPlatform("windows")]
public sealed class VirtualDiskCompactorNativeTests : IDisposable
{
    private static readonly TimeSpan endWait = TimeSpan.FromSeconds(7);
    private readonly string workspace = Path.Combine(
        Path.GetTempPath(), "podwin-compaction-native-" + Guid.NewGuid().ToString("N")[..16]);
    private readonly List<SafeFileHandle> kept = [];

    public VirtualDiskCompactorNativeTests() => Directory.CreateDirectory(workspace);

    public void Dispose()
    {
        foreach (var file in kept)
            file.Dispose();
        StorageTestSupport.DeleteTree(workspace);
    }

    // ----- the progress can't be read -----

    [Fact]
    public async Task AProgressThatCannotBeReadCancelsTheOperationWaitsForItAndOnlyThenFreesWhatWindowsMayWriteTo()
    {
        var native = new FakeNative(Running(10), Unreadable());
        var disk = Review(CreateFile());
        List<int> percent = [];

        var result = await Compactor(native).CompactAsync(disk, new Collecting(percent), default);

        // Not a failure with sizes: PodWin can't tell how the compaction ended, and it says nothing else.
        Assert.Equal(VirtualDiskCompactionOutcome.Unknown, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.None, result.Refusal);
        Assert.Null(result.ErrorCode);
        Assert.Equal(result.BytesBefore, result.BytesAfter);
        Assert.Equal([10], percent);
        // Windows is asked to end the operation and waited for. The block and the disk are let go of after that and not before.
        Assert.Equal(
            ["open", "start", "progress", "wait:poll", "progress", "cancel", "wait:end", "release", "close"], native.Calls);
        // The operation ended, so nothing has to stay open, and the file is free again.
        Assert.Empty(kept);
        using (new FileStream(disk.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }
    }

    [Fact]
    public async Task IfTheOperationDoesNotEndNothingIsFreedAndTheFileStaysOpenSoNothingCanChangeItMeanwhile()
    {
        var native = new FakeNative(Unreadable()) { WaitEnds = false };
        var path = CreateFile();
        var disk = Review(path);

        var result = await Compactor(native).CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Unknown, result.Outcome);
        Assert.Equal(result.BytesBefore, result.BytesAfter);
        // The block, the event and the disk handle stay as they are, because Windows may still write to them.
        Assert.Equal(["open", "start", "progress", "cancel", "wait:end"], native.Calls);
        // The file that Windows may still work on stays open and protected until PodWin closes: it can't be deleted or replaced.
        var file = Assert.Single(kept);
        Assert.False(file.IsClosed);
        Assert.Throws<IOException>(() => File.Delete(path));
        Assert.Throws<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None));
    }

    [Fact]
    public async Task AnUnexpectedFailureWhileTheOperationRunsFreesNothingThatWindowsMayStillWriteTo()
    {
        var native = new FakeNative(Running(10), Running(20), Done());
        var disk = Review(CreateFile());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Compactor(native).CompactAsync(disk, new Throwing(), default));

        Assert.Equal(["open", "start", "progress"], native.Calls);
    }

    // ----- the ways that a compaction ends in the ordinary way -----

    [Fact]
    public async Task ACompactionThatFinishesFreesItsMemoryOnlyAfterWindowsReportedTheFinalStatus()
    {
        var native = new FakeNative(Running(10), Running(60), Done());
        var disk = Review(CreateFile());
        List<int> percent = [];

        var result = await Compactor(native).CompactAsync(disk, new Collecting(percent), default);

        Assert.Equal(VirtualDiskCompactionOutcome.Completed, result.Outcome);
        Assert.Null(result.ErrorCode);
        Assert.Equal([10, 60], percent);
        Assert.Equal(
            ["open", "start", "progress", "wait:poll", "progress", "wait:poll", "progress", "release", "close"], native.Calls);
        Assert.Empty(kept);
    }

    [Fact]
    public async Task ACallThatEndsAtOnceHasNothingToWaitForAndGivesItsStatus()
    {
        var finished = new FakeNative { StartStatus = 0 };
        var failed = new FakeNative { StartStatus = 87 };
        var disk = Review(CreateFile());

        var completed = await Compactor(finished).CompactAsync(disk, null, default);
        var refused = await Compactor(failed).CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Completed, completed.Outcome);
        Assert.Equal(["open", "start", "close"], finished.Calls);
        Assert.Equal(VirtualDiskCompactionOutcome.Failed, refused.Outcome);
        Assert.Equal(unchecked((int)0x80070057), refused.ErrorCode);
        Assert.Equal(["open", "start", "close"], failed.Calls);
    }

    [Fact]
    public async Task ADiskThatWindowsCouldNotOpenIsNeverStartedAndHasNothingToClose()
    {
        var native = new FakeNative { OpenStatus = 87 };
        var disk = Review(CreateFile());

        var result = await Compactor(native).CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Failed, result.Outcome);
        Assert.Equal(unchecked((int)0x80070057), result.ErrorCode);
        Assert.Equal(["open"], native.Calls);
    }

    // Windows says 32 or 33 when something opened the disk after the exclusive check. Nothing was started, so the disk is in
    // use, and "Windows stopped compacting" would not be true.
    [Theory]
    [InlineData(32u, false)]
    [InlineData(33u, false)]
    [InlineData(32u, true)]
    [InlineData(33u, true)]
    public async Task ASharingOrLockViolationWhenWindowsOpensOrStartsTheDiskIsRefusedAsInUse(uint status, bool atStart)
    {
        var native = atStart ? new FakeNative { StartStatus = status } : new FakeNative { OpenStatus = status };
        var disk = Review(CreateFile());

        var result = await Compactor(native).CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.InUse, result.Refusal);
        Assert.Null(result.ErrorCode);
        Assert.Equal(result.BytesBefore, result.BytesAfter);
        string[] calls = atStart ? ["open", "start", "close"] : ["open"];
        Assert.Equal(calls, native.Calls);
    }

    // A Win32Exception always has E_FAIL as its HResult. The code of Windows is in NativeErrorCode, and that is the one to show.
    [Fact]
    public async Task AnExceptionIsReportedWithTheCodeOfWindowsAndNotWithTheEFailOfAWin32Exception()
    {
        var disk = Review(CreateFile());

        var windows = await Compactor(new FakeNative { OpenFailure = new Win32Exception(5) })
            .CompactAsync(disk, null, default);
        var io = await Compactor(new FakeNative { OpenFailure = new IOException("disk", unchecked((int)0x80070070)) })
            .CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Failed, windows.Outcome);
        Assert.Equal(unchecked((int)0x80070005), windows.ErrorCode);
        Assert.Equal(VirtualDiskCompactionOutcome.Failed, io.Outcome);
        Assert.Equal(unchecked((int)0x80070070), io.ErrorCode);
    }

    // A disk in an EFS-encrypted profile needs the flag. Builds before 23H2 reject it even for a disk that isn't encrypted.
    [Theory]
    [InlineData(22000, 0u)]
    [InlineData(22621, 0u)]
    [InlineData(22630, 0u)]
    [InlineData(22631, 0x800u)]
    [InlineData(26100, 0x800u)]
    public void TheFlagForEncryptedFilesIsPassedOnlyOnTheBuildsThatTakeIt(int build, uint expected) =>
        Assert.Equal(expected, NativeVirtualDisk.OpenFlags(build));

    // ----- the file that is opened is the file that was reviewed -----

    [Fact]
    public async Task AFileThatIsReplacedAfterTheExclusiveCheckIsRefusedAsChangedAndNothingIsStarted()
    {
        var native = new FakeNative(Done());
        var path = CreateFile();
        var disk = Review(path);
        var original = File.ReadAllBytes(path);
        var replacement = "Another file, created after the exclusive check."u8.ToArray();
        // The exclusive handle is closed here, so the person's own rights can still move the file and create another one.
        var compactor = new VirtualDiskCompactor(native, endWait, kept.Add, () =>
        {
            File.Move(path, path + ".reviewed");
            File.WriteAllBytes(path, replacement);
        });

        var result = await compactor.CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.Changed, result.Refusal);
        Assert.Empty(native.Calls);
        Assert.Empty(kept);
        // Neither file was touched, and the one that PodWin opened to pin is closed again.
        Assert.Equal(original, File.ReadAllBytes(path + ".reviewed"));
        Assert.Equal(replacement, File.ReadAllBytes(path));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }
    }

    // ----- canceling -----

    [Fact]
    public async Task ACancelAsksWindowsToEndTheOperationOnceAndAnErrorThatEndsItIsStillACancel()
    {
        // Windows ends a canceled operation with an error code of its own (995, operation aborted).
        var native = new FakeNative(Running(10), Done(995));
        using var cancel = new CancellationTokenSource();
        var disk = Review(CreateFile());

        var result = await Compactor(native).CompactAsync(disk, new Canceling(cancel), cancel.Token);

        Assert.Equal(VirtualDiskCompactionOutcome.Canceled, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.None, result.Refusal);
        Assert.Null(result.ErrorCode);
        Assert.Equal(["open", "start", "progress", "cancel", "wait:poll", "progress", "release", "close"], native.Calls);
    }

    [Fact]
    public async Task AnOperationThatFinishedWhileTheCancelArrivedIsReportedAsCompleted()
    {
        var native = new FakeNative(Running(10), Done());
        using var cancel = new CancellationTokenSource();
        var disk = Review(CreateFile());

        var result = await Compactor(native).CompactAsync(disk, new Canceling(cancel), cancel.Token);

        Assert.Equal(VirtualDiskCompactionOutcome.Completed, result.Outcome);
        Assert.Null(result.ErrorCode);
    }

    private VirtualDiskCompactor Compactor(FakeNative native) => new(native, endWait, kept.Add);

    private string CreateFile()
    {
        var path = Path.Combine(workspace, "synthetic-" + Guid.NewGuid().ToString("N")[..8] + ".vhdx");
        File.WriteAllBytes(path, new byte[64 * 1024]);
        return path;
    }

    // What the review would hold, read on its own with attribute-only opens.
    private static DiskCompactionDisk Review(string path)
    {
        using var handle = DiskFileProbe.Open(
            path, DiskFileProbe.ReadAttributes, FileShare.ReadWrite | FileShare.Delete, out var error);
        Assert.True(handle is not null, $"Open failed with {error}.");
        var state = DiskFileProbe.Describe(handle);
        return new(DiskCompactionTarget.ForSession, path, state.VolumeSerial, state.FileIndex, state.AllocatedBytes,
            state.LastWrite, "PodWin");
    }

    // What the fake answers to one read of the progress: the result of the read itself, and what Windows reports.
    private readonly record struct Answer(uint Read, uint Status, ulong Current, ulong Total);

    private static Answer Running(ulong percent) => new(0, 997, percent, 100);

    private static Answer Done(uint status = 0) => new(0, status, 100, 100);

    private static Answer Unreadable(uint error = 87) => new(error, 0, 0, 0);

    // Windows as a script. The answers come in order and the last one repeats. A poll never ends the wait, so the loop never
    // sleeps, and the wait after a cancel ends only when a test says so. Every call is recorded.
    private sealed class FakeNative(params Answer[] script) : IVirtualDiskNative
    {
        private readonly Queue<Answer> answers = new(script);

        public List<string> Calls { get; } = [];
        public uint OpenStatus { get; set; }
        public Exception? OpenFailure { get; set; }
        public uint StartStatus { get; set; } = 997;
        public bool WaitEnds { get; set; } = true;

        public uint Open(string path, out IntPtr disk)
        {
            Calls.Add("open");
            if (OpenFailure is not null)
                throw OpenFailure;
            disk = new IntPtr(1);
            return OpenStatus;
        }

        public uint Start(IntPtr disk, out IVirtualDiskOperation? operation)
        {
            Calls.Add("start");
            operation = StartStatus == 997 ? new Operation(this) : null;
            return StartStatus;
        }

        public void Close(IntPtr disk) => Calls.Add("close");

        private sealed class Operation(FakeNative native) : IVirtualDiskOperation
        {
            public uint Progress(out VirtualDiskProgress progress)
            {
                native.Calls.Add("progress");
                var answer = native.answers.Count > 1 ? native.answers.Dequeue() : native.answers.Peek();
                progress = new() { OperationStatus = answer.Status, CurrentValue = answer.Current, CompletionValue = answer.Total };
                return answer.Read;
            }

            public void Cancel() => native.Calls.Add("cancel");

            public bool WaitForEnd(TimeSpan timeout)
            {
                var afterCancel = timeout == endWait;
                native.Calls.Add(afterCancel ? "wait:end" : "wait:poll");
                return afterCancel && native.WaitEnds;
            }

            public void Release() => native.Calls.Add("release");
        }
    }

    private sealed class Collecting(List<int> seen) : IProgress<int>
    {
        public void Report(int value) => seen.Add(value);
    }

    // The person cancels while Windows works: the first progress that arrives cancels the token, on the thread that polls.
    private sealed class Canceling(CancellationTokenSource source) : IProgress<int>
    {
        public void Report(int value) => source.Cancel();
    }

    private sealed class Throwing : IProgress<int>
    {
        public void Report(int value) => throw new InvalidOperationException("synthetic");
    }
}
