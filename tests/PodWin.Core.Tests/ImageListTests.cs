using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageListTests
{
    private static readonly string digest = "sha256:" + new string('a', 64);
    private static readonly string otherDigest = "sha256:" + new string('b', 64);
    private static readonly ImageSummary tagged = new(digest, "example/web", "stable", "24 MB");
    private static readonly ImageSummary dangling = new(otherDigest, "<none>", "<none>", "12 MB");

    [Theory]
    [InlineData(RuntimeAvailability.PrerequisitesBlocked)]
    [InlineData(RuntimeAvailability.UnavailableOnThisPc)]
    public void InventoryToolbarVisibilityFollowsConnectionAndRuntimeAvailability(
        RuntimeAvailability unavailable)
    {
        var model = NewModel();

        Assert.False(model.IsInventoryToolbarVisible);
        model.RuntimeAvailability = unavailable;
        model.Apply([]);
        Assert.False(model.IsInventoryToolbarVisible);

        model.RuntimeAvailability = RuntimeAvailability.Available;
        Assert.True(model.IsInventoryToolbarVisible);
    }

    [Fact]
    public async Task ClearFiltersRestoresImageSnapshotWithoutRuntimeDispatch()
    {
        var runtimeCalls = 0;
        var inventory = new ContainersViewModel(LocalizationTests.English);
        await inventory.ReadInventoryAsync(_ =>
        {
            runtimeCalls++;
            return Task.FromResult(new Inventory([], [tagged, dangling], DateTimeOffset.UtcNow));
        }, default);
        var model = new ImagesViewModel(LocalizationTests.English, inventory);
        model.Apply([tagged, dangling], []);
        model.SearchText = "missing";
        model.DanglingOnly = true;

        Assert.Equal(InventoryEmptyKind.NoMatches, model.EmptyStateKind);
        Assert.Equal(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        Assert.Equal("Clear filters", model.EmptyStateActionText);

        model.ClearFiltersCommand.Execute(null);

        Assert.Equal(1, runtimeCalls);
        Assert.Equal("", model.SearchText);
        Assert.False(model.DanglingOnly);
        Assert.Equal(2, model.Items.Count);
        Assert.False(model.IsEmptyStateActionVisible);

        inventory.Invalidate();
        model.SearchText = "missing";
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        model.Apply([]);
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
    }

    [Fact]
    public void ClearFiltersIsHiddenForATrulyEmptyImageSnapshot()
    {
        var model = NewModel();

        model.Apply([], []);

        Assert.Equal(InventoryEmptyKind.NoItems, model.EmptyStateKind);
        Assert.Equal(EmptyStateActionKind.None, model.EmptyStateAction);
        Assert.False(model.IsEmptyStateActionVisible);
    }

    [Fact]
    public void UsageIncludesStoppedContainersAndResolvesTagsDigestsAndShortIds()
    {
        var alias = tagged with { Tag = "latest" };
        var model = NewModel();
        model.Apply([tagged, alias, dangling],
        [
            new("tagged", "web", "example/web:stable", "running", "Up", ""),
            new("digest", "web", $"example/web@{digest}", "exited", "Exited", ""),
            new("short", "web", "sha256:bbbbbbbbbbbb", "exited", "Exited", ""),
            new("short", "web", "sha256:bbbbbbbbbbbb", "exited", "Exited", "")
        ]);

        Assert.All(model.Items.Where(row => row.Id == digest), row =>
        {
            Assert.Equal(2, row.ContainerCount);
            Assert.Equal("In use by 2 containers", row.Usage);
        });
        Assert.Equal(1, Assert.Single(model.Items, row => row.Id == otherDigest).ContainerCount);
    }

    [Theory]
    [InlineData("example/missing:stable")]
    [InlineData("aaaaaaaaaaa")]
    [InlineData("sha256:aaaaaaaaaaa")]
    [InlineData("")]
    public void UnresolvedContainerReferencesNeverBecomeUnusedOrExactCounts(string reference)
    {
        var model = NewModel();
        model.Apply([tagged, dangling],
            [new("known", "web", digest, "running", "", ""), new("unknown", "old", reference, "exited", "", "")]);

        Assert.All(model.Items, row =>
        {
            Assert.Null(row.ContainerCount);
            Assert.Equal("Usage unknown", row.Usage);
            Assert.True(row.IsUsageUnknown);
            Assert.Equal("Image identity could not be resolved unambiguously.", row.UsageHelp);
        });
    }

    [Fact]
    public void AmbiguousTagsAndShortIdsStayUnknown()
    {
        var differentImage = tagged with { Id = otherDigest };
        var ambiguousTag = ImageUsage.CountContainers([tagged, differentImage],
            [new("one", "web", "example/web:stable", "running", "", "")]);
        var collision = digest[..19] + new string('b', 52);
        var ambiguousShortId = ImageUsage.CountContainers([tagged, tagged with { Id = collision }],
            [new("one", "web", "sha256:aaaaaaaaaaaa", "exited", "", "")]);

        Assert.Null(ambiguousTag);
        Assert.Null(ambiguousShortId);
    }

    [Fact]
    public void MissingInventoryAndNonDigestImageIdentityAreUnknownButEmptyInventoryIsKnown()
    {
        Assert.Null(ImageUsage.CountContainers(tagged, null));
        Assert.Null(ImageUsage.CountContainers(tagged with { Id = "sha256:aaaa" }, []));
        Assert.Equal(0, ImageUsage.CountContainers(tagged, []));
        Assert.Equal(1, ImageUsage.CountContainers(tagged, [new("one", "web", digest, "exited", "", "")]));
    }

    [Fact]
    public void FullDigestComparisonDoesNotUsePrefixesOrRepositoryTags()
    {
        var sibling = tagged with { Id = digest[..^1] + "b" };
        var counts = ImageUsage.CountContainers([tagged, sibling],
            [new("one", "web", digest, "exited", "", "")]);

        Assert.NotNull(counts);
        Assert.Equal(1, counts[digest]);
        Assert.Equal(0, counts[sibling.Id]);
    }

    [Theory]
    [InlineData("sha256:", 'g', 64)]
    [InlineData("sha256:", 'A', 64)]
    [InlineData("sha256:", '/', 64)]
    [InlineData("sha256:", ':', 64)]
    [InlineData("sha256:", 'é', 64)]
    [InlineData("sha256:", '\n', 64)]
    [InlineData("sha256:", 'a', 63)]
    [InlineData("sha256:", 'a', 65)]
    [InlineData("SHA256:", 'a', 64)]
    [InlineData("sha512:", 'a', 64)]
    [InlineData("sha256/", 'a', 64)]
    public void InvalidDigestBoundariesRemainUnknownForImagesAndContainerReferences(string prefix, char last, int length)
    {
        var invalidDigest = prefix + new string('a', length - 1) + last;

        Assert.Null(ImageUsage.CountContainers(tagged with { Id = invalidDigest }, []));
        Assert.Null(ImageUsage.CountContainers(tagged, [new("one", "web", invalidDigest, "exited", "", "")]));
    }

    [Theory]
    [InlineData(" EXAMPLE/WEB ", "stable")]
    [InlineData("STABLE", "stable")]
    [InlineData("bbbbbbbb", "<none>")]
    public void SearchMatchesRepositoryTagAndId(string query, string expectedTag)
    {
        var model = NewModel();
        model.Apply([tagged, dangling], []);
        model.SearchText = query;

        Assert.Equal(expectedTag, Assert.Single(model.Items).Tag);
        Assert.False(model.IsEmpty);
    }

    [Theory]
    [InlineData(0, "a", "z")]
    [InlineData(1, "z", "a")]
    [InlineData(2, "z", "a")]
    [InlineData(3, "a", "z")]
    [InlineData(4, "a", "z")]
    [InlineData(5, "z", "a")]
    public void SortingUsesTheSelectedFieldAndSurvivesFiltering(int sortIndex, string first, string second)
    {
        var model = NewModel();
        model.Apply([tagged with { Repository = "z", Tag = "a", Id = otherDigest },
            tagged with { Repository = "a", Tag = "z" }], []);
        model.SortIndex = sortIndex;
        model.SearchText = " ";
        Assert.Equal(new[] { first, second }, model.Items.Select(row => row.Repository));
    }

    [Theory]
    [InlineData(6, "a", "b", "c")]
    [InlineData(7, "b", "a", "c")]
    [InlineData(8, "b", "a", "c")]
    [InlineData(9, "c", "a", "b")]
    [InlineData(10, "c", "b", "a")]
    [InlineData(11, "a", "b", "c")]
    public void CreatedSizeAndUsageSortInBothDirectionsWithUnknownValuesLast(
        int sortIndex, string first, string second, string third)
    {
        var images = new[]
        {
            new ImageSummary(digest, "a", "stable", "1 GB", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            new ImageSummary(otherDigest, "b", "stable", "512 MB", new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            new ImageSummary("sha256:" + new string('c', 64), "c", "stable", "1.5 GB")
        };
        var containers = new[]
        {
            new ContainerSummary("a1", "a", "a:stable", "running", "", ""),
            new ContainerSummary("a2", "a", "a:stable", "exited", "", ""),
            new ContainerSummary("b1", "b", "b:stable", "exited", "", "")
        };
        var model = NewModel();
        model.Apply(images, containers);
        model.SortIndex = sortIndex;

        Assert.Equal(new[] { first, second, third }, model.Items.Select(row => row.Repository));
    }

    [Fact]
    public void CliImageFixtureFlowsThroughParserIntoViewModel()
    {
        var output = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "image-list.json"));
        var images = WslcJson.ParseImages(output);
        var model = NewModel();
        model.Apply(images,
        [
            new("tag", "web", "example/web:stable", "running", "", ""),
            new("digest", "web", $"example/web@{digest}", "exited", "", ""),
            new("short", "api", "sha256:bbbbbbbbbbbb", "exited", "", "")
        ]);

        Assert.Equal(4, model.Items.Count);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 13, 45, 0, TimeSpan.Zero),
            Assert.Single(model.Items, row => row.Tag == "stable").CreatedAt);
        Assert.Equal("Not reported", Assert.Single(model.Items, row => row.Tag == "latest").CreatedText);
        Assert.Equal("Not reported", Assert.Single(model.Items, row => row.Tag == "v2").CreatedText);
        Assert.All(model.Items.Where(row => row.Id == digest), row => Assert.Equal(2, row.ContainerCount));
        Assert.Equal(1, Assert.Single(model.Items, row => row.Tag == "v2").ContainerCount);
    }

    [Theory]
    [InlineData("10.4 GB", "9.7 GB")]
    [InlineData("10.4GB", "9.7 GB")]
    [InlineData("1024 B", "1 KB")]
    [InlineData("1 KiB", "1 KB")]
    public void RuntimeSizesUseTheSharedBinaryDisplayFormat(string reported, string expected)
    {
        Assert.Equal(expected, ImagesViewModel.FormatSize(reported));

        var model = NewModel();
        model.Apply([tagged with { Size = reported }], []);

        Assert.Equal(expected,
            ImagesViewModel.RowAccessibleName(Assert.Single(model.Items), LocalizationTests.English).Split(", ")[1]);
    }

    [Fact]
    public async Task PullOutcomeSuppressesTheStaleInlineInventorySentence()
    {
        var inventory = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var model = new ImagesViewModel(LocalizationTests.English, inventory) { CanRefresh = true };
        model.Apply([tagged], []);
        inventory.Invalidate(InventoryStaleReason.ImagePull);
        Assert.Equal(LocalizationTests.English.GetString("ImagesStaleAfterPull"), model.InventoryStatus);
        Assert.True(model.IsStatusVisible);

        model.Pull.HasRunningOwner = true;
        var statusNotifications = new List<string?>();
        model.PropertyChanged += (_, args) => statusNotifications.Add(args.PropertyName);
        await model.Pull.RunAsync(new(70, "PodWin"), (_, _) => Task.CompletedTask, CancellationToken.None);

        Assert.True(model.Outcome.IsOpen);
        Assert.False(model.IsStatusVisible);
        Assert.Contains(nameof(model.IsStatusVisible), statusNotifications);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, true)]
    public async Task InventoryCaptionVisibilityHasExactlyOnePullAwareSurface(
        bool statusVisible, bool pulling, bool toolbarVisible, bool pullVisible)
    {
        var model = NewModel();
        model.Apply(statusVisible ? [tagged] : [], []);
        Task? pending = null;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (pulling)
            pending = model.Pull.RunAsync(new(70, "PodWin"), (_, _) => completion.Task, CancellationToken.None);

        Assert.Equal(statusVisible, model.IsStatusVisible);
        Assert.Equal(toolbarVisible, model.IsToolbarStatusVisible);
        Assert.Equal(pullVisible, model.IsPullInventoryStatusVisible);
        Assert.False(model.IsToolbarStatusVisible && model.IsPullInventoryStatusVisible);

        if (pending is not null)
        {
            completion.SetResult();
            await pending;
        }
    }

    [Fact]
    public async Task InventoryCaptionVisibilityNotifiesForPullAndInventoryStateChanges()
    {
        var model = NewModel();
        model.Apply([tagged], []);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = model.Pull.RunAsync(new(70, "PodWin"), (_, _) => completion.Task, CancellationToken.None);
        Assert.Contains(nameof(model.IsToolbarStatusVisible), changed);
        Assert.Contains(nameof(model.IsPullInventoryStatusVisible), changed);
        changed.Clear();
        completion.SetResult();
        await pending;

        Assert.Contains(nameof(model.IsToolbarStatusVisible), changed);
        Assert.Contains(nameof(model.IsPullInventoryStatusVisible), changed);
        changed.Clear();
        model.Apply([], []);
        Assert.Contains(nameof(model.IsToolbarStatusVisible), changed);
        Assert.Contains(nameof(model.IsPullInventoryStatusVisible), changed);
    }

    [Fact]
    public void ImageColumnsUseSingleLineHeadersAndTheSharedWidthTokens()
    {
        var page = System.Xml.Linq.XDocument.Load(Path.Combine(
            SourceTree.Root(), @"src\PodWin.App\ImagesPage.xaml"));
        System.Xml.Linq.XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var headers = page.Descendants(ui + "TextBlock")
            .Where(element => ((string?)element.Attribute(x + "Uid"))?
                .StartsWith("ImagesColumn", StringComparison.Ordinal) == true)
            .ToArray();

        Assert.Equal(7, headers.Length);
        Assert.All(headers, element => Assert.Equal("NoWrap", (string?)element.Attribute("TextWrapping")));
        Assert.DoesNotContain(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagesDetails");
        Assert.Contains("3*", page.Descendants(ui + "GridLength")
            .Single(element => (string?)element.Attribute(x + "Key") == "PodWinImageRepositoryColumnWidth").Value);
        Assert.Contains("72", page.Descendants(ui + "GridLength")
            .Single(element => (string?)element.Attribute(x + "Key") == "PodWinImageActionsColumnWidth").Value);
    }

    [Fact]
    public async Task ImageInventoryStatesDistinguishEmptyFailedAndStaleSnapshots()
    {
        var containers = new ContainersViewModel(LocalizationTests.English);
        var model = new ImagesViewModel(LocalizationTests.English, containers);
        Assert.Equal("Not connected. Image inventory is unknown.", model.InventoryStatus);

        var failure = new IOException("fixture read failure");
        var failedRead = containers.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(failure), CancellationToken.None);
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => failedRead));
        Assert.Equal(InventoryEmptyKind.Unavailable, model.EmptyStateKind);
        Assert.Equal("Image inventory unavailable", model.EmptyStateTitle);
        Assert.Contains("not an empty result", model.EmptyStateSubtitle);

        containers.Apply([new("container", "web", digest, "exited", "", "")]);
        model.Apply([tagged], [new("container", "web", digest, "exited", "", "")]);
        model.SearchText = "missing";
        Assert.True(model.IsEmpty);
        Assert.Equal(InventoryEmptyKind.NoMatches, model.EmptyStateKind);
        Assert.Equal("No matching images", model.EmptyStateTitle);
        Assert.Equal("Change or clear the filters.", model.EmptyStateSubtitle);

        var staleFailure = new IOException("fixture refresh failure");
        var staleRead = containers.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(staleFailure), CancellationToken.None);
        Assert.Same(staleFailure, await Assert.ThrowsAsync<IOException>(() => staleRead));
        Assert.Contains("Stale", model.InventoryStatus);
        Assert.Equal(InventoryEmptyKind.Stale, model.EmptyStateKind);
        Assert.Contains("No last-known images match your filters.", model.EmptyStateSubtitle);
    }

    [Fact]
    public void DanglingMeansUntaggedNotUnusedAndFiltersPersistAcrossSnapshots()
    {
        var model = NewModel();
        model.Apply([tagged, dangling], [new("one", "old", otherDigest, "exited", "", "")]);
        model.DanglingOnly = true;
        Assert.Equal(1, Assert.Single(model.Items).ContainerCount);
        model.SearchText = "missing";
        Assert.True(model.IsEmpty);
        Assert.Equal(InventoryEmptyKind.NoMatches, model.EmptyStateKind);
        Assert.Equal("No matching images", model.EmptyStateTitle);
        model.Apply([]);
        Assert.Equal(InventoryEmptyKind.NoItems, model.EmptyStateKind);
        model.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.Equal("Connect a WSLc session", model.EmptyStateTitle);
        Assert.True(model.DanglingOnly);
        Assert.Equal("missing", model.SearchText);
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData("", "<none>", true)]
    [InlineData("<none>", "", true)]
    [InlineData("<none>", "<none>", true)]
    [InlineData("example/web", "stable", false)]
    [InlineData("example/web", "<none>", false)]
    [InlineData("<none>", "stable", false)]
    [InlineData("", "stable", false)]
    [InlineData("example/web", "", false)]
    public void DanglingFilterAndPrunePreviewUseTheSameReferenceDefinition(
        string repository,
        string tag,
        bool expectedDangling)
    {
        var image = new ImageSummary(digest, repository, tag, "12 MB");
        var model = NewModel();
        model.Apply([image], []);
        model.DanglingOnly = true;

        var item = Assert.Single(model.InventoryItems!);
        Assert.Equal(expectedDangling, image.IsDangling);
        Assert.Equal(expectedDangling, item.IsDangling);
        Assert.Equal(expectedDangling, model.Items.Contains(item));

        var plan = ImageMutationPlanner.CreatePrunePreview(
            new Inventory([], [image], DateTimeOffset.UtcNow));
        var expectedTargets = expectedDangling ? new[] { image.Id } : Array.Empty<string>();
        Assert.Equal(expectedTargets, plan.Targets.Select(target => target.ImageId));
    }

    [Fact]
    public void RowActionNameUsesShortIdAndTooltipOmitsId()
    {
        var first = ImagesViewModel.RowActionName("example/web", "stable", digest, LocalizationTests.English);
        var second = ImagesViewModel.RowActionName("example/web", "stable", otherDigest, LocalizationTests.English);

        Assert.Equal("More actions for example/web:stable (aaaaaaaaaaaa)", first);
        Assert.Equal("More actions for example/web:stable (bbbbbbbbbbbb)", second);
        Assert.NotEqual(first, second);
        Assert.DoesNotContain("sha256:", first);
        Assert.DoesNotContain(digest, first);
        Assert.Equal("More actions for example/web:stable",
            ImagesViewModel.RowActionTooltip("example/web", "stable", LocalizationTests.English));
        Assert.Equal("More actions for example/web:Not reported (aaaaaaaaaaaa)",
            ImagesViewModel.RowActionName("example/web", " ", digest, LocalizationTests.English));
        Assert.Equal("More actions for example/web:Not reported",
            ImagesViewModel.RowActionTooltip("example/web", " ", LocalizationTests.English));
    }

    [Fact]
    public void RowIdentityShowsATwelveCharacterDigestAndKeepsTheCopyReference()
    {
        var item = new ImageListItem(tagged, 0, "Not reported", "Not in use");
        Assert.Equal("aaaaaaaaaaaa", item.ShortId);
        Assert.Equal(digest, item.Id);
        Assert.Equal("example/web:stable", item.Reference);

        var external = tagged with { Id = "smoke-pulled-image" };
        Assert.Equal("smoke-pulled-image", new ImageListItem(external, null, "", "").ShortId);
        Assert.Empty(new ImageListItem(dangling, 0, "", "").Reference);
    }

    [Fact]
    public void RowAccessibleNameUsesReadableFieldsAndNeverTheDigest()
    {
        var item = new ImageListItem(
            new ImageSummary("sha256:fedcba9876543210", "smoke", "latest", "1048576 B"), 1, "Not reported", "In use by 1 container");
        Assert.Equal("smoke:latest, 1 MB, In use by 1 container",
            ImagesViewModel.RowAccessibleName(item, LocalizationTests.English));

        var empty = new ImageListItem(new ImageSummary("sha256:abc", "", " ", ""), 0, "Not reported", "Not in use");
        Assert.Equal("Not reported:Not reported, Not reported, Not in use",
            ImagesViewModel.RowAccessibleName(empty, LocalizationTests.English));
    }

    private static ImagesViewModel NewModel() => new(LocalizationTests.English);
}
