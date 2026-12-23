using System.Collections;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using PodWin.App.Controls;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App;

/// <summary>
/// Switches an inventory list between columns and stacked rows, and remembers which stacked rows are open. It only
/// rearranges what is already on screen: no switch or expansion reads the runtime.
/// </summary>
internal sealed class InventoryRows
{
    private readonly Grid header;
    private readonly ListView list;
    private readonly double columnsWidth;
    private readonly Func<object, InventoryRowIdentity> identify;
    private readonly ExpandedRows expanded = new();
    private readonly Dictionary<int, string> columnLabels;

    public InventoryRows(Grid header, ListView list, double columnsWidth, Func<object, InventoryRowIdentity> identify)
    {
        this.header = header;
        this.list = list;
        this.columnsWidth = columnsWidth;
        this.identify = identify;
        columnLabels = header.Children.OfType<TextBlock>().ToDictionary(Grid.GetColumn, label => label.Text);
        list.ContainerContentChanging += (_, args) =>
        {
            if (!args.InRecycleQueue)
                Show(args.ItemContainer, args.Item);
        };
        list.RegisterPropertyChangedCallback(ItemsControl.ItemsSourceProperty, (_, _) =>
        {
            if (!expanded.IsEmpty)
                expanded.Keep((list.ItemsSource as IEnumerable ?? Array.Empty<object>())
                    .Cast<object>().Select(item => identify(item).Key));
        });
    }

    public bool IsStacked { get; private set; }

    public void Update(double listWidth, double textScale)
    {
        var next = InventoryRowLayout.IsStacked(listWidth, textScale, columnsWidth, IsStacked);
        if (next == IsStacked)
            return;
        IsStacked = next;
        header.Visibility = IsStacked ? Visibility.Collapsed : Visibility.Visible;
        if (list.ItemsPanelRoot is not ItemsStackPanel panel || list.XamlRoot is null)
            return;

        var focused = FocusManager.GetFocusedElement(list.XamlRoot) as DependencyObject;
        var anchor = AnchorOf(panel);
        foreach (var container in panel.Children.OfType<ListViewItem>().ToArray())
        {
            if (list.ItemFromContainer(container) is not { } item)
                continue;
            // A focused control stays on screen, so its row opens.
            if (IsStacked && (container.ContentTemplateRoot as InventoryRow)?.HasDetailWith(focused) == true)
                expanded.Set(identify(item).Key, true);
            Show(container, item);
        }
        // Rows changed height, so bring the user's place back after the new layout.
        BringBack(anchor);
    }

    /// <summary>
    /// Runs a change that makes the list taller or shorter, then keeps the person's place: the focused row, the
    /// selected row or the first row on screen stays in view, and nothing else scrolls.
    /// </summary>
    public void KeepPlace(Action change)
    {
        var anchor = list.ItemsPanelRoot is ItemsStackPanel panel && list.XamlRoot is not null ? AnchorOf(panel) : null;
        change();
        BringBack(anchor);
    }

    // The row that holds the person's place. A row that is off screen never does.
    private object? AnchorOf(ItemsStackPanel panel)
    {
        var focused = FocusManager.GetFocusedElement(list.XamlRoot) as DependencyObject;
        var withFocus = panel.Children.OfType<ListViewItem>().FirstOrDefault(container => VisualTree.IsWithin(focused, container));
        return InventoryRowLayout.ScrollAnchor(
            withFocus is null ? null : list.IndexFromContainer(withFocus), list.SelectedIndex,
            panel.FirstVisibleIndex, panel.LastVisibleIndex) is { } index ? list.Items[index] : null;
    }

    // After the new layout the row goes back to the top of the list, so the place stays where the person left it. A row
    // that is still whole on screen stays where it is.
    private void BringBack(object? anchor)
    {
        if (anchor is not null)
            list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(list, () =>
            {
                if (list.Items.Contains(anchor) && !IsWhollyVisible(anchor))
                    list.ScrollIntoView(anchor, ScrollIntoViewAlignment.Leading);
            }));
    }

    private bool IsWhollyVisible(object item)
    {
        if (list.ContainerFromItem(item) is not FrameworkElement container || container.ActualHeight <= 0)
            return false;
        var bounds = container.TransformToVisual(list).TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
        return bounds.Top >= -0.5 && bounds.Bottom <= list.ActualHeight + 0.5;
    }

    private void Show(SelectorItem container, object item)
    {
        if (container.ContentTemplateRoot is not InventoryRow row)
            return;
        if (!IsStacked)
        {
            row.ShowColumns();
            return;
        }
        row.ExpandRequested -= Row_ExpandRequested;
        row.ExpandRequested += Row_ExpandRequested;
        var identity = identify(item);
        row.ShowStacked(identity, expanded.Contains(identity.Key), columnLabels);
    }

    private void Row_ExpandRequested(InventoryRow row, bool expand)
    {
        var identity = identify(row.DataContext);
        expanded.Set(identity.Key, expand);
        row.ShowStacked(identity, expand, columnLabels);
        if (expand)
            list.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                row.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false }));
    }
}
