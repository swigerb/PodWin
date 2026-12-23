using System.Text.Json;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageShortListsTests
{
    private static readonly DateTimeOffset start = new(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecentKeepsTheLastTwentyNewestFirst()
    {
        var lists = ImageShortLists.Empty;
        for (var number = 1; number <= 25; number++)
            lists = lists.AddRecent($"docker.io/library/image{number}:latest", start.AddMinutes(number));

        Assert.Equal(20, lists.Recent.Length);
        Assert.Equal("docker.io/library/image25:latest", lists.Recent[0].Reference);
        Assert.Equal("docker.io/library/image6:latest", lists.Recent[^1].Reference);
        Assert.Equal(lists.Recent.OrderByDescending(item => item.PulledAt), lists.Recent);
    }

    [Fact]
    public void PullingAReferenceAgainMovesItToTheFrontWithoutADuplicate()
    {
        var lists = ImageShortLists.Empty
            .AddRecent("alpine:latest", start)
            .AddRecent("busybox:latest", start.AddMinutes(1))
            .AddRecent("alpine:latest", start.AddMinutes(2));

        Assert.Equal(["alpine:latest", "busybox:latest"], lists.Recent.Select(item => item.Reference));
        Assert.Equal(start.AddMinutes(2), lists.Recent[0].PulledAt);
    }

    [Fact]
    public void PinsKeepThePersonsOrderAndPinningAgainChangesNothing()
    {
        var lists = ImageShortLists.Empty.Pin("nginx:alpine").Pin("alpine:latest").Pin("busybox:latest").Pin("alpine:latest");

        Assert.Equal<string>(["nginx:alpine", "alpine:latest", "busybox:latest"], lists.Pinned);
        Assert.Equal<string>(["nginx:alpine", "busybox:latest"], lists.Unpin("alpine:latest").Pinned);
    }

    [Fact]
    public void AtMostFiftyReferencesCanBePinned()
    {
        var lists = ImageShortLists.Empty;
        for (var number = 1; number <= ImageShortLists.MaximumPinned; number++)
            lists = lists.Pin($"image{number}:latest");

        Assert.False(lists.CanPin);
        Assert.Throws<InvalidOperationException>(() => lists.Pin("one-more:latest"));
        Assert.Same(lists, lists.Pin("image1:latest"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Upper/Case")]
    [InlineData("repo//double")]
    [InlineData("https://docker.io/library/alpine")]
    public void ADraftThatFailsThePullValidatorIsNeverListed(string reference)
    {
        Assert.Throws<ArgumentException>(() => ImageShortLists.Empty.AddRecent(reference, start));
        Assert.Throws<ArgumentException>(() => ImageShortLists.Empty.Pin(reference));
    }

    [Fact]
    public void AnAllowedLookupStaysUntilThePersonTakesItBackAndNothingElseForgetsIt()
    {
        var allowed = ImageShortLists.Empty
            .AllowLookup(LookupHosts.Quay)
            .AllowLookup(LookupHosts.MicrosoftArtifactRegistry)
            .AllowLookup(LookupHosts.Quay);

        var worked = allowed.AddRecent("alpine:latest", start).Pin("nginx:alpine").Unpin("nginx:alpine");
        var cleared = worked with { Recent = [], Pinned = [] };
        var revoked = cleared.RevokeLookup(LookupHosts.Quay);

        Assert.Equal<string>([LookupHosts.Quay, LookupHosts.MicrosoftArtifactRegistry], allowed.AllowedLookups);
        Assert.Equal<string>(allowed.AllowedLookups, worked.AllowedLookups);
        Assert.Equal<string>(allowed.AllowedLookups, cleared.AllowedLookups);
        Assert.True(cleared.IsLookupAllowed(LookupHosts.Quay));
        Assert.False(cleared.IsLookupAllowed(LookupHosts.DockerHub));
        Assert.Equal<string>([LookupHosts.MicrosoftArtifactRegistry], revoked.AllowedLookups);
        Assert.False(revoked.IsLookupAllowed(LookupHosts.Quay));
        Assert.Same(revoked, revoked.RevokeLookup(LookupHosts.Quay));
        Assert.Empty(ImageShortLists.Empty.AllowedLookups);
    }

    [Theory]
    [InlineData("")]
    [InlineData("docker.io")]
    [InlineData("example.com")]
    [InlineData("Quay.io")]
    [InlineData("quay.io ")]
    [InlineData("https://quay.io")]
    public void OnlyTheThreeKnownHostsCanBeAllowed(string host)
    {
        Assert.Throws<ArgumentException>(() => ImageShortLists.Empty.AllowLookup(host));
        Assert.False((ImageShortLists.Empty with { AllowedLookups = [host] }).IsLookupAllowed(host));
        Assert.All(LookupHosts.All, known => Assert.True(ImageShortLists.Empty.AllowLookup(known).IsLookupAllowed(known)));
    }
}

public sealed class JsonImageShortListsStoreTests : IDisposable
{
    private static readonly DateTimeOffset start = new(2026, 12, 23, 5, 0, 0, TimeSpan.Zero);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "image-lists-test-" + Guid.NewGuid().ToString("N"));
    private string ListPath => Path.Combine(directory, JsonImageShortListsStore.FileName);
    private JsonImageShortListsStore Store => new(directory);

    [Fact]
    public async Task ListsSurviveAFreshStoreBesideTheSettingsFileWithoutTouchingIt()
    {
        var lists = ImageShortLists.Empty
            .AddRecent("docker.io/library/alpine:latest", start)
            .AddRecent("mcr.microsoft.com/dotnet/aspnet:10.0", start.AddMinutes(5))
            .Pin("quay.io/fedora/fedora:latest")
            .Pin("alpine:latest")
            .AllowLookup(LookupHosts.Quay)
            .AllowLookup(LookupHosts.MicrosoftArtifactRegistry);

        await Store.SaveAsync(lists, CancellationToken.None);
        await Store.SaveAsync(lists, CancellationToken.None); // Exercise replacement, not just creation.
        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(ImageShortListsLoadNotice.None, loaded.Notice);
        Assert.True(loaded.CanSave);
        Assert.Equal<RecentImage>(lists.Recent, loaded.Lists.Recent);
        Assert.Equal<string>(lists.Pinned, loaded.Lists.Pinned);
        Assert.Equal<string>(lists.AllowedLookups, loaded.Lists.AllowedLookups);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(ListPath));
        Assert.Equal(1, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        // The hosts are written as the file format keeps them, so a saved permission survives a rename of the constants.
        Assert.Equal<string?>(["quay.io", "mcr.microsoft.com"], json.RootElement.GetProperty("AllowedLookups").EnumerateArray().Select(host => host.GetString()));
        Assert.Equal(["image-lists.json", "image-lists.json.lock"], Directory.GetFiles(directory).Select(file => Path.GetFileName(file)!).Order().ToArray());
        Assert.False(File.Exists(Path.Combine(directory, "settings.json")));
    }

    [Fact]
    public async Task WithoutAFileTheListsAreEmptyAndNothingIsReported()
    {
        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Empty(loaded.Lists.Recent);
        Assert.Empty(loaded.Lists.Pinned);
        Assert.Equal(ImageShortListsLoadNotice.None, loaded.Notice);
        Assert.True(loaded.CanSave);
    }

    [Fact]
    public async Task WithTheFolderButWithoutTheFileTheListsAreEmptyAndNothingIsReported()
    {
        Directory.CreateDirectory(directory);

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Empty(loaded.Lists.Recent);
        Assert.Empty(loaded.Lists.Pinned);
        Assert.Equal(ImageShortListsLoadNotice.None, loaded.Notice);
        Assert.True(loaded.CanSave);
    }

    [Fact]
    public async Task ACanceledOrBlockedSaveKeepsTheCommittedFileAndLeavesNoStagingFile()
    {
        var first = ImageShortLists.Empty.Pin("alpine:latest");
        await Store.SaveAsync(first, CancellationToken.None);
        var committed = await File.ReadAllTextAsync(ListPath);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store.SaveAsync(first.Pin("busybox:latest"), new CancellationToken(true)));
        using (new FileStream(ListPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<IOException>(() => Store.SaveAsync(first.Pin("busybox:latest"), CancellationToken.None));

        Assert.Equal(committed, await File.ReadAllTextAsync(ListPath));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    // Only the commit step may change the committed file. Before it, the complete new file waits beside the old one, so a
    // failure or a crash never leaves half a file in the place of the lists.
    [Fact]
    public async Task ASaveStagesTheCompleteNewFileBesideTheOldOneAndChangesTheCommittedFileOnlyInTheCommitStep()
    {
        var steps = new List<(string Staging, string Target, string StagedJson, byte[]? TargetBytes)>();
        var store = new JsonImageShortListsStore(directory, async (staging, target, cancellationToken) =>
        {
            steps.Add((staging, target, await File.ReadAllTextAsync(staging, cancellationToken),
                File.Exists(target) ? await File.ReadAllBytesAsync(target, cancellationToken) : null));
            await JsonSettingsStore.CommitAsync(staging, target, cancellationToken);
        });
        var first = ImageShortLists.Empty.Pin("alpine:latest");

        await store.SaveAsync(first, CancellationToken.None);
        var committedFirst = await File.ReadAllBytesAsync(ListPath);
        await store.SaveAsync(first.Pin("busybox:latest"), CancellationToken.None);
        var committedSecond = await File.ReadAllTextAsync(ListPath);
        await store.StartNewListAsync(CancellationToken.None);

        Assert.Equal(3, steps.Count);
        Assert.Null(steps[0].TargetBytes);
        Assert.Equal(committedFirst, steps[1].TargetBytes);
        Assert.Equal(committedSecond, System.Text.Encoding.UTF8.GetString(steps[2].TargetBytes!));
        Assert.All(steps, step =>
        {
            Assert.Equal(ListPath, step.Target);
            Assert.NotEqual(step.Target, step.Staging);
            Assert.Equal(Path.GetDirectoryName(step.Target), Path.GetDirectoryName(step.Staging));
        });
        Assert.Equal(committedSecond, steps[1].StagedJson);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public async Task ASaveThatFailsInTheCommitStepLeavesTheCommittedFileAsItWasAndNoStagingFile()
    {
        var first = ImageShortLists.Empty.Pin("alpine:latest");
        await Store.SaveAsync(first, CancellationToken.None);
        var committed = await File.ReadAllBytesAsync(ListPath);
        var failing = new JsonImageShortListsStore(directory, (_, _, _) => Task.FromException(new IOException("The disk is full.")));

        await Assert.ThrowsAsync<IOException>(() => failing.SaveAsync(first.Pin("busybox:latest"), CancellationToken.None));

        Assert.Equal(committed, await File.ReadAllBytesAsync(ListPath));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        Assert.Equal<string>(["alpine:latest"], (await Store.LoadAsync(CancellationToken.None)).Lists.Pinned);
    }

    [Fact]
    public async Task ASaveWhileAnotherSaveHoldsTheLockIsBusyAndLeavesTheFileAsItWas()
    {
        var first = ImageShortLists.Empty.Pin("alpine:latest");
        await Store.SaveAsync(first, CancellationToken.None);
        var committed = await File.ReadAllBytesAsync(ListPath);

        // Another save has the lock file open for as long as it runs.
        using (new FileStream(ListPath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<ImageShortListsBusyException>(() => Store.SaveAsync(first.Pin("busybox:latest"), CancellationToken.None));
            await Assert.ThrowsAsync<ImageShortListsBusyException>(() => Store.StartNewListAsync(CancellationToken.None));
        }

        Assert.Equal(committed, await File.ReadAllBytesAsync(ListPath));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        await Store.SaveAsync(first.Pin("busybox:latest"), CancellationToken.None);
        Assert.Equal<string>(["alpine:latest", "busybox:latest"], (await Store.LoadAsync(CancellationToken.None)).Lists.Pinned);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("""{"SchemaVersion":2,"Recent":[],"Pinned":[]}""")]
    public async Task ADamagedOrNewerFileIsAPlainIOExceptionSoACallerCanTellItFromABusySave(string contents)
    {
        await WriteAsync(contents);

        var failure = await Assert.ThrowsAnyAsync<IOException>(() => Store.SaveAsync(ImageShortLists.Empty, CancellationToken.None));

        Assert.IsNotType<ImageShortListsBusyException>(failure);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"SchemaVersion":"1","Recent":[],"Pinned":[]}""")]
    [InlineData("""{"SchemaVersion":0,"Recent":[],"Pinned":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Pinned":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[{"Reference":1,"PulledAt":"2026-12-23T05:00:00+00:00"}],"Pinned":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[{"Reference":"alpine","PulledAt":"yesterday"}],"Pinned":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[],"Pinned":[3]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":{},"Pinned":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[],"Pinned":[],"AllowedLookups":"quay.io"}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[],"Pinned":[],"AllowedLookups":null}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[],"Pinned":[],"AllowedLookups":{}}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[],"Pinned":[],"AllowedLookups":[7]}""")]
    [InlineData("""{"SchemaVersion":1,"Recent":[],"Pinned":[],"AllowedLookups":["quay.io",null]}""")]
    public async Task ADamagedFileIsReportedNeverOverwrittenAndSavingIsRefusedUntilANewListIsStarted(string contents)
    {
        await WriteAsync(contents);

        var loaded = await Store.LoadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => Store.SaveAsync(ImageShortLists.Empty.Pin("alpine:latest"), CancellationToken.None));

        Assert.Equal(ImageShortListsLoadNotice.Damaged, loaded.Notice);
        Assert.False(loaded.CanSave);
        Assert.Empty(loaded.Lists.Pinned);
        Assert.Equal(contents, await File.ReadAllTextAsync(ListPath));

        await Store.StartNewListAsync(CancellationToken.None);
        var fresh = await Store.LoadAsync(CancellationToken.None);
        Assert.Equal(ImageShortListsLoadNotice.None, fresh.Notice);
        Assert.True(fresh.CanSave);
        await Store.SaveAsync(ImageShortLists.Empty.Pin("alpine:latest"), CancellationToken.None);
        Assert.Equal<string>(["alpine:latest"], (await Store.LoadAsync(CancellationToken.None)).Lists.Pinned);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("99")]
    [InlineData("2147483647")]
    [InlineData("2147483648")]
    [InlineData("1e20")]
    public async Task ANewerFileIsPreservedEvenWhenItArrivesAfterTheLoad(string version)
    {
        var store = Store;
        Assert.True((await store.LoadAsync(CancellationToken.None)).CanSave);
        var future = $$"""{"SchemaVersion":{{version}},"Recent":[],"Pinned":["alpine:latest"],"SecretNewField":"preserve"}""";
        await WriteAsync(future);

        var loaded = await store.LoadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(ImageShortLists.Empty.Pin("busybox:latest"), CancellationToken.None));

        Assert.Equal(ImageShortListsLoadNotice.NewerVersion, loaded.Notice);
        Assert.False(loaded.CanSave);
        Assert.Empty(loaded.Lists.Pinned);
        Assert.Equal(future, await File.ReadAllTextAsync(ListPath));
    }

    [Fact]
    public async Task AFileOverTheSizeLimitIsDamagedAndLeftAlone()
    {
        var padding = new string('x', JsonImageShortListsStore.MaximumBytes);
        await WriteAsync($$"""{"SchemaVersion":1,"Recent":[],"Pinned":[],"Padding":"{{padding}}"}""");

        var loaded = await Store.LoadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => Store.SaveAsync(ImageShortLists.Empty.Pin("alpine:latest"), CancellationToken.None));

        Assert.Equal(ImageShortListsLoadNotice.Damaged, loaded.Notice);
        Assert.False(loaded.CanSave);
        Assert.True(new FileInfo(ListPath).Length > JsonImageShortListsStore.MaximumBytes);
    }

    // The depth bound is 8 levels, and the root object is the first level. The numbers are the contract on purpose, so
    // that a changed bound fails here.
    [Theory]
    [InlineData(7, ImageShortListsLoadNotice.None, true)]
    [InlineData(8, ImageShortListsLoadNotice.Damaged, false)]
    public async Task AFileNestedDeeperThanEightLevelsIsDamagedAndOneOfEightLevelsLoads(
        int nestedArrays, ImageShortListsLoadNotice notice, bool canSave)
    {
        var nest = new string('[', nestedArrays) + new string(']', nestedArrays);
        await WriteAsync($$"""{"SchemaVersion":1,"Recent":[],"Pinned":[],"Extra":{{nest}}}""");

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(notice, loaded.Notice);
        Assert.Equal(canSave, loaded.CanSave);
    }

    [Fact]
    public async Task AFileThatCannotBeReadIsReportedAndLeftAlone()
    {
        Directory.CreateDirectory(ListPath); // A folder where the file belongs cannot be read as a file.

        var loaded = await Store.LoadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => Store.SaveAsync(ImageShortLists.Empty, CancellationToken.None));

        Assert.Equal(ImageShortListsLoadNotice.Unreadable, loaded.Notice);
        Assert.False(loaded.CanSave);
        Assert.True(Directory.Exists(ListPath));
    }

    [Fact]
    public async Task AnAllowedLookupThatNamesNoKnownHostIsLeftOutWithTheNoticeOfAnInvalidEntry()
    {
        await WriteAsync("""
            {"SchemaVersion":1,"Recent":[],"Pinned":["nginx:alpine"],
             "AllowedLookups":["hub.docker.com","docker.io","Quay.io","example.com","","quay.io","hub.docker.com"]}
            """);

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(ImageShortListsLoadNotice.ReferencesIgnored, loaded.Notice);
        Assert.True(loaded.CanSave);
        Assert.Equal<string>([LookupHosts.DockerHub, LookupHosts.Quay], loaded.Lists.AllowedLookups);
        Assert.Equal<string>(["nginx:alpine"], loaded.Lists.Pinned);
    }

    [Fact]
    public async Task AFileFromBeforeTheMemberExistedAllowsNothingAndIsNotDamaged()
    {
        await WriteAsync("""{"SchemaVersion":1,"Recent":[],"Pinned":["nginx:alpine"]}""");

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(ImageShortListsLoadNotice.None, loaded.Notice);
        Assert.True(loaded.CanSave);
        Assert.Empty(loaded.Lists.AllowedLookups);
        Assert.Equal<string>(["nginx:alpine"], loaded.Lists.Pinned);
    }

    [Fact]
    public async Task ASaveKeepsWhatThePersonAllowedAndAStartedNewListAllowsNothing()
    {
        await Store.SaveAsync(ImageShortLists.Empty.AllowLookup(LookupHosts.DockerHub), CancellationToken.None);
        var loaded = (await Store.LoadAsync(CancellationToken.None)).Lists;

        // Pulling and pinning save the lists that were loaded, with what they allow.
        await Store.SaveAsync(loaded.AddRecent("alpine:latest", start).Pin("nginx:alpine"), CancellationToken.None);
        var afterWork = (await Store.LoadAsync(CancellationToken.None)).Lists;
        await WriteAsync("{broken");
        await Store.StartNewListAsync(CancellationToken.None);
        var afterNewList = (await Store.LoadAsync(CancellationToken.None)).Lists;

        Assert.Equal<string>([LookupHosts.DockerHub], afterWork.AllowedLookups);
        Assert.Empty(afterNewList.AllowedLookups);
    }

    [Fact]
    public async Task ASaveRefusesAnAllowedHostThatCouldNeverBeLoaded()
    {
        var unknown = ImageShortLists.Empty with { AllowedLookups = ["example.com"] };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.SaveAsync(unknown, CancellationToken.None));

        Assert.False(File.Exists(ListPath));
    }

    [Fact]
    public async Task AReferenceThatNoLongerPassesTheValidatorIsLeftOutAndTheRestIsKept()
    {
        await WriteAsync("""
            {"SchemaVersion":1,
             "Recent":[{"Reference":"Alpine:LATEST","PulledAt":"2026-12-23T05:00:00+00:00"},
                       {"Reference":"docker.io/library/alpine:latest","PulledAt":"2026-12-23T04:00:00+00:00"}],
             "Pinned":["","nginx:alpine","repo//double"]}
            """);

        var loaded = await Store.LoadAsync(CancellationToken.None);

        Assert.Equal(ImageShortListsLoadNotice.ReferencesIgnored, loaded.Notice);
        Assert.True(loaded.CanSave);
        Assert.Equal(["docker.io/library/alpine:latest"], loaded.Lists.Recent.Select(item => item.Reference));
        Assert.Equal<string>(["nginx:alpine"], loaded.Lists.Pinned);
    }

    [Fact]
    public async Task RecentReferencesLoadNewestFirstWhateverTheOrderOfTheFile()
    {
        await WriteAsync($$"""{"SchemaVersion":1,"Recent":[{{RecentEntry(1, 1)}},{{RecentEntry(3, 3)}},{{RecentEntry(2, 2)}}],"Pinned":[]}""");

        var loaded = (await Store.LoadAsync(CancellationToken.None)).Lists;

        Assert.Equal(["image3:latest", "image2:latest", "image1:latest"], loaded.Recent.Select(item => item.Reference));
    }

    [Fact]
    public async Task ARecentReferenceThatIsInTheFileTwiceLoadsOnceWithItsNewestTime()
    {
        await WriteAsync($$"""{"SchemaVersion":1,"Recent":[{{RecentEntry(1, 1)}},{{RecentEntry(2, 3)}},{{RecentEntry(1, 5)}}],"Pinned":[]}""");

        var loaded = (await Store.LoadAsync(CancellationToken.None)).Lists;

        Assert.Equal(["image1:latest", "image2:latest"], loaded.Recent.Select(item => item.Reference));
        Assert.Equal(start.AddMinutes(5), loaded.Recent[0].PulledAt);
    }

    [Fact]
    public async Task AtMostTwentyRecentReferencesLoadAndTheyAreTheNewest()
    {
        var entries = Enumerable.Range(1, 30).Select(number => RecentEntry(number, number));
        await WriteAsync($$"""{"SchemaVersion":1,"Recent":[{{string.Join(',', entries)}}],"Pinned":[]}""");

        var loaded = (await Store.LoadAsync(CancellationToken.None)).Lists;

        Assert.Equal(20, loaded.Recent.Length);
        Assert.Equal("image30:latest", loaded.Recent[0].Reference);
        Assert.Equal("image11:latest", loaded.Recent[^1].Reference);
    }

    [Fact]
    public async Task PinnedReferencesLoadInTheOrderOfTheFileWithoutDuplicates()
    {
        await WriteAsync("""{"SchemaVersion":1,"Recent":[],"Pinned":["image2:latest","image1:latest","image2:latest","image3:latest"]}""");

        var loaded = (await Store.LoadAsync(CancellationToken.None)).Lists;

        Assert.Equal<string>(["image2:latest", "image1:latest", "image3:latest"], loaded.Pinned);
    }

    [Fact]
    public async Task AtMostFiftyPinnedReferencesLoadAndTheyAreTheFirstOnes()
    {
        var pinned = Enumerable.Range(1, 60).Select(number => $"\"image{number}:latest\"");
        await WriteAsync($$"""{"SchemaVersion":1,"Recent":[],"Pinned":[{{string.Join(',', pinned)}}]}""");

        var loaded = (await Store.LoadAsync(CancellationToken.None)).Lists;

        Assert.Equal(50, loaded.Pinned.Length);
        Assert.Equal("image1:latest", loaded.Pinned[0]);
        Assert.Equal("image50:latest", loaded.Pinned[^1]);
    }

    private static string RecentEntry(int number, int minute) =>
        $$"""{"Reference":"image{{number}}:latest","PulledAt":"{{start.AddMinutes(minute):o}}"}""";

    [Fact]
    public async Task ASaveRefusesWhatCouldNeverBeLoaded()
    {
        var tooMany = ImageShortLists.Empty with { Pinned = [.. Enumerable.Range(1, 51).Select(number => $"image{number}:latest")] };
        var invalid = ImageShortLists.Empty with { Pinned = ["Upper/Case"] };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.SaveAsync(tooMany, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.SaveAsync(invalid, CancellationToken.None));
        Assert.False(File.Exists(ListPath));
    }

    private async Task WriteAsync(string contents)
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(ListPath, contents);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
