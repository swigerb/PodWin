using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageRowKeysTests
{
    private static readonly string digestA = "sha256:" + new string('a', 64);
    private static readonly string digestB = "sha256:" + new string('b', 64);

    [Fact]
    public void RowsSharingADigestGetTheHexKeyThenNumberedSuffixesByName()
    {
        var rows = new[]
        {
            new ImageSummary(digestA, "zeta/app", "1", "1 MB"),
            new ImageSummary(digestA, "alpha/app", "2", "1 MB"),
            new ImageSummary(digestA, "alpha/app", "1", "1 MB"),
        };

        var keys = ImageRowKeys.Assign(rows);

        var hex = new string('a', 64);
        Assert.Equal(hex, keys[2]);
        Assert.Equal(hex + "-2", keys[1]);
        Assert.Equal(hex + "-3", keys[0]);
    }

    [Fact]
    public void SuffixesDoNotDependOnTheSnapshotOrder()
    {
        var rows = new[]
        {
            new ImageSummary(digestA, "zeta/app", "1", "1 MB"),
            new ImageSummary(digestA, "alpha/app", "2", "1 MB"),
            new ImageSummary(digestA, "alpha/app", "1", "1 MB"),
        };
        var reversed = rows.Reverse().ToArray();

        var forward = ImageRowKeys.Assign(rows);
        var backward = ImageRowKeys.Assign(reversed);

        for (var index = 0; index < rows.Length; index++)
            Assert.Equal(forward[index], backward[rows.Length - 1 - index]);
    }

    [Fact]
    public void RowsWithoutAFullDigestAreKeyedByTheirSnapshotPosition()
    {
        var rows = new[]
        {
            new ImageSummary(digestB, "app", "1", "1 MB"),
            new ImageSummary("", "<none>", "<none>", "1 MB"),
            new ImageSummary("sha256:abc", "app", "2", "1 MB"),
        };

        var keys = ImageRowKeys.Assign(rows);

        Assert.Equal(new string('b', 64), keys[0]);
        Assert.Equal("unidentified-1", keys[1]);
        Assert.Equal("unidentified-2", keys[2]);
    }

    [Fact]
    public void EveryRowInASnapshotGetsADistinctKey()
    {
        var rows = new[]
        {
            new ImageSummary(digestA, "app", "1", "1 MB"),
            new ImageSummary(digestA, "app", "1", "1 MB"),
            new ImageSummary(digestB, "app", "1", "1 MB"),
            new ImageSummary("", "<none>", "<none>", "1 MB"),
        };

        var keys = ImageRowKeys.Assign(rows);

        Assert.Equal(rows.Length, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryImageMenuActionKeepsItsItemDependentPrefix()
    {
        const string key = "aaaaaaaaaaaa";

        Assert.Equal("ImageDetailsAction_" + key, ImageRowKeys.Details(key));
        Assert.Equal("ImageCopyIdAction_" + key, ImageRowKeys.CopyId(key));
        Assert.Equal("ImageCopyReferenceAction_" + key, ImageRowKeys.CopyReference(key));
        Assert.Equal("ImageUsedByAction_" + key, ImageRowKeys.UsedBy(key));
        Assert.Equal("ImageUsage_" + key, ImageRowKeys.Usage(key));
        Assert.Equal("ImageUsageCell_" + key, ImageRowKeys.UsageCell(key));
    }
}
