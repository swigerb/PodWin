using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>A list file that tests script: what a read finds, what a save does, and how many of them run at once.</summary>
internal sealed class FakeShortListsStore : IImageShortListsStore
{
    private readonly Lock gate = new();
    private int running;

    public ImageShortListsLoadResult LoadResult { get; set; } = new(ImageShortLists.Empty);
    public int Loads { get; private set; }
    public int NewLists { get; private set; }
    public int MaximumRunningSaves { get; private set; }
    public Exception? NewListFailure { get; set; }
    public Func<ImageShortLists, Task>? OnSave { get; set; }
    public List<ImageShortLists> Saved { get; } = [];

    public Task<ImageShortListsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        lock (gate)
            Loads++;
        return Task.FromResult(LoadResult);
    }

    public async Task SaveAsync(ImageShortLists lists, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            running++;
            MaximumRunningSaves = Math.Max(MaximumRunningSaves, running);
            Saved.Add(lists);
        }
        try
        {
            if (OnSave is { } hook)
                await hook(lists);
        }
        finally
        {
            lock (gate)
                running--;
        }
    }

    public Task StartNewListAsync(CancellationToken cancellationToken)
    {
        lock (gate)
            NewLists++;
        if (NewListFailure is { } failure)
            throw failure;
        LoadResult = new(ImageShortLists.Empty);
        return Task.CompletedTask;
    }
}

