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

    private static readonly RuntimeSession session = new(70, "PodWin");
    private readonly OutcomeBannerViewModel outcome = new(LocalizationTests.English);

    private ImageLoadViewModel Create()
    {
        outcome.SetConnectedSession(session);
        return new(LocalizationTests.English, outcome);
    }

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
    [InlineData(ImageLoadOutcome.Succeeded, true, 1)]
    [InlineData(ImageLoadOutcome.Failed, true, 1)]
    [InlineData(ImageLoadOutcome.Canceled, true, 1)]
    [InlineData(ImageLoadOutcome.Failed, false, 0)]
    [InlineData(ImageLoadOutcome.Canceled, false, 0)]
    [InlineData(ImageLoadOutcome.Refused, false, 0)]
    public async Task TheListIsReadOnceAndOnlyWhenWslcStartedTheLoad(ImageLoadOutcome result, bool dispatched, int expected)
    {
        var model = Create();
        var reads = 0;
        await model.RunAsync(session, (_, _) => Task.FromResult(Result(result, dispatched)), _ =>
        {
            reads++;
            Assert.False(outcome.IsOpen);
            Assert.True(model.IsRefreshing);
            Assert.False(model.CanCancel);
            return Task.FromResult(new ImageLoadRefresh(InventoryRefresh.Succeeded));
        }, default);

        Assert.Equal(expected, reads);
        Assert.True(outcome.IsOpen);
        Assert.True(model.IsIdle);
    }

    [Fact]
    public async Task ALoadThatThrowsIsNotFollowedByARead()
    {
        await Create().RunAsync(session, (_, _) => throw new IOException("x"),
            _ => throw new InvalidOperationException("No read expected."), default);
        Assert.Equal(OutcomeSeverity.Error, outcome.Severity);
        Assert.True(outcome.OffersRefresh);
    }

    [Fact]
    public async Task AFailedReadNeverTurnsAFinishedLoadIntoAFailure()
    {
        var model = Create();
        await model.RunAsync(session,
            (_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded, true, ArchiveCleanupState.Failed)),
            _ => throw new IOException("private runtime output"), default);

        Assert.Equal(new(OutcomeSeverity.Warning, "Archive loaded. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), outcome.Current);
        Assert.True(model.CleanupWarningVisible);

        outcome.NoteRefreshed(session, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(new(OutcomeSeverity.Success, "Archive loaded", "Inventory refreshed.", false), outcome.Current);
        model.DismissCleanupWarning();
        Assert.False(model.IsActivityVisible);
    }

    [Theory]
    [InlineData(ImageTagComparisonKind.Changed, "Inventory refreshed. New or changed image tags since the previous inventory: 2.")]
    [InlineData(ImageTagComparisonKind.NoChange, "Inventory refreshed. No new or changed image tags were seen.")]
    [InlineData(ImageTagComparisonKind.Unverified, "Inventory refreshed. Image tag changes could not be compared.")]
    public async Task TheResultSaysWhatTheListShowed(ImageTagComparisonKind kind, string expected)
    {
        await Create().RunAsync(session, (_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded, true)),
            _ => Task.FromResult(new ImageLoadRefresh(InventoryRefresh.Succeeded, new(kind, 2))), default);
        Assert.Equal(new(OutcomeSeverity.Success, "Archive loaded", expected, false), outcome.Current);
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
