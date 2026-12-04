using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainersRefreshReuseTests
{
    private static readonly ContainerSummary web = new("id-a", "web", "nginx", "running", "Up", "");
    private static readonly ContainerSummary database = new("id-b", "database", "postgres", "exited", "Exited", "");
    private static readonly ContainerSummary cache = new("id-c", "cache", "redis", "running", "Up", "");

    [Fact]
    public async Task UnchangedReadKeepsTheItemsInstanceAndRaisesNoItemsChange()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database]);
        var items = model.Items;
        var changes = 0;
        model.PropertyChanged += (_, args) => changes += args.PropertyName == nameof(model.Items) ? 1 : 0;

        await Read(model, web with { }, database with { });

        Assert.Same(items, model.Items);
        Assert.Same(web, Row(model, "id-a"));
        Assert.Same(database, Row(model, "id-b"));
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task ChangedRowIsReplacedAndUnchangedRowsAreReused()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database]);
        var items = model.Items;
        var changed = web with { Status = "Up 2 minutes" };

        await Read(model, changed, database with { });

        Assert.NotSame(items, model.Items);
        Assert.Same(changed, Row(model, "id-a"));
        Assert.Same(database, Row(model, "id-b"));
    }

    [Fact]
    public async Task RemovedAndAddedRowsAreReflected()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web, database]);

        await Read(model, web with { }, cache);

        Assert.Equal(["id-c", "id-a"], model.Items.Select(row => row.Id));
        Assert.Same(web, Row(model, "id-a"));
        Assert.Same(cache, Row(model, "id-c"));
    }

    [Fact]
    public void DuplicateIdsAreReusedAtMostOnce()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web]);

        model.Apply([web with { }, web with { }]);

        Assert.Equal(2, model.Items.Count);
        Assert.NotSame(model.Items[0], model.Items[1]);
        Assert.Contains(model.Items, row => ReferenceEquals(row, web));
    }

    [Fact]
    public async Task UnchangedRefreshKeepsTheSelectionAndChangedRowsDropOut()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([web, database, cache]);
        model.SetSelection([web, database]);
        var selectionChanges = 0;
        model.PropertyChanged += (_, args) => selectionChanges +=
            args.PropertyName == nameof(model.SelectedContainers) ? 1 : 0;
        var pending = new TaskCompletionSource<Inventory>();

        var read = model.ReadInventoryAsync(_ => pending.Task, default);
        Assert.Equal(2, model.SelectedContainers.Count);
        Assert.False(model.CanCopyIds);
        pending.SetResult(new Inventory([web with { }, database with { }, cache with { }], [], DateTimeOffset.UtcNow));
        await read;
        model.Apply(model.InventoryItems);

        Assert.Equal([database, web], model.SelectedContainers, ReferenceEqualityComparer.Instance);
        Assert.True(model.CanCopyIds);
        Assert.Equal(0, selectionChanges);

        await Read(model, web with { State = "exited" }, database with { }, cache with { });
        Assert.Same(database, Assert.Single(model.SelectedContainers));
    }

    [Fact]
    public void SessionStopMarksTheLastSnapshotStaleUntilASuccessfulRead()
    {
        var capturedAt = new DateTimeOffset(2026, 12, 2, 18, 30, 0, TimeSpan.Zero);
        var stoppedAt = capturedAt.AddMinutes(1);
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([web], capturedAt);

        model.MarkSessionStopped(stoppedAt);

        Assert.True(model.IsSessionStopped);
        Assert.True(model.IsSnapshotStale);
        Assert.False(model.CanUseRows);
        Assert.Contains(
            capturedAt.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture),
            model.StaleSnapshotMessage,
            StringComparison.Ordinal);
        Assert.Contains("Container states may no longer be active.", model.StaleSnapshotMessage,
            StringComparison.Ordinal);

        model.Apply([web], stoppedAt.AddMinutes(1));

        Assert.False(model.IsSessionStopped);
        Assert.False(model.IsSnapshotStale);
        Assert.True(model.CanUseRows);
        Assert.Equal("", model.StaleSnapshotMessage);
    }

    [Fact]
    public void StaleReadFailureShowsTheSnapshotWarningWithoutSessionStoppedInput()
    {
        var capturedAt = new DateTimeOffset(2026, 12, 2, 18, 30, 0, TimeSpan.Zero);
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], capturedAt);

        model.Invalidate();

        Assert.True(model.IsStale);
        Assert.True(model.IsSnapshotStale);
        Assert.Contains("Last refresh failed", model.StaleSnapshotMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("Session stopped", model.StaleSnapshotMessage, StringComparison.Ordinal);
        Assert.Contains(capturedAt.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture),
            model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshFailureWhileLoadedNotifiesTheFinalStaleMessage()
    {
        var capturedAt = new DateTimeOffset(2026, 12, 2, 18, 30, 0, TimeSpan.Zero);
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], capturedAt);
        var rows = model.Items;
        var messages = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.StaleSnapshotMessage))
                messages.Add(model.StaleSnapshotMessage);
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ReadInventoryAsync(
            _ => Task.FromException<Inventory>(new InvalidOperationException("synthetic failure")), default));

        Assert.Same(rows, model.Items);
        Assert.True(model.IsSnapshotStale);
        Assert.NotEmpty(model.StaleSnapshotMessage);
        Assert.Contains("Last refresh failed", messages[^1], StringComparison.Ordinal);
        Assert.Equal(model.StaleSnapshotMessage, messages[^1]);
        Assert.NotEmpty(messages);
    }

    [Fact]
    public async Task RepeatedRefreshFailureWhileLoadedNotifiesTheFinalStaleMessage()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], DateTimeOffset.UtcNow);
        var messages = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.StaleSnapshotMessage))
                messages.Add(model.StaleSnapshotMessage);
        };

        for (var attempt = 0; attempt < 2; attempt++)
        {
            messages.Clear();
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ReadInventoryAsync(
                _ => Task.FromException<Inventory>(new InvalidOperationException("synthetic failure")), default));
            Assert.NotEmpty(messages);
            Assert.NotEmpty(messages[^1]);
            Assert.Contains("Last refresh failed", messages[^1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void StaleSnapshotMessageIsNotifiedBeforeTheInfoBarOpenState()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], DateTimeOffset.UtcNow);
        var refreshNotifications = new List<(string? PropertyName, string Message)>();
        model.PropertyChanged += (_, args) =>
            refreshNotifications.Add((args.PropertyName, model.StaleSnapshotMessage));

        model.Invalidate();

        Assert.True(model.IsSnapshotStale);
        var refreshFirstMessageIndex = refreshNotifications.FindIndex(
            notification => notification.PropertyName == nameof(model.StaleSnapshotMessage));
        var refreshLastMessageIndex = refreshNotifications.FindLastIndex(
            notification => notification.PropertyName == nameof(model.StaleSnapshotMessage));
        var refreshStaleIndex = refreshNotifications.FindIndex(
            notification => notification.PropertyName == nameof(model.IsSnapshotStale));
        var refreshReasonIndex = refreshNotifications.FindIndex(
            notification => notification.PropertyName == nameof(model.StaleReason));
        Assert.True(refreshFirstMessageIndex >= 0);
        Assert.True(refreshLastMessageIndex >= 0);
        Assert.True(refreshStaleIndex >= 0);
        Assert.True(refreshReasonIndex >= 0);
        Assert.True(refreshLastMessageIndex < refreshStaleIndex);
        Assert.True(refreshFirstMessageIndex < refreshReasonIndex);
        var refreshCaptureBeforeOpen = refreshNotifications.Take(refreshStaleIndex).Last();
        Assert.NotEmpty(refreshCaptureBeforeOpen.Message);
        Assert.StartsWith("Last refresh failed", refreshCaptureBeforeOpen.Message, StringComparison.Ordinal);

        model.Apply([web], DateTimeOffset.UtcNow);
        var stopNotifications = new List<(string? PropertyName, string Message)>();
        model.PropertyChanged += (_, args) =>
            stopNotifications.Add((args.PropertyName, model.StaleSnapshotMessage));
        model.MarkSessionStopped(DateTimeOffset.UtcNow);

        Assert.True(model.IsSnapshotStale);
        var stopMessageIndex = stopNotifications.FindIndex(
            notification => notification.PropertyName == nameof(model.StaleSnapshotMessage));
        var stopStaleIndex = stopNotifications.FindIndex(
            notification => notification.PropertyName == nameof(model.IsSnapshotStale));
        var stopTimestampIndex = stopNotifications.FindIndex(
            notification => notification.PropertyName == nameof(model.SessionStoppedAt));
        Assert.True(stopMessageIndex >= 0);
        Assert.True(stopStaleIndex >= 0);
        Assert.True(stopTimestampIndex >= 0);
        Assert.True(stopMessageIndex < stopStaleIndex);
        Assert.True(stopMessageIndex < stopTimestampIndex);
        var stopCaptureBeforeOpen = stopNotifications.Take(stopStaleIndex).Last();
        Assert.NotEmpty(stopCaptureBeforeOpen.Message);
        Assert.StartsWith("Session stopped", stopCaptureBeforeOpen.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleSnapshotWarningSuppressesDuplicateInventoryStatusForPullAndReadFailure()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], DateTimeOffset.UtcNow);

        model.Invalidate(InventoryStaleReason.ImagePull);

        Assert.NotEmpty(model.StaleSnapshotMessage);
        Assert.Empty(model.InventoryStatus);
        Assert.False(model.IsStatusVisible);

        model.Apply([web], DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            model.ReadInventoryAsync(
                _ => Task.FromException<Inventory>(new InvalidOperationException("synthetic failure")),
                default));

        Assert.NotEmpty(model.StaleSnapshotMessage);
        Assert.Empty(model.InventoryStatus);
        Assert.False(model.IsStatusVisible);
    }

    [Fact]
    public async Task StoppingDuringRefreshHidesTheBlankedStatusUntilTheReadCompletes()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], DateTimeOffset.UtcNow);
        var pending = new TaskCompletionSource<Inventory>();

        var read = model.ReadInventoryAsync(_ => pending.Task, default);

        Assert.True(model.IsLoading);
        Assert.NotEmpty(model.InventoryStatus);
        Assert.True(model.IsStatusVisible);

        var changedProperties = new List<string?>();
        model.PropertyChanged += OnPropertyChanged;
        model.MarkSessionStopped(DateTimeOffset.UtcNow);
        model.PropertyChanged -= OnPropertyChanged;

        Assert.True(model.IsSnapshotStale);
        Assert.Empty(model.InventoryStatus);
        Assert.Contains(nameof(model.IsStatusVisible), changedProperties);
        Assert.False(model.IsStatusVisible);

        pending.SetResult(new Inventory([web with { }], [], DateTimeOffset.UtcNow));
        await read;

        Assert.Equal(ContainerInventoryState.Ready, model.InventoryState);
        Assert.False(model.IsSessionStopped);
        Assert.False(model.IsSnapshotStale);
        Assert.Equal(model.ItemCountText, model.InventoryStatus);
        Assert.False(model.IsStatusVisible);

        void OnPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
            changedProperties.Add(args.PropertyName);
    }

    [Fact]
    public async Task StoppingAfterInitialReadFailurePreservesTheFailureStatus()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        var pending = new TaskCompletionSource<Inventory>();

        var read = model.ReadInventoryAsync(_ => pending.Task, default);
        pending.SetException(new InvalidOperationException("synthetic read failure"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => read);

        Assert.Equal(ContainerInventoryState.Failed, model.InventoryState);
        Assert.Null(model.InventoryItems);
        Assert.Empty(model.Items);
        var failureStatus = LocalizationTests.English.GetString("ContainersReadFailed");
        Assert.Equal(failureStatus, model.InventoryStatus);
        Assert.True(model.IsStatusVisible);

        model.MarkSessionStopped(DateTimeOffset.UtcNow);

        Assert.True(model.IsSessionStopped);
        Assert.True(model.IsSnapshotStale);
        Assert.Equal(failureStatus, model.InventoryStatus);
        Assert.True(model.IsStatusVisible);
        Assert.Equal(LocalizationTests.English.GetString("ContainersSessionStoppedNoRows"),
            model.StaleSnapshotMessage);
        Assert.DoesNotContain("last-known snapshot", model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void N2NoRowsBannerRequiresAnEmptySnapshot()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([], DateTimeOffset.UtcNow);
        model.MarkSessionStopped(DateTimeOffset.UtcNow);

        Assert.Empty(model.Items);
        Assert.Equal(LocalizationTests.English.GetString("ContainersSessionStoppedNoRows"),
            model.StaleSnapshotMessage);
        Assert.DoesNotContain("last-known snapshot", model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void GEmptySnapshotBannerRequiresZeroRows()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], DateTimeOffset.UtcNow);
        model.MarkSessionStopped(DateTimeOffset.UtcNow);

        Assert.Single(model.Items);
        Assert.NotEqual(LocalizationTests.English.GetString("ContainersSessionStoppedNoRows"),
            model.StaleSnapshotMessage);
        Assert.Contains("last-known snapshot", model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void HNoRowsBannerRequiresSessionStopped()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([], DateTimeOffset.UtcNow);

        Assert.Empty(model.Items);
        Assert.False(model.IsSessionStopped);
        Assert.NotEqual(LocalizationTests.English.GetString("ContainersSessionStoppedNoRows"),
            model.StaleSnapshotMessage);

        model.Invalidate();
        Assert.NotEqual(LocalizationTests.English.GetString("ContainersSessionStoppedNoRows"),
            model.StaleSnapshotMessage);
    }

    [Fact]
    public void N3RealizedRowNamesTransitionInPlaceBetweenLiveAndStale()
    {
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], DateTimeOffset.UtcNow);

        var liveName = ContainersViewModel.RowAccessibleName(
            web, LocalizationTests.English, isSnapshotStale: model.IsSnapshotStale);
        Assert.DoesNotContain("stale", liveName, StringComparison.OrdinalIgnoreCase);

        model.Invalidate();
        var staleName = ContainersViewModel.RowAccessibleName(
            web, LocalizationTests.English, isSnapshotStale: model.IsSnapshotStale);
        Assert.Contains("stale", staleName, StringComparison.OrdinalIgnoreCase);

        model.Apply([web], DateTimeOffset.UtcNow);
        var restoredName = ContainersViewModel.RowAccessibleName(
            web, LocalizationTests.English, isSnapshotStale: model.IsSnapshotStale);
        Assert.DoesNotContain("stale", restoredName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ImagePullShowsAnImagePullSnapshotWarning()
    {
        var capturedAt = new DateTimeOffset(2026, 12, 2, 18, 30, 0, TimeSpan.Zero);
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web], capturedAt);
        var rows = model.Items;
        var messages = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.StaleSnapshotMessage))
                messages.Add(model.StaleSnapshotMessage);
        };

        model.Invalidate(PodWin.Presentation.InventoryStaleReason.ImagePull);

        Assert.Same(rows, model.Items);
        Assert.NotEmpty(messages);
        Assert.NotEmpty(messages[^1]);
        Assert.Equal(model.StaleSnapshotMessage, messages[^1]);
        Assert.Contains("An image pull may have changed", model.StaleSnapshotMessage,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Session stopped", model.StaleSnapshotMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("Last refresh failed", model.StaleSnapshotMessage, StringComparison.Ordinal);
        Assert.Contains(capturedAt.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture),
            model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingSnapshotTimeDoesNotUseTheSessionStopTime()
    {
        var stoppedAt = new DateTimeOffset(2026, 12, 2, 18, 30, 0, TimeSpan.Zero);
        var model = new ContainersViewModel(LocalizationTests.English);
        model.Apply([web]);

        model.MarkSessionStopped(stoppedAt);

        Assert.Contains("an unknown time", model.StaleSnapshotMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(stoppedAt.ToLocalTime().ToString(
            "g", System.Globalization.CultureInfo.CurrentCulture),
            model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoppedSnapshotSurvivesLoadingAndAThrowingRead()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.Apply([web], DateTimeOffset.UnixEpoch);
        model.SetSelection([web]);
        model.MarkSessionStopped(DateTimeOffset.UtcNow);
        var pending = new TaskCompletionSource<Inventory>();

        var read = model.ReadInventoryAsync(_ => pending.Task, default);

        Assert.True(model.IsLoading);
        Assert.True(model.IsSnapshotStale);
        Assert.True(model.IsSessionStopped);
        Assert.False(model.CanUseRows);
        Assert.False(model.CanReadLogs);
        Assert.False(model.CanCopyIds);
        Assert.Contains("Session stopped", model.StaleSnapshotMessage, StringComparison.Ordinal);

        pending.SetException(new InvalidOperationException("synthetic read failure"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => read);

        Assert.True(model.IsSnapshotStale);
        Assert.True(model.IsSessionStopped);
        Assert.False(model.CanUseRows);
        Assert.False(model.CanReadLogs);
        Assert.False(model.CanCopyIds);
        Assert.Contains("Session stopped", model.StaleSnapshotMessage, StringComparison.Ordinal);
    }

    private static Task<Inventory> Read(ContainersViewModel model, params ContainerSummary[] rows) =>
        model.ReadInventoryAsync(_ => Task.FromResult(new Inventory(rows, [], DateTimeOffset.UtcNow)), default);

    private static ContainerSummary Row(ContainersViewModel model, string id) =>
        Assert.Single(model.Items, row => row.Id == id);
}
