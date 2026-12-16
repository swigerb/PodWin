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

        Assert.Equal("ImageUsageCell_", ImageRowKeys.UsageCellPrefix);
        Assert.Equal("ImageRepositoryCell_", ImageRowKeys.RepositoryCellPrefix);
        Assert.Equal("ImageTagCell_", ImageRowKeys.TagCellPrefix);
        Assert.Equal("ImageIdCell_", ImageRowKeys.IdCellPrefix);
        Assert.Equal("ImageCreatedCell_", ImageRowKeys.CreatedCellPrefix);
        Assert.Equal("ImageSizeCell_", ImageRowKeys.SizeCellPrefix);
        Assert.Equal("ImageDetailsAction_" + key, ImageRowKeys.Details(key));
        Assert.Equal("ImageCopyIdAction_" + key, ImageRowKeys.CopyId(key));
        Assert.Equal("ImageCopyReferenceAction_" + key, ImageRowKeys.CopyReference(key));
        Assert.Equal("ImageUsedByAction_" + key, ImageRowKeys.UsedBy(key));
        Assert.Equal("ImageUsage_" + key, ImageRowKeys.Usage(key));
        Assert.Equal("ImageUsageCell_" + key, ImageRowKeys.UsageCell(key));
        Assert.Equal("ImageRepositoryCell_" + key, ImageRowKeys.RepositoryCell(key));
        Assert.Equal("ImageTagCell_" + key, ImageRowKeys.TagCell(key));
        Assert.Equal("ImageIdCell_" + key, ImageRowKeys.IdCell(key));
        Assert.Equal("ImageCreatedCell_" + key, ImageRowKeys.CreatedCell(key));
        Assert.Equal("ImageSizeCell_" + key, ImageRowKeys.SizeCell(key));
    }

    [Fact]
    public void RunActionHasItsOwnItemDependentPrefixAndNoPrefixCollides()
    {
        const string key = "aaaaaaaaaaaa";

        Assert.Equal("ImageRunAction_", ImageRowKeys.RunPrefix);
        Assert.Equal("ImageRunAction_" + key, ImageRowKeys.Run(key));
        var prefixes = typeof(ImageRowKeys).GetFields()
            .Where(field => field.IsLiteral && field.Name.EndsWith("Prefix", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToArray();
        Assert.Equal(prefixes.Length, prefixes.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(prefixes, a => prefixes.Any(b =>
            a != b && b.StartsWith(a, StringComparison.Ordinal)));
    }

    [Fact]
    public void RunAutomationIdIsPerRowAndIndependentOfSortPosition()
    {
        var first = new ImageListItem(
            new ImageSummary(digestA, "example/app", "latest", "1 MB"), 1, "today", "in use", "row-a");
        var second = new ImageListItem(
            new ImageSummary(digestB, "example/app", "stable", "1 MB"), 1, "today", "in use", "row-b");

        Assert.Equal("ImageRunAction_row-a", first.RunAutomationId);
        Assert.NotEqual(first.RunAutomationId, second.RunAutomationId);
        Assert.NotEqual(first.RunAutomationId, first.TryInSandboxAutomationId);
        Assert.NotEqual(first.RunAutomationId, first.RemoveAutomationId);
        Assert.NotEqual(first.RunAutomationId, first.AddTagAutomationId);
    }

    [Fact]
    public void ListItemAutomationIdsAreDistinctAndDeriveFromTheAssignedRowKey()
    {
        const string key = "row-key-0001";
        var item = new ImageListItem(
            new ImageSummary(digestA, "example/app", "latest", "1 MB"), 1, "today", "in use",
            key);

        var ids = new[]
        {
            item.RowAutomationId,
            item.ActionsAutomationId,
            item.DetailsAutomationId,
            item.CopyIdAutomationId,
            item.CopyReferenceAutomationId,
            item.UsedByAutomationId,
            item.UsageAutomationId,
            item.UsageCellAutomationId,
            item.RepositoryCellAutomationId,
            item.TagCellAutomationId,
            item.IdCellAutomationId,
            item.CreatedCellAutomationId,
            item.SizeCellAutomationId,
        };

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("ImagesRow_" + key, item.RowAutomationId);
        Assert.Equal("ImagesRowActions_" + key, item.ActionsAutomationId);
        Assert.Equal("ImageDetailsAction_" + key, item.DetailsAutomationId);
        Assert.Equal("ImageCopyIdAction_" + key, item.CopyIdAutomationId);
        Assert.Equal("ImageCopyReferenceAction_" + key, item.CopyReferenceAutomationId);
        Assert.Equal("ImageUsedByAction_" + key, item.UsedByAutomationId);
        Assert.Equal("ImageUsage_" + key, item.UsageAutomationId);
        Assert.Equal("ImageUsageCell_" + key, item.UsageCellAutomationId);
        Assert.Equal("ImageRepositoryCell_" + key, item.RepositoryCellAutomationId);
        Assert.Equal("ImageTagCell_" + key, item.TagCellAutomationId);
        Assert.Equal("ImageIdCell_" + key, item.IdCellAutomationId);
        Assert.Equal("ImageCreatedCell_" + key, item.CreatedCellAutomationId);
        Assert.Equal("ImageSizeCell_" + key, item.SizeCellAutomationId);

        const string otherKey = "row-key-0002";
        var otherItem = new ImageListItem(
            new ImageSummary(digestA, "example/app", "stable", "1 MB"), 1, "today", "in use",
            otherKey);

        Assert.NotEqual(item.RepositoryCellAutomationId, otherItem.RepositoryCellAutomationId);
        Assert.NotEqual(item.TagCellAutomationId, otherItem.TagCellAutomationId);
        Assert.NotEqual(item.IdCellAutomationId, otherItem.IdCellAutomationId);
        Assert.NotEqual(item.CreatedCellAutomationId, otherItem.CreatedCellAutomationId);
        Assert.NotEqual(item.SizeCellAutomationId, otherItem.SizeCellAutomationId);
        Assert.NotEqual(item.UsageCellAutomationId, otherItem.UsageCellAutomationId);
    }
}
