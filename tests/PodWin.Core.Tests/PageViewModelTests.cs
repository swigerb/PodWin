using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class PageViewModelTests
{
    private static readonly ContainerSummary web = new("1", "web", "nginx", "running", "Up", "80");
    private static readonly ContainerSummary database = new("2", "database", "postgres", "stopped", "Exited", "");

    private sealed class CountingContainerRows(IReadOnlyList<ContainerSummary> rows) : IReadOnlyList<ContainerSummary>
    {
        public int VisitedRows { get; private set; }
        public int Count => rows.Count;
        public ContainerSummary this[int index] => rows[index];

        public IEnumerator<ContainerSummary> GetEnumerator()
        {
            foreach (var row in rows)
            {
                VisitedRows++;
                yield return row;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Theory]
    [InlineData(RuntimeAvailability.PrerequisitesBlocked)]
    [InlineData(RuntimeAvailability.UnavailableOnThisPc)]
    public void InventoryToolbarVisibilityFollowsConnectionAndRuntimeAvailability(
        RuntimeAvailability unavailable)
    {
        var model = new ContainersViewModel(LocalizationTests.English);

        Assert.False(model.IsInventoryToolbarVisible);
        model.RuntimeAvailability = unavailable;
        model.Apply([]);
        Assert.False(model.IsInventoryToolbarVisible);

        model.RuntimeAvailability = RuntimeAvailability.Available;
        Assert.True(model.IsInventoryToolbarVisible);
    }

    [Theory]
    [InlineData(RuntimeAvailability.PrerequisitesBlocked)]
    [InlineData(RuntimeAvailability.UnavailableOnThisPc)]
    public void InventoryToolbarCollapsesForDisconnectedGatedAndFailedStates(RuntimeAvailability unavailable)
    {
        var model = new ContainersViewModel(LocalizationTests.English);

        model.Apply(null);
        Assert.False(model.IsInventoryToolbarVisible);

        model.Apply([]);
        Assert.True(model.IsInventoryToolbarVisible);
        model.RuntimeAvailability = unavailable;
        Assert.False(model.IsInventoryToolbarVisible);

        model.RuntimeAvailability = RuntimeAvailability.Available;
        model.Apply(null);
        model.Invalidate();
        Assert.Equal(InventoryEmptyKind.Unavailable, model.EmptyStateKind);
        Assert.False(model.IsInventoryToolbarVisible);
    }

    [Fact]
    public void SetupCardSuppressionHidesOnlyTheDisconnectedEmptyStateAndToolbar()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        Assert.True(model.IsDisconnectedEmptyStateVisible);

        model.SuppressDisconnectedEmptyState = true;

        Assert.False(model.IsDisconnectedEmptyStateVisible);
        Assert.False(model.IsInventoryToolbarVisible);

        model.Apply([]);
        Assert.True(model.IsDisconnectedEmptyStateVisible);
        Assert.False(model.IsInventoryToolbarVisible);
    }

    [Fact]
    public void PrerequisitePanelSuppressionHidesOnlyTheBlockedEmptyStateAndNotifies()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;
        model.Apply([]);
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        Assert.True(model.IsDisconnectedEmptyStateVisible);
        model.SuppressPrerequisiteBlockedEmptyState = true;

        Assert.False(model.IsDisconnectedEmptyStateVisible);
        Assert.Contains(nameof(model.SuppressPrerequisiteBlockedEmptyState), changes);
        Assert.Contains(nameof(model.IsDisconnectedEmptyStateVisible), changes);

        changes.Clear();
        model.SuppressPrerequisiteBlockedEmptyState = false;

        Assert.True(model.IsDisconnectedEmptyStateVisible);
        Assert.Contains(nameof(model.IsDisconnectedEmptyStateVisible), changes);
    }

    [Fact]
    public void SetupCardSuppressionKeepsFilterEmptyConnectedContainersVisible()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database]);
        model.SuppressDisconnectedEmptyState = true;
        model.SearchText = "missing";

        Assert.Equal(InventoryEmptyKind.NoMatches, model.EmptyStateKind);
        Assert.Equal(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        Assert.True(model.IsDisconnectedEmptyStateVisible);
    }

    [Fact]
    public async Task ClearFiltersRestoresContainerSnapshotWithoutRuntimeDispatch()
    {
        var runtimeCalls = 0;
        var model = new ContainersViewModel(LocalizationTests.English);
        await model.ReadInventoryAsync(_ =>
        {
            runtimeCalls++;
            return Task.FromResult(new Inventory([web, database], [], DateTimeOffset.UtcNow));
        }, default);
        model.SearchText = "missing";
        model.OnlyRunning = true;

        Assert.Equal(InventoryEmptyKind.NoMatches, model.EmptyStateKind);
        Assert.Equal(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        Assert.Equal("Clear filters", model.EmptyStateActionText);

        model.ClearFiltersCommand.Execute(null);

        Assert.Equal(1, runtimeCalls);
        Assert.Equal("", model.SearchText);
        Assert.False(model.OnlyRunning);
        Assert.Equal(["database", "web"], model.Items.Select(row => row.Name));
        Assert.Equal(ContainerInventoryState.Ready, model.InventoryState);
        Assert.False(model.IsStale);
        Assert.False(model.IsEmptyStateActionVisible);

        model.Invalidate();
        model.SearchText = "missing";
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        model.Apply([]);
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
    }

    [Fact]
    public void FilterUsesNameAndImageAndInvalidatesHiddenSelection()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database]);
        model.CanRefresh = true;
        model.SelectedContainer = database;
        Assert.True(model.CanReadLogs);

        model.SearchText = " NGINX ";

        Assert.Equal(web, Assert.Single(model.Items));
        Assert.Null(model.SelectedContainer);
        Assert.False(model.CanReadLogs);
        Assert.False(model.IsEmpty);
        model.SearchText = "DATA";
        Assert.Equal(database, Assert.Single(model.Items));
    }

    [Fact]
    public void SearchAndOnlyRunningCombineAndCanBeClearedIndependently()
    {
        var worker = new ContainerSummary("3", "worker", "postgres", "RUNNING", "Up", "");
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([worker, web, database]);
        model.SearchText = " POSTGRES ";
        Assert.Equal(["2", "3"], model.Items.Select(row => row.Id));
        model.OnlyRunning = true;
        Assert.Equal(worker, Assert.Single(model.Items));
        Assert.Equal(1, model.FilteredCount);
        Assert.Equal(3, model.TotalCount);
        Assert.Equal("Snapshot · 1 of 3 containers", model.ItemCountText);

        model.SearchText = " WEB ";
        Assert.Equal(web, Assert.Single(model.Items));
        model.SearchText = "  ";
        Assert.Equal(["1", "3"], model.Items.Select(row => row.Id));
        model.OnlyRunning = false;
        Assert.Equal(["2", "1", "3"], model.Items.Select(row => row.Id));
        Assert.Equal("Snapshot · 3 of 3 containers", model.ItemCountText);
    }

    [Theory]
    [InlineData("running", true)]
    [InlineData("RuNnInG", true)]
    [InlineData("stopped", false)]
    [InlineData("exited", false)]
    [InlineData("paused", false)]
    [InlineData("restarting", false)]
    [InlineData("not-running", false)]
    [InlineData(" running ", false)]
    [InlineData("", false)]
    public void OnlyRunningMatchesExactStateNotStatus(string state, bool included)
    {
        var model = new ContainersViewModel(LocalizationTests.English) { OnlyRunning = true };
        var row = web with { State = state, Status = included ? "Exited" : "running" };
        model.Apply([row]);
        Assert.Equal(included ? new[] { row } : Array.Empty<ContainerSummary>(), model.Items);
        Assert.Equal(!included, model.IsEmpty);
        Assert.Equal(included ? 1 : 0, model.FilteredCount);
        Assert.Equal(1, model.TotalCount);
    }

    [Theory]
    [InlineData(0, "A,a,c,d")]
    [InlineData(1, "d,c,A,a")]
    [InlineData(2, "c,d,A,a")]
    [InlineData(3, "d,c,A,a")]
    public void SortUsesCaseInsensitiveKeysAndOrdinalIdTiebreaker(int sortIndex, string expected)
    {
        ContainerSummary[] rows =
        [
            new("a", "alpha", "z-image", "running", "", ""),
            new("d", "Zeta", "a-image", "created", "", ""),
            new("A", "ALPHA", "Z-image", "RUNNING", "", ""),
            new("c", "beta", "A-image", "exited", "", "")
        ];
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply(rows);
        model.SortIndex = sortIndex;
        Assert.Equal(expected.Split(','), model.Items.Select(row => row.Id));
        model.Apply(rows.Reverse().ToArray());
        Assert.Equal(expected.Split(','), model.Items.Select(row => row.Id));
    }

    [Fact]
    public void SortingAndUnchangedRefreshRetainSelectionButFilteringAndChangedRowsInvalidateIt()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([web, database]);
        model.SelectedContainer = database;
        model.SortIndex = 1;
        Assert.Same(database, model.SelectedContainer);
        Assert.True(model.CanReadLogs);
        model.OnlyRunning = true;
        Assert.Null(model.SelectedContainer);
        Assert.False(model.CanReadLogs);
        model.SelectedContainer = web;
        model.Apply([web with { }, database]);
        Assert.Same(web, model.SelectedContainer);
        var restarted = web with { Status = "Up 1 second" };
        model.Apply([restarted, database]);
        Assert.Null(model.SelectedContainer);
        Assert.False(model.CanReadLogs);

        model.SearchText = " NGINX ";
        model.SelectedContainer = restarted;
        Assert.Same(restarted, model.SelectedContainer);
        model.Apply(null);
        Assert.Null(model.SelectedContainer);
        Assert.False(model.CanReadLogs);
        Assert.Empty(model.Items);
        Assert.Equal(0, model.FilteredCount);
        Assert.Equal(0, model.TotalCount);
        Assert.Equal("Container count unknown", model.ItemCountText);
        Assert.Equal(" NGINX ", model.SearchText);
        Assert.True(model.OnlyRunning);
        Assert.Equal(1, model.SortIndex);
    }

    [Fact]
    public void CountsNotifyAfterInventoryAndFilterChanges()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        var counts = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.ItemCountText))
                counts.Add(model.ItemCountText);
        };
        model.Apply([web, database]);
        model.OnlyRunning = true;
        model.SearchText = "missing";
        model.Apply([]);
        model.Apply(null);
        Assert.Equal(["Snapshot · 2 of 2 containers", "Snapshot · 1 of 2 containers",
            "Snapshot · 0 of 2 containers", "Snapshot · 0 of 0 containers", "Container count unknown"], counts);
    }

    [Fact]
    public void SelectionPaneTextFollowsSelectionCount()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        var texts = new List<string>();
        var hasRows = new List<bool>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.SelectionPaneText))
                texts.Add(model.SelectionPaneText);
            if (e.PropertyName == nameof(model.HasRows))
                hasRows.Add(model.HasRows);
        };

        model.Apply([web, database]);
        Assert.Equal([true], hasRows);
        var hint = model.SelectionPaneText;
        Assert.False(string.IsNullOrWhiteSpace(hint));

        model.SetSelection([web]);
        Assert.Equal(model.SelectedDetails, model.SelectionPaneText);
        Assert.Contains(web.Id, model.SelectionPaneText);

        model.SetSelection([web, database]);
        var multiple = model.SelectionPaneText;
        Assert.NotEqual(hint, multiple);
        Assert.NotEqual(model.SelectedDetails, multiple);

        texts.Clear();
        model.SetSelection([]);
        Assert.Equal(hint, model.SelectionPaneText);
        Assert.Equal([hint], texts);

        model.Apply([]);
        Assert.Equal([true, false], hasRows);
        Assert.False(model.HasRows);
    }

    [Fact]
    public void SelectionTargetTextNamesOnlyASingleSelection()
    {
        var unnamed = new ContainerSummary("3", " ", "alpine", "running", "Up", "");
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database, unnamed]);

        Assert.Equal("", model.SelectionTargetText);
        Assert.False(model.HasSingleSelection);

        model.SetSelection([web]);
        Assert.Equal("Selected: web", model.SelectionTargetText);
        Assert.True(model.HasSingleSelection);

        model.SetSelection([unnamed]);
        Assert.Equal("Selected: 3", model.SelectionTargetText);
        Assert.True(model.HasSingleSelection);

        model.SetSelection([web, database]);
        Assert.Equal("", model.SelectionTargetText);
        Assert.False(model.HasSingleSelection);
    }

    [Fact]
    public void SelectionTargetAndSingleSelectionNotifyOnSelectionChange()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database]);
        var changed = new List<string>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);

        model.SetSelection([web]);
        Assert.Contains(nameof(model.SelectionTargetText), changed);
        Assert.Contains(nameof(model.HasSingleSelection), changed);

        changed.Clear();
        model.SetSelection([web, database]);
        Assert.Contains(nameof(model.SelectionTargetText), changed);
        Assert.Contains(nameof(model.HasSingleSelection), changed);
    }

    [Fact]
    public void FiveHundredSyntheticContainersProduceExactFilteredAndSortedResults()
    {
        var rows = Enumerable.Range(0, 500).Select(index => new ContainerSummary(
            $"id{index:D3}", $"container{index:D3}", index % 5 == 0 ? "needle" : "other",
            index % 2 == 0 ? "running" : "exited", "", "")).Reverse().ToArray();
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply(rows);
        Assert.Equal(Enumerable.Range(0, 500).Select(index => $"id{index:D3}"),
            model.Items.Select(row => row.Id));
        Assert.Equal("Snapshot · 500 of 500 containers", model.ItemCountText);
        model.SearchText = " NEEDLE ";
        Assert.Equal(100, model.FilteredCount);
        model.OnlyRunning = true;
        model.SortIndex = 1;
        Assert.Equal(Enumerable.Range(0, 50).Reverse().Select(index => $"id{index * 10:D3}"),
            model.Items.Select(row => row.Id));
        Assert.Equal(50, model.FilteredCount);
        Assert.Equal(500, model.TotalCount);
        Assert.Equal("Snapshot · 50 of 500 containers", model.ItemCountText);
        model.SearchText = "";
        model.OnlyRunning = false;
        Assert.Equal(Enumerable.Range(0, 500).Reverse().Select(index => $"id{index:D3}"),
            model.Items.Select(row => row.Id));
        Assert.Equal("Snapshot · 500 of 500 containers", model.ItemCountText);
    }

    [Theory]
    [InlineData("en-US", 0, "0 of 0 containers")]
    [InlineData("en-US", 1, "1 of 1 container")]
    [InlineData("en-US", 2, "2 of 2 containers")]
    [InlineData("en-US", 1000, "1,000 of 1,000 containers")]
    [InlineData("de-DE", 0, "0 of 0 containers")]
    [InlineData("de-DE", 1, "1 of 1 container")]
    [InlineData("de-DE", 2, "2 of 2 containers")]
    [InlineData("de-DE", 1000, "1.000 of 1.000 containers")]
    public void ContainerCaptionUsesCultureAwareGroupedCountsAndPluralizesByTheTotal(
        string cultureName, int count, string expectedCount)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var rows = Enumerable.Range(0, count).Select(index =>
                new ContainerSummary($"id-{index}", $"container-{index}", "image", "running", "Up", "")).ToArray();
            var model = new ContainersViewModel(LocalizationTests.English);

            model.Apply(rows);

            Assert.Equal("Snapshot · " + expectedCount, model.ItemCountText);
            model.SetSelection(rows);
            Assert.Equal(count > 1
                    ? string.Format(CultureInfo.CurrentCulture, "{0:N0} selected", count)
                    : "",
                model.SelectionCountText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FiveHundredContainerFiltersSortAndSelectionUseBoundedInventoryScans()
    {
        var rows = new CountingContainerRows(Enumerable.Range(0, 500).Select(index => new ContainerSummary(
            $"full-id-{index:D3}", $"container{index:D3}", index % 5 == 0 ? "needle" : "other",
            index % 2 == 0 ? "running" : "stopped", "", "")).Reverse().ToArray());
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply(rows);
        model.SetSelection(model.Items);
        model.SearchText = " NEEDLE ";
        model.OnlyRunning = true;
        model.SortIndex = 1;

        Assert.Equal(Enumerable.Range(0, 50).Reverse().Select(index => $"full-id-{index * 10:D3}"),
            model.Items.Select(row => row.Id));
        Assert.Equal(model.Items, model.SelectedContainers);
        Assert.Equal(50, model.FilteredCount);

        var visitsAfterFiltering = rows.VisitedRows;
        Assert.InRange(visitsAfterFiltering, rows.Count, rows.Count * 5);
        Assert.True(model.CanCopyIds);
        Assert.Equal(string.Join(Environment.NewLine, model.Items.Select(row => row.Id)), model.GetSelectedIds());
        Assert.Equal(visitsAfterFiltering, rows.VisitedRows);
    }

    [Fact]
    public async Task UnchangedThousandRowRefreshDoesNoRowChurn()
    {
        static ContainerSummary[] Create() => Enumerable.Range(0, 1000).Select(index => new ContainerSummary(
            $"full-id-{index:D4}", $"container{index:D4}", "image", "running", "Up", "")).ToArray();
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply(Create());
        var items = model.Items;
        var rows = new CountingContainerRows(Create());

        await model.ReadInventoryAsync(_ => Task.FromResult(new Inventory(rows, [], DateTimeOffset.UtcNow)), default);

        Assert.Same(items, model.Items);
        Assert.True(rows.VisitedRows <= rows.Count * 5);
    }

    [Fact]
    public void ContainersDistinguishDisconnectedEmptyAndFilteredEmptyStates()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.Equal("Connect a WSLc session", model.EmptyStateTitle);
        Assert.True(model.IsEmpty);
        model.Apply([]);
        Assert.Equal(InventoryEmptyKind.NoItems, model.EmptyStateKind);
        Assert.Equal("No containers", model.EmptyStateTitle);
        Assert.Equal("This session has no containers.", model.EmptyStateSubtitle);
        model.Apply([web]);
        model.SearchText = "missing";
        Assert.True(model.IsEmpty);
        Assert.Equal(InventoryEmptyKind.NoMatches, model.EmptyStateKind);
        Assert.Equal("No matching containers", model.EmptyStateTitle);
        model.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.Equal("Connect a WSLc session", model.EmptyStateTitle);
        Assert.Equal("missing", model.SearchText);
    }

    [Fact]
    public async Task InitialReadShowsLoadingThenFailureWithoutInventingEmptySuccess()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        var pending = new TaskCompletionSource<Inventory>();
        using var cancellation = new CancellationTokenSource();
        var read = model.ReadInventoryAsync(token =>
        {
            Assert.Equal(cancellation.Token, token);
            return pending.Task;
        }, cancellation.Token);
        Assert.True(model.IsLoading);
        Assert.Equal(ContainerInventoryState.Loading, model.InventoryState);
        Assert.Equal(InventoryEmptyKind.Loading, model.EmptyStateKind);
        Assert.Equal("Reading containers", model.EmptyStateTitle);
        Assert.Equal("Container count unknown", model.ItemCountText);
        pending.SetException(new IOException("secret runtime output"));

        await Assert.ThrowsAsync<IOException>(() => read);

        Assert.Equal(ContainerInventoryState.Failed, model.InventoryState);
        Assert.False(model.IsLoading);
        Assert.Equal(InventoryEmptyKind.Unavailable, model.EmptyStateKind);
        Assert.Contains("not an empty result", model.EmptyStateSubtitle);
        Assert.Contains("unknown", model.InventoryStatus);
        Assert.DoesNotContain("secret", model.InventoryStatus);
        Assert.Equal("Container count unknown", model.ItemCountText);
        Assert.Empty(model.Items);
        Assert.Null(model.CapturedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedRefreshRetainsClearlyStaleSnapshotAndRestoresSuccess(bool empty)
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var captured = new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
        var snapshot = new Inventory(empty ? [] : [web, database], [], captured);
        Assert.Same(snapshot, await model.ReadInventoryAsync(_ => Task.FromResult(snapshot), default));
        model.SearchText = " NGINX ";
        model.OnlyRunning = true;
        model.SortIndex = 1;
        model.SelectedContainer = empty ? null : web;
        var pending = new TaskCompletionSource<Inventory>();
        var read = model.ReadInventoryAsync(_ => pending.Task, default);
        Assert.True(model.IsLoading);
        Assert.Contains("last known", model.InventoryStatus);
        Assert.Contains("(last known)", model.ItemCountText);
        Assert.False(model.CanReadLogs);
        pending.SetException(new IOException("do not display"));
        await Assert.ThrowsAsync<IOException>(() => read);

        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.Empty(model.InventoryStatus);
        Assert.False(model.IsStatusVisible);
        Assert.Equal(captured, model.CapturedAt);
        Assert.Equal(Caption(empty ? "0 of 0 containers (last known)" : "1 of 2 containers (last known)", captured),
            model.ItemCountText);
        Assert.Equal(empty ? Array.Empty<ContainerSummary>() : [web], model.Items);
        Assert.False(model.CanReadLogs);
        // A non-empty stale snapshot keeps its rows visible, so no empty state is shown until filters remove them.
        Assert.Equal(empty ? InventoryEmptyKind.Stale : InventoryEmptyKind.None, model.EmptyStateKind);
        if (empty)
            Assert.Equal("Last-known inventory unavailable", model.EmptyStateTitle);
        if (empty)
            Assert.Contains("The last successful inventory was empty", model.EmptyStateSubtitle);
        model.SearchText = "missing";
        Assert.Equal(InventoryEmptyKind.Stale, model.EmptyStateKind);
        if (empty)
            Assert.Contains("current state is unknown", model.EmptyStateSubtitle);
        else
            Assert.Equal("No last-known containers match your filter.", model.EmptyStateSubtitle);

        await model.ReadInventoryAsync(_ => Task.FromResult(new Inventory([], [], captured.AddMinutes(1))), default);

        Assert.Equal(ContainerInventoryState.Ready, model.InventoryState);
        Assert.Equal(InventoryEmptyKind.NoItems, model.EmptyStateKind);
        Assert.Equal("No containers", model.EmptyStateTitle);
        Assert.Equal(Caption("0 of 0 containers", captured.AddMinutes(1)), model.ItemCountText);
        Assert.DoesNotContain("Stale", model.InventoryStatus);
        Assert.Equal(captured.AddMinutes(1), model.CapturedAt);
        Assert.Null(model.SelectedContainer);
        Assert.True(model.OnlyRunning);
        Assert.Equal(1, model.SortIndex);
        Assert.Equal("missing", model.SearchText);
        model.Apply(null);
        Assert.Equal(ContainerInventoryState.Unknown, model.InventoryState);
        Assert.Null(model.CapturedAt);
        Assert.Equal("Container count unknown", model.ItemCountText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledReadIsNeverSuccessfulEmptyInventory(bool retainRows)
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        if (retainRows)
            model.Apply([web]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.ReadInventoryAsync(token => Task.FromCanceled<Inventory>(token), cancellation.Token));
        Assert.Equal(retainRows ? ContainerInventoryState.Stale : ContainerInventoryState.Failed, model.InventoryState);
        Assert.False(model.IsLoading);
        if (retainRows)
            Assert.Empty(model.InventoryStatus);
        else
            Assert.Contains("canceled", model.InventoryStatus, StringComparison.Ordinal);
        Assert.Equal(retainRows ? new[] { web } : [], model.Items);
    }

    [Fact]
    public async Task RestoredNonemptyInventoryKeepsCombinedFiltersAndNotifiesStateBindings()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { SearchText = "NGINX", OnlyRunning = true, SortIndex = 1, CanRefresh = true };
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        await Assert.ThrowsAsync<IOException>(() => model.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(new IOException()), default));
        await model.ReadInventoryAsync(_ => Task.FromResult(new Inventory([database, web], [], DateTimeOffset.UtcNow)), default);
        Assert.Equal(web, Assert.Single(model.Items));
        Assert.StartsWith("Snapshot · 1 of 2 containers · ", model.ItemCountText);
        model.SelectedContainer = web;
        Assert.True(model.CanReadLogs);
        foreach (var property in new[] { nameof(model.InventoryState), nameof(model.InventoryStatus),
                     nameof(model.IsLoading), nameof(model.EmptyStateTitle), nameof(model.ItemCountText),
                     nameof(model.CanReadLogs), nameof(model.SelectedDetails), nameof(model.HasSelection) })
            Assert.Contains(property, changes);
    }

    [Fact]
    public void DetailsPreserveFullIdentityAndMissingFieldsWithoutClaimingInspectData()
    {
        var id = new string('a', 64);
        var row = new ContainerSummary(id, "full name", "registry.example/image:tag", "", null!, " ");
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([row]);
        model.SelectedContainer = row;
        Assert.True(model.HasSelection);
        Assert.Equal($"Container ID: {id}\nName: full name\nImage: registry.example/image:tag\n" +
            "State: Not reported\nStatus: Not reported\nPorts: Not reported", model.SelectedDetails);
        model.SearchText = "missing";
        Assert.False(model.HasSelection);
        Assert.Equal("", model.SelectedDetails);
        model.Apply([row with { Name = null!, Image = null! }]);
        model.SearchText = "";
        Assert.Single(model.Items);
    }

    [Fact]
    public void ImagesDistinguishDisconnectedAndSuccessfulEmptyAndPublishChanges()
    {
        var model = new ImagesViewModel(LocalizationTests.English);
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        model.Apply([new("image-id", "repository", "tag", "size")]);
        Assert.False(model.IsEmpty);
        Assert.Equal("image-id", Assert.Single(model.Items).Id);
        model.Apply([]);
        Assert.True(model.IsEmpty);
        Assert.Equal(InventoryEmptyKind.NoItems, model.EmptyStateKind);
        Assert.Equal("No images", model.EmptyStateTitle);
        Assert.Equal("This session has no images.", model.EmptyStateSubtitle);
        model.Apply(null);
        Assert.Equal(InventoryEmptyKind.NotConnected, model.EmptyStateKind);
        Assert.Contains(nameof(model.Items), changes);
        Assert.Contains(nameof(model.IsEmpty), changes);
    }

    [Fact]
    public void LogsRequireBothConnectedAvailabilityAndASelection()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web]);
        model.SelectedContainer = web;
        Assert.False(model.CanReadLogs);
        model.CanRefresh = true;
        Assert.True(model.CanReadLogs);
        model.CanRefresh = false;
        Assert.False(model.CanReadLogs);
        model.Apply(null);
        Assert.Null(model.SelectedContainer);
    }

    [Fact]
    public void MultipleSelectionCopiesFullIdsInVisibleOrderAndPrunesHiddenRows()
    {
        var fullId = new string('b', 64);
        var full = web with { Id = fullId };
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([full, database]);
        model.SetSelection([full, database, full]);
        Assert.Equal("2 selected", model.SelectionCountText);
        Assert.Null(model.SelectedContainer);
        Assert.False(model.CanReadLogs);
        Assert.True(model.CanCopyIds);
        Assert.Equal($"2{Environment.NewLine}{fullId}", model.GetSelectedIds());

        model.SortIndex = 1;
        Assert.Equal([full, database], model.SelectedContainers);
        Assert.Equal($"{fullId}{Environment.NewLine}2", model.GetSelectedIds());
        model.SearchText = "NGINX";
        Assert.Same(full, model.SelectedContainer);
        Assert.True(model.CanReadLogs);
        model.SearchText = "";
        Assert.Same(full, Assert.Single(model.SelectedContainers));
        model.SetSelection([]);
        Assert.False(model.HasSelection);
        Assert.False(model.CanCopyIds);
        Assert.Equal("", model.GetSelectedIds());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-option")]
    [InlineData("id with spaces")]
    [InlineData("id\0target")]
    public void InvalidIdentitiesCannotReadLogsOrCopyButRetainHonestSummary(string id)
    {
        var row = web with { Id = id };
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([row]);
        model.SelectedContainer = row;
        Assert.True(model.CanUseRow(row));
        Assert.False(model.CanUseIdentity(row));
        Assert.False(model.CanReadLogs);
        Assert.False(model.CanCopyIds);
        Assert.Equal("", model.GetSelectedIds());
        Assert.Contains("Container ID:", model.SelectedDetails);
    }

    [Fact]
    public void AmbiguousOrExternalRowsCannotTargetActions()
    {
        var duplicate = web with { Name = "duplicate" };
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([web, duplicate, database]);
        model.SelectedContainer = web;
        Assert.False(model.CanReadLogs);
        Assert.False(model.CanCopyIds);
        Assert.False(model.CanUseIdentity(duplicate));
        model.SelectedContainer = database with { };
        Assert.False(model.HasSelection);
        Assert.False(model.CanUseRow(database with { }));
        model.SetSelection([web, database]);
        Assert.False(model.CanCopyIds);
    }

    [Fact]
    public async Task RefreshFailureReconnectAndSessionInvalidationDiscardAllSelection()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([web, database]);
        model.SetSelection([web, database]);
        var pending = new TaskCompletionSource<Inventory>();
        var read = model.ReadInventoryAsync(_ => pending.Task, default);
        Assert.Equal(2, model.SelectedContainers.Count);
        Assert.False(model.CanUseRow(web));
        Assert.False(model.CanUseIdentity(web));
        Assert.False(model.CanCopyIds);
        pending.SetException(new IOException());
        await Assert.ThrowsAsync<IOException>(() => read);
        Assert.Empty(model.SelectedContainers);
        model.SetSelection([web, database]);
        Assert.False(model.CanReadLogs);
        Assert.False(model.CanCopyIds);
        Assert.False(model.CanUseRows);
        model.Apply([web, database]);
        Assert.True(model.CanCopyIds);
        model.SelectedContainer = web;
        Assert.True(model.CanReadLogs);
        model.Invalidate();
        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.Empty(model.SelectedContainers);
        Assert.False(model.CanUseIdentity(web));
        model.Apply(null);
        model.Apply([web, database]);
        Assert.Empty(model.SelectedContainers);
        model.SelectedContainer = web;
        model.CanRefresh = false;
        Assert.False(model.CanUseRows);
        Assert.False(model.CanCopyIds);
        Assert.False(model.CanReadLogs);
    }

    [Theory]
    [InlineData(InventoryStaleReason.ImagePull, "pull")]
    [InlineData(InventoryStaleReason.ImageLoad, "load")]
    public async Task StaleInventoryUsesImageOperationCopyUntilARefreshFails(InventoryStaleReason reason, string operation)
    {
        var captured = new DateTimeOffset(2026, 5, 4, 13, 30, 0, TimeSpan.Zero);
        var inventory = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var images = new ImagesViewModel(LocalizationTests.English, inventory) { CanRefresh = true };
        var image = new ImageSummary("sha256:" + new string('a', 64), "example/web", "latest", "24 MB");
        inventory.Apply([web], captured);
        images.Apply([image], [web], captured);

        inventory.Invalidate(reason);

        Assert.Equal(reason, inventory.StaleReason);
        Assert.Equal(ContainerInventoryState.Stale, inventory.InventoryState);
        Assert.Empty(inventory.InventoryStatus);
        Assert.False(inventory.IsStatusVisible);
        var message = $"An image {operation} may have changed this inventory";
        Assert.DoesNotContain("Last refresh failed", inventory.StaleSnapshotMessage, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(message, inventory.StaleSnapshotMessage, StringComparison.Ordinal);
        Assert.Contains(captured.ToLocalTime().ToString("g", CultureInfo.CurrentCulture), inventory.StaleSnapshotMessage);
        Assert.Equal(message + ". Refresh to see current images.", images.InventoryStatus);
        Assert.DoesNotContain("read failed", inventory.InventoryStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("read failed", images.InventoryStatus, StringComparison.OrdinalIgnoreCase);

        await Assert.ThrowsAsync<IOException>(() =>
            inventory.ReadInventoryAsync(
                _ => Task.FromException<Inventory>(new IOException("runtime output is not copied")),
                CancellationToken.None));

        Assert.Equal(InventoryStaleReason.ReadFailed, inventory.StaleReason);
        Assert.Empty(inventory.InventoryStatus);
        Assert.False(inventory.IsStatusVisible);
        Assert.Contains("read failed or was canceled", images.InventoryStatus, StringComparison.Ordinal);
    }

    [Fact]
    public void FiveHundredSelectionsFollowCombinedFilteringAndCannotSurviveSnapshotReplacement()
    {
        var rows = Enumerable.Range(0, 500).Select(index => new ContainerSummary(
            $"full-id-{index:D3}", $"container{index:D3}", index % 5 == 0 ? "needle" : "other",
            index % 2 == 0 ? "running" : "exited", "runtime status", "runtime ports")).ToArray();
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply(rows);
        model.SetSelection(rows);
        Assert.Equal(500, model.SelectedContainers.Count);
        Assert.Equal(string.Join(Environment.NewLine, rows.Select(row => row.Id)), model.GetSelectedIds());
        model.OnlyRunning = true;
        model.SearchText = "needle";
        model.SortIndex = 1;
        Assert.Equal(Enumerable.Range(0, 50).Reverse().Select(index => $"full-id-{index * 10:D3}"),
            model.SelectedContainers.Select(row => row.Id));
        Assert.Equal("50 selected", model.SelectionCountText);
        Assert.Equal("Snapshot · 50 of 500 containers", model.ItemCountText);
        Assert.False(model.CanReadLogs);
        Assert.True(model.CanCopyIds);
        model.Apply(rows.Select(row => row with { }).ToArray());
        Assert.Equal(50, model.SelectedContainers.Count);
        Assert.True(model.CanCopyIds);
        model.Apply(rows.Select(row => row with { Status = "runtime status changed" }).ToArray());
        Assert.Empty(model.SelectedContainers);
        Assert.False(model.CanCopyIds);
        Assert.Equal("Snapshot · 50 of 500 containers", model.ItemCountText);
    }

    [Fact]
    public void UnavailablePagesExplainTheirActualBoundaries()
    {
        Assert.Equal("Connect a WSLc session", new VolumesViewModel(
            LocalizationTests.English).EmptyStateTitle);
        Assert.False(new NetworksViewModel(LocalizationTests.English).CanRead);
        Assert.Contains("Not reported",
            new EnvironmentViewModel(LocalizationTests.English).WslVersion);
        Assert.Contains("unavailable", new ComposeViewModel(LocalizationTests.English).Title);
        Assert.Contains("does not load or run", new ComposeViewModel(LocalizationTests.English).Message);
    }

    [Theory]
    [InlineData("running", true, false, false)]
    [InlineData(" Running ", true, false, false)]
    [InlineData("paused", false, true, false)]
    [InlineData("restarting", false, true, false)]
    [InlineData("exited", false, false, true)]
    [InlineData("created", false, false, true)]
    [InlineData("healthy", false, false, true)]
    [InlineData("", false, false, true)]
    [InlineData(null, false, false, true)]
    public void ContainerStateMapsToToneWithoutHealthInference(
        string? state, bool running, bool attention, bool neutral)
    {
        Assert.Equal(running, PodWin.App.ContainerRowText.IsRunningTone(state));
        Assert.Equal(attention, PodWin.App.ContainerRowText.IsAttentionTone(state));
        Assert.Equal(neutral, PodWin.App.ContainerRowText.IsNeutralTone(state));
        Assert.Equal(1,
            new[] { running, attention, neutral }.Count(tone => tone));
    }

    private static string Caption(string count, DateTimeOffset capturedAt)
    {
        var caption = string.Format(CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("ContainersSnapshotCaption"), count);
        return string.Format(CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("ContainersSnapshotCaptionTimed"),
            caption, capturedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
    }
}
