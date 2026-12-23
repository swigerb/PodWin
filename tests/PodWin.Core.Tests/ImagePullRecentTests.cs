using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagePullRecentTests
{
    private static readonly RuntimeSession session = new(70, "PodWin");
    private readonly OutcomeBannerViewModel outcome = new(LocalizationTests.English);
    private readonly FakeShortListsStore store = new();

    private (ImagePullViewModel Model, ImageShortListsKeeper Keeper) Open(string reference)
    {
        var keeper = new ImageShortListsKeeper(store, new FixedTime());
        return (new ImagePullViewModel(LocalizationTests.English, outcome, keeper) { HasRunningOwner = true, Reference = reference }, keeper);
    }

    [Fact]
    public async Task APullThatWslcReportsAsFinishedGoesFirstInRecent()
    {
        var (model, keeper) = Open("alpine:latest");
        await model.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
        Assert.Equal(["alpine:latest"], keeper.Lists.Recent.Select(item => item.Reference));
        Assert.Equal(["alpine:latest"], Assert.Single(store.Saved).Recent.Select(item => item.Reference));
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 6, 0, 0, TimeSpan.Zero), keeper.Lists.Recent[0].PulledAt);
    }

    [Fact]
    public async Task ACanceledPullAndAFailedPullAreNotRemembered()
    {
        var (model, keeper) = Open("alpine:latest");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = model.RunAsync(session, (_, token) => ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), CancellationToken.None);
        model.CancelCommand.Execute(null);
        completion.SetResult();
        await canceled;

        Assert.Equal(OutcomeSeverity.Warning, outcome.Severity);

        await model.RunAsync(session, (_, _) => throw new ImagePullException(unchecked((int)0x80070057)), CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(OutcomeSeverity.Error, outcome.Severity);
        Assert.Empty(keeper.Lists.Recent);
        Assert.Empty(store.Saved);
        Assert.Equal(0, store.Loads);
    }

    [Fact]
    public async Task TheRememberedReferenceIsTheOneThatWasConfirmedWhateverTheTextBoxHoldsLater()
    {
        var (model, keeper) = Open("alpine:latest");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = model.RunAsync(session, (_, _) => completion.Task, CancellationToken.None);

        model.Reference = "busybox:latest";
        completion.SetResult();
        await pending;
        await keeper.WhenSavedAsync();

        Assert.Equal(["alpine:latest"], keeper.Lists.Recent.Select(item => item.Reference));
    }

    [Fact]
    public async Task APullStillReportsItsResultWhenTheListsCannotBeSaved()
    {
        store.LoadResult = new(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false);
        var (model, keeper) = Open("alpine:latest");

        await model.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
        Assert.Empty(store.Saved);
        Assert.Equal(ImageShortListsNotice.Damaged, keeper.Notice);
    }

    [Fact]
    public async Task APullWithoutTheListsStillWorks()
    {
        var model = new ImagePullViewModel(LocalizationTests.English, outcome) { HasRunningOwner = true, Reference = "alpine:latest" };

        await model.RunAsync(session, (_, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);
    }
}
