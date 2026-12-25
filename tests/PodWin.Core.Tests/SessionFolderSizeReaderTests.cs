using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PodWin.Core.Tests;

// Every test works inside its own temporary folder. None of them opens a virtual disk or starts anything.
[SupportedOSPlatform("windows")]
public sealed class SessionFolderSizeReaderTests : IDisposable
{
    private static readonly string[] layout = ["owner-v2.json", @"storage\storage.vhdx", @"storage\swap.vhdx"];
    private static readonly string[] recordAndDisk = ["owner-v2.json", @"storage\storage.vhdx"];
    private readonly string workspace = Path.Combine(
        Path.GetTempPath(), "podwin-sizes-" + Guid.NewGuid().ToString("N")[..16]);

    public SessionFolderSizeReaderTests() => Directory.CreateDirectory(workspace);

    public void Dispose() => StorageTestSupport.DeleteTree(workspace);

    private string NewSession(int diskBytes = 5000, int swapBytes = 0, bool record = true)
    {
        var root = Path.Combine(workspace, "PodWin.Sessions.Store");
        Directory.CreateDirectory(Path.Combine(root, "storage"));
        if (record)
            File.WriteAllText(Path.Combine(root, "owner-v2.json"), "{}");
        if (diskBytes > 0)
            File.WriteAllBytes(Path.Combine(root, "storage", "storage.vhdx"), new byte[diskBytes]);
        if (swapBytes > 0)
            File.WriteAllBytes(Path.Combine(root, "storage", "swap.vhdx"), new byte[swapBytes]);
        return root;
    }

