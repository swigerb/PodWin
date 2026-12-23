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
}
