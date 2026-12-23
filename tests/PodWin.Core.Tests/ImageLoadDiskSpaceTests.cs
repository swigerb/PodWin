namespace PodWin.Core.Tests;

public sealed class ImageLoadDiskSpaceTests
{
    private const long gib = 1024L * 1024 * 1024;

    [Fact]
    public void TheResultRemembersTheSizeThatItWasCalculatedFor()
    {
        // The load compares it with the size of the archive that it checked, so that a result for another archive is not used.
        var space = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", 100 * gib), new(@"D:\", 50 * gib));

        Assert.Equal(10 * gib, space.UnpackedBytes);
    }

    [Fact]
    public void ThePrivateVolumeNeedsOneCopyAndTheVolumeOfTheSessionTwoAndEachTheHeadroom()
    {
        // The session unpacks the archive into a temporary folder before it applies the layers, and holds both for a while.
        var space = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", 100 * gib), new(@"D:\", 50 * gib));

        Assert.Collection(space.Volumes,
            first => Assert.Equal((@"C:\", 12 * gib, 100 * gib), (first.Root, first.NeededBytes, first.FreeBytes)),
            second => Assert.Equal((@"D:\", 22 * gib, 50 * gib), (second.Root, second.NeededBytes, second.FreeBytes)));
        Assert.True(space.IsEnough);
    }

    [Fact]
    public void OneVolumeNeedsAllThreeCopiesAndTheHeadroomOnce()
    {
        var space = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", 100 * gib), new(@"C:\", 100 * gib));

        var volume = Assert.Single(space.Volumes);
        Assert.Equal((@"C:\", 32 * gib, 100 * gib), (volume.Root, volume.NeededBytes, volume.FreeBytes));
        Assert.True(space.IsEnough);
    }

    [Theory]
    [InlineData(@"C:\", @"c:\")]
    [InlineData(@"C:\", "C:")]
    [InlineData(@"\\server\share\", @"\\SERVER\Share")]
    public void RootsThatDifferOnlyByCaseOrByAClosingBackslashAreOneVolume(string privateRoot, string sessionRoot)
    {
        var space = ImageLoadDiskSpace.Calculate(gib, new(privateRoot, 50 * gib), new(sessionRoot, 50 * gib));
        Assert.Equal(5 * gib, Assert.Single(space.Volumes).NeededBytes);
    }

    [Theory]
    [InlineData(@"C:\", @"D:\")]
    [InlineData(@"C:\", @"\\server\share\")]
    public void OtherRootsAreOtherVolumes(string privateRoot, string sessionRoot) =>
        Assert.Equal(2, ImageLoadDiskSpace.Calculate(gib, new(privateRoot, 50 * gib), new(sessionRoot, 50 * gib)).Volumes.Count);

    [Fact]
    public void TheIdentityOfTheVolumeDecidesWhenBothHaveOneAndNotTheTextOfTheRoot()
    {
        // A substituted drive or a junction gives two texts for one volume.
        var one = ImageLoadDiskSpace.Calculate(
            10 * gib, new(@"C:\", 100 * gib, "1a2b3c4d"), new(@"X:\data", 100 * gib, "1a2b3c4d"));
        var volume = Assert.Single(one.Volumes);
        Assert.Equal((@"C:\", 32 * gib), (volume.Root, volume.NeededBytes));

        // The same text can only mean one volume at one moment, but when the identities differ the volumes do.
        var two = ImageLoadDiskSpace.Calculate(
            10 * gib, new(@"C:\", 100 * gib, "1a2b3c4d"), new(@"C:\", 100 * gib, "5e6f7a8b"));
        Assert.Equal(2, two.Volumes.Count);

        // A volume without an identity is compared by the text of its root, as before.
        Assert.Single(ImageLoadDiskSpace.Calculate(gib, new(@"C:\", 50 * gib, "1a2b3c4d"), new(@"c:", 50 * gib)).Volumes);
        Assert.Equal(2, ImageLoadDiskSpace.Calculate(gib, new(@"C:\", 50 * gib, "1a2b3c4d"), new(@"D:\", 50 * gib)).Volumes.Count);
    }

    [Fact]
    public void WhatIsFreeIsEnoughWhenItIsAsMuchAsNeededAndNotWhenItIsOneByteLess()
    {
        // 10 GiB unpacked: the private volume needs one copy and the headroom, the volume of the session two copies and it.
        var privateNeeded = 12 * gib;
        var sessionNeeded = 22 * gib;
        Assert.True(ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", privateNeeded), new(@"D:\", sessionNeeded)).IsEnough);

        var short1 = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", privateNeeded - 1), new(@"D:\", sessionNeeded));
        Assert.False(short1.IsEnough);
        Assert.Equal(1, short1.Volumes[0].MissingBytes);
        Assert.Equal(0, short1.Volumes[1].MissingBytes);

        var short2 = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", privateNeeded), new(@"D:\", sessionNeeded - 1));
        Assert.False(short2.IsEnough);
        Assert.Equal(0, short2.Volumes[0].MissingBytes);
        Assert.Equal(1, short2.Volumes[1].MissingBytes);
    }

    [Fact]
    public void OneVolumeThatIsShortForAllThreeCopiesIsNotEnoughEvenIfItWouldHoldTwo()
    {
        var space = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", 25 * gib), new(@"C:\", 25 * gib));
        Assert.False(space.IsEnough);
        Assert.Equal(7 * gib, Assert.Single(space.Volumes).MissingBytes);
    }

    [Fact]
    public void TheSmallerFreeNumberCountsWhenTwoFoldersOnOneVolumeReportDifferentSpace()
    {
        // Two readings of one volume at two moments are not the same, and the one with less is the safe one.
        var space = ImageLoadDiskSpace.Calculate(gib, new(@"C:\", 40 * gib), new(@"C:\", 5 * gib));
        Assert.Equal(5 * gib, Assert.Single(space.Volumes).FreeBytes);
    }

    [Fact]
    public void NothingToUnpackStillNeedsTheHeadroom()
    {
        var space = ImageLoadDiskSpace.Calculate(0, new(@"C:\", 3 * gib), new(@"D:\", 2 * gib - 1));
        Assert.Equal([2 * gib, 2 * gib], space.Volumes.Select(volume => volume.NeededBytes));
        Assert.False(space.IsEnough);
        Assert.Equal(1, space.Volumes[1].MissingBytes);
    }

    [Fact]
    public void TheLargestImageThatIsAcceptedHasANumberThatFitsAndAnImpossibleOneDoesNotWrap()
    {
        // 32 GiB unpacked, as the limit of the reader allows.
        var limit = ImageLoadDiskSpace.Calculate(32 * gib, new(@"C:\", 1000 * gib), new(@"C:\", 1000 * gib));
        Assert.Equal(98 * gib, Assert.Single(limit.Volumes).NeededBytes);

        var huge = ImageLoadDiskSpace.Calculate(long.MaxValue, new(@"C:\", long.MaxValue), new(@"C:\", long.MaxValue));
        Assert.Equal(long.MaxValue, Assert.Single(huge.Volumes).NeededBytes);
        Assert.False(ImageLoadDiskSpace.Calculate(long.MaxValue, new(@"C:\", 1), new(@"D:\", 1)).IsEnough);
    }

    [Fact]
    public void ANegativeSizeOrAnEmptyRootIsAMistakeOfTheCallerAndIsNotCalculated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageLoadDiskSpace.Calculate(-1, new(@"C:\", gib), new(@"D:\", gib)));
        Assert.Throws<ArgumentException>(() => ImageLoadDiskSpace.Calculate(1, new("", gib), new(@"D:\", gib)));
        Assert.Throws<ArgumentException>(() => ImageLoadDiskSpace.Calculate(1, new(@"C:\", gib), new("  ", gib)));
    }
}
