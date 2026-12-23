using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;
using PodWin.Core.Tests.Catalog;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The lists, the permissions and the dialog with the real file in a real folder: nothing here is a fake of the file. The fake
// store of the other tests is kinder than the disk. These tests use the lock that another save holds, a file that was damaged
// by someone else, and a restart of PodWin, which is a new keeper that reads what the last one wrote.
public sealed class ImagePickerRealFilesTests : IDisposable
{
    private const string quay = LookupHosts.Quay;
    private readonly string directory = Path.Combine(Path.GetTempPath(), "image-picker-files-" + Guid.NewGuid().ToString("N"));
    private string ListPath => Path.Combine(directory, JsonImageShortListsStore.FileName);
    private string LockPath => ListPath + ".lock";

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private ImageShortListsKeeper NewKeeper() => new(new JsonImageShortListsStore(directory));

    private static async Task<ImagePickerViewModel> OpenPickerAsync(ImageShortListsKeeper keeper, FakeRegistry registry)
    {
        var pull = new ImagePullViewModel(LocalizationTests.English, new OutcomeBannerViewModel(LocalizationTests.English), keeper)
        {
            HasRunningOwner = true
        };
        var picker = new ImagePickerViewModel(
            LocalizationTests.English,
            pull,
            keeper,
            _ => Task.FromResult(ShippedSafeStartersCatalogTests.Shipped()),
            () => new WslPolicyReader(new FakePolicyRegistry(_ => null)).Read(),
            RuntimeArchitecture.X64,
            static action => action(),
            new ImageRegistries(registry, registry, registry));
        await picker.LoadAsync(CancellationToken.None);
        return picker;
    }

    private static void SelectQuay(ImagePickerViewModel picker) =>
        picker.SourceIndex = picker.SourceOptions.ToList().FindIndex(option => option.Source == ImagePickerSource.Quay);

    private static FakeRegistry QuayThatFindsOneRepository() => new(new(CanSearch: true, CanFilterTags: true))
    {
        OnSearch = (_, _, _) => Task.FromResult(LiveFixture.Repositories(false, "prometheus/prometheus"))
    };

