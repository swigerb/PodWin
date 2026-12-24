using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PodWin.App.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class InventoryColumnHeaders
{
    private const double widthTolerance = 0.1;

    public static void Attach(Grid header, ListView list)
    {
        ScrollViewer? viewport = null;
        void Synchronize()
        {
            // Stacked rows have no columns to follow.
            if (header.Visibility == Visibility.Collapsed)
                return;
            viewport ??= FindDescendant<ScrollViewer>(list);
            if (viewport is not null && viewport.ViewportWidth > 0 &&
                (double.IsNaN(header.Width) || Math.Abs(header.Width - viewport.ViewportWidth) > widthTolerance))
            {
                header.Width = viewport.ViewportWidth;
            }
            header.HorizontalAlignment = list.FlowDirection == FlowDirection.RightToLeft
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left;

            var row = FindRow(list, header.ColumnDefinitions.Count);
            if (row is null)
                return;
            AlignPadding(header, row);
            for (var index = 0; index < header.ColumnDefinitions.Count; index++)
            {
                var width = row.ColumnDefinitions[index].ActualWidth;
                var current = header.ColumnDefinitions[index].Width;
                // A row whose columns are not laid out yet can report an infinite width, which GridLength refuses.
                if (InventoryRowLayout.IsUsableColumnWidth(width) &&
                    (!current.IsAbsolute || Math.Abs(current.Value - width) > widthTolerance))
                    header.ColumnDefinitions[index].Width = new GridLength(width);
            }
        }

        list.Loaded += (_, _) => Synchronize();
        list.SizeChanged += (_, _) => Synchronize();
        list.LayoutUpdated += (_, _) => Synchronize();
    }

    private static void AlignPadding(Grid header, Grid row)
    {
        if (header.ActualWidth <= 0 || row.ActualWidth <= 0)
            return;
        var origin = row.TransformToVisual(header).TransformPoint(default);
        var padding = new Thickness(
            Math.Max(0, origin.X) + row.Padding.Left,
            row.Padding.Top,
            Math.Max(0, header.ActualWidth - origin.X - row.ActualWidth) + row.Padding.Right,
            row.Padding.Bottom);
        if (header.Padding != padding)
            header.Padding = padding;
    }

    // A stacked row doesn't lay out its columns, so what its column definitions say means nothing.
    private static Grid? FindRow(DependencyObject root, int columns)
    {
        if (root is InventoryRow { IsStacked: true })
            return null;
        if (root is Grid candidate && candidate.ColumnDefinitions.Count == columns)
            return candidate;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (FindRow(VisualTreeHelper.GetChild(root, index), columns) is { } result)
                return result;
        return null;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                return match;
            if (FindDescendant<T>(child) is { } result)
                return result;
        }
        return null;
    }
}
