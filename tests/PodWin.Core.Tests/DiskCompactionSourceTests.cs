using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PodWin.Core.Tests;

// Every test works inside its own temporary folder. A plain file stands in for the disk: the source only reads attributes and
// never opens a virtual disk.
[SupportedOSPlatform("windows")]
public sealed class DiskCompactionSourceTests : IDisposable
{
    private readonly string workspace = Path.Combine(
        Path.GetTempPath(), "podwin-compaction-source-" + Guid.NewGuid().ToString("N")[..16]);

    public DiskCompactionSourceTests() => Directory.CreateDirectory(workspace);

    public void Dispose() => StorageTestSupport.DeleteTree(workspace);

    private sealed class FakeSessionStorage : ISessionStorage
    {
        public SessionCreationRequest? Request { get; set; } = new("PodWin", 2, 2048);
        public RetainedSessionProbeResult Probe { get; set; } = RetainedSessionProbeResult.Reusable;
        public Exception? ReadFailure { get; set; }
        public int ProbeCalls { get; private set; }

        public ISessionStorageLease CreateNew(SessionCreationRequest request) => throw new NotSupportedException();
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) => throw new NotSupportedException();

        public SessionCreationRequest? ReadRetainedSessionRequest() =>
            ReadFailure is null ? Request : throw ReadFailure;

