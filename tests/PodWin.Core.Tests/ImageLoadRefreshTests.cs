using System.Collections.Immutable;
using PodWin.Core;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageLoadRefreshTests
{
    private static readonly DateTimeOffset start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Inventory Snapshot(DateTimeOffset at, params ImageSummary[] images) => new([], images, at);

    private static ImageSummary Image(string id, string repository, string tag) => new(id, repository, tag, "1 MB");

    private static ImageLoadViewModel Create() => new(new ResourceStrings(key => key switch
    {
        "ImageLoadSucceeded" => "loaded",
        "ImageLoadFailed" => "failed {0}",
        "ImageLoadCanceled" => "canceled",
        "ImageLoadRefreshedChanged" => "changed {0}",
        "ImageLoadRefreshedNoChange" => "nochange",
        "ImageLoadRefreshedUnverified" => "unverified",
        "ImageLoadRefreshFailed" => "readfail",
        _ => key,
    }));

    private static ImageLoadResult Result(ImageLoadOutcome outcome, bool dispatched,
        ArchiveCleanupState cleanup = ArchiveCleanupState.Succeeded) =>
        new(outcome, ImageLoadRefusal.None, ArchiveStageFailure.None, null, new ArchiveCleanupResult(cleanup), dispatched);

    [Fact]
    public void ComparisonReportsAddedAndRetargetedTagsOnly()
    {
        var before = Snapshot(start, Image("sha256:a", "r/a", "1"), Image("sha256:b", "r/b", "1"));
        var after = Snapshot(start.AddSeconds(1), Image("sha256:a", "r/a", "1"), Image("sha256:c", "r/b", "1"),
            Image("sha256:d", "r/c", "1"), Image("sha256:e", "<none>", "<none>"));

        Assert.Equal(new ImageTagComparison(ImageTagComparisonKind.Changed, 2),
            ImageLoadInventoryComparison.Compare(before, after));
        Assert.Equal(ImageTagComparisonKind.NoChange,
            ImageLoadInventoryComparison.Compare(before, Snapshot(start.AddSeconds(1), [.. before.Images])).Kind);
    }

    [Fact]
    public void ComparisonStaysUnverifiedWhenSnapshotsCannotBeTrusted()
    {
        var good = Snapshot(start, Image("sha256:a", "r/a", "1"));
        Assert.Equal(ImageTagComparisonKind.Unverified, ImageLoadInventoryComparison.Compare(null, good).Kind);
        Assert.Equal(ImageTagComparisonKind.Unverified, ImageLoadInventoryComparison.Compare(good, null).Kind);
        Assert.Equal(ImageTagComparisonKind.Unverified, ImageLoadInventoryComparison.Compare(good, good).Kind);
        Assert.Equal(ImageTagComparisonKind.Unverified, ImageLoadInventoryComparison.Compare(
            good, Snapshot(start.AddSeconds(1), Image("", "r/a", "1"))).Kind);
        Assert.Equal(ImageTagComparisonKind.Unverified, ImageLoadInventoryComparison.Compare(
            good, Snapshot(start.AddSeconds(1), Image("sha256:a", "r/a", "1"), Image("sha256:b", "r/a", "1"))).Kind);
    }

    [Theory]
    [InlineData(ImageLoadOutcome.Succeeded, true, true)]
    [InlineData(ImageLoadOutcome.Failed, true, true)]
    [InlineData(ImageLoadOutcome.Canceled, true, true)]
    [InlineData(ImageLoadOutcome.Failed, false, false)]
    [InlineData(ImageLoadOutcome.Canceled, false, false)]
    [InlineData(ImageLoadOutcome.Refused, false, false)]
    public async Task OnlyProvenDispatchSettlesForRefresh(ImageLoadOutcome outcome, bool dispatched, bool expected)
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(Result(outcome, dispatched)), default);
        Assert.Equal(expected, model.DispatchSettled);
    }

    [Fact]
    public async Task ThrownOperationNeverSettlesForRefresh()
    {
        var model = Create();
        await model.RunAsync((_, _) => throw new IOException("x"), default);
        Assert.False(model.DispatchSettled);
    }

    [Fact]
    public async Task RefreshStatusIsSeparateFromOutcomeAndCleanupAndAppendsOnce()
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(
            Result(ImageLoadOutcome.Failed, true, ArchiveCleanupState.Failed)), default);

        model.NoteRefreshFailed();
        model.NoteRefresh(new(ImageTagComparisonKind.Changed, 3));

        Assert.Equal(ImageLoadViewOutcome.Failed, model.Outcome);
        Assert.True(model.HasCleanupFailure);
        Assert.EndsWith(" readfail", model.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("changed", model.Status, StringComparison.Ordinal);

        model.DismissOutcome();
        Assert.False(model.DispatchSettled);
        model.NoteRefresh(new(ImageTagComparisonKind.Changed, 3));
        Assert.Equal("", model.Status);
    }

    [Theory]
    [InlineData(ImageTagComparisonKind.Changed, "loaded changed 2")]
    [InlineData(ImageTagComparisonKind.NoChange, "loaded nochange")]
    [InlineData(ImageTagComparisonKind.Unverified, "loaded unverified")]
    public async Task RefreshStatusDescribesTagComparison(ImageTagComparisonKind kind, string expected)
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded, true)), default);
        model.NoteRefresh(new(kind, 2));
        Assert.Equal(expected, model.Status);
    }

    [Fact]
    public async Task OwnerThatThrowsIsNotDispatched()
    {
        var owner = new ThrowingOwner();
        Assert.False(ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Failed, 1).Dispatched);
        Assert.True(ImageLoadNativeResult.Succeeded().Dispatched);
        Assert.True(ImageLoadNativeResult.Canceled(1).Dispatched);
        await Assert.ThrowsAsync<IOException>(() => owner.LoadImageAsync("x", new Progress<ImagePullProgress>(), () => true, default));
    }

    private sealed class ThrowingOwner : IImageLoadOwner
    {
        public Task<ImageLoadNativeResult> LoadImageAsync(string stagedPath, IProgress<ImagePullProgress> progress,
            Func<bool> stillCurrent, CancellationToken cancellationToken) => throw new IOException("x");
    }
}