    [Fact]
    public void SumsTheSizeOnDiskOfEveryFileSoThatSwapAndTheRecordCount()
    {
        var root = NewSession(diskBytes: 300_000, swapBytes: 70_000);
        var files = layout.Select(name => Path.Combine(root, name)).ToArray();

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Measured, item.State);
        Assert.Equal(StorageItemKind.Session, item.Kind);
        Assert.Null(item.SandboxId);
        Assert.Equal(files.Sum(StorageTestSupport.Allocation), item.AllocatedBytes);
        Assert.True(item.AllocatedBytes > 300_000 + 70_000);
        Assert.Equal(files.Max(StorageTestSupport.LastWrite), item.LastUsed);
        Assert.Null(item.MaximumBytes);
    }

    [Fact]
    public void ReadsTheSizeOnDiskAndNotTheLengthOfASparseFile()
    {
        var root = NewSession(diskBytes: 0);
        var disk = Path.Combine(root, "storage", "storage.vhdx");
        using (var stream = new FileStream(disk, FileMode.Create, FileAccess.ReadWrite))
        {
            if (!StorageTestSupport.TrySetSparse(stream.SafeFileHandle))
                return;
            stream.SetLength(32L * 1024 * 1024);
        }
        var logicalLength = new FileInfo(disk).Length;
        Assert.Equal(32L * 1024 * 1024, logicalLength);

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Measured, item.State);
        Assert.Equal(recordAndDisk
            .Sum(name => StorageTestSupport.Allocation(Path.Combine(root, name))), item.AllocatedBytes);
        Assert.True(item.AllocatedBytes < logicalLength / 4, $"Measured {item.AllocatedBytes} for a sparse file of {logicalLength}.");
    }

    [Fact]
    public void AFolderThatDoesNotExistIsNotPresentAndNothingIsCreated()
    {
        var root = Path.Combine(workspace, "PodWin.Sessions.Store");

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.NotPresent, item.State);
        Assert.Null(item.AllocatedBytes);
        Assert.False(item.HasSize);
        Assert.False(Directory.Exists(root));
        Assert.Empty(Directory.EnumerateFileSystemEntries(workspace));
    }

    [Fact]
    public void AnUnavailableStorageRootIsNamedAndReadsNothing()
    {
        var item = new SessionFolderSizeReader("").MeasureSession(default);

        Assert.Equal(StorageItemState.Unavailable, item.State);
        Assert.Null(item.AllocatedBytes);
    }

    [Theory]
    [InlineData("root")]
    [InlineData("storage")]
    [InlineData("disk")]
    [InlineData("ancestor")]
    public void ALinkIsNeverFollowedAndItsTargetIsNeverCounted(string where)
    {
        var target = Path.Combine(workspace, "target");
        Directory.CreateDirectory(Path.Combine(target, "storage"));
        File.WriteAllText(Path.Combine(target, "owner-v2.json"), "{}");
        File.WriteAllBytes(Path.Combine(target, "storage", "storage.vhdx"), new byte[1_000_000]);
        string root;
        IReadOnlyList<string> ancestors = [];
        switch (where)
        {
            case "root":
                root = Path.Combine(workspace, "PodWin.Sessions.Store");
                PrivateSessionStorageTests.CreateJunction(root, target);
                break;
            case "storage":
                root = NewSession(diskBytes: 0);
                Directory.Delete(Path.Combine(root, "storage"));
                PrivateSessionStorageTests.CreateJunction(Path.Combine(root, "storage"), Path.Combine(target, "storage"));
                break;
            case "disk":
                root = NewSession(diskBytes: 0);
                var linkedDisk = Path.Combine(root, "storage", "storage.vhdx");
                if (!StorageTestSupport.TryCreateSymlink(linkedDisk, Path.Combine(target, "storage", "storage.vhdx")))
                    return;
                break;
            default:
                var privateStore = Path.Combine(workspace, ".podwin");
                PrivateSessionStorageTests.CreateJunction(privateStore, target);
                root = Path.Combine(privateStore, "PodWin.Sessions.Store");
                Directory.CreateDirectory(Path.Combine(target, "PodWin.Sessions.Store"));
                ancestors = [privateStore];
                break;
        }

        var item = new SessionFolderSizeReader(root, ancestors).MeasureSession(default);

        Assert.Equal(StorageItemState.Unverifiable, item.State);
        Assert.Equal(RetainedSandboxStorageIssue.Link, item.Issue);
        Assert.Null(item.AllocatedBytes);
        Assert.False(item.HasSize);
    }

    [Fact]
    public void AHardLinkedDiskIsRefusedBecauseItsBytesAreNotOnlyPodWins()
    {
        var root = NewSession();
        var other = Path.Combine(workspace, "other.vhdx");
        Assert.True(StorageTestSupport.CreateHardLink(other, Path.Combine(root, "storage", "storage.vhdx")));

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Unverifiable, item.State);
        Assert.Equal(RetainedSandboxStorageIssue.Link, item.Issue);
    }

    [Theory]
    [InlineData("root-file", RetainedSandboxStorageIssue.UnexpectedContent)]

    [InlineData("no-record", RetainedSandboxStorageIssue.OwnershipRecord)]
    [InlineData("root-is-file", RetainedSandboxStorageIssue.UnexpectedContent)]
    public void SomethingThatPodWinDidNotCreateIsNamedAndNotCounted(string kind, RetainedSandboxStorageIssue issue)
    {
        var root = kind == "no-record" ? NewSession(record: false) : NewSession();
        switch (kind)
        {
            case "root-file":
                File.WriteAllText(Path.Combine(root, "notes.txt"), "mine");
                break;

            case "root-is-file":
                StorageTestSupport.DeleteTree(root);
                File.WriteAllText(root, "not a folder");
                break;
        }

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Unverifiable, item.State);
        Assert.Equal(issue, item.Issue);
        Assert.Null(item.AllocatedBytes);
    }

    // The disks of VHD volumes are files of their own in the storage folder, and they can be the largest part of a session.
    [Fact]
    public void TheDisksOfVolumesAndEverythingElseInTheStorageCount()
    {
        var root = NewSession(diskBytes: 50_000);
        var volumes = Path.Combine(root, "storage", "volumes");
        Directory.CreateDirectory(volumes);
        Assert.Equal(StorageItemState.Measured, new SessionFolderSizeReader(root).MeasureSession(default).State);
        File.WriteAllBytes(Path.Combine(volumes, "data.vhdx"), new byte[400_000]);
        File.WriteAllBytes(Path.Combine(volumes, "more.vhdx"), new byte[200_000]);
        File.WriteAllBytes(Path.Combine(root, "storage", "later.bin"), new byte[100_000]);

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Measured, item.State);
        Assert.Equal(
            Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(StorageTestSupport.Allocation), item.AllocatedBytes);
        Assert.True(item.AllocatedBytes > 750_000);
    }

    [Theory]
    [InlineData("volumes")]
    [InlineData(@"volumes\data.vhdx")]
    public void ALinkBelowTheStorageIsNotFollowed(string name)
    {
        var root = NewSession();
        var target = Path.Combine(workspace, "elsewhere");
        Directory.CreateDirectory(target);
        File.WriteAllBytes(Path.Combine(target, "large.bin"), new byte[1_000_000]);
        var link = Path.Combine(root, "storage", name);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        PrivateSessionStorageTests.CreateJunction(link, target);

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Unverifiable, item.State);
        Assert.Equal(RetainedSandboxStorageIssue.Link, item.Issue);
        Assert.Null(item.AllocatedBytes);
    }

    [Fact]
    public void ADiskThatARunningSessionHoldsExclusivelyIsStillMeasured()
    {
        var root = NewSession(diskBytes: 123_456, swapBytes: 4_096);
        var disk = Path.Combine(root, "storage", "storage.vhdx");
        var swap = Path.Combine(root, "storage", "swap.vhdx");
        using var heldDisk = new FileStream(disk, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var heldSwap = new FileStream(swap, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Measured, item.State);
        Assert.True(item.AllocatedBytes >= 123_456 + 4_096);
        Assert.Throws<IOException>(() => File.OpenRead(disk));
    }

    [Fact]
    public void AnEmptyPrivateRootIsMeasuredAsNothingStored()
    {
        var root = Path.Combine(workspace, "PodWin.Sessions.Store");
        Directory.CreateDirectory(root);

        var item = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(StorageItemState.Measured, item.State);
        Assert.Equal(0, item.AllocatedBytes);
        Assert.Null(item.LastUsed);
    }

    [Fact]
    public void AFolderThatCannotBeListedIsUnreadableWithItsErrorNotZero()
    {
        var root = NewSession();
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        var info = new DirectoryInfo(root);
        var security = info.GetAccessControl();
        var deny = new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny);
        security.AddAccessRule(deny);
        info.SetAccessControl(security);
        try
        {
            var item = new SessionFolderSizeReader(root).MeasureSession(default);

            Assert.Equal(StorageItemState.Unreadable, item.State);
            Assert.Equal(unchecked((int)0x80070005), item.ErrorCode);
            Assert.Null(item.AllocatedBytes);
        }
        finally
        {
            security = info.GetAccessControl();
            security.RemoveAccessRule(deny);
            info.SetAccessControl(security);
        }
    }

    [Fact]
    public void ACanceledReadThrowsInsteadOfReportingASize()
    {
        var root = NewSession();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        Assert.Throws<OperationCanceledException>(() => new SessionFolderSizeReader(root).MeasureSession(canceled.Token));
    }

    [Fact]
    public void ReadingChangesNothingInTheFolder()
    {
        var root = NewSession(swapBytes: 2048);
        var before = StorageTestSupport.Snapshot(root);

        _ = new SessionFolderSizeReader(root).MeasureSession(default);

        Assert.Equal(before, StorageTestSupport.Snapshot(root));
    }
}

