namespace PodWin.Presentation;

public readonly record struct WindowBounds(double X, double Y, double Width, double Height);

public interface IWindowFrame
{
    bool IsMinimized { get; }
    bool IsMaximized { get; }

    // Position and size the window has (or would have) when neither maximized nor minimized, in physical
    // virtual-screen pixels (not the work-area-relative coordinates GetWindowPlacement reports).
    WindowBounds RestoreBounds { get; }

    void Resize(double width, double height);
    void MoveAndResize(WindowBounds bounds);
    void Maximize();
}

public interface IMonitorProvider
{
    IReadOnlyList<MonitorWorkArea> GetWorkAreas();
    MonitorWorkArea? GetMonitorFor(WindowBounds bounds);
}

public static class MonitorDpi
{
    public static double ToScale(uint effectiveDpi) => effectiveDpi == 0 ? 1.0 : effectiveDpi / 96.0;
}

public static class WorkspaceCoordinates
{
    // GetWindowPlacement reports workspace coordinates, offset from screen coordinates by the
    // distance between the window's monitor and that monitor's work area (taskbars).
    public static WindowBounds ToScreen(int left, int top, int right, int bottom,
        int workLeft, int workTop, int monitorLeft, int monitorTop) =>
        new(left + workLeft - monitorLeft, top + workTop - monitorTop, right - left, bottom - top);
}

public sealed class WindowPlacementCoordinator(SettingsViewModel settings, IWindowFrame frame, IMonitorProvider monitors)
{
    public const double MinimumEffectiveWidth = 900;
    public const double MinimumEffectiveHeight = 640;
    private const int placementVersion = 1;
    private bool restored;

    public void Restore()
    {
        var resolved = WindowPlacementResolver.Resolve(
            settings.CurrentPlacement, monitors.GetWorkAreas(), MinimumEffectiveWidth, MinimumEffectiveHeight);
        // No usable monitor: keep the default size and let Windows choose the position.
        if (resolved.MonitorId is null)
            frame.Resize(resolved.Width, resolved.Height);
        else
        {
            var bounds = new WindowBounds(resolved.X, resolved.Y, resolved.Width, resolved.Height);
            // The first move can cross onto a monitor with another DPI, where Windows rescales the requested
            // size (WM_DPICHANGED). Moving again on the target monitor keeps the resolved size.
            frame.MoveAndResize(bounds);
            frame.MoveAndResize(bounds);
            if (resolved.IsMaximized)
                frame.Maximize();
        }
        // A restore before settings load used defaults; capturing it would overwrite the saved placement.
        restored = settings.IsLoaded;
    }

    public async Task CaptureAsync(CancellationToken cancellationToken)
    {
        if (!restored || !settings.IsLoaded || frame.IsMinimized)
            return;
        var bounds = frame.RestoreBounds;
        if (monitors.GetMonitorFor(bounds) is not { } monitor)
            return;
        var placement = new WindowPlacement(
            placementVersion, bounds.X, bounds.Y, bounds.Width, bounds.Height, frame.IsMaximized, monitor);
        if (!placement.IsValid)
            return;
        try
        {
            await settings.SetPlacementAsync(placement, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Closing must never wait on best-effort placement persistence.
        }
    }
}
