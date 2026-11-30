using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class WindowPlacementCoordinatorTests
{
    private static MonitorWorkArea Primary { get; } = new("primary", 0, 0, 3840, 2160, 1, true);

    private static MonitorWorkArea Secondary { get; } = new("secondary", -3840, -2160, 3840, 2160, 1);

    [Fact]
    public void RestoreWithNoMonitorsOnlyResizesToTheDefault()
    {
        var frame = new FakeFrame();
        var coordinator = new WindowPlacementCoordinator(new SettingsViewModel(new RecordingSettingsStore(), LocalizationTests.English), frame, new FakeMonitors());

        coordinator.Restore();

        Assert.Equal((1200d, 800d), Assert.Single(frame.Resizes));
        Assert.Empty(frame.Calls);
    }

    [Fact]
    public async Task RestoreMovesTwiceBeforeMaximizingSoADpiChangeCannotRescaleTheSavedSize()
    {
        var (model, _) = await LoadedAsync(new(1, 100, 100, 1000, 700, true, Primary));
        var frame = new FakeFrame { FirstMoveScale = 1.5 };
        var coordinator = new WindowPlacementCoordinator(model, frame, new FakeMonitors { WorkAreas = [Primary] });

        coordinator.Restore();

        var bounds = new WindowBounds(100, 100, 1000, 700);
        Assert.Equal(new object[] { bounds, bounds, "Maximize" }, frame.Calls);
        Assert.Equal(bounds, frame.RestoreBounds);
        Assert.True(frame.IsMaximized);
        Assert.Empty(frame.Resizes);
    }

    [Fact]
    public async Task RestoreKeepsTheResolvedSizeWhenTheFirstMoveCrossesADpiChange()
    {
        var (model, _) = await LoadedAsync(new(1, 100, 100, 1000, 700, false, Primary));
        var frame = new FakeFrame { FirstMoveScale = 1.5 };
        var coordinator = new WindowPlacementCoordinator(model, frame, new FakeMonitors { WorkAreas = [Primary] });

        coordinator.Restore();

        Assert.Equal(new WindowBounds(100, 100, 1000, 700), frame.RestoreBounds);
        Assert.False(frame.IsMaximized);
        Assert.DoesNotContain("Maximize", frame.Calls);
    }

    [Fact]
    public async Task RestoreFallsBackToThePrimaryMonitorWhenTheSavedOneIsGone()
    {
        var (model, _) = await LoadedAsync(new(1, -3000, -2000, 1000, 700, false, Secondary));
        var frame = new FakeFrame();
        var coordinator = new WindowPlacementCoordinator(model, frame, new FakeMonitors { WorkAreas = [Primary] });

        coordinator.Restore();

        var bounds = new WindowBounds(840, 160, 1000, 700);
        Assert.Equal(new object[] { bounds, bounds }, frame.Calls);
    }

    [Fact]
    public async Task RestoreClampsFarOffScreenRectOfAMissingMonitorBeforeEveryMove()
    {
        var (model, _) = await LoadedAsync(new(1, 20000, 15000, 1000, 700, false, Secondary));
        var frame = new FakeFrame();
        var coordinator = new WindowPlacementCoordinator(model, frame, new FakeMonitors { WorkAreas = [Primary] });

        coordinator.Restore();

        var bounds = new WindowBounds(2840, 1460, 1000, 700);
        Assert.Equal(new object[] { bounds, bounds }, frame.Calls);
        Assert.Equal(bounds, frame.RestoreBounds);
        Assert.Empty(frame.Resizes);
    }

    [Fact]
    public async Task CaptureStoresRestoreBoundsMonitorAndMaximizedFlag()
    {
        var (model, store) = await LoadedAsync(null);
        var frame = new FakeFrame();
        var monitors = new FakeMonitors { WorkAreas = [Primary] };
        var coordinator = new WindowPlacementCoordinator(model, frame, monitors);
        coordinator.Restore();
        frame.RestoreBounds = new(200, 150, 1100, 750);
        frame.IsMaximized = true;
        monitors.Current = Primary;

        await coordinator.CaptureAsync(CancellationToken.None);

        Assert.Equal(new WindowPlacement(1, 200, 150, 1100, 750, true, Primary), Assert.Single(store.Saves).Placement);
    }

    [Fact]
    public async Task CaptureBeforeRestoreOrBeforeSettingsLoadWritesNothing()
    {
        var (model, store) = await LoadedAsync(null);
        var notRestored = new WindowPlacementCoordinator(model, new FakeFrame(), new FakeMonitors { WorkAreas = [Primary], Current = Primary });
        await notRestored.CaptureAsync(CancellationToken.None);
        Assert.Empty(store.Saves);

        var unloadedStore = new RecordingSettingsStore();
        var notLoaded = new WindowPlacementCoordinator(
            new SettingsViewModel(unloadedStore, LocalizationTests.English), new FakeFrame(), new FakeMonitors { WorkAreas = [Primary], Current = Primary });
        notLoaded.Restore();
        await notLoaded.CaptureAsync(CancellationToken.None);
        Assert.Empty(unloadedStore.Saves);
    }

    [Fact]
    public async Task RestoreBeforeSettingsLoadNeverCapturesOverTheSavedPlacement()
    {
        var store = new RecordingSettingsStore(new(new(Appearance.System, new WindowPlacement(1, 100, 100, 1000, 700, false, Primary))));
        var model = new SettingsViewModel(store, LocalizationTests.English);
        var coordinator = new WindowPlacementCoordinator(model, new FakeFrame(), new FakeMonitors { WorkAreas = [Primary], Current = Primary });
        coordinator.Restore();
        await model.LoadAsync(CancellationToken.None);

        await coordinator.CaptureAsync(CancellationToken.None);

        Assert.Empty(store.Saves);
    }

    [Fact]
    public async Task CaptureWhileMinimizedWritesNothing()
    {
        var (model, store) = await LoadedAsync(null);
        var frame = new FakeFrame();
        var coordinator = new WindowPlacementCoordinator(model, frame, new FakeMonitors { WorkAreas = [Primary], Current = Primary });
        coordinator.Restore();
        frame.IsMinimized = true;

        await coordinator.CaptureAsync(CancellationToken.None);

        Assert.Empty(store.Saves);
    }

    [Fact]
    public async Task CaptureWithUnknownOrInvalidMonitorWritesNothing()
    {
        var (model, store) = await LoadedAsync(null);
        var monitors = new FakeMonitors { WorkAreas = [Primary] };
        var coordinator = new WindowPlacementCoordinator(model, new FakeFrame(), monitors);
        coordinator.Restore();

        await coordinator.CaptureAsync(CancellationToken.None);
        monitors.Current = Primary with { DpiScale = 0 };
        await coordinator.CaptureAsync(CancellationToken.None);

        Assert.Empty(store.Saves);
    }

    [Fact]
    public async Task CaptureSwallowsCancellationAndSaveFailure()
    {
        var (model, store) = await LoadedAsync(null);
        var coordinator = new WindowPlacementCoordinator(model, new FakeFrame(), new FakeMonitors { WorkAreas = [Primary], Current = Primary });
        coordinator.Restore();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await coordinator.CaptureAsync(canceled.Token);
        store.SaveError = new IOException();
        await coordinator.CaptureAsync(CancellationToken.None);

        Assert.Empty(store.Saves);
        Assert.True(model.CanEditAppearance);
    }

    [Theory]
    [InlineData(96u, 1.0)]
    [InlineData(120u, 1.25)]
    [InlineData(144u, 1.5)]
    [InlineData(0u, 1.0)]
    public void DpiScaleFromEffectiveDpi(uint effectiveDpi, double expected) =>
        Assert.Equal(expected, MonitorDpi.ToScale(effectiveDpi));

    [Theory]
    // Primary monitor with a left taskbar: workspace X is shifted by the taskbar width.
    [InlineData(52, 20, 852, 620, 48, 0, 0, 0, 100, 20)]
    // Secondary monitor at X 1920 with a top taskbar on that monitor.
    [InlineData(2000, 10, 2800, 610, 1920, 40, 1920, 0, 2000, 50)]
    // Monitor left of the primary with no taskbar: workspace equals screen.
    [InlineData(-1500, 100, -700, 700, -1920, 0, -1920, 0, -1500, 100)]
    public void WorkspaceRectanglesConvertToScreenByTheirMonitorsWorkAreaOffset(int left, int top,
        int right, int bottom, int workLeft, int workTop, int monitorLeft, int monitorTop, double x, double y) =>
        Assert.Equal(new WindowBounds(x, y, right - left, bottom - top),
            WorkspaceCoordinates.ToScreen(left, top, right, bottom, workLeft, workTop, monitorLeft, monitorTop));

    private static async Task<(SettingsViewModel Model, RecordingSettingsStore Store)> LoadedAsync(WindowPlacement? saved)
    {
        var store = new RecordingSettingsStore(new(new(Appearance.System, saved)));
        var model = new SettingsViewModel(store, LocalizationTests.English);
        await model.LoadAsync(CancellationToken.None);
        return (model, store);
    }

    private sealed class FakeFrame : IWindowFrame
    {
        public bool IsMinimized { get; set; }
        public bool IsMaximized { get; set; }
        public WindowBounds RestoreBounds { get; set; } = new(100, 100, 1000, 700);
        // Simulates WM_DPICHANGED: the first move onto another monitor rescales the requested size.
        public double FirstMoveScale { get; init; } = 1;
        public List<(double Width, double Height)> Resizes { get; } = [];
        public List<object> Calls { get; } = [];

        public void Resize(double width, double height) => Resizes.Add((width, height));

        public void MoveAndResize(WindowBounds bounds)
        {
            var scale = Calls.Count == 0 ? FirstMoveScale : 1;
            RestoreBounds = bounds with { Width = bounds.Width * scale, Height = bounds.Height * scale };
            Calls.Add(bounds);
        }

        public void Maximize()
        {
            IsMaximized = true;
            Calls.Add("Maximize");
        }
    }

    private sealed class FakeMonitors : IMonitorProvider
    {
        public List<MonitorWorkArea> WorkAreas { get; init; } = [];
        public MonitorWorkArea? Current { get; set; }

        public IReadOnlyList<MonitorWorkArea> GetWorkAreas() => WorkAreas;

        public MonitorWorkArea? GetMonitorFor(WindowBounds bounds) => Current;
    }
}