public sealed class ImageShortListsKeeperTests
{
    private static readonly DateTimeOffset now = new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);

    private static ImageShortListsLoadResult Unreadable(ImageShortListsLoadNotice notice) =>
        new(ImageShortLists.Empty, notice, CanSave: false);

    private static ImageShortListsKeeper Keeper(FakeShortListsStore store) => new(store, new FixedTime(now));

    [Fact]
    public async Task AFileThatWasReadStaysInMemoryAndIsReadOnlyOnce()
    {
        var store = new FakeShortListsStore
        {
            LoadResult = new(ImageShortLists.Empty.Pin("nginx:alpine").AllowLookup(LookupHosts.Quay))
        };
        var keeper = Keeper(store);

        await keeper.LoadAsync(CancellationToken.None);
        await keeper.LoadAsync(CancellationToken.None);

        Assert.Equal(1, store.Loads);
        Assert.Equal<string>(["nginx:alpine"], keeper.Lists.Pinned);
        Assert.True(keeper.Lists.IsLookupAllowed(LookupHosts.Quay));
        Assert.Empty(store.Saved);
        Assert.Equal(ImageShortListsNotice.None, keeper.Notice);
    }

    [Fact]
    public async Task AChangeMadeBeforeTheFileWasReadWaitsForTheReadAndKeepsWhatTheFileHolds()
    {
        var store = new FakeShortListsStore { LoadResult = new(ImageShortLists.Empty.Pin("nginx:alpine")) };
        var keeper = Keeper(store);

        await keeper.RecordPulledAsync("alpine:latest", CancellationToken.None);
        await keeper.WhenSavedAsync();

        var saved = Assert.Single(store.Saved);
        Assert.Equal<string>(["nginx:alpine"], saved.Pinned);
        Assert.Equal(["alpine:latest"], saved.Recent.Select(item => item.Reference));
    }

    [Theory]
    [InlineData(ImageShortListsLoadNotice.Damaged, ImageShortListsNotice.Damaged)]
    [InlineData(ImageShortListsLoadNotice.NewerVersion, ImageShortListsNotice.NewerVersion)]
    [InlineData(ImageShortListsLoadNotice.Unreadable, ImageShortListsNotice.Unreadable)]
    public async Task AFileThatCannotBeUsedSavesNothingAndNamesTheReason(ImageShortListsLoadNotice loaded, ImageShortListsNotice expected)
    {
        var store = new FakeShortListsStore { LoadResult = Unreadable(loaded) };
        var keeper = Keeper(store);

        await keeper.LoadAsync(CancellationToken.None);
        await keeper.PinAsync("nginx:alpine", CancellationToken.None);
        await keeper.RecordPulledAsync("alpine:latest", CancellationToken.None);
        await keeper.AllowLookupAsync(LookupHosts.Quay, CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(expected, keeper.Notice);
        Assert.False(keeper.CanSave);
        Assert.Empty(store.Saved);
        Assert.Empty(keeper.Lists.Pinned);
        Assert.Empty(keeper.Lists.Recent);
        Assert.Empty(keeper.Lists.AllowedLookups);
    }

    [Fact]
    public async Task OpeningAgainReadsAFileThatCouldNotBeReadAndPicksUpTheFixedFile()
    {
        var store = new FakeShortListsStore { LoadResult = Unreadable(ImageShortListsLoadNotice.Unreadable) };
        var keeper = Keeper(store);
        await keeper.LoadAsync(CancellationToken.None);

        store.LoadResult = new(ImageShortLists.Empty.Pin("nginx:alpine"));
        await keeper.LoadAsync(CancellationToken.None);

        Assert.Equal(2, store.Loads);
        Assert.True(keeper.CanSave);
        Assert.Equal(ImageShortListsNotice.None, keeper.Notice);
        Assert.Equal<string>(["nginx:alpine"], keeper.Lists.Pinned);
    }

    [Fact]
    public async Task StartingANewListReplacesTheFileForgetsThePermissionsAndSavesAgain()
    {
        var store = new FakeShortListsStore { LoadResult = Unreadable(ImageShortListsLoadNotice.Damaged) };
        var keeper = Keeper(store);
        await keeper.LoadAsync(CancellationToken.None);

        await keeper.StartNewListAsync(CancellationToken.None);
        await keeper.PinAsync("nginx:alpine", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(1, store.NewLists);
        Assert.True(keeper.CanSave);
        Assert.Equal(ImageShortListsNotice.None, keeper.Notice);
        Assert.Empty(keeper.Lists.AllowedLookups);
        Assert.Equal<string>(["nginx:alpine"], Assert.Single(store.Saved).Pinned);
    }

    [Fact]
    public async Task AFailedStartOfANewListSaysSoAndChangesNothing()
    {
        var store = new FakeShortListsStore
        {
            LoadResult = Unreadable(ImageShortListsLoadNotice.Damaged),
            NewListFailure = new ImageShortListsBusyException()
        };
        var keeper = Keeper(store);
        await keeper.LoadAsync(CancellationToken.None);

        await keeper.StartNewListAsync(CancellationToken.None);

        Assert.Equal(ImageShortListsNotice.StartNewListFailed, keeper.Notice);
        Assert.False(keeper.CanSave);
        Assert.Equal(1, store.NewLists);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task SavesRunOneAtATimeAndABurstOfChangesCostsOneMoreSaveWithTheLatestLists()
    {
        var store = new FakeShortListsStore();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.OnSave = async _ =>
        {
            firstStarted.TrySetResult();
            await release.Task;
        };
        var keeper = Keeper(store);

        var first = keeper.PinAsync("a:1", CancellationToken.None);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = keeper.PinAsync("b:1", CancellationToken.None);
        var third = keeper.PinAsync("c:1", CancellationToken.None);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (keeper.Lists.Pinned.Length < 3 && DateTime.UtcNow < deadline)
            await Task.Yield();
        Assert.Equal(3, keeper.Lists.Pinned.Length);
        release.SetResult();
        await Task.WhenAll(first, second, third).WaitAsync(TimeSpan.FromSeconds(10));
        await keeper.WhenSavedAsync();

        Assert.Equal(1, store.MaximumRunningSaves);
        Assert.Equal(2, store.Saved.Count);
        Assert.Equal<string>(["a:1", "b:1", "c:1"], store.Saved[^1].Pinned);
    }

    [Fact]
    public async Task AFailedSaveKeepsTheChangeSaysSoAndALaterSaveClearsTheNotice()
    {
        var store = new FakeShortListsStore { OnSave = _ => throw new ImageShortListsBusyException() };
        var keeper = Keeper(store);

        await keeper.PinAsync("a:1", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(ImageShortListsNotice.SaveFailed, keeper.Notice);
        Assert.Equal<string>(["a:1"], keeper.Lists.Pinned);
        Assert.True(keeper.CanSave);

        store.OnSave = null;
        await keeper.PinAsync("b:1", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(ImageShortListsNotice.None, keeper.Notice);
        Assert.Equal<string>(["a:1", "b:1"], store.Saved[^1].Pinned);
    }

    [Fact]
    public async Task APinThatChangesNothingSavesNothingAndPinsStopAtTheLimit()
    {
        var store = new FakeShortListsStore();
        var keeper = Keeper(store);
        await keeper.PinAsync("a:1", CancellationToken.None);
        await keeper.WhenSavedAsync();
        await keeper.PinAsync("a:1", CancellationToken.None);
        await keeper.UnpinAsync("never-pinned:1", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Single(store.Saved);
        for (var number = 2; number <= ImageShortLists.MaximumPinned + 5; number++)
            await keeper.PinAsync($"image{number}:1", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(ImageShortLists.MaximumPinned, keeper.Lists.Pinned.Length);
        Assert.Equal(ImageShortLists.MaximumPinned, store.Saved[^1].Pinned.Length);
    }

    [Fact]
    public async Task OnlyAReferenceThatPassesThePullValidatorIsRecordedAndItGetsTheTimeOfThePull()
    {
        var store = new FakeShortListsStore();
        var keeper = Keeper(store);

        await keeper.RecordPulledAsync("Not A Reference", CancellationToken.None);
        await keeper.RecordPulledAsync("alpine:latest", CancellationToken.None);
        await keeper.WhenSavedAsync();

        var recent = Assert.Single(Assert.Single(store.Saved).Recent);
        Assert.Equal(("alpine:latest", now), (recent.Reference, recent.PulledAt));
    }

    [Fact]
    public async Task APermissionIsSavedAndTakenBackAndTheListsAreNotTouchedByIt()
    {
        var store = new FakeShortListsStore { LoadResult = new(ImageShortLists.Empty.Pin("nginx:alpine")) };
        var keeper = Keeper(store);

        await keeper.AllowLookupAsync(LookupHosts.Quay, CancellationToken.None);
        await keeper.WhenSavedAsync();
        Assert.True(store.Saved[^1].IsLookupAllowed(LookupHosts.Quay));
        Assert.Equal<string>(["nginx:alpine"], store.Saved[^1].Pinned);

        await keeper.RevokeLookupAsync(LookupHosts.Quay, CancellationToken.None);
        await keeper.WhenSavedAsync();
        Assert.False(store.Saved[^1].IsLookupAllowed(LookupHosts.Quay));
        Assert.Equal<string>(["nginx:alpine"], store.Saved[^1].Pinned);
    }

    private sealed class FixedTime(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }
}
