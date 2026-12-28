using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// Shows the whole row when the focus comes to it or to a control in it: with the keyboard, after a refresh, or when a dialog
/// closes (see <see cref="FocusedRowPlace"/>). A click leaves the list as it is, so nothing moves under the pointer.
/// </summary>
internal static class FocusedRowReveal
{
    public static void Attach(ListView list)
    {
        // WinUI glides to the control that takes the focus. A glide that still runs would move the row out of its place again.
        var panelFound = false;
        list.ContainerContentChanging += (_, _) =>
        {
            if (panelFound || list.ItemsPanelRoot is not { } panel)
                return;
            panelFound = true;
            panel.BringIntoViewRequested += (_, args) => args.AnimationDesired = false;
        };
        list.GotFocus += (_, args) =>
        {
            if (args.OriginalSource is not UIElement { FocusState: not FocusState.Pointer } focused ||
                RowOf(list, focused) is null)
                return;
            // WinUI scrolls to the control that took the focus first. This looks at the row after that.
            list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                AppShutdown.Run(list, () => Show(list, focused)));
        };
    }

    /// <summary>The item of the row that has the focus, itself or in one of its controls, or null.</summary>
    public static object? ItemWithFocus(ListView list) =>
        list.XamlRoot is { } root ? ItemOf(list, FocusManager.GetFocusedElement(root) as DependencyObject) : null;

    /// <summary>The item of the row that is or holds an element, or null.</summary>
    public static object? ItemOf(ListView list, DependencyObject? element) =>
        element is not null && RowOf(list, element) is { } row ? list.ItemFromContainer(row) : null;

    private static void Show(ListView list, UIElement focused)
    {
        // The focus may have moved on, and then the row that has it now asks for itself.
        if (list.XamlRoot is not { } root || !ReferenceEquals(FocusManager.GetFocusedElement(root), focused) ||
            RowOf(list, focused) is not { ActualHeight: > 0 } row || ViewerOf(row, list) is not { } viewer)
            return;
        var top = row.TransformToVisual(viewer).TransformPoint(default).Y;
        if (FocusedRowPlace.OffsetFor(
                viewer.VerticalOffset, viewer.ViewportHeight, viewer.ScrollableHeight, top, row.ActualHeight) is { } offset)
            viewer.ChangeView(null, offset, null, disableAnimation: true);
    }

    private static FrameworkElement? RowOf(ListView list, DependencyObject focused)
    {
        for (var node = focused; node is not null && !ReferenceEquals(node, list); node = VisualTreeHelper.GetParent(node))
            if (list.IndexFromContainer(node) >= 0)
                return node as FrameworkElement;
        return null;
    }

    private static ScrollViewer? ViewerOf(DependencyObject row, ListView list)
    {
        for (var node = VisualTreeHelper.GetParent(row); node is not null && !ReferenceEquals(node, list);
             node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer viewer)
                return viewer;
        return null;
    }
}