        public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request)
        {
            ProbeCalls++;
            return Probe;
        }
    }

    private string NewSession(int diskBytes = 50_000, string name = "PodWin.Sessions.Store")
    {
        var root = Path.Combine(workspace, name);
        Directory.CreateDirectory(Path.Combine(root, "storage"));
        File.WriteAllText(Path.Combine(root, "owner-v2.json"), "{}");
        if (diskBytes > 0)
            File.WriteAllBytes(DiskOf(root), new byte[diskBytes]);
        return root;
    }

    private static string DiskOf(string root) => Path.Combine(root, "storage", "storage.vhdx");

    [Fact]
    public void ASessionThatTheStorageProvesIsPodWinsIsDescribedWithTheIdentityOfItsDisk()
    {
        var root = NewSession();
        var other = Path.Combine(workspace, "other.vhdx");
        File.WriteAllBytes(other, new byte[1000]);
        var storage = new FakeSessionStorage();

        var found = new DiskCompactionSource(storage, root, "").FindSessionDisk(default);

        Assert.Equal(DiskCompactionRefusal.None, found.Refusal);
        var disk = found.Disk!;
        Assert.Equal(DiskCompactionTarget.ForSession, disk.Target);
        Assert.Equal(DiskOf(root), disk.Path);
        Assert.Equal("PodWin", disk.RegisteredName);
        Assert.Equal(StorageTestSupport.Allocation(DiskOf(root)), disk.AllocatedBytes);
        Assert.Equal(StorageTestSupport.LastWrite(DiskOf(root)), disk.LastUsed);
        var (volume, index) = Identity(DiskOf(root));
        Assert.Equal(volume, disk.VolumeSerial);
        Assert.Equal(index, disk.FileIndex);
        Assert.NotEqual(Identity(other).Index, disk.FileIndex);
        Assert.Equal(1, storage.ProbeCalls);
    }

    [Fact]
    public void ADiskThatAnotherProgramHoldsExclusivelyIsStillDescribedBecauseOnlyAttributesAreRead()
    {
        var root = NewSession();
        using var held = new FileStream(DiskOf(root), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var found = new DiskCompactionSource(new FakeSessionStorage(), root, "").FindSessionDisk(default);

        Assert.Equal(DiskCompactionRefusal.None, found.Refusal);
        Assert.NotNull(found.Disk);
    }

    [Theory]
    [InlineData(RetainedSessionProbeResult.None, DiskCompactionRefusal.NotFound)]
    [InlineData(RetainedSessionProbeResult.EmptyPrivateRoot, DiskCompactionRefusal.NoDisk)]
    [InlineData(RetainedSessionProbeResult.Unusable, DiskCompactionRefusal.Unverifiable)]
    [InlineData(RetainedSessionProbeResult.Unknown, DiskCompactionRefusal.InUse)]
    public void ASessionThatTheStorageDoesNotProveIsNotOffered(
        RetainedSessionProbeResult probe, DiskCompactionRefusal expected)
    {
        var root = NewSession();
        var before = StorageTestSupport.Snapshot(root);

        var found = new DiskCompactionSource(new FakeSessionStorage { Probe = probe }, root, "").FindSessionDisk(default);

        Assert.Equal(expected, found.Refusal);
        Assert.Null(found.Disk);
        Assert.Equal(before, StorageTestSupport.Snapshot(root));
    }

    [Fact]
    public void WithoutARetainedSessionOrAFolderThereIsNothingToOffer()
    {
        var root = NewSession();

        var none = new DiskCompactionSource(new FakeSessionStorage { Request = null }, root, "").FindSessionDisk(default);
        var unavailable = new DiskCompactionSource(new FakeSessionStorage(), "", "").FindSessionDisk(default);

        Assert.Equal(DiskCompactionRefusal.NotFound, none.Refusal);
        Assert.Equal(DiskCompactionRefusal.StorageUnavailable, unavailable.Refusal);
    }

    [Fact]
    public void AStorageThatCannotBeReadIsReportedWithItsCodeOrAsUnverifiable()
    {
        var root = NewSession();

        var invalid = new DiskCompactionSource(
            new FakeSessionStorage { ReadFailure = new IOException("The ownership record is not valid.") }, root, "")
            .FindSessionDisk(default);
        var denied = new DiskCompactionSource(
            new FakeSessionStorage { ReadFailure = new UnauthorizedAccessException("denied") }, root, "")
            .FindSessionDisk(default);
        // A Win32Exception always has E_FAIL as its HResult, and Windows' own code is the one to show.
        var windows = new DiskCompactionSource(
            new FakeSessionStorage { ReadFailure = new System.ComponentModel.Win32Exception(5) }, root, "")
            .FindSessionDisk(default);

        Assert.Equal(DiskCompactionRefusal.Unverifiable, invalid.Refusal);
        Assert.Equal(DiskCompactionRefusal.Unreadable, denied.Refusal);
        Assert.Equal(new UnauthorizedAccessException().HResult, denied.ErrorCode);
        Assert.Equal(DiskCompactionRefusal.Unreadable, windows.Refusal);
        Assert.Equal(unchecked((int)0x80070005), windows.ErrorCode);
    }

    [Fact]
    public void AMissingDiskAHardLinkAndAFolderInItsPlaceAreNeverOffered()
    {
        var missing = new DiskCompactionSource(new FakeSessionStorage(), NewSession(diskBytes: 0, "missing"), "")
            .FindSessionDisk(default);

        var linked = NewSession(name: "linked");
        Assert.True(StorageTestSupport.CreateHardLink(Path.Combine(workspace, "second-name.vhdx"), DiskOf(linked)));
        var hardLink = new DiskCompactionSource(new FakeSessionStorage(), linked, "").FindSessionDisk(default);

        var folder = NewSession(diskBytes: 0, "folder");
        Directory.CreateDirectory(DiskOf(folder));
        var directory = new DiskCompactionSource(new FakeSessionStorage(), folder, "").FindSessionDisk(default);

        Assert.Equal(DiskCompactionRefusal.NoDisk, missing.Refusal);
        Assert.Equal(DiskCompactionRefusal.Unverifiable, hardLink.Refusal);
        Assert.Equal(DiskCompactionRefusal.Unverifiable, directory.Refusal);
    }

    [Fact]
    public void ACanceledLookupEndsWithoutAnAnswer()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            new DiskCompactionSource(new FakeSessionStorage(), NewSession(), "").FindSessionDisk(cancel.Token));
    }

    [Fact]
    public void ASandboxDiskIsInItsOwnFolderUnderTheSandboxRootAndAnUnavailableRootHasNone()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        var path = new DiskCompactionSource(new FakeSessionStorage(), "", workspace).SandboxDiskPath(id);

        Assert.Equal(Path.Combine(workspace, "0f8fad5bd9cb469fa16570867728950e", "storage", "storage.vhdx"), path);
        Assert.Null(new DiskCompactionSource(new FakeSessionStorage(), "", "").SandboxDiskPath(id));
    }

    // Read on its own from the file system, so that the test never trusts the code that it checks.
    private static (uint Volume, ulong Index) Identity(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.True(GetFileInformationByHandle(stream.SafeFileHandle.DangerousGetHandle(), out var information),
            $"Identity read failed: {Marshal.GetLastWin32Error()}");
        return (information.Volume, ((ulong)information.IndexHigh << 32) | information.IndexLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(IntPtr handle, out FileInformation information);
}
