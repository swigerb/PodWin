using System.Runtime.Versioning;

namespace PodWin.Core.Tests;

/// <summary>The volume of a folder as Windows says it, measured on real folders in a temporary folder.</summary>
[SupportedOSPlatform("windows")]
public sealed class VolumeProbeTests
{
    private const long gib = 1024L * 1024 * 1024;

    [Fact]
    public void AFolderIsMeasuredOnTheVolumeThatHoldsIt()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var volume = VolumeProbe.Measure(workspace);

            Assert.True(Path.IsPathRooted(volume.Root) && volume.Root.EndsWith('\\'), volume.Root);
            Assert.Matches("^[0-9a-f]{8}$", volume.Identity);
            var reported = new DriveInfo(volume.Root).AvailableFreeSpace;
            Assert.InRange(volume.FreeBytes, Math.Max(1, reported - 8 * gib), reported + 8 * gib);
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public void AFolderThatDoesNotExistYetIsMeasuredOnItsNearestFolderAndIsNotCreated()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var missing = Path.Combine(workspace, "a", "b", "c");

            Assert.Equal(WithoutFreeSpace(VolumeProbe.Measure(workspace)), WithoutFreeSpace(VolumeProbe.Measure(missing)));
            Assert.False(Directory.Exists(Path.Combine(workspace, "a")));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public void OtherSpellingsOfOneFolderAreOneVolume()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var expected = WithoutFreeSpace(VolumeProbe.Measure(workspace));
            string[] spellings =
            [
                workspace.ToUpperInvariant(), workspace.ToLowerInvariant(), workspace + @"\", Path.Combine(workspace, "x", ".."),
                @"\\?\" + workspace
            ];
            foreach (var spelling in spellings)
                Assert.Equal(expected, WithoutFreeSpace(VolumeProbe.Measure(spelling)));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public void AJunctionToAnotherVolumeIsMeasuredOnTheVolumeItLeadsTo()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        var junction = Path.Combine(workspace, "to-another-volume");
        try
        {
            var home = VolumeProbe.Measure(workspace);
            var (another, target) = AnotherVolume(home);
            if (target is null)
            {
                Console.WriteLine("SKIPPED no second volume on this PC.");
                return;
            }
            try { PrivateSessionStorageTests.CreateJunction(junction, target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"SKIPPED junction fixture unavailable: {ex.GetType().Name}: {ex.Message}");
                return;
            }

            // The path starts in the temporary folder, and the volume is the one that the junction leads to.
            var measured = VolumeProbe.Measure(junction);
            Assert.Equal(WithoutFreeSpace(another), WithoutFreeSpace(measured));
            Assert.NotEqual(home.Identity, measured.Identity);
            var later = VolumeProbe.Measure(Path.Combine(junction, "not-yet", "deeper"));
            Assert.Equal(another.Identity, later.Identity);

            var space = ImageLoadDiskSpace.Calculate(gib, home, measured);
            Assert.Equal(
                new[] { home.Root, another.Root }, space.Volumes.Select(volume => volume.Root), StringComparer.OrdinalIgnoreCase);
            Assert.Single(ImageLoadDiskSpace.Calculate(gib, home, VolumeProbe.Measure(Path.Combine(workspace, "sub"))).Volumes);
        }
        finally
        {
            // Only the link goes: the folder that it leads to is never touched.
            if (Directory.Exists(junction))
                Directory.Delete(junction);
            ArchiveStagerTests.DeleteWorkspace(workspace);
        }
    }

    [Fact]
    public void WhatWindowsCannotFindIsAnErrorAndNotAnEmptyAnswer()
    {
        var used = DriveInfo.GetDrives().Select(drive => char.ToUpperInvariant(drive.Name[0])).ToHashSet();
        var free = Enumerable.Range('D', 'Z' - 'D' + 1).Select(letter => (char)letter).Last(letter => !used.Contains(letter));

        Assert.ThrowsAny<IOException>(() => VolumeProbe.Measure($@"{free}:\nothing\here"));
        Assert.Throws<ArgumentException>(() => VolumeProbe.Measure(" "));
    }

    private static VolumeSpace WithoutFreeSpace(VolumeSpace volume) => volume with { FreeBytes = 0 };

    // A fixed drive that is not the volume of the temporary folder, or nothing when the PC has only one.
    private static (VolumeSpace Volume, string? Root) AnotherVolume(VolumeSpace home)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;
            try
            {
                var volume = VolumeProbe.Measure(drive.RootDirectory.FullName);
                if (volume.Identity != home.Identity)
                    return (volume, drive.RootDirectory.FullName);
            }
            catch (IOException) { /* A drive that Windows cannot read is not a candidate. */ }
        }
        return (default, null);
    }
}
