using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class RetainedSandboxStoreTests
{
    [Fact]
    public void RenameContentionDetailIsStrictAndNamesNoOwnerWhenDirectoryOnly()
    {
        var root = Path.Combine(Path.GetTempPath(), "podwin-retained-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var directoryHandle = OpenDirectoryWithoutDeleteSharing(root);
            var failure = Assert.Throws<IOException>(() =>
                FileContentionDiagnostics.MoveDirectoryWithContentionDetail(root, root + "-moved"));
            var detail = failure.Message;
            Assert.Contains("RetainedStoreRenameContention", detail, StringComparison.Ordinal);
            Assert.Contains(
                "RestartManagerOwners=none (directory handles are not reported by Restart Manager)",
                detail,
                StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ReadListsOnlyCanonicalGuidFoldersAndChangesNothing()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var ready = Guid.NewGuid();
        var pending = Guid.NewGuid();
        fixture.Create(ready, disk: true, swap: true);
        fixture.Create(pending);
        fixture.CreateIgnoredNames(ready);
        var before = Snapshot(fixture.Workspace);

        var entries = fixture.Store.Read(null, default);

        Assert.Equal(new[] { pending, ready }.OrderBy(item => item.ToString("N"), StringComparer.Ordinal),
            entries.Select(item => item.SandboxId).OrderBy(item => item.ToString("N"), StringComparer.Ordinal));
        Assert.All(entries, item => Assert.Equal(RetainedSandboxStorageState.Removable, item.State));
        var readyEntry = Assert.Single(entries, item => item.SandboxId == ready);
        var files = new[]
        {
            Path.Combine(fixture.Root(ready), "owner-v2.json"),
            Path.Combine(fixture.Root(ready), "storage", "storage.vhdx"),
            Path.Combine(fixture.Root(ready), "storage", "swap.vhdx")
        };
        Assert.Equal(files.Sum(Allocation), readyEntry.AllocatedBytes);
        Assert.Equal(files.Max(LastWrite), readyEntry.LastUsed);
        Assert.Equal(before, Snapshot(fixture.Workspace));
    }

    [Fact]
    public void LeasedStorageIsInUseUntilReleased()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        using (var lease = fixture.CreateLease(id, ready: false))
        {
            var inUse = Assert.Single(fixture.Store.Read(id, default));
            Assert.Equal(RetainedSandboxStorageState.InUse, inUse.State);
            var placeholder = Entry(id, "storage", "owner-v2.json", "");
            var refusal = Assert.Throws<RetainedSandboxStorageRefusedException>(
                () => fixture.Store.Acquire(placeholder));
            Assert.Equal(RetainedSandboxRemovalRefusal.InUse, refusal.Refusal);
        }

        var removable = Assert.Single(fixture.Store.Read(id, default));
        Assert.Equal(RetainedSandboxStorageState.Removable, removable.State);
        using var held = fixture.Store.Acquire(removable);
        Assert.Equal(RetainedSandboxRemovalOutcome.Removed, held.DeleteAndVerify().Outcome);

        var crashed = Guid.NewGuid();
        fixture.Create(crashed, disk: false);
        File.Delete(Path.Combine(fixture.Root(crashed), "owner-v2.json"));
        var missingRecord = Assert.Single(fixture.Store.Read(crashed, default));
        Assert.Equal(RetainedSandboxStorageState.Unverifiable, missingRecord.State);
        Assert.Equal(RetainedSandboxStorageIssue.OwnershipRecord, missingRecord.Issue);
    }

    [Fact]
    public void InnerObjectMissingBetweenEnumerationAndOpenIsUnreadableNotDropped()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, swap: true);
        var swap = Path.Combine(fixture.Root(id), "storage", "swap.vhdx");
        var raced = false;
        var store = fixture.StoreWithOpenHook(path =>
        {
            if (!raced && string.Equals(path, swap, StringComparison.Ordinal))
            {
                raced = true;
                File.Delete(path);
            }
        });

        var missing = Assert.Single(store.Read(id, default));

        Assert.True(raced);
        Assert.Equal(RetainedSandboxStorageState.Unreadable, missing.State);
        Assert.Equal(RetainedSandboxStorageIssue.None, missing.Issue);
        Assert.True(missing.ErrorCode == unchecked((int)0x80070002) ||
            missing.ErrorCode == unchecked((int)0x80070003));
        Assert.Empty(missing.Objects);
        Assert.True(Directory.Exists(fixture.Root(id)));
        Assert.True(File.Exists(Path.Combine(fixture.Root(id), "owner-v2.json")));
        Assert.Equal(RetainedSandboxStorageState.Removable,
            Assert.Single(fixture.Store.Read(id, default)).State);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void RemoveDeletesOnlyTheExactSandboxAndReportsMeasuredBytes(RuntimeChannel channel)
    {
        using var fixture = new Fixture(channel);
        var selected = Guid.NewGuid();
        var sibling = Guid.NewGuid();
        fixture.Create(selected, disk: true, swap: true);
        fixture.Create(sibling, disk: true);
        fixture.CreateOwnedSession();
        var siblingBefore = Snapshot(fixture.Root(sibling));
        var sessionBefore = Snapshot(fixture.Paths.SessionDirectory);
        var rootAcl = Acl(fixture.Paths.SandboxDirectory);
        var entry = Assert.Single(fixture.Store.Read(selected, default));
        var expected = entry.AllocatedBytes;

        using var held = fixture.Store.Acquire(entry);
        var result = held.DeleteAndVerify();

        Assert.Equal(RetainedSandboxRemovalOutcome.Removed, result.Outcome);
        Assert.Equal(expected, result.BytesRemoved);
        Assert.Equal(0, result.BytesRemaining);
        Assert.False(Directory.Exists(fixture.Root(selected)));
        Assert.Equal(siblingBefore, Snapshot(fixture.Root(sibling)));
        Assert.Equal(sessionBefore, Snapshot(fixture.Paths.SessionDirectory));
        Assert.Equal(rootAcl, Acl(fixture.Paths.SandboxDirectory));
        Assert.True(Directory.Exists(fixture.Paths.SandboxDirectory));
        if (channel == RuntimeChannel.Store)
            Assert.True(Directory.Exists(fixture.Paths.PrivateStoreDirectory));
    }

    [Theory]
    [InlineData("sandbox-root")]
    [InlineData("storage")]
    [InlineData("disk")]
    [InlineData("record")]
    [InlineData("file-symlink")]
    [InlineData("channel-root")]
    [InlineData("store-root")]
    public void ReparsePointsAreRefusedAndTargetsUntouched(string kind)
    {
        var channel = kind == "store-root" ? RuntimeChannel.Store : RuntimeChannel.Direct;
        using var fixture = new Fixture(channel);
        var id = Guid.NewGuid();
        var target = Path.Combine(fixture.Workspace, "target-" + kind);
        Directory.CreateDirectory(target);
        if (kind == "sandbox-root")
        {
            fixture.Create(Guid.NewGuid());
            PrivateSessionStorageTests.CreateJunction(fixture.Root(id), target);
        }
        else if (kind == "storage")
        {
            fixture.Create(id);
            Directory.Delete(Path.Combine(fixture.Root(id), "storage"));
            PrivateSessionStorageTests.CreateJunction(Path.Combine(fixture.Root(id), "storage"), target);
        }
        else if (kind is "disk" or "file-symlink")
        {
            fixture.Create(id);
            var disk = Path.Combine(fixture.Root(id), "storage", "storage.vhdx");
            if (kind == "disk")
                PrivateSessionStorageTests.CreateJunction(disk, target);
            else
            {
                var fileTarget = Path.Combine(target, "disk-target");
                File.WriteAllText(fileTarget, "unchanged");
                if (!TryCreateSymlink(disk, fileTarget)) return;
            }
        }
        else if (kind == "record")
        {
            fixture.Create(id);
            var record = Path.Combine(fixture.Root(id), "owner-v2.json");
            File.Delete(record);
            PrivateSessionStorageTests.CreateJunction(record, target);
        }
        else if (kind == "channel-root")
        {
            fixture.Create(id);
            Directory.Delete(fixture.Paths.SandboxDirectory, true);
            Directory.CreateDirectory(Path.Combine(target, id.ToString("N")));
            PrivateSessionStorageTests.CreateJunction(fixture.Paths.SandboxDirectory, target);
        }
        else
        {
            fixture.Create(id);
            Directory.Delete(fixture.Paths.PrivateStoreDirectory!, true);
            Directory.CreateDirectory(Path.Combine(target, "PodWin.Sandboxes.Store", id.ToString("N")));
            PrivateSessionStorageTests.CreateJunction(fixture.Paths.PrivateStoreDirectory!, target);
        }
        File.WriteAllText(Path.Combine(target, "sentinel"), "unchanged");
        var before = Snapshot(target);

        var entry = Assert.Single(fixture.Store.Read(id, default));
        Assert.Equal(RetainedSandboxStorageState.Unverifiable, entry.State);
        Assert.Equal(RetainedSandboxStorageIssue.Link, entry.Issue);
        var objects = kind switch
        {
            "disk" or "file-symlink" =>
                Entry(id, @"storage\storage.vhdx", "storage", "owner-v2.json", ""),
            "storage" or "record" => Entry(id, "storage", "owner-v2.json", ""),
            _ => Entry(id, "owner-v2.json", "")
        };
        AssertRefusal(() => fixture.Store.Acquire(objects));
        Assert.Equal(before, Snapshot(target));
    }

    [Theory]
    [InlineData("schema")]
    [InlineData("user")]
    [InlineData("channel")]
    [InlineData("name")]
    [InlineData("storage")]
    [InlineData("empty")]
    [InlineData("oversize")]
    [InlineData("stream")]
    [InlineData("state")]
    [InlineData("partial-identity")]
    [InlineData("replaced-disk")]
    [InlineData("extra-field")]
    [InlineData("missing-field")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("\"x\"")]
    [InlineData("true")]
    public void ForeignOrTamperedRecordsAreUnverifiable(string mutation)
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        var valid = Guid.NewGuid();
        fixture.Create(id, disk: mutation == "replaced-disk");
        fixture.Create(valid, disk: true);
        var record = Path.Combine(fixture.Root(id), "owner-v2.json");
        if (mutation is "[]" or "null" or "1" or "\"x\"" or "true")
            File.WriteAllText(record, mutation);
        else if (mutation is "empty" or "oversize")
            File.WriteAllBytes(record, new byte[mutation == "empty" ? 0 : 4097]);
        else if (mutation == "stream")
            File.WriteAllText(record + ":unexpected", "not-owned");
        else if (mutation == "replaced-disk")
        {
            var disk = Path.Combine(fixture.Root(id), "storage", "storage.vhdx");
            File.Delete(disk);
            PrivateSessionStorageTests.WriteRuntimeDisk(disk, [1, 2, 3, 4]);
        }
        else
            MutateRecord(record, mutation);

        var entries = fixture.Store.Read(null, default);
        Assert.Equal(2, entries.Length);
        var entry = Assert.Single(entries, item => item.SandboxId == id);
        Assert.Equal(RetainedSandboxStorageState.Removable,
            Assert.Single(entries, item => item.SandboxId == valid).State);

        Assert.Equal(RetainedSandboxStorageState.Unverifiable, entry.State);
        Assert.Equal(mutation == "stream"
            ? RetainedSandboxStorageIssue.UnexpectedContent
            : mutation == "replaced-disk"
                ? RetainedSandboxStorageIssue.DiskIdentity
                : RetainedSandboxStorageIssue.OwnershipRecord, entry.Issue);
        Assert.True(File.Exists(record));
    }

    [Theory]
    [InlineData("root-extra", RetainedSandboxStorageIssue.UnexpectedContent)]
    [InlineData("storage-extra", RetainedSandboxStorageIssue.UnexpectedContent)]
    [InlineData("hard-link", RetainedSandboxStorageIssue.Link)]
    [InlineData("read-only", RetainedSandboxStorageIssue.Permissions)]
    [InlineData("record-acl", RetainedSandboxStorageIssue.Permissions)]
    [InlineData("disk-acl", RetainedSandboxStorageIssue.Permissions)]
    [InlineData("root-acl", RetainedSandboxStorageIssue.Permissions)]
    [InlineData("storage-acl", RetainedSandboxStorageIssue.Permissions)]
    public void UnexpectedContentHardLinksReadOnlyAndAclAreRefused(
        string mutation, RetainedSandboxStorageIssue issue)
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true);
        var root = fixture.Root(id);
        var disk = Path.Combine(root, "storage", "storage.vhdx");
        var record = Path.Combine(root, "owner-v2.json");
        string extra = "";
        switch (mutation)
        {
            case "root-extra":
                extra = Path.Combine(root, "unexpected");
                File.WriteAllText(extra, "foreign");
                break;
            case "storage-extra":
                extra = Path.Combine(root, "storage", "unexpected");
                File.WriteAllText(extra, "foreign");
                break;
            case "hard-link":
                extra = Path.Combine(fixture.Workspace, "disk-link");
                Assert.True(CreateHardLink(extra, disk, IntPtr.Zero));
                break;
            case "read-only":
                File.SetAttributes(record, File.GetAttributes(record) | FileAttributes.ReadOnly);
                break;
            case "record-acl":
            case "disk-acl":
                AddBuiltinUsersRule(mutation == "record-acl" ? record : disk);
                break;
            case "root-acl":
                AddBuiltinUsersRule(root);
                break;
            case "storage-acl":
                AddBuiltinUsersRule(Path.Combine(root, "storage"));
                break;
        }

        var entry = Assert.Single(fixture.Store.Read(id, default));

        Assert.Equal(RetainedSandboxStorageState.Unverifiable, entry.State);
        Assert.Equal(issue, entry.Issue);
        Assert.True(File.Exists(record));
        Assert.True(File.Exists(disk));
        Assert.True(Directory.Exists(root));
        Assert.True(Directory.Exists(Path.Combine(root, "storage")));
        if (mutation.EndsWith("-acl", StringComparison.Ordinal) &&
            mutation is "root-acl" or "storage-acl")
        {
            AssertRefusal(() => fixture.Store.Acquire(
                Entry(id, @"storage\storage.vhdx", "storage", "owner-v2.json", "")));
            Assert.True(File.Exists(record));
            Assert.True(File.Exists(disk));
        }
        if (extra.Length != 0)
            Assert.True(File.Exists(extra));
    }

    [Theory]
    [InlineData("swap")]
    [InlineData("disk")]
    [InlineData("disk-time")]
    [InlineData("record")]
    [InlineData("path")]
    [InlineData("extra")]
    public void AcquireRefusesChangedIdentity(string mutation)
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var root = fixture.Root(id);
        var outside = Path.Combine(fixture.Workspace, "outside");
        File.WriteAllText(outside, "untouched");
        if (mutation == "swap")
        {
            var swap = Path.Combine(root, "storage", "swap.vhdx");
            File.Delete(swap);
            File.WriteAllBytes(swap, [1, 2, 3]);
        }
        else if (mutation is "disk" or "disk-time")
        {
            var disk = Path.Combine(root, "storage", "storage.vhdx");
            var originalLastWriteTimeUtc = File.GetLastWriteTimeUtc(disk);
            if (mutation == "disk")
            {
                using var stream = new FileStream(disk,
                    FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.Write(new byte[256 * 1024]);
            }
            else
            {
                var bytes = File.ReadAllBytes(disk);
                File.WriteAllBytes(disk, bytes);
            }
            if (mutation == "disk")
            {
                File.SetLastWriteTimeUtc(disk, originalLastWriteTimeUtc);
                Assert.Equal(originalLastWriteTimeUtc, File.GetLastWriteTimeUtc(disk));
            }
            else
            {
                File.SetLastWriteTimeUtc(disk, originalLastWriteTimeUtc.AddSeconds(-2));
            }
        }
        else if (mutation == "record")
        {
            var record = Path.Combine(root, "owner-v2.json");
            var bytes = File.ReadAllBytes(record);
            File.Delete(record);
            File.WriteAllBytes(record, bytes);
            MakePrivateFile(record);
        }
        else if (mutation == "path")
            entry = entry with
            {
                Objects = entry.Objects.Insert(0, new(@"..\outside", false, 0, 0, 0,
                    DateTimeOffset.UtcNow))
            };
        else
            entry = entry with { Objects = entry.Objects.Insert(0, entry.Objects[0]) };

        var refusal = Assert.Throws<RetainedSandboxStorageRefusedException>(
            () => fixture.Store.Acquire(entry));

        Assert.Equal(RetainedSandboxRemovalRefusal.Changed, refusal.Refusal);
        Assert.Equal("untouched", File.ReadAllText(outside));
    }

    [Fact]
    public void InterruptedRemovalResumes()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true);
        var disk = Path.Combine(fixture.Root(id), "storage", "storage.vhdx");
        File.Delete(disk);
        Directory.Delete(Path.Combine(fixture.Root(id), "storage"));

        var partial = Assert.Single(fixture.Store.Read(id, default));
        Assert.Equal(RetainedSandboxStorageState.PartiallyRemoved, partial.State);
        using var held = fixture.Store.Acquire(partial);
        var result = held.DeleteAndVerify();

        Assert.Equal(RetainedSandboxRemovalOutcome.Removed, result.Outcome);
        Assert.False(Directory.Exists(fixture.Root(id)));
    }

    [Fact]
    public void DeletionStopsAtFirstFailureWithHonestPartialBytes()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var diskBytes = entry.Objects.Where(item => !item.IsDirectory &&
            item.RelativePath.StartsWith(@"storage\", StringComparison.Ordinal))
            .Sum(item => item.AllocatedBytes);
        var recordBytes = entry.Objects.Single(item => item.RelativePath == "owner-v2.json").AllocatedBytes;
        using (var held = fixture.Store.Acquire(entry))
        {
            File.WriteAllText(Path.Combine(fixture.Root(id), "storage", "extra.bin"), "foreign");
            var result = held.DeleteAndVerify();
            Assert.Equal(RetainedSandboxRemovalOutcome.Incomplete, result.Outcome);
            Assert.Equal(diskBytes, result.BytesRemoved);
            Assert.Equal(recordBytes, result.BytesRemaining);
            Assert.Equal(unchecked((int)0x80070091), result.ErrorCode);
        }
        Assert.True(File.Exists(Path.Combine(fixture.Root(id), "owner-v2.json")));
        Assert.True(File.Exists(Path.Combine(fixture.Root(id), "storage", "extra.bin")));
        var read = Assert.Single(fixture.Store.Read(id, default));
        Assert.Equal(RetainedSandboxStorageState.Unverifiable, read.State);
        Assert.Equal(RetainedSandboxStorageIssue.UnexpectedContent, read.Issue);
    }

    [Fact]
    public void ExtraRootFileLeavesOnlyForeignContentAfterPlannedFilesAreRemoved()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        using var held = fixture.Store.Acquire(entry);
        File.WriteAllText(Path.Combine(fixture.Root(id), "extra.bin"), "foreign");

        var result = held.DeleteAndVerify();

        Assert.Equal(RetainedSandboxRemovalOutcome.Incomplete, result.Outcome);
        Assert.True(result.BytesRemoved > 0);
        Assert.Equal(0, result.BytesRemaining);
        Assert.Equal(["extra.bin"], Directory.GetFileSystemEntries(fixture.Root(id))
            .Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("owner-v2.json")]
    [InlineData(@"storage\storage.vhdx")]
    [InlineData(@"storage\swap.vhdx")]
    public void OpenerSharingReadsWritesAndDeletesRefusesInUse(string relativePath)
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var path = Path.Combine(fixture.Root(id), relativePath);
        using var opener = new FileStream(path, FileMode.Open, FileAccess.ReadWrite,
            FileShare.ReadWrite | FileShare.Delete);

        IRetainedSandboxRemovalLock? unexpectedlyAcquired = null;
        try
        {
            var refusal = Assert.Throws<RetainedSandboxStorageRefusedException>(
                () => unexpectedlyAcquired = fixture.Store.Acquire(entry));
            Assert.Equal(RetainedSandboxRemovalRefusal.InUse, refusal.Refusal);
            Assert.True(File.Exists(Path.Combine(fixture.Root(id), "owner-v2.json")));
            Assert.True(File.Exists(Path.Combine(fixture.Root(id), "storage", "storage.vhdx")));
        }
        finally
        {
            unexpectedlyAcquired?.Dispose();
        }
    }

    [Fact]
    public void AcquireExcludesDataOpensAndDirectoryRenamesUntilDisposed()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var root = fixture.Root(id);
        var storage = Path.Combine(root, "storage");
        var files = new[]
        {
            Path.Combine(root, "owner-v2.json"),
            Path.Combine(storage, "storage.vhdx"),
            Path.Combine(storage, "swap.vhdx")
        };
        using (fixture.Store.Acquire(entry))
        {
            foreach (var path in files)
                Assert.ThrowsAny<IOException>(() =>
                {
                    using var opened = new FileStream(path, FileMode.Open, FileAccess.ReadWrite,
                        FileShare.ReadWrite | FileShare.Delete);
                });
            Assert.ThrowsAny<IOException>(() => Directory.Move(storage, storage + "-moved"));
            Assert.ThrowsAny<IOException>(() => Directory.Move(root, root + "-moved"));
        }

        foreach (var path in files)
            using (var opened = new FileStream(path, FileMode.Open, FileAccess.ReadWrite,
                       FileShare.ReadWrite | FileShare.Delete))
                Assert.True(opened.CanRead);
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(storage, storage + "-moved");
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(storage + "-moved", storage);
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(root, root + "-moved");
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(root + "-moved", root);
    }

    [Fact]
    public void AcquireDirectoryShareModeBlocksRenameWithoutChildHandles()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var storage = Path.Combine(fixture.Root(id), "storage");
        Assert.Empty(Directory.EnumerateFileSystemEntries(storage));

        using (fixture.Store.Acquire(entry))
        {
            SafeFileHandle? deleteAccess = null;
            try
            {
                var exception = Assert.Throws<Win32Exception>(
                    () => deleteAccess = OpenDirectoryForDelete(storage));
                Assert.Equal(32, exception.NativeErrorCode);
            }
            finally
            {
                deleteAccess?.Dispose();
            }
            Assert.ThrowsAny<IOException>(() => Directory.Move(storage, storage + "-moved"));
        }

        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(storage, storage + "-moved");
    }

    [Fact]
    public void FailedAcquireReleasesAllHandles()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var changed = entry.Objects[0] with { FileIndex = entry.Objects[0].FileIndex + 1 };
        var stale = entry with { Objects = entry.Objects.SetItem(0, changed) };

        var refusal = Assert.Throws<RetainedSandboxStorageRefusedException>(
            () => fixture.Store.Acquire(stale));

        Assert.Equal(RetainedSandboxRemovalRefusal.Changed, refusal.Refusal);
        var root = fixture.Root(id);
        var storage = Path.Combine(root, "storage");
        foreach (var path in new[]
        {
            Path.Combine(storage, "swap.vhdx"),
            Path.Combine(storage, "storage.vhdx"),
            Path.Combine(root, "owner-v2.json")
        })
        {
            using var exclusive = new FileStream(
                path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.CanWrite);
        }
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(storage, storage + "-probe");
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(storage + "-probe", storage);
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(root, root + "-probe");
        FileContentionDiagnostics.MoveDirectoryWithContentionDetail(root + "-probe", root);
    }

    [Fact]
    public void HardLinkCreatedAfterAcquirePreventsDeletionAndByteOverstatement()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, disk: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var disk = Path.Combine(fixture.Root(id), "storage", "storage.vhdx");
        var link = Path.Combine(fixture.Workspace, "disk-hard-link");
        var expectedRemaining = entry.Objects.Where(item => !item.IsDirectory)
            .Sum(item => item.AllocatedBytes);

        using var held = fixture.Store.Acquire(entry);
        Assert.True(CreateHardLink(link, disk, IntPtr.Zero),
            $"Hard link creation failed: {Marshal.GetLastWin32Error()}");

        var result = held.DeleteAndVerify();

        Assert.Equal(RetainedSandboxRemovalOutcome.Failed, result.Outcome);
        Assert.Equal(0, result.BytesRemoved);
        Assert.Equal(expectedRemaining, result.BytesRemaining);
        Assert.Equal(unchecked((int)0x80070476), result.ErrorCode);
        Assert.True(File.Exists(disk));
        Assert.True(File.Exists(link));
        Assert.True(File.Exists(Path.Combine(fixture.Root(id), "owner-v2.json")));
    }

    [Fact]
    public void AttributeOnlyHandlePreventsVerifiedDeletionAndByteCredit()
    {
        using var fixture = new Fixture(RuntimeChannel.Direct);
        var id = Guid.NewGuid();
        fixture.Create(id, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        var swap = Path.Combine(fixture.Root(id), "storage", "swap.vhdx");
        Assert.Equal(@"storage\swap.vhdx", entry.Objects[0].RelativePath);

        using var held = fixture.Store.Acquire(entry);
        using (var attributes = OpenAttributes(swap))
        {
            var result = held.DeleteAndVerify();

            Assert.Equal(RetainedSandboxRemovalOutcome.Failed, result.Outcome);
            Assert.Equal(0, result.BytesRemoved);
            Assert.Equal(unchecked((int)0x80070005), result.ErrorCode);
            Assert.True(GetFileInformationByHandleEx(attributes, 1, out Standard standard,
                Marshal.SizeOf<Standard>()), $"File state read failed: {Marshal.GetLastWin32Error()}");
            Assert.NotEqual<byte>(0, standard.DeletePending);
        }

        Assert.False(File.Exists(swap));
    }

    [Fact]
    public void AbsentDistinguishesMissingAndPresentObjects()
    {
        var workspace = NewFixtureWorkspace();
        Directory.CreateDirectory(workspace);
        var path = Path.Combine(workspace, "file");
        try
        {
            File.WriteAllText(path, "present");
            Assert.False(InvokeAbsent(path, out var presentError));
            Assert.Equal(unchecked((int)0x80070050), presentError);

            File.Delete(path);
            Assert.True(InvokeAbsent(path, out var missingError));
            Assert.Null(missingError);
        }
        finally
        {
            if (Directory.Exists(workspace)) Directory.Delete(workspace, true);
        }
    }

    [Fact]
    public void ConstructorRejectsUnsafeRoots()
    {
        var workspace = NewFixtureWorkspace();
        var root = Path.Combine(workspace, "root");
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            @"relative\root", root, []));
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            @"\\server\share\root", root, []));
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            Path.Combine(workspace, "child", "..", "root"), root, []));
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            root + @"\.", Path.Combine(workspace, "sessions"), [root]));
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            Path.Combine(root, "child"), root, [root, Path.Combine(root, "child")]));
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            root, Path.Combine(root, "sessions"), [root]));
        Assert.Throws<ArgumentException>(() => new PrivateSessionStorage.RetainedSandboxStore(
            root, Path.Combine(workspace, "sessions"), [Path.Combine(workspace, "other")]));

        var unavailable = new PrivateSessionStorage.RetainedSandboxStore("", "ignored", ["ignored"]);
        Assert.False(unavailable.IsAvailable);
        Assert.Empty(unavailable.Read(null, default));
    }

    [Fact]
    public void MissingRootListsNothingAndCreatesNothing()
    {
        var workspace = NewFixtureWorkspace();
        Directory.CreateDirectory(workspace);
        var root = Path.Combine(workspace, "missing-root");
        try
        {
            var store = new PrivateSessionStorage.RetainedSandboxStore(
                root, Path.Combine(workspace, "sessions"), [root]);
            Assert.Empty(store.Read(null, default));
            var refusal = Assert.Throws<RetainedSandboxStorageRefusedException>(
                () => store.Acquire(Entry(Guid.NewGuid(), "owner-v2.json", "")));
            Assert.Equal(RetainedSandboxRemovalRefusal.NotFound, refusal.Refusal);
            Assert.False(Directory.Exists(root));
            Assert.False(Directory.Exists(Path.Combine(workspace, ".podwin")));
        }
        finally { Directory.Delete(workspace, true); }
    }

    [Fact]
    public void PrivateSandboxStructureSupportsPathsBeyond260Characters()
    {
        using var fixture = new Fixture(RuntimeChannel.Store, longPath: true);
        var id = Guid.NewGuid();
        Assert.True(fixture.Root(id).Length > 260);
        fixture.Create(id, disk: true, swap: true);
        var entry = Assert.Single(fixture.Store.Read(id, default));
        using var held = fixture.Store.Acquire(entry);

        var result = held.DeleteAndVerify();

        Assert.Equal(RetainedSandboxRemovalOutcome.Removed, result.Outcome);
        Assert.False(Directory.Exists(fixture.Root(id)));
    }

    [Fact]
    public void DirectAndStoreRootsAreIsolated()
    {
        using var direct = new Fixture(RuntimeChannel.Direct);
        using var store = new Fixture(RuntimeChannel.Store);
        var directId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        direct.Create(directId, disk: true);
        store.Create(storeId, disk: true);
        var entry = Assert.Single(store.Store.Read(storeId, default));

        Assert.Empty(store.Store.Read(directId, default));
        Assert.Empty(direct.Store.Read(storeId, default));
        using var held = store.Store.Acquire(entry);
        held.DeleteAndVerify();
        Assert.True(Directory.Exists(direct.Root(directId)));
    }

    [Fact]
    public async Task DeleteTreeRetriesUntilATransientFileSharingViolationClears()
    {
        var workspace = NewFixtureWorkspace();
        Directory.CreateDirectory(workspace);
        var path = Path.Combine(workspace, "held.txt");
        File.WriteAllText(path, "held");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var deletion = Task.Run(() => DeleteTree(workspace, held.Dispose));
        await deletion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(Directory.Exists(workspace));
    }

    [Fact]
    public void DeleteTreeFailsAfterRetryBudgetForPersistentFileSharingViolation()
    {
        var workspace = NewFixtureWorkspace();
        Directory.CreateDirectory(workspace);
        var path = Path.Combine(workspace, "held.txt");
        File.WriteAllText(path, "held");
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var error = Assert.Throws<IOException>(() =>
                DeleteTree(workspace, retryBudget: TimeSpan.FromMilliseconds(350)));

            Assert.True(IsSharingViolation(error));
            Assert.True(Directory.Exists(workspace));
        }
        finally
        {
            held.Dispose();
            DeleteTree(workspace);
        }
    }

    private static string Acl(string path) =>
        Directory.Exists(NativePath(path))
            ? new DirectoryInfo(NativePath(path)).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.All)
            : new FileInfo(NativePath(path)).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.All);

    private static string[] Snapshot(string root)
    {
        if (!Directory.Exists(root))
            return [File.Exists(root) ? SnapshotOne(root) : "missing"];
        return new[] { SnapshotOne(root) }
            .Concat(Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal).Select(SnapshotOne)).ToArray();
    }

    private static string SnapshotOne(string path)
    {
        var native = NativePath(path);
        FileAttributes attrs;
        try { attrs = File.GetAttributes(native); }
        catch (Exception exception) when (
            exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return "unaddressable|" + path;
        }
        var isDirectory = (attrs & FileAttributes.Directory) != 0;
        var identity = Identity(native);
        return string.Join("|", path, attrs, isDirectory ? 0 : Allocation(native), LastWrite(native).Ticks,
            Acl(native), identity.Volume, identity.Index);
    }

    private static string NativePath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + Path.GetFullPath(path);

    private static void DeleteTree(
        string path,
        Action? onSharingViolationRetry = null,
        TimeSpan? retryBudget = null)
    {
        var native = NativePath(path);
        if (!Directory.Exists(native))
        {
            if (File.Exists(native))
            {
                File.SetAttributes(native, FileAttributes.Normal);
                DeleteWithRetry(() => File.Delete(native), onSharingViolationRetry, retryBudget);
            }
            return;
        }
        foreach (var child in Directory.EnumerateFileSystemEntries(native))
        {
            var attributes = File.GetAttributes(child);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0)
                    DeleteWithRetry(() => Directory.Delete(child), onSharingViolationRetry, retryBudget,
                        directoryDelete: true);
                else
                    DeleteWithRetry(() => File.Delete(child), onSharingViolationRetry, retryBudget);
            }
            else if ((attributes & FileAttributes.Directory) != 0)
                DeleteTree(child, onSharingViolationRetry, retryBudget);
            else
            {
                File.SetAttributes(child, FileAttributes.Normal);
                DeleteWithRetry(() => File.Delete(child), onSharingViolationRetry, retryBudget);
            }
        }
        DeleteWithRetry(() => Directory.Delete(native), onSharingViolationRetry, retryBudget,
            directoryDelete: true);
    }

    private static void DeleteWithRetry(
        Action delete,
        Action? onSharingViolationRetry = null,
        TimeSpan? retryBudget = null,
        bool directoryDelete = false)
    {
        var started = Stopwatch.GetTimestamp();
        var budget = retryBudget ?? TimeSpan.FromSeconds(5);
        var delay = TimeSpan.FromMilliseconds(50);
        while (true)
        {
            try
            {
                delete();
                return;
            }
            catch (IOException exception) when (IsSharingViolation(exception) ||
                directoryDelete && IsDirectoryNotEmpty(exception))
            {
                if (Stopwatch.GetElapsedTime(started) >= budget)
                    throw;
                if (IsSharingViolation(exception))
                    onSharingViolationRetry?.Invoke();
                var remaining = budget - Stopwatch.GetElapsedTime(started);
                Thread.Sleep(delay < remaining ? delay : remaining);
                delay = delay < TimeSpan.FromSeconds(1)
                    ? TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 1000))
                    : delay;
            }
        }
    }

    private static bool IsSharingViolation(IOException exception) =>
        (exception.HResult & 0xffff) is 32 or 33;

    private static bool IsDirectoryNotEmpty(IOException exception) =>
        (exception.HResult & 0xffff) == 145;

    private static RetainedSandboxStorageEntry Entry(Guid id, params string[] paths) =>
        new(id, RetainedSandboxStorageState.Removable, RetainedSandboxStorageIssue.None,
            paths.Select((path, index) => new RetainedSandboxStorageObject(
                path, path is "storage" or "", 0, (ulong)index + 1, 0,
                DateTimeOffset.UnixEpoch)).ToImmutableArray(), null);

    private static string NewFixtureWorkspace(bool longPath = false)
    {
        var workspace = Path.Combine(
            Path.GetTempPath(), "podwin-rs-" + Guid.NewGuid().ToString("N")[..16]);
        if (longPath)
        {
            while (workspace.Length < 320)
                workspace = Path.Combine(workspace, new string('d', 48));
        }
        return Path.GetFullPath(workspace);
    }

    private static bool InvokeAbsent(string path, out int? error)
    {
        var removalLock = typeof(PrivateSessionStorage.RetainedSandboxStore)
            .GetNestedType("RemovalLock", BindingFlags.NonPublic)!;
        var method = removalLock.GetMethod("Absent", BindingFlags.NonPublic | BindingFlags.Static)!;
        object?[] arguments = [path, null];
        var absent = (bool)method.Invoke(null, arguments)!;
        error = (int?)arguments[1];
        return absent;
    }

    private static void AssertRefusal(Func<IRetainedSandboxRemovalLock> acquire)
    {
        IRetainedSandboxRemovalLock? unexpectedlyAcquired = null;
        try
        {
            Assert.Equal(RetainedSandboxRemovalRefusal.Unverifiable,
                Assert.Throws<RetainedSandboxStorageRefusedException>(
                    () => unexpectedlyAcquired = acquire()).Refusal);
        }
        finally
        {
            unexpectedlyAcquired?.Dispose();
        }
    }

    private static void MutateRecord(string path, string mutation)
    {
        var record = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        switch (mutation)
        {
            case "schema": record["SchemaVersion"] = 1; break;
            case "user": record["User"] = "S-1-5-21-999999999-999999999-999999999-9999"; break;
            case "channel": record["ChannelRoot"] = "other"; break;
            case "name": record["Name"] = "other"; break;
            case "storage": record["StoragePath"] = @"C:\other\storage"; break;
            case "state": record["Ready"] = false; break;
            case "partial-identity": record["DiskVolume"] = 1; break;
            case "extra-field": record["Unexpected"] = true; break;
            case "missing-field": record.Remove("CpuCount"); break;
        }
        File.WriteAllText(path, record.ToJsonString());
    }

    private static void AddBuiltinUsersRule(string path)
    {
        var identity = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        if (Directory.Exists(path))
        {
            var security = new DirectoryInfo(path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.Read,
                InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).SetAccessControl(security);
        }
        else
        {
            var security = new FileInfo(path).GetAccessControl();
            security.AddAccessRule(new FileSystemAccessRule(
                identity, FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(security);
        }
    }

    private static void MakePrivateFile(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new IOException("A user identity is required.");
        var security = new FileSecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(
            user, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static bool TryCreateSymlink(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                  or PlatformNotSupportedException)
        {
            Console.WriteLine(
                $"SKIPPED symlink fixture (no privilege): {exception.GetType().Name}: {exception.Message}");
            return false;
        }
    }

    private static long Allocation(string path)
    {
        using var handle = Open(path);
        Assert.True(GetFileInformationByHandleEx(handle, 1, out Standard info,
            Marshal.SizeOf<Standard>()), $"Allocation read failed: {Marshal.GetLastWin32Error()}");
        return info.Allocation;
    }

    private static DateTimeOffset LastWrite(string path)
    {
        using var handle = Open(path);
        Assert.True(GetFileInformationByHandle(handle, out Basic info));
        return new DateTimeOffset(DateTime.FromFileTimeUtc(
            ((long)info.Write.dwHighDateTime << 32) | (uint)info.Write.dwLowDateTime));
    }

    private static (uint Volume, ulong Index) Identity(string path)
    {
        using var handle = Open(path);
        Assert.True(GetFileInformationByHandle(handle, out Basic info));
        return (info.Volume, (ulong)info.IndexHigh << 32 | info.IndexLow);
    }

    private static SafeFileHandle Open(string path)
    {
        var handle = CreateFile(path, 0x80000000, FileShare.Read | FileShare.Write | FileShare.Delete,
            IntPtr.Zero, FileMode.Open,
            0x02200000, IntPtr.Zero);
        Assert.False(handle.IsInvalid, $"Open failed: {Marshal.GetLastWin32Error()}");
        return handle;
    }

    private static SafeFileHandle OpenAttributes(string path)
    {
        var handle = CreateFile(path, 0x80, FileShare.Read | FileShare.Write | FileShare.Delete,
            IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        Assert.False(handle.IsInvalid, $"Attribute open failed: {Marshal.GetLastWin32Error()}");
        return handle;
    }

    private static SafeFileHandle OpenDirectoryForDelete(string path)
    {
        var handle = CreateFile(path, 0x10000, FileShare.Read | FileShare.Write | FileShare.Delete,
            IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }
        return handle;
    }

    private static SafeFileHandle OpenDirectoryWithoutDeleteSharing(string path)
    {
        var handle = CreateFile(path, 0x10000, FileShare.ReadWrite,
            IntPtr.Zero, FileMode.Open, 0x02200000, IntPtr.Zero);
        Assert.False(handle.IsInvalid, $"Directory open failed: {Marshal.GetLastWin32Error()}");
        return handle;
    }

    private sealed class Fixture : IDisposable
    {
        public string Workspace { get; }
        public ChannelStoragePaths Paths { get; }
        public PrivateSessionStorage.RetainedSandboxStore Store { get; }
        private readonly string[] ancestors;

        public Fixture(RuntimeChannel channel, bool longPath = false)
        {
            Workspace = NewFixtureWorkspace(longPath);
            var profile = Path.Combine(Workspace, "Profile");
            Directory.CreateDirectory(profile);
            var local = Path.Combine(profile, "AppData", "Local");
            Directory.CreateDirectory(local);
            Paths = ChannelStoragePaths.Create(channel, channel == RuntimeChannel.Store,
                local, Path.Combine(profile, "PackageLocal"), profile);
            ancestors = Paths.PrivateStoreDirectory is { } privateStore
                ? [privateStore, Paths.SandboxDirectory]
                : [Paths.SandboxDirectory];
            Store = new(Paths.SandboxDirectory, Paths.SessionDirectory, ancestors);
        }

        public string Root(Guid id) => Path.Combine(Paths.SandboxDirectory, id.ToString("N"));

        public PrivateSessionStorage.RetainedSandboxStore StoreWithOpenHook(Action<string> beforeOpen) =>
            new(Paths.SandboxDirectory, Paths.SessionDirectory, ancestors, beforeOpen);

        public void Create(Guid id, bool ready = true, bool disk = false, bool swap = false) =>
            CreateLease(id, ready, disk, swap).Dispose();

        public ISessionStorageLease CreateLease(Guid id, bool ready = true, bool disk = false, bool swap = false)
        {
            var lease = new PrivateSessionStorage(Root(id), ancestors).CreateNew(
                new SessionCreationRequest(id.ToString("N"), 1, 1024));
            if (disk)
                PrivateSessionStorageTests.WriteRuntimeDisk(
                    Path.Combine(lease.StoragePath, "storage.vhdx"), [1, 2, 3, 4]);
            if (swap)
                File.WriteAllBytes(Path.Combine(lease.StoragePath, "swap.vhdx"), [8, 9]);
            if (ready)
                lease.MarkReady(new RuntimeSession(17, id.ToString("N")));
            return lease;
        }

        public void CreateOwnedSession()
        {
            var name = Paths.PrivateStoreDirectory is null ? "PodWin" : "PodWinStore";
            using var lease = new PrivateSessionStorage(Paths.SessionDirectory,
                Paths.PrivateStoreDirectory is { } root ? [root] : []).CreateNew(
                    new SessionCreationRequest(name, 1, 1024));
            lease.MarkReady(new RuntimeSession(41, name));
        }

        public void CreateIgnoredNames(Guid id)
        {
            Directory.CreateDirectory(Path.Combine(
                Paths.SandboxDirectory, Guid.NewGuid().ToString("N").ToUpperInvariant()));
            Directory.CreateDirectory(Path.Combine(Paths.SandboxDirectory, "{" + id + "}"));
            Directory.CreateDirectory(Path.Combine(Paths.SandboxDirectory, id.ToString("D")));
            Directory.CreateDirectory(Path.Combine(Paths.SandboxDirectory, Guid.NewGuid().ToString("N") + ".bak"));
            Directory.CreateDirectory(Path.Combine(Paths.SandboxDirectory, Guid.Empty.ToString("N")));
            File.WriteAllText(Path.Combine(Paths.SandboxDirectory, Guid.NewGuid().ToString("N")), "not a directory");
            var dotted = Path.Combine(Paths.SandboxDirectory, Guid.NewGuid().ToString("N") + ".");
            Directory.CreateDirectory(@"\\?\" + dotted);
        }

        public void Dispose()
        {
            if (Directory.Exists(Workspace))
                DeleteTree(Workspace);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Standard
    {
        public long Allocation, EndOfFile;
        public uint Links;
        public byte DeletePending, Directory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Basic
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
        IntPtr attributes, FileMode disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out Basic info);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle handle, int informationClass, out Standard info, int bufferSize);

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr security);
}
