using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using PodWin.Presentation;
using Windows.Graphics;

namespace PodWin.App;

// Win32 adapters for WindowPlacementCoordinator; all values are physical pixels.
internal sealed class AppWindowFrame(AppWindow window, nint windowHandle) : IWindowFrame
{
    private OverlappedPresenterState? State => (window.Presenter as OverlappedPresenter)?.State;

    public bool IsMinimized => State == OverlappedPresenterState.Minimized;

    public bool IsMaximized => State == OverlappedPresenterState.Maximized;

    public WindowBounds RestoreBounds
    {
        get
        {
            var placement = new PlacementNative.WindowPlacementData
            {
                Length = Marshal.SizeOf<PlacementNative.WindowPlacementData>()
            };
            if (!PlacementNative.GetWindowPlacement(windowHandle, ref placement))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            var monitor = PlacementNative.MonitorFromWindow(windowHandle, PlacementNative.MonitorDefaultToNearest);
            if (!PlacementNative.TryGetMonitorInfo(monitor, out var info))
                throw new InvalidOperationException("The window's monitor is unavailable.");
            var normal = placement.NormalPosition;
            return WorkspaceCoordinates.ToScreen(normal.Left, normal.Top, normal.Right, normal.Bottom,
                info.Work.Left, info.Work.Top, info.Monitor.Left, info.Monitor.Top);
        }
    }

    public void Resize(double width, double height) =>
        window.Resize(new SizeInt32(PlacementNative.ToPixels(width), PlacementNative.ToPixels(height)));

    public void MoveAndResize(WindowBounds bounds) =>
        window.MoveAndResize(new RectInt32(PlacementNative.ToPixels(bounds.X), PlacementNative.ToPixels(bounds.Y),
            PlacementNative.ToPixels(bounds.Width), PlacementNative.ToPixels(bounds.Height)));

    public void Maximize()
    {
        if (window.Presenter is OverlappedPresenter presenter)
            presenter.Maximize();
    }
}

internal sealed class Win32MonitorProvider : IMonitorProvider
{
    public IReadOnlyList<MonitorWorkArea> GetWorkAreas()
    {
        var handles = new List<nint>();
        PlacementNative.MonitorEnumProc collect = (monitor, _, _, _) =>
        {
            handles.Add(monitor);
            return true;
        };
        var enumerated = PlacementNative.EnumDisplayMonitors(0, 0, collect, 0);
        GC.KeepAlive(collect);
        if (!enumerated)
            return [];
        return [.. handles.Select(Describe).OfType<MonitorWorkArea>()];
    }

    public MonitorWorkArea? GetMonitorFor(WindowBounds bounds)
    {
        var rect = new PlacementNative.NativeRect
        {
            Left = PlacementNative.ToPixels(bounds.X),
            Top = PlacementNative.ToPixels(bounds.Y),
            Right = PlacementNative.ToPixels(bounds.X + bounds.Width),
            Bottom = PlacementNative.ToPixels(bounds.Y + bounds.Height)
        };
        var monitor = PlacementNative.MonitorFromRect(ref rect, PlacementNative.MonitorDefaultToNull);
        return monitor == 0 ? null : Describe(monitor);
    }

    private static MonitorWorkArea? Describe(nint monitor)
    {
        if (!PlacementNative.TryGetMonitorInfo(monitor, out var info))
            return null;
        var dpi = PlacementNative.GetDpiForMonitor(monitor, PlacementNative.EffectiveDpi, out var dpiX, out _) == 0
            ? dpiX : 0;
        var work = info.Work;
        return new(info.DeviceName, work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top,
            MonitorDpi.ToScale(dpi), (info.Flags & PlacementNative.MonitorInfoPrimary) != 0);
    }
}

internal static class PlacementNative
{
    public const uint MonitorDefaultToNull = 0;
    public const uint MonitorDefaultToNearest = 2;
    public const uint MonitorInfoPrimary = 1;
    public const int EffectiveDpi = 0;

    public static int ToPixels(double value) => checked((int)Math.Round(value));

    public static bool TryGetMonitorInfo(nint monitor, out MonitorInfoEx info)
    {
        info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        return monitor != 0 && GetMonitorInfoW(monitor, ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPlacementData
    {
        public int Length;
        public int Flags;
        public int ShowCmd;
        public NativePoint MinPosition;
        public NativePoint MaxPosition;
        public NativeRect NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MonitorInfoEx
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public delegate bool MonitorEnumProc(nint monitor, nint deviceContext, nint clip, nint data);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowPlacement(nint window, ref WindowPlacementData placement);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint MonitorFromRect(ref NativeRect rect, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(nint deviceContext, nint clip, MonitorEnumProc callback, nint data);

    [DllImport("shcore.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfoEx info);
}