// The helpers read the real file system on their own, so a test never trusts the code that it checks.
[SupportedOSPlatform("windows")]
internal static class StorageTestSupport
{
    public static long Allocation(string path)
    {
        using var handle = OpenAttributes(path);
        Assert.True(GetFileInformationByHandleEx(handle, 1, out Standard info, Marshal.SizeOf<Standard>()),
            $"Allocation read failed: {Marshal.GetLastWin32Error()}");
        return info.Allocation;
    }

    public static DateTimeOffset LastWrite(string path) =>
        new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);

    public static string[] Snapshot(string root) =>
        [.. new[] { root }.Concat(Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => string.Join("|", path, File.GetAttributes(path),
                Directory.Exists(path) ? 0 : Allocation(path), File.GetLastWriteTimeUtc(path).Ticks))];

    public static bool TrySetSparse(SafeFileHandle handle) =>
        DeviceIoControl(handle, 0x900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);

    public static bool TryCreateSymlink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                  or PlatformNotSupportedException)
        {
            Console.WriteLine($"SKIPPED symlink fixture (no privilege): {exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }

    public static bool CreateHardLink(string newName, string existingName) =>
        CreateHardLinkW(newName, existingName, IntPtr.Zero);

    public static void DeleteTree(string path)
    {
        if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return;
        }
        if (!Directory.Exists(path))
            return;
        foreach (var child in Directory.EnumerateFileSystemEntries(path))
        {
            var attributes = File.GetAttributes(child);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0)
                    Directory.Delete(child);
                else
                    File.Delete(child);
            }
            else if ((attributes & FileAttributes.Directory) != 0)
                DeleteTree(child);
            else
            {
                File.SetAttributes(child, FileAttributes.Normal);
                File.Delete(child);
            }
        }
        Directory.Delete(path);
    }

    private static SafeFileHandle OpenAttributes(string path)
    {
        var handle = CreateFileW(path, 0x80, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open,
            0x02200000, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Standard
    {
        public long Allocation, EndOfFile;
        public uint Links;
        public byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
        IntPtr attributes, FileMode disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out Standard info, int bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr input, int inputSize,
        IntPtr output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newName, string existingName, IntPtr security);
}
