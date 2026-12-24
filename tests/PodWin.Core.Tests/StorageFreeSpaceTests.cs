using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class StorageFreeSpaceTests
{
    [Fact]
    public void ADriveThatHoldsARealFolderReportsItsFreeSpace()
    {
        var folder = Path.Combine(Path.GetTempPath(), "podwin-free-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var free = StorageFreeSpace.Of(folder);

            Assert.NotNull(free);
            Assert.InRange(free.Value, 0, new DriveInfo(Path.GetPathRoot(folder)!).TotalSize);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFolderThatDoesNotExistYetAnswersForItsDrive()
    {
        var missing = Path.Combine(Path.GetTempPath(), "podwin-missing-" + Guid.NewGuid().ToString("N"), "volumes");

        Assert.False(Directory.Exists(missing));
        Assert.NotNull(StorageFreeSpace.Of(missing));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\0b")]
    [InlineData(@"\\no-such-server\share\folder")]
    public void APathWithoutAReadableDriveHasNoAnswer(string? path) => Assert.Null(StorageFreeSpace.Of(path));

    [Fact]
    public void ADriveLetterThatDoesNotExistHasNoAnswer()
    {
        var used = DriveInfo.GetDrives().Select(drive => char.ToUpperInvariant(drive.Name[0])).ToHashSet();
        var letter = "ZYXWVUTSRQPONMLKJIHGFEDCBA".First(candidate => !used.Contains(candidate));

        Assert.Null(StorageFreeSpace.Of($@"{letter}:\podwin\volumes"));
    }

    // Windows decides which volume a folder is on, so a folder behind a link answers for what the link leads to.
    [Fact]
    public void AFolderBehindALinkAnswersForTheFolderThatTheLinkLeadsTo()
    {
        var root = Path.Combine(Path.GetTempPath(), "podwin-link-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "target");
        var link = Path.Combine(root, "link");
        Directory.CreateDirectory(target);
        try
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Only a privileged account can make a symbolic link, so there is nothing to look at without it.
                return;
            }

            var viaLink = StorageFreeSpace.Of(Path.Combine(link, "not-yet", "volumes"));
            var direct = StorageFreeSpace.Of(target);

            Assert.NotNull(viaLink);
            Assert.NotNull(direct);
            Assert.InRange(Math.Abs(viaLink.Value - direct.Value), 0, 256L << 20);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // Windows decides which volume a folder is on. A folder behind a link to another drive answers for that drive, which
    // the text of the path never shows. The test needs a second drive that it may write to and the privilege to make a
    // link. Without them there is nothing to look at.
    [Fact]
    public void AFolderBehindALinkToAnotherDriveAnswersForThatDriveAndNotForTheDriveOfItsText()
    {
        var textDrive = new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!);
        foreach (var other in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady &&
                     !string.Equals(drive.Name, textDrive.Name, StringComparison.OrdinalIgnoreCase) &&
                     Math.Abs(drive.AvailableFreeSpace - textDrive.AvailableFreeSpace) > 2L << 30))
        {
            var target = Path.Combine(other.Name, "podwin-link-target-" + Guid.NewGuid().ToString("N"));
            var linkRoot = Path.Combine(Path.GetTempPath(), "podwin-link-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(target);
                Directory.CreateDirectory(linkRoot);
                Directory.CreateSymbolicLink(Path.Combine(linkRoot, "link"), target);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DeleteIfThere(linkRoot);
                DeleteIfThere(target);
                continue;
            }

            try
            {
                var behindLink = StorageFreeSpace.Of(Path.Combine(linkRoot, "link", "not-yet", "volumes"));

                Assert.NotNull(behindLink);
                Assert.InRange(Math.Abs(behindLink.Value - other.AvailableFreeSpace), 0, 1L << 30);
                Assert.True(Math.Abs(behindLink.Value - textDrive.AvailableFreeSpace) > 1L << 30,
                    "The answer is the one of the drive in the text of the path.");
                return;
            }
            finally
            {
                DeleteIfThere(linkRoot);
                DeleteIfThere(target);
            }
        }
    }

    private static void DeleteIfThere(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
