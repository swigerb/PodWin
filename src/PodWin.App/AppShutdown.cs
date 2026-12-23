using Microsoft.UI.Xaml;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Says that the window is closing for good. Unloaded can come late, or not at all, when a window closes, so a timer or a
/// queued callback can still run on a closed tree. The window says so from its own close path, and whatever runs late
/// asks here first (see <see cref="LateWork"/>).
/// </summary>
internal static class AppShutdown
{
    private static int begun;

    internal static bool HasBegun => Volatile.Read(ref begun) != 0;

    /// <summary>Called wherever the window decides to close: it never opens for work again.</summary>
    internal static void Begin() => Volatile.Write(ref begun, 1);

    /// <summary>
    /// Runs what a timer or the dispatcher queue delivers, while the window is open and <paramref name="element"/> is in
    /// it. <paramref name="whenClosing"/> stops whatever keeps delivering work.
    /// </summary>
    internal static void Run(FrameworkElement element, Action work, Action? whenClosing = null) =>
        LateWork.Run(() => HasBegun, () => element.IsLoaded && element.XamlRoot is not null, work, whenClosing);

    /// <summary>
    /// For the tick of a timer that ends itself, such as one that runs for a bounded time: it must also end when its
    /// element is out of the tree, so the work decides by itself what that element still allows.
    /// </summary>
    internal static void Tick(Action work, Action whenClosing) =>
        LateWork.Run(() => HasBegun, () => true, work, whenClosing);
}
