using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class VolumesViewModelTests
{
    private static readonly RuntimeSession mutationSession = new(69, "UI smoke");
    private static readonly RuntimeCapabilityContext capableVolumeDelete = new(
        "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(RuntimeAvailability.PrerequisitesBlocked)]
    [InlineData(RuntimeAvailability.UnavailableOnThisPc)]
    public void InventoryToolbarVisibilityFollowsConnectionAndRuntimeAvailability(
        RuntimeAvailability unavailable)
    {
        var model = new VolumesViewModel(LocalizationTests.English);

        Assert.False(model.IsInventoryToolbarVisible);
        model.SetSessionConnected(true);
        Assert.True(model.IsInventoryToolbarVisible);

        model.RuntimeAvailability = unavailable;
        Assert.False(model.IsInventoryToolbarVisible);
    }

    [Fact]
    public async Task ClearFiltersRestoresVolumeSnapshotWithoutRuntimeDispatch()
    {
        var runtimeCalls = 0;
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        await model.ReadInventoryAsync(_ =>
        {
            runtimeCalls++;
            return Task.FromResult<IReadOnlyList<VolumeSummary>>([Volume("alpha"), Volume("beta")]);
        }, default);
        model.SearchText = "missing";

        Assert.Equal(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        Assert.Equal("Clear filters", model.EmptyStateActionText);

        model.ClearFiltersCommand.Execute(null);

        Assert.Equal(1, runtimeCalls);
        Assert.Equal("", model.SearchText);
        Assert.Equal(2, model.Items.Count);
        Assert.False(model.IsEmptyStateActionVisible);

        await Assert.ThrowsAsync<IOException>(() =>
            model.ReadInventoryAsync(
                _ => Task.FromException<IReadOnlyList<VolumeSummary>>(new IOException()), default));
        model.SearchText = "missing";
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
        model.Apply([]);
        Assert.NotEqual(EmptyStateActionKind.ClearFilters, model.EmptyStateAction);
    }

    [Fact]
    public async Task DisconnectedReadNeverDispatchesAndConnectedStateWaitsForRefresh()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        var calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            model.ReadInventoryAsync(_ =>
            {
                calls++;
                return Task.FromResult<IReadOnlyList<VolumeSummary>>([Volume("data")]);
            }, default));

        Assert.Equal(0, calls);
        Assert.Equal(VolumeInventoryState.NotConnected, model.InventoryState);
        Assert.True(model.IsConnectActionVisible);
        Assert.False(model.CanRefresh);
        Assert.False(model.CanInspectSelected);

        model.SetSessionConnected(true);
        model.CanRefresh = true;

        Assert.Equal(VolumeInventoryState.NotRead, model.InventoryState);
        Assert.Equal("Volume inventory not read", model.EmptyStateTitle);
        Assert.False(model.IsConnectActionVisible);
        Assert.Equal(EmptyStateActionKind.Read, model.EmptyStateAction);
        Assert.Equal("Read volume inventory", model.EmptyStateActionText);
        Assert.True(model.CanRefresh);
        Assert.Empty(model.Items);
    }

    [Fact]
    public void DisconnectClearsCurrentRowsAndReconnectRequiresARead()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;
        model.Apply([Volume("data")]);
        var loaded = Assert.Single(model.Items);
        model.SelectedVolume = loaded;
        Assert.True(model.CanInspectSelected);

        model.SetSessionConnected(true);

        Assert.Equal(VolumeInventoryState.Ready, model.InventoryState);
        Assert.Same(loaded, Assert.Single(model.Items));
        Assert.Same(loaded, model.SelectedVolume);
        Assert.True(model.CanInspectSelected);

        model.SetSessionConnected(false);

        Assert.Equal(VolumeInventoryState.NotConnected, model.InventoryState);
        Assert.Equal("Not connected. Volume inventory is unknown.", model.InventoryStatus);
        Assert.Empty(model.Items);
        Assert.Null(model.SelectedVolume);
        Assert.False(model.CanInspectSelected);

        model.SetSessionConnected(true);

        Assert.Equal(VolumeInventoryState.NotRead, model.InventoryState);
        Assert.Equal("Volume inventory not read", model.EmptyStateTitle);
        Assert.Empty(model.Items);
        Assert.Null(model.SelectedVolume);
        Assert.False(model.CanInspectSelected);
    }

    [Fact]
    public void SearchSortSelectionAndSafeIdentityUseOnlyTheCurrentRows()
    {
        var beta = Volume("beta", driver: "zfs", scope: "global", mountpoint: "/b", size: "2 GB");
        var alpha = Volume("alpha", driver: "local", mountpoint: "/a", size: "1 GB");
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;
        model.Apply([beta, alpha]);
        model.SelectedVolume = model.Items[0];
        var selected = model.SelectedVolume;

        Assert.Equal(["alpha", "beta"], model.Items.Select(row => row.Name));
        Assert.True(model.CanInspectSelected);

        model.SortIndex = 1;
        Assert.Equal(["beta", "alpha"], model.Items.Select(row => row.Name));
        Assert.Same(selected, model.SelectedVolume);

        model.SearchText = "ZFS";
        Assert.Equal(beta, Assert.Single(model.Items).Volume);
        model.SelectedVolume = Assert.Single(model.Items);
        Assert.True(model.CanInspectSelected);
        model.SearchText = "missing";
        Assert.Empty(model.Items);
        Assert.Null(model.SelectedVolume);
        Assert.Equal("No matching volumes", model.EmptyStateTitle);
    }

    [Fact]
    public void SizeSortUsesBytesAndKeepsUnknownSizesLastInBothDirections()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;
        model.Apply(
        [
            Volume("unknown", size: "N/A"),
            Volume("small", size: "500 KB"),
            Volume("binary", size: "1 GiB"),
            Volume("large", size: "2 GB"),
            Volume("blank", size: ""),
            Volume("invalid", size: "many")
        ]);

        model.SortIndex = 5;
        Assert.Equal(
            ["large", "binary", "small", "blank", "invalid", "unknown"],
            model.Items.Select(row => row.Name));

        model.SortIndex = 6;
        Assert.Equal(
            ["small", "binary", "large", "blank", "invalid", "unknown"],
            model.Items.Select(row => row.Name));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    public void SizeSortUsesInvariantParserSemanticsInEveryCulture(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var model = new VolumesViewModel(LocalizationTests.English);
            model.SetSessionConnected(true);
            model.CanRefresh = true;
            model.Apply(
            [
                Volume("two", size: "2 GB"),
                Volume("fractional", size: "1.5 GB"),
                Volume("one", size: "1 GB"),
                Volume("decimal", size: "1000 KB"),
                Volume("binary", size: "1 KiB"),
                Volume("negative", size: "-5 GB"),
                Volume("comma", size: "1,5 GB"),
                Volume("grouped", size: "1,500 GB"),
                Volume("overflow", size: "999999999999999999999999999999 PB")
            ]);

            model.SortIndex = 5;
            Assert.Equal(
                ["two", "fractional", "one", "decimal", "binary", "comma", "grouped",
                    "negative", "overflow"],
                model.Items.Select(row => row.Name));

            model.SortIndex = 6;
            Assert.Equal(
                ["binary", "decimal", "one", "fractional", "two", "comma", "grouped",
                    "negative", "overflow"],
                model.Items.Select(row => row.Name));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task InventoryStatusVisibilityTracksReadyStaleFailedAndLoadingSnapshots()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;

        var initialPending = new TaskCompletionSource<IReadOnlyList<VolumeSummary>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var initialRead = model.ReadInventoryAsync(_ => initialPending.Task, default);
        Assert.Equal(VolumeInventoryState.Loading, model.InventoryState);
        Assert.False(model.IsInventoryStatusVisible);
        initialPending.SetResult([]);
        await initialRead;

        model.Apply([Volume("ready")]);
        Assert.False(model.IsInventoryStatusVisible);

        var pending = new TaskCompletionSource<IReadOnlyList<VolumeSummary>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var read = model.ReadInventoryAsync(_ => pending.Task, default);
        Assert.Equal(VolumeInventoryState.Loading, model.InventoryState);
        Assert.True(model.IsInventoryStatusVisible);

        pending.SetResult([Volume("ready")]);
        await read;
        await Assert.ThrowsAsync<IOException>(() =>
            model.ReadInventoryAsync(
                _ => Task.FromException<IReadOnlyList<VolumeSummary>>(new IOException()), default));
        Assert.Equal(VolumeInventoryState.Stale, model.InventoryState);
        Assert.True(model.IsInventoryStatusVisible);

        model.SetSessionConnected(false);
        model.SetSessionConnected(true);
        await Assert.ThrowsAsync<IOException>(() =>
            model.ReadInventoryAsync(
                _ => Task.FromException<IReadOnlyList<VolumeSummary>>(new IOException()), default));
        Assert.Equal(VolumeInventoryState.Failed, model.InventoryState);
        Assert.True(model.IsInventoryStatusVisible);
    }

    [Fact]
    public async Task InitialFailureIsNotEmptyAndFailedRefreshKeepsOnlyALabeledStaleSnapshot()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;

        await Assert.ThrowsAsync<IOException>(() =>
            model.ReadInventoryAsync(_ => Task.FromException<IReadOnlyList<VolumeSummary>>(
                new IOException("sensitive runtime output")), default));

        Assert.Equal(VolumeInventoryState.Failed, model.InventoryState);
        Assert.Equal("Volume inventory unavailable", model.EmptyStateTitle);
        Assert.Contains("not an empty result", model.EmptyStateSubtitle);
        Assert.DoesNotContain("sensitive", model.InventoryStatus);
        Assert.Equal("Volume count unknown", model.ItemCountText);
        Assert.Empty(model.Items);

        var row = Volume("data");
        await model.ReadInventoryAsync(_ =>
            Task.FromResult<IReadOnlyList<VolumeSummary>>([row]), default);
        model.SelectedVolume = Assert.Single(model.Items);
        var retained = Assert.Single(model.Items);

        await Assert.ThrowsAsync<IOException>(() =>
            model.ReadInventoryAsync(_ => Task.FromException<IReadOnlyList<VolumeSummary>>(
                new IOException()), default));

        Assert.Equal(VolumeInventoryState.Stale, model.InventoryState);
        Assert.Same(retained, Assert.Single(model.Items));
        Assert.Same(retained, model.SelectedVolume);
        Assert.False(model.CanInspectSelected);
        Assert.Contains("last known", model.InventoryStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("1 of 1 volume (last known)", model.ItemCountText);
    }

    [Fact]
    public void DuplicateOrOptionShapedNamesCannotDriveInspect()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;
        model.Apply([Volume("duplicate"), Volume("duplicate"), Volume("--all")]);

        foreach (var row in model.Items)
        {
            model.SelectedVolume = row;
            Assert.False(model.CanInspectSelected);
        }
    }

    [Fact]
    public void RowKeysAreStableSafeAndUniqueWithinASnapshot()
    {
        var rows = new[]
        {
            Volume("same/name", mountpoint: "/z"),
            Volume("same/name", mountpoint: "/a"),
            Volume("another")
        };

        var first = VolumeRowKeys.Assign(rows);
        var second = VolumeRowKeys.Assign(rows.Reverse().ToArray());

        Assert.Equal(3, first.Distinct(StringComparer.Ordinal).Count());
        Assert.All(first, key => Assert.Matches(@"^name-[0-9a-f]{16}(?:-\d+)?$", key));
        Assert.Equal(first[0], second[2]);
        Assert.Equal(first[1], second[1]);
        Assert.Equal("VolumesNameCell_", VolumeRowKeys.NameCellPrefix);
        Assert.Equal("VolumesDriverCell_", VolumeRowKeys.DriverCellPrefix);
        Assert.Equal("VolumesScopeCell_", VolumeRowKeys.ScopeCellPrefix);
        Assert.Equal("VolumesMountpointCell_", VolumeRowKeys.MountpointCellPrefix);
        Assert.Equal("VolumesSizeCell_", VolumeRowKeys.SizeCellPrefix);
        Assert.Equal("VolumesRowActionsCell_", VolumeRowKeys.ActionsCellPrefix);
        Assert.All(first, key => Assert.StartsWith(VolumeRowKeys.RowPrefix, VolumeRowKeys.Row(key)));
        Assert.All(first, key =>
        {
            Assert.Equal(VolumeRowKeys.DetailsPrefix + key, VolumeRowKeys.Details(key));
            Assert.Equal(VolumeRowKeys.NameCellPrefix + key, VolumeRowKeys.NameCell(key));
            Assert.Equal(VolumeRowKeys.DriverCellPrefix + key, VolumeRowKeys.DriverCell(key));
            Assert.Equal(VolumeRowKeys.ScopeCellPrefix + key, VolumeRowKeys.ScopeCell(key));
            Assert.Equal(VolumeRowKeys.MountpointCellPrefix + key, VolumeRowKeys.MountpointCell(key));
            Assert.Equal(VolumeRowKeys.SizeCellPrefix + key, VolumeRowKeys.SizeCell(key));
        });
    }

    [Fact]
    public void ListItemAutomationIdsAreDistinctAndDeriveFromTheAssignedRowKey()
    {
        const string key = "volume-row-key";
        var item = new VolumeListItem(Volume("alpha"), key);

        var ids = new[]
        {
            item.RowAutomationId,
            item.DetailsAutomationId,
            item.NameCellAutomationId,
            item.DriverCellAutomationId,
            item.ScopeCellAutomationId,
            item.MountpointCellAutomationId,
            item.SizeCellAutomationId,
            item.DeleteAutomationId,
            item.ActionsAutomationId,
            item.DeleteReasonAutomationId,
            item.ActionsCellAutomationId,
        };

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Contains(key, id, StringComparison.Ordinal));
        Assert.Equal(VolumeRowKeys.DeletePrefix + key + "_Reason", item.DeleteReasonAutomationId);
    }

    [Theory]
    [InlineData(VolumeInventoryState.NotConnected, EmptyStateActionKind.Connect, "Connect WSLc session")]
    [InlineData(VolumeInventoryState.NotRead, EmptyStateActionKind.Read, "Read volume inventory")]
    [InlineData(VolumeInventoryState.Loading, EmptyStateActionKind.None, "")]
    [InlineData(VolumeInventoryState.Ready, EmptyStateActionKind.None, "")]
    [InlineData(VolumeInventoryState.Failed, EmptyStateActionKind.None, "")]
    [InlineData(VolumeInventoryState.Stale, EmptyStateActionKind.None, "")]
    public async Task EmptyActionMatchesEveryInventoryState(
        VolumeInventoryState state,
        EmptyStateActionKind expectedAction,
        string expectedText)
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        TaskCompletionSource<IReadOnlyList<VolumeSummary>>? pendingRead = null;
        Task<IReadOnlyList<VolumeSummary>>? readTask = null;
        if (state != VolumeInventoryState.NotConnected)
        {
            model.SetSessionConnected(true);
            model.CanRefresh = true;
        }

        switch (state)
        {
            case VolumeInventoryState.Loading:
                pendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
                readTask = model.ReadInventoryAsync(_ => pendingRead.Task, default);
                break;
            case VolumeInventoryState.Ready:
                model.Apply([Volume("ready")]);
                break;
            case VolumeInventoryState.Failed:
                await Assert.ThrowsAsync<IOException>(() =>
                    model.ReadInventoryAsync(
                        _ => Task.FromException<IReadOnlyList<VolumeSummary>>(new IOException()), default));
                break;
            case VolumeInventoryState.Stale:
                model.Apply([Volume("stale")]);
                await Assert.ThrowsAsync<IOException>(() =>
                    model.ReadInventoryAsync(
                        _ => Task.FromException<IReadOnlyList<VolumeSummary>>(new IOException()), default));
                break;
        }

        Assert.Equal(state, model.InventoryState);
        Assert.Equal(expectedAction, model.EmptyStateAction);
        Assert.Equal(expectedText, model.EmptyStateActionText);
        Assert.Equal(expectedAction != EmptyStateActionKind.None, model.IsEmptyStateActionVisible);

        if (pendingRead is not null && readTask is not null)
        {
            pendingRead.SetResult([]);
            await readTask;
        }
    }

    [Fact]
    public async Task HasInventoryDisablesFiltersOnlyBeforeTheFirstSnapshot()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        Assert.False(model.HasInventory);
        model.SetSessionConnected(true);
        Assert.False(model.HasInventory);

        var pending = new TaskCompletionSource<IReadOnlyList<VolumeSummary>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var read = model.ReadInventoryAsync(_ => pending.Task, default);
        Assert.False(model.HasInventory);
        pending.SetResult([Volume("ready")]);
        await read;
        Assert.True(model.HasInventory);

        await Assert.ThrowsAsync<IOException>(() =>
            model.ReadInventoryAsync(
                _ => Task.FromException<IReadOnlyList<VolumeSummary>>(new IOException()), default));
        Assert.True(model.HasInventory);
        Assert.Equal(VolumeInventoryState.Stale, model.InventoryState);

        model.SetSessionConnected(false);
        Assert.False(model.HasInventory);
        model.SetSessionConnected(true);
        Assert.False(model.HasInventory);
    }

    [Theory]
    [InlineData("en-US", 0, "0 of 0 volumes")]
    [InlineData("en-US", 1, "1 of 1 volume")]
    [InlineData("en-US", 2, "2 of 2 volumes")]
    [InlineData("en-US", 1000, "1,000 of 1,000 volumes")]
    [InlineData("de-DE", 1000, "1.000 of 1.000 volumes")]
    public void CountUsesCultureGroupingAndTotalBasedPluralization(
        string cultureName, int count, string expected)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var model = new VolumesViewModel(LocalizationTests.English);
            model.SetSessionConnected(true);
            model.Apply(Enumerable.Range(0, count)
                .Select(index => Volume("volume-" + index.ToString(CultureInfo.InvariantCulture)))
                .ToArray());

            Assert.Equal("Snapshot", model.InventoryStatus);
            Assert.Equal(expected, model.ItemCountText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FilteringChangesTheCountWithoutAnnouncingSnapshotState()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.Apply([Volume("alpha"), Volume("beta")]);
        var changes = new List<string?>();
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        model.SearchText = "alpha";

        Assert.Equal("1 of 2 volumes", model.ItemCountText);
        Assert.DoesNotContain(nameof(model.InventoryStatus), changes);
        Assert.Contains(nameof(model.ItemCountText), changes);
        var row = Assert.Single(model.Items);
        Assert.Equal("Details for volume alpha", row.DetailsAccessibleName);
        Assert.StartsWith(VolumeRowKeys.DetailsPrefix, row.DetailsAutomationId);
    }

    [Theory]
    [InlineData(1, "Snapshot · 1 of 1 volume · ")]
    [InlineData(2, "Snapshot · 2 of 2 volumes · ")]
    public void InventoryCaptionFormatsPluralizationAndReadTime(int count, string expectedPrefix)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var capturedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 0, TimeSpan.Zero);
            var model = new VolumesViewModel(LocalizationTests.English);
            model.SetSessionConnected(true);
            model.Apply(Enumerable.Range(0, count)
                .Select(index => Volume("volume-" + index))
                .ToArray(), capturedAt);

            Assert.StartsWith(expectedPrefix, model.InventoryCaption, StringComparison.Ordinal);
            Assert.EndsWith(
                capturedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                model.InventoryCaption, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task DetailsHideArbitraryMapValuesUntilAnExplicitReveal()
    {
        var summary = Volume("private-data");
        var inspect = new VolumeInspect
        {
            Name = summary.Name,
            Driver = "local",
            CreatedAt = "2026-01-01T00:00:00Z",
            Mountpoint = summary.Mountpoint,
            Scope = "local",
            Options = new() { ["credential"] = "option-secret" },
            Labels = new() { ["token"] = "label-secret" },
            Status = new() { ["owner"] = "status-secret" }
        };
        var model = new VolumeDetailsViewModel(
            LocalizationTests.English, _ => Task.FromResult(inspect),
            new VolumeListItem(summary));

        await model.LoadAsync(default);

        Assert.Equal("Driver: local · Scope: local", model.HeaderBadge);
        Assert.True(model.HasInspect);
        Assert.True(model.CanReveal);
        Assert.True(model.IsSensitiveNoticeVisible);
        Assert.Equal("Reveal values", model.RevealLabel);
        Assert.Equal("Reveal values for this volume", model.RevealAccessibleName);
        Assert.DoesNotContain("option-secret", model.Options);
        Assert.DoesNotContain("label-secret", model.Labels);
        Assert.DoesNotContain("status-secret", model.InspectStatus);
        Assert.Contains("<redacted>", model.Options);
        Assert.Contains("<redacted>", model.Labels);
        Assert.Contains("<redacted>", model.InspectStatus);
        Assert.All(model.OptionsRows, row => Assert.True(row.IsMonospace));
        Assert.All(model.LabelsRows, row => Assert.True(row.IsMonospace));
        Assert.All(model.InspectStatusRows, row => Assert.True(row.IsMonospace));
        Assert.Equal("credential", Assert.Single(model.OptionsRows).Label);
        Assert.Equal("<redacted>", Assert.Single(model.OptionsRows).Value);
        Assert.Collection(model.OverviewRows,
            row => AssertOverviewRow(row, "Name", "Name", "private-data"),
            row => AssertOverviewRow(row, "Driver", "Driver", "local"),
            row => AssertOverviewRow(row, "Scope", "Scope", "local"),
            row =>
            {
                AssertOverviewRow(row, "Mountpoint", "Mountpoint", summary.Mountpoint);
                Assert.True(row.IsMonospace);
                Assert.Equal("Copy mountpoint", row.CopyName);
            },
            row =>
            {
                AssertOverviewRow(row, "Created", "Created",
                    DateTimeOffset.Parse("2026-01-01T00:00:00Z", CultureInfo.InvariantCulture)
                        .ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
                Assert.Equal("2026-01-01T00:00:00Z", row.ValueTooltip);
            });

        model.RevealValues();

        Assert.True(model.ValuesRevealed);
        Assert.False(model.CanReveal);
        Assert.False(model.IsSensitiveNoticeVisible);
        Assert.Equal("Values revealed", model.RevealLabel);
        Assert.Equal("Values revealed for this volume", model.RevealAccessibleName);
        Assert.Contains("option-secret", model.Options);
        Assert.Contains("label-secret", model.Labels);
        Assert.Contains("status-secret", model.InspectStatus);
        Assert.Equal("option-secret", Assert.Single(model.OptionsRows).Value);
        Assert.Equal("label-secret", Assert.Single(model.LabelsRows).Value);
        Assert.Equal("status-secret", Assert.Single(model.InspectStatusRows).Value);
        model.Discard();
        Assert.DoesNotContain("secret", model.Options + model.Labels + model.InspectStatus);
        Assert.True(model.IsSensitiveNoticeVisible);
        Assert.Equal("Reveal values", model.RevealLabel);
        Assert.Equal("Reveal values for this volume", model.RevealAccessibleName);
    }

    [Theory]
    [InlineData("", "Not reported", null)]
    [InlineData("not-a-timestamp", "not-a-timestamp", "not-a-timestamp")]
    public async Task DetailsPreserveMissingAndUnparseableCreatedValues(
        string createdAt, string expected, string? tooltip)
    {
        var summary = Volume("created");
        var model = new VolumeDetailsViewModel(
            LocalizationTests.English,
            _ => Task.FromResult(new VolumeInspect
            {
                Name = summary.Name,
                Driver = "local",
                CreatedAt = createdAt,
                Mountpoint = summary.Mountpoint,
                Scope = "local"
            }),
            new VolumeListItem(summary));

        await model.LoadAsync(default);

        var created = Assert.Single(model.OverviewRows, row => row.Key == "Created");
        Assert.Equal(expected, created.Value);
        Assert.Equal(tooltip, created.ValueTooltip);
    }

    [Fact]
    public async Task FailedOrMismatchedDetailsApplyNoDataAndExposeNoExceptionText()
    {
        var summary = Volume("expected");
        var failed = new VolumeDetailsViewModel(
            LocalizationTests.English,
            _ => Task.FromException<VolumeInspect>(new IOException("secret runtime data")),
            new(summary));

        await failed.LoadAsync(default);
        Assert.False(failed.HasInspect);
        Assert.Empty(failed.OverviewRows);
        Assert.Equal("Volume inspect failed or was canceled. No details were applied.", failed.Status);
        Assert.DoesNotContain("secret", failed.Status);

        var mismatched = new VolumeDetailsViewModel(
            LocalizationTests.English,
            _ => Task.FromResult(new VolumeInspect
            {
                Name = "other", Driver = "local", CreatedAt = "", Mountpoint = "", Scope = "local"
            }),
            new(summary));
        await mismatched.LoadAsync(default);
        Assert.False(mismatched.HasInspect);
        Assert.Empty(mismatched.OverviewRows);
    }

    [Fact]
    public async Task DeleteIsAvailableAfterEveryReadWithoutSortingOrSearching()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true, mutationSession);
        model.CanRefresh = true;

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(MutationInventory(0)), capableVolumeDelete, default));
        AssertCanDelete();

        // CanRefresh is off for the whole deletion, as in the app, and the deletion still has to run.
        Assert.True(await DeleteSuccessfullyAsync(model));
        AssertCanDelete();

        var row = Assert.Single(model.Items);
        await RunOperationAsync(model, () =>
        {
            Assert.False(model.CanDelete(row));
            return Task.CompletedTask;
        });
        Assert.Same(row, Assert.Single(model.Items));
        AssertCanDelete();

        void AssertCanDelete()
        {
            var current = Assert.Single(model.Items);
            Assert.Equal("", current.DeleteUnavailableReason);
            Assert.True(current.CanDelete);
            Assert.True(model.CanDelete(current));
        }
    }

    [Fact]
    public void DeleteIsUnavailableWithAReasonWhenVolumeIsInUse()
    {
        var model = MutationModel(1);

        var row = Assert.Single(model.Items);

        Assert.False(model.CanDelete(row));
        Assert.Contains("1", row.DeleteUnavailableReason, StringComparison.Ordinal);
        Assert.Contains("container", row.DeleteUnavailableReason,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DeleteIsUnavailableWhenCapabilityIsUnavailable()
    {
        var model = MutationModel(0,
            capableVolumeDelete with { Architecture = RuntimeArchitecture.Unknown });

        var row = Assert.Single(model.Items);

        Assert.False(model.CanDelete(row));
        Assert.Contains("capability", row.DeleteUnavailableReason,
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("data\n")]
    public void InvalidVolumeNamesRenderWithDeleteUnavailable(string name)
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true);
        model.CanRefresh = true;

        model.Apply(new VolumeInventory(
            mutationSession, [new(Volume(name), 0)], DateTimeOffset.UtcNow, null),
            capableVolumeDelete);

        var row = Assert.Single(model.Items);
        Assert.Equal(name, row.Name);
        Assert.False(model.CanDelete(row));
        Assert.Contains("usage", row.DeleteUnavailableReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StaleMutationInventoryDisablesDeleteAndShowsAReason()
    {
        var model = MutationModel(0);

        await Assert.ThrowsAsync<IOException>(() => RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromException<VolumeInventory>(new IOException()),
            capableVolumeDelete, default)));

        var row = Assert.Single(model.Items);
        Assert.Equal(VolumeInventoryState.Stale, model.InventoryState);
        Assert.False(model.CanDelete(row));
        Assert.Equal("Volume deletion is unavailable.", row.DeleteUnavailableReason);
    }

    [Fact]
    public async Task DecliningDeleteDoesNotDispatchAMutation()
    {
        var model = MutationModel(0);
        var mutations = 0;

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(false),
            (_, _, _) =>
            {
                mutations++;
                return Task.FromResult(new VolumeMutationExecutionResult([], false));
            },
            _ => Task.FromResult(MutationInventory(0)),
            capableVolumeDelete, default));

        Assert.False(deleted);
        Assert.Equal(0, mutations);
    }

    [Fact]
    public async Task FailedDeleteIsNotReportedAsSuccess()
    {
        var model = MutationModel(0);
        var reads = 0;

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (plan, consent, _) =>
            {
                Assert.Equal(plan.Session, consent.Session);
                return Task.FromResult(new VolumeMutationExecutionResult(
                    [new("data", VolumeMutationItemStatus.Failed, "refused")], false));
            },
            _ =>
            {
                reads++;
                return Task.FromResult(MutationInventory(0));
            },
            capableVolumeDelete, default));

        Assert.False(deleted);
        Assert.Equal(1, reads);
        Assert.Equal(new(OutcomeSeverity.Error, "Volume not deleted",
            "WSLc reported a failure for data. Its state may have changed. Inventory refreshed.", false), model.Outcome.Current);
    }

    [Theory]
    [InlineData(CommandNotStartedReason.Connection,
        "PodWin ran no command, because the connection to the session changed. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Session,
        "PodWin ran no command, because the session changed or is gone. Nothing was changed. Choose Discover and connect to the exact session again.")]
    [InlineData(CommandNotStartedReason.Requirements,
        "PodWin ran no command, because this PC or WSLc no longer meets a requirement. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Unchecked,
        "PodWin ran no command, because it couldn't check the session first. Nothing was changed.")]
    public async Task ACheckThatStopsTheDeleteBeforeItsCommandSaysThatNothingRanAndWhyAndReadsNothing(
        CommandNotStartedReason reason, string message)
    {
        var model = MutationModel(0);
        var reads = 0;

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new CommandNotStartedException(reason, new IOException()),
            _ =>
            {
                reads++;
                return Task.FromResult(MutationInventory(0));
            },
            capableVolumeDelete, default));

        Assert.False(deleted);
        Assert.Equal(0, reads);
        Assert.Equal(new(OutcomeSeverity.Informational, "Volume not deleted", message, false), model.Outcome.Current);
        Assert.Equal("data", Assert.Single(model.Items).Name);
    }

    [Fact]
    public async Task ExecutorExceptionLeavesDeleteOutcomeUnknownAfterInventoryRefresh()
    {
        var model = MutationModel(0);
        var reads = 0;

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new InvalidOperationException("Executor failed."),
            _ =>
            {
                reads++;
                return Task.FromResult(MutationInventory(0));
            },
            capableVolumeDelete, default));

        Assert.False(deleted);
        Assert.Equal(1, reads);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.DoesNotContain("Executor failed", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownDeleteItemLeavesDeleteOutcomeUnknownAfterInventoryRefresh()
    {
        var model = MutationModel(0);

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult(
                [new("data", VolumeMutationItemStatus.Unknown, "unknown")], false)),
            _ => Task.FromResult(MutationInventory(0)),
            capableVolumeDelete, default));

        Assert.False(deleted);
        Assert.Equal("Result unknown", model.Outcome.Title);
    }

    [Fact]
    public async Task SuccessfulDeleteWithFailedRefreshNamesBothResults()
    {
        var model = MutationModel(0);

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult(
                [new("data", VolumeMutationItemStatus.Succeeded, "removed")], false)),
            _ => throw new IOException("Inventory refresh failed."),
            capableVolumeDelete, default));

        Assert.False(deleted);
        var warning = new OutcomePresentation(OutcomeSeverity.Warning, "Volume deleted. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true);
        Assert.Equal(warning, model.Outcome.Current);

        // Refresh inventory can fail again, and people who listen need to hear that it did.
        var announced = 0;
        model.Outcome.OpenResultChanged += (_, _) => announced++;
        await Assert.ThrowsAsync<IOException>(() => RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromException<VolumeInventory>(new IOException()), capableVolumeDelete, default)));
        Assert.Equal(1, announced);
        Assert.Equal(warning, model.Outcome.Current);

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(MutationInventory(0)), capableVolumeDelete, default));
        Assert.Equal(new(OutcomeSeverity.Success, "Volume deleted", "Inventory refreshed.", false), model.Outcome.Current);
        Assert.Equal(2, announced);
    }

    [Fact]
    public async Task DeleteExecutorReceivesExactTargetNameAndConnectedSession()
    {
        var model = MutationModel(0);
        var target = Assert.Single(model.Items);

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            target,
            (_, _) => Task.FromResult(true),
            (plan, consent, _) =>
            {
                Assert.Equal(mutationSession, plan.Session);
                Assert.Equal(mutationSession, consent.Session);
                Assert.Single(consent.VolumeNames);
                Assert.Equal(target.Name, consent.VolumeNames[0], StringComparer.Ordinal);
                return Task.FromResult(new VolumeMutationExecutionResult(
                    [new("data", VolumeMutationItemStatus.Succeeded, "removed")], false));
            },
            _ => Task.FromResult(MutationInventory(0)),
            capableVolumeDelete, default));

        Assert.True(deleted);
    }

    [Fact]
    public async Task SuccessfulDeleteRereadsInventory()
    {
        var model = MutationModel(0);
        var reads = 0;

        var deleted = await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult(
                [new("data", VolumeMutationItemStatus.Succeeded, "removed")], false)),
            _ =>
            {
                reads++;
                return Task.FromResult(new VolumeInventory(
                    mutationSession, [], DateTimeOffset.UtcNow, null));
            },
            capableVolumeDelete, default));

        Assert.True(deleted);
        Assert.Equal(1, reads);
        Assert.Empty(model.Items);
        Assert.Equal(new(OutcomeSeverity.Success, "Volume deleted", "Inventory refreshed.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task StartingAnotherDeleteClosesThePreviousResult()
    {
        var model = MutationModel(0);
        await DeleteSuccessfullyAsync(model);
        Assert.True(model.Outcome.IsOpen);

        await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(false),
            (_, _, _) => throw new InvalidOperationException("Mutation must not run."),
            _ => Task.FromResult(MutationInventory(0)),
            capableVolumeDelete, default));

        Assert.False(model.Outcome.IsOpen);
    }

    [Fact]
    public async Task DisconnectAfterSuccessfulDeleteClosesTheResult()
    {
        var model = MutationModel(0);
        await DeleteSuccessfullyAsync(model);
        Assert.True(model.Outcome.IsOpen);

        model.SetSessionConnected(false);

        Assert.False(model.Outcome.IsOpen);
        Assert.Equal("Not connected. Volume inventory is unknown.", model.InventoryStatus);
    }

    private static Task<bool> DeleteSuccessfullyAsync(VolumesViewModel model) =>
        RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult(
                [new("data", VolumeMutationItemStatus.Succeeded, "removed")], false)),
            _ => Task.FromResult(MutationInventory(0)),
            capableVolumeDelete, default));

    private static VolumeSummary Volume(
        string name, string driver = "local", string scope = "local",
        string mountpoint = "/data", string size = "1 GB") => new()
        {
            Availability = "N/A",
            Driver = driver,
            Group = "N/A",
            Labels = "",
            Links = "N/A",
            Mountpoint = mountpoint,
            Name = name,
            Scope = scope,
            Size = size,
            Status = "N/A"
        };

    // The app turns CanRefresh off for the length of every read and deletion, so rows are always built while it is off.
    private static async Task<T> RunOperationAsync<T>(VolumesViewModel model, Func<Task<T>> operation)
    {
        model.CanRefresh = false;
        try
        {
            return await operation();
        }
        finally
        {
            model.CanRefresh = true;
        }
    }

    private static async Task RunOperationAsync(VolumesViewModel model, Func<Task> operation) =>
        await RunOperationAsync(model, async () =>
        {
            await operation();
            return true;
        });

    private static VolumesViewModel MutationModel(
        int references, RuntimeCapabilityContext? capabilities = null)
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true, mutationSession);
        model.Apply(MutationInventory(references), capabilities ?? capableVolumeDelete);
        model.CanRefresh = true;
        return model;
    }

    private static VolumeInventory MutationInventory(int references) => new(
        mutationSession,
        [new(Volume("data"), references)],
        DateTimeOffset.UtcNow,
        null);

    private static void AssertOverviewRow(PropertyRow row, string key, string label, string value)
    {
        Assert.Equal(key, row.Key);
        Assert.Equal(label, row.Label);
        Assert.Equal(value, row.Value);
    }
}