    [Fact]
    public async Task WhatThePersonDidIsInTheRealFileAndANewKeeperThatReadsItSeesTheSameAfterARestart()
    {
        var before = NewKeeper();
        await before.PinAsync("alpine:latest", CancellationToken.None);
        await before.AllowLookupAsync(quay, CancellationToken.None);
        await before.RecordPulledAsync("docker.io/library/nginx:alpine", CancellationToken.None);
        await before.WhenSavedAsync();

        var after = NewKeeper();
        await after.LoadAsync(CancellationToken.None);

        Assert.Equal<string>(["alpine:latest"], after.Lists.Pinned);
        Assert.Equal(["docker.io/library/nginx:alpine"], after.Lists.Recent.Select(item => item.Reference));
        Assert.True(after.Lists.IsLookupAllowed(quay));
        Assert.False(after.Lists.IsLookupAllowed(LookupHosts.DockerHub));
        Assert.Equal(ImageShortListsNotice.None, after.Notice);
        Assert.Equal([JsonImageShortListsStore.FileName, JsonImageShortListsStore.FileName + ".lock"],
            Directory.GetFiles(directory).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task ALockThatAnotherSaveHoldsFailsTheSaveKeepsTheChangeAndTheNextSaveWritesEverything()
    {
        var keeper = NewKeeper();
        await keeper.LoadAsync(CancellationToken.None);
        Directory.CreateDirectory(directory);

        // Another PodWin is saving, so it has the lock file open for as long as it takes.
        using (new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await keeper.PinAsync("alpine:latest", CancellationToken.None);
            await keeper.WhenSavedAsync();

            Assert.Equal(ImageShortListsNotice.SaveFailed, keeper.Notice);
            Assert.Equal<string>(["alpine:latest"], keeper.Lists.Pinned);
            Assert.False(File.Exists(ListPath));
        }

        await keeper.PinAsync("busybox:latest", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(ImageShortListsNotice.None, keeper.Notice);
        Assert.Equal<string>(["alpine:latest", "busybox:latest"], (await new JsonImageShortListsStore(directory).LoadAsync(CancellationToken.None)).Lists.Pinned);
    }

    [Fact]
    public async Task ADamagedFileIsNeverWrittenByAnythingThePersonDoesAndANewListReplacesItAndForgetsEveryPermission()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(ListPath, """{"SchemaVersion":1,"Recent":[],"Pinned":[],"AllowedLookups":["quay.io"],""");
        var damaged = await File.ReadAllBytesAsync(ListPath);
        var keeper = NewKeeper();

        await keeper.LoadAsync(CancellationToken.None);
        await keeper.PinAsync("alpine:latest", CancellationToken.None);
        await keeper.AllowLookupAsync(LookupHosts.DockerHub, CancellationToken.None);
        await keeper.RecordPulledAsync("docker.io/library/nginx:alpine", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.Equal(ImageShortListsNotice.Damaged, keeper.Notice);
        Assert.False(keeper.CanSave);
        // Nothing that the person does changes the lists while the file can't be used, in memory or on disk.
        Assert.Empty(keeper.Lists.Pinned);
        Assert.Empty(keeper.Lists.Recent);
        Assert.False(keeper.Lists.IsLookupAllowed(quay));
        Assert.False(keeper.Lists.IsLookupAllowed(LookupHosts.DockerHub));
        Assert.Equal(damaged, await File.ReadAllBytesAsync(ListPath));

        await keeper.StartNewListAsync(CancellationToken.None);
        await keeper.AllowLookupAsync(LookupHosts.DockerHub, CancellationToken.None);
        await keeper.WhenSavedAsync();

        var onDisk = await new JsonImageShortListsStore(directory).LoadAsync(CancellationToken.None);
        Assert.Equal(ImageShortListsLoadNotice.None, onDisk.Notice);
        Assert.Equal<string>([LookupHosts.DockerHub], onDisk.Lists.AllowedLookups);
        Assert.False(onDisk.Lists.IsLookupAllowed(quay));
    }

    [Fact]
    public async Task AllowingARegistryInTheDialogIsInTheRealFileSoTheNextStartDoesNotAskAgain()
    {
        var registry = QuayThatFindsOneRepository();
        var keeper = NewKeeper();
        var first = await OpenPickerAsync(keeper, registry);
        SelectQuay(first);
        first.LiveQuery = "prom";

        await first.SearchAsync();

        Assert.True(first.Live.IsFirstUseVisible);
        Assert.Empty(registry.Calls);
        Assert.False(File.Exists(ListPath));

        await first.AllowAndSearchAsync();
        await keeper.WhenSavedAsync();

        Assert.Equal(["search:prom:1"], registry.Calls);
        Assert.Contains("\"quay.io\"", await File.ReadAllTextAsync(ListPath), StringComparison.Ordinal);

        // The next start of PodWin: a new keeper, and a new dialog, over the same folder.
        var second = await OpenPickerAsync(NewKeeper(), registry);
        SelectQuay(second);
        second.LiveQuery = "prom";
        await second.SearchAsync();

        Assert.False(second.Live.IsFirstUseVisible);
        Assert.True(second.Live.IsAllowed);
        Assert.Equal(["search:prom:1", "search:prom:1"], registry.Calls);
    }

    [Fact]
    public async Task APermissionThatTheLockKeptFromTheFileHoldsOnlyForThisRunAndTheDialogSaysThatItWasNotSaved()
    {
        var registry = QuayThatFindsOneRepository();
        var keeper = NewKeeper();
        var picker = await OpenPickerAsync(keeper, registry);
        SelectQuay(picker);
        picker.LiveQuery = "prom";
        await picker.SearchAsync();
        Directory.CreateDirectory(directory);

        using (new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await picker.AllowAndSearchAsync();
            await keeper.WhenSavedAsync();

            Assert.Equal(["search:prom:1"], registry.Calls);
            Assert.True(picker.Live.IsAllowed);
            // The registry view says it as well: a choice that is not in the file is not called saved.
            Assert.Equal(
                "PodWin may contact Quay.io until you close PodWin. It couldn't save your choice, so it will ask again next time.",
                picker.Live.PermissionText);
            Assert.Equal(
                "PodWin couldn't save your recent and pinned images or the registries that you allowed. They stay until you close PodWin.",
                picker.ListsNotice);
            Assert.False(File.Exists(ListPath));
        }

        await picker.TakeBackAsync();
        await keeper.WhenSavedAsync();

        Assert.Equal("", picker.ListsNotice);
        var restart = await OpenPickerAsync(NewKeeper(), registry);
        SelectQuay(restart);
        restart.LiveQuery = "prom";
        await restart.SearchAsync();
        Assert.True(restart.Live.IsFirstUseVisible);
        Assert.Equal(["search:prom:1"], registry.Calls);
    }

    [Fact]
    public async Task ATakeBackThatTheLockKeptFromTheFileSaysSoAsksAgainInThisRunAndIsSavedWhenThePersonTakesBackAgain()
    {
        const string notSaved = "PodWin couldn't save this. It will ask again until you close PodWin. Choose Take back again to save it.";
        var registry = QuayThatFindsOneRepository();
        var keeper = NewKeeper();
        // The person allowed Quay.io on another day, so the file holds the permission.
        await keeper.AllowLookupAsync(quay, CancellationToken.None);
        await keeper.WhenSavedAsync();
        var picker = await OpenPickerAsync(keeper, registry);
        SelectQuay(picker);
        picker.LiveQuery = "prom";
        Assert.True(picker.Live.IsAllowed);
        Assert.Equal("You allowed PodWin to contact Quay.io.", picker.Live.PermissionText);

        // Another PodWin is saving, so it holds the lock for as long as it takes.
        using (new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await picker.TakeBackAsync();
            await keeper.WhenSavedAsync();

            // The file keeps the permission, so a restart would search without asking. The registry view says what is true.
            Assert.Contains("\"quay.io\"", await File.ReadAllTextAsync(ListPath), StringComparison.Ordinal);
            Assert.False(picker.Live.IsAllowed);
            Assert.True(picker.Live.CanTakeBack);
            Assert.Equal(notSaved, picker.Live.PermissionText);
            Assert.Equal("", picker.Live.Status);
            Assert.Equal(notSaved, picker.LiveAnnouncement);

            // PodWin asks again in this run, whatever the file says, and Take back stays for the person to choose again.
            await picker.SearchAsync();
            Assert.True(picker.Live.IsFirstUseVisible);
            Assert.True(picker.Live.CanTakeBack);
            Assert.Empty(registry.Calls);
        }

        // Choosing Take back again saves it, although PodWin already asks again. Then the view says that it did.
        await picker.TakeBackAsync();
        await keeper.WhenSavedAsync();

        Assert.False(picker.Live.CanTakeBack);
        Assert.Equal("", picker.Live.PermissionText);
        Assert.Equal("PodWin will ask before it contacts Quay.io again.", picker.Live.Status);
        Assert.DoesNotContain("\"quay.io\"", await File.ReadAllTextAsync(ListPath), StringComparison.Ordinal);
        Assert.Equal(ImageShortListsNotice.None, keeper.Notice);

        var restart = await OpenPickerAsync(NewKeeper(), registry);
        SelectQuay(restart);
        restart.LiveQuery = "prom";
        await restart.SearchAsync();
        Assert.True(restart.Live.IsFirstUseVisible);
        Assert.Empty(registry.Calls);
    }

    [Fact]
    public async Task ATakeBackThatIsNotSavedStaysInTheViewOfTheNextDialogAndAnyLaterSaveEndsIt()
    {
        var registry = QuayThatFindsOneRepository();
        var keeper = NewKeeper();
        await keeper.AllowLookupAsync(quay, CancellationToken.None);
        await keeper.WhenSavedAsync();
        var picker = await OpenPickerAsync(keeper, registry);
        SelectQuay(picker);
        using (new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await picker.TakeBackAsync();
            await keeper.WhenSavedAsync();
        }
        picker.Dispose();

        // A new dialog over the same keeper: the file still allows the registry, and the view says so before anything is typed.
        var next = await OpenPickerAsync(keeper, registry);
        SelectQuay(next);
        Assert.True(next.Live.CanTakeBack);
        Assert.StartsWith("PodWin couldn't save this.", next.Live.PermissionText, StringComparison.Ordinal);

        // Pinning an image saves every list, so the file no longer allows the registry, and the row goes.
        await keeper.PinAsync("alpine:latest", CancellationToken.None);
        await keeper.WhenSavedAsync();

        Assert.False(next.Live.CanTakeBack);
        Assert.DoesNotContain("\"quay.io\"", await File.ReadAllTextAsync(ListPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClosingLetsASaveThatRunsEndSoTheFileHoldsWhatThePersonJustDid()
    {
        var committing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new JsonImageShortListsStore(directory, async (staging, target, cancellationToken) =>
        {
            committing.TrySetResult();
            await release.Task;
            await JsonSettingsStore.CommitAsync(staging, target, cancellationToken);
        });
        var keeper = new ImageShortListsKeeper(store);
        var pinning = keeper.PinAsync("alpine:latest", CancellationToken.None);
        await committing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(File.Exists(ListPath));

        // The window closes while the file is being written.
        var closing = keeper.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        release.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(10));
        await pinning.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal<string>(["alpine:latest"], (await new JsonImageShortListsStore(directory).LoadAsync(CancellationToken.None)).Lists.Pinned);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public async Task StartingANewListThroughTheDialogReplacesADamagedFileAndTheDialogSaysSo()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(ListPath, "not json");
        var registry = QuayThatFindsOneRepository();
        var keeper = NewKeeper();
        var picker = await OpenPickerAsync(keeper, registry);

        Assert.True(picker.HasListsNotice);
        Assert.True(picker.CanStartNewList);

        Assert.True(await picker.StartNewListAsync());
        await keeper.WhenSavedAsync();

        Assert.False(picker.HasListsNotice);
        Assert.Equal("Started a new list.", picker.ListsStartedText);
        Assert.Equal(ImageShortListsLoadNotice.None, (await new JsonImageShortListsStore(directory).LoadAsync(CancellationToken.None)).Notice);
    }
}
