using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Xunit.Abstractions;

namespace PodWin.Core.Tests;

// The tests of the real compaction call. Every test creates its own small dynamic VHDX in its own temporary folder with
// CreateVirtualDisk, and never attaches it. Nothing outside that folder is opened, changed or deleted. Creating, opening and
// compacting a disk need no administrator rights, so the name of the first case says whether this run was elevated.
[SupportedOSPlatform("windows")]
public sealed class VirtualDiskCompactorTests : IDisposable
{
    private const ulong diskBytes = 64UL * 1024 * 1024;
    private static readonly Guid microsoftVendor = new("EC984AEC-A0F9-47e9-901F-71415A66345B");
    private readonly ITestOutputHelper output;
    private readonly string workspace = Path.Combine(
        Path.GetTempPath(), "podwin-compaction-" + Guid.NewGuid().ToString("N")[..16]);

    public VirtualDiskCompactorTests(ITestOutputHelper output)
    {
        this.output = output;
        Directory.CreateDirectory(workspace);
    }

    public void Dispose() => StorageTestSupport.DeleteTree(workspace);

    public static TheoryData<string> ElevationStates => [CurrentElevation()];

    private static string CurrentElevation()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) ? "Elevated" : "NotElevated";
    }

    [Theory]
    [MemberData(nameof(ElevationStates))]
    public async Task CompactsASyntheticDynamicVhdxThatIsNeverAttachedAndItStillOpensRunAs(string elevation)
    {
        output.WriteLine($"This run was {elevation}.");
        var path = CreateDisk();
        var disk = DescribeForReview(path);
        var identity = (disk.VolumeSerial, disk.FileIndex);
        var percent = new List<int>();

        var first = await new VirtualDiskCompactor().CompactAsync(disk, new Collecting(percent), default);

        Assert.Equal(VirtualDiskCompactionOutcome.Completed, first.Outcome);
        Assert.Equal(DiskCompactionRefusal.None, first.Refusal);
        Assert.Null(first.ErrorCode);
        Assert.Equal(disk.AllocatedBytes, first.BytesBefore);
        Assert.True(first.BytesAfter <= first.BytesBefore, $"The disk grew from {first.BytesBefore} to {first.BytesAfter}.");
        Assert.All(percent, value => Assert.InRange(value, 0, 100));
        // Compaction never deletes data and never replaces the file: it is the same file, and Windows opens it as before.
        var after = DescribeForReview(path);
        Assert.Equal(identity, (after.VolumeSerial, after.FileIndex));
        var info = ReadSize(path);
        Assert.Equal(diskBytes, info.VirtualSize);
        Assert.Equal(1u << 20, info.BlockSize);
        Assert.Equal(first.BytesAfter, after.AllocatedBytes);

        // A compaction can be run again after any other one, which is what makes interrupting it safe.
        var second = await new VirtualDiskCompactor().CompactAsync(after, null, default);
        Assert.Equal(VirtualDiskCompactionOutcome.Completed, second.Outcome);
        Assert.Equal(diskBytes, ReadSize(path).VirtualSize);
    }

    [Fact]
    public async Task ADiskThatAnotherProgramHoldsIsRefusedAsInUseAndIsNotTouched()
    {
        var path = CreateDisk();
        var disk = DescribeForReview(path);
        var before = File.ReadAllBytes(path);
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = await new VirtualDiskCompactor().CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.InUse, result.Refusal);
        Assert.Equal(disk.AllocatedBytes, result.BytesBefore);
        Assert.Equal(disk.AllocatedBytes, result.BytesAfter);
        held.Dispose();
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    // The holders in the next two tests are the realistic ones: a backup tool, an indexer or a VM keeps the file open and lets
    // everybody else read, write and delete it. A holder that shares nothing is stopped by the pin as well. These are stopped
    // only by the exclusive open that asks for sharing nothing, so they prove that open.
    [Fact]
    public async Task ADiskThatAnotherProgramHasOpenAndSharesReadsWritesAndDeletesIsRefusedAsInUseAndIsNotTouched()
    {
        var path = CreateDisk();
        var disk = DescribeForReview(path);
        var before = File.ReadAllBytes(path);
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

        var result = await new VirtualDiskCompactor().CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.InUse, result.Refusal);
        Assert.Equal(disk.AllocatedBytes, result.BytesBefore);
        Assert.Equal(disk.AllocatedBytes, result.BytesAfter);
        held.Dispose();
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task ADiskThatAnotherProgramOnlyReadsAndSharesEverythingIsRefusedAsInUseAndIsNotTouched()
    {
        var path = CreateDisk();
        var disk = DescribeForReview(path);
        var before = File.ReadAllBytes(path);
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var result = await new VirtualDiskCompactor().CompactAsync(disk, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.InUse, result.Refusal);
        Assert.Equal(disk.AllocatedBytes, result.BytesBefore);
        Assert.Equal(disk.AllocatedBytes, result.BytesAfter);
        held.Dispose();
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task AFileThatIsNotTheReviewedOneIsRefusedAsChangedAndIsNotTouched()
    {
        var path = CreateDisk();
        var reviewed = DescribeForReview(path);
        var before = File.ReadAllBytes(path);

        var otherIndex = await new VirtualDiskCompactor().CompactAsync(reviewed with { FileIndex = reviewed.FileIndex + 1 }, null, default);
        var otherVolume = await new VirtualDiskCompactor().CompactAsync(reviewed with { VolumeSerial = reviewed.VolumeSerial + 1 }, null, default);

        Assert.Equal(DiskCompactionRefusal.Changed, otherIndex.Refusal);
        Assert.Equal(DiskCompactionRefusal.Changed, otherVolume.Refusal);
        Assert.Equal(VirtualDiskCompactionOutcome.Refused, otherIndex.Outcome);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task ADiskThatHasAnotherNameIsRefusedAsAnUnverifiableLinkAndIsNotTouched()
    {
        var path = CreateDisk();
        var reviewed = DescribeForReview(path);
        Assert.True(StorageTestSupport.CreateHardLink(Path.Combine(workspace, "second-name.vhdx"), path));
        var before = File.ReadAllBytes(path);

        var result = await new VirtualDiskCompactor().CompactAsync(reviewed, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.Unverifiable, result.Refusal);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task AFileThatIsNotAVirtualDiskFailsWithTheCodeOfWindowsAndItsBytesStayTheSame()
    {
        var path = Path.Combine(workspace, "not-a-disk.vhdx");
        File.WriteAllText(path, "This is text, not a virtual disk.");
        var reviewed = DescribeForReview(path);
        var before = File.ReadAllBytes(path);

        var result = await new VirtualDiskCompactor().CompactAsync(reviewed, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Failed, result.Outcome);
        Assert.NotNull(result.ErrorCode);
        Assert.NotEqual(0, result.ErrorCode);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task ADiskThatIsNotThereIsRefusedAsNotFound()
    {
        var path = CreateDisk();
        var reviewed = DescribeForReview(path);
        File.Delete(path);

        var result = await new VirtualDiskCompactor().CompactAsync(reviewed, null, default);

        Assert.Equal(VirtualDiskCompactionOutcome.Refused, result.Outcome);
        Assert.Equal(DiskCompactionRefusal.NotFound, result.Refusal);
    }

    [Fact]
    public async Task ACanceledTokenEndsBeforeAnythingIsOpened()
    {
        var path = CreateDisk();
        var reviewed = DescribeForReview(path);
        // Nobody could open this disk now. A compaction that tried would say that it is in use, so that it says canceled
        // proves that it never tried.
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        var result = await new VirtualDiskCompactor().CompactAsync(reviewed, null, cancel.Token);

        Assert.Equal(VirtualDiskCompactionOutcome.Canceled, result.Outcome);
        Assert.Equal(reviewed.AllocatedBytes, result.BytesBefore);
        Assert.Equal(reviewed.AllocatedBytes, result.BytesAfter);
    }

    private string CreateDisk(string name = "synthetic.vhdx")
    {
        var path = Path.Combine(workspace, name);
        var type = new StorageType { DeviceId = 3, VendorId = microsoftVendor };
        var parameters = new CreateParameters { Version = 1, MaximumSize = diskBytes, BlockSizeInBytes = 1 << 20 };
        var error = CreateVirtualDisk(ref type, path, 0x00100000, IntPtr.Zero, 0, 0, ref parameters, IntPtr.Zero,
            out var handle);
        Assert.True(error == 0, $"CreateVirtualDisk failed with {error}.");
        CloseHandle(handle);
        Assert.Contains(workspace, path, StringComparison.OrdinalIgnoreCase);
        return path;
    }

    // What the review would hold, read here on its own with attribute-only opens.
    private static DiskCompactionDisk DescribeForReview(string path)
    {
        using var handle = DiskFileProbe.Open(
            path, DiskFileProbe.ReadAttributes, FileShare.ReadWrite | FileShare.Delete, out var error);
        Assert.True(handle is not null, $"Open failed with {error}.");
        var state = DiskFileProbe.Describe(handle);
        return new(DiskCompactionTarget.ForSession, path, state.VolumeSerial, state.FileIndex, state.AllocatedBytes,
            state.LastWrite, "PodWin");
    }

    private static (ulong VirtualSize, ulong PhysicalSize, uint BlockSize) ReadSize(string path)
    {
        var type = new StorageType { DeviceId = 3, VendorId = microsoftVendor };
        var opened = OpenVirtualDisk(ref type, path, 0x00080000, 0, IntPtr.Zero, out var handle);
        Assert.True(opened == 0, $"The disk did not open again: {opened}.");
        var buffer = Marshal.AllocHGlobal(256);
        try
        {
            Marshal.WriteInt32(buffer, 0, 1);
            var size = 256u;
            var read = GetVirtualDiskInformation(handle, ref size, buffer, IntPtr.Zero);
            Assert.True(read == 0, $"The disk did not describe itself: {read}.");
            return ((ulong)Marshal.ReadInt64(buffer, 8), (ulong)Marshal.ReadInt64(buffer, 16),
                (uint)Marshal.ReadInt32(buffer, 24));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(handle);
        }
    }

    private sealed class Collecting(List<int> seen) : IProgress<int>
    {
        public void Report(int value) => seen.Add(value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StorageType
    {
        public uint DeviceId;
        public Guid VendorId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct CreateParameters
    {
        [FieldOffset(0)] public int Version;
        [FieldOffset(8)] public Guid UniqueId;
        [FieldOffset(24)] public ulong MaximumSize;
        [FieldOffset(32)] public uint BlockSizeInBytes;
        [FieldOffset(36)] public uint SectorSizeInBytes;
        [FieldOffset(40)] public IntPtr ParentPath;
        [FieldOffset(48)] public IntPtr SourcePath;
    }

    [DllImport("virtdisk.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint CreateVirtualDisk(
        ref StorageType storageType, string path, uint access, IntPtr securityDescriptor, uint flags,
        uint providerSpecificFlags, ref CreateParameters parameters, IntPtr overlapped, out IntPtr handle);

    [DllImport("virtdisk.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint OpenVirtualDisk(
        ref StorageType storageType, string path, uint access, uint flags, IntPtr parameters, out IntPtr handle);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    private static extern uint GetVirtualDiskInformation(
        IntPtr handle, ref uint size, IntPtr information, IntPtr sizeUsed);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
