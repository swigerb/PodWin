using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App;

/// <summary>
/// An Auto-height row measures its content with unlimited height, so a ScrollViewer there never scrolls and
/// expanded controls can push the inventory off the page. Capping the viewport at a share of its host keeps
/// controls that need bounded scrolling at a practical height and leaves the inventory a visible row.
/// </summary>
internal static class BoundedViewport
{
    public const double ShareOfHost = 0.6;

    public static double Cap(double hostHeight, double share = ShareOfHost) => Math.Max(0, hostHeight * share);

    public static void Attach(
        ScrollViewer viewport,
        FrameworkElement host,
        double share = ShareOfHost) =>
        host.SizeChanged += (_, args) => viewport.MaxHeight = Cap(args.NewSize.Height, share);

    public static void Attach(
        ScrollViewer viewport,
        FrameworkElement host,
        Func<double> share) =>
        host.SizeChanged += (_, args) => viewport.MaxHeight =
            Cap(args.NewSize.Height, share());

    public static void Attach(
        ScrollViewer viewport,
        FrameworkElement host,
        Func<double, double> maximumHeight) =>
        host.SizeChanged += (_, args) => viewport.MaxHeight =
            maximumHeight(args.NewSize.Height);

    public static void Attach(
        ScrollViewer viewport,
        FrameworkElement host,
        Func<double, double?> maximumHeight) =>
        host.SizeChanged += (_, args) =>
        {
            if (maximumHeight(args.NewSize.Height) is { } cap)
                viewport.MaxHeight = cap;
        };
}
