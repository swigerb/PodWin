using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App.Controls;

/// <summary>
/// Keeps a person's place in an inventory list across a refresh: Containers, Images, Volumes and Networks use this one. The
/// page looks at the list before it reads, and when the read is over it puts the list back where it was (see
/// <see cref="InventoryRefreshRestore"/> for the rules, which are tested). Whether that holds when the refresh brought other
/// rows is the page's choice (<see cref="RefreshRowsPolicy"/>). Everything here is late work, so each callback asks
/// <see cref="AppShutdown"/> first.
/// </summary>
internal sealed class RefreshPlaceKeeper
{
    private readonly FrameworkElement page;
    private readonly ListView list;
    private readonly Func<object, string> keyOf;
    private readonly RefreshRowsPolicy rows;
    private Refresh? active;

    /// <param name="page">The page that holds the list. What a person does in it while it reads is theirs.</param>
    /// <param name="list">The list.</param>
    /// <param name="keyOf">The identity of a row, which stays the same for the same item across reads.</param>
    /// <param name="rows">
    /// What a refresh that brings other rows does to the place. Every page says it; nothing stands in for it.
    /// </param>
    public RefreshPlaceKeeper(FrameworkElement page, ListView list, Func<object, string> keyOf, RefreshRowsPolicy rows)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(keyOf);
        this.page = page;
        this.list = list;
        this.keyOf = keyOf;
        this.rows = rows;
        // A click, a key or the wheel is the person's: the list, its scroll bar and its buttons handle theirs, so the
        // handlers ask for handled events too.
        page.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(MarkInteraction), true);
        page.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(MarkInteraction), true);
        page.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(MarkInteraction), true);
        list.LayoutUpdated += (_, _) => OnLayoutUpdated();
    }

    /// <summary>
    /// Runs the refresh. The list is looked at before it starts, while the page is still as the person left it, and put
    /// back when it is over.
    /// </summary>
    public async Task KeepAsync(Func<Task> refresh)
    {
        ArgumentNullException.ThrowIfNull(refresh);
        // The shell refuses a second read while one runs, so there is one place to keep.
        if (active is { Reading: true })
        {
            await refresh();
            return;
        }
        active?.End();
        var current = Begin();
        active = current;
        // The key or the click that asked for this read can still be on its way up the page: that is not the person scrolling.
        current.Starting = true;
        Enqueue(current, () => current.Starting = false, DispatcherQueuePriority.High);
        try
        {
            await refresh();
        }
        finally
        {
            current.Reading = false;
            Settle(current);
        }
    }

    private Refresh Begin()
    {
        var viewer = FindDescendant<ScrollViewer>(list);
        var keys = RowKeys();
        var holding = RowHoldingFocus();
        var anchor = InventoryRefreshRestore.ChooseAnchor(
            holding, Shows(holding, viewer), list.SelectedItems.Cast<object>().ToArray());
        double? top = null;
        var height = 0d;
        if (viewer is not null && anchor is not null && list.ContainerFromItem(anchor) is FrameworkElement container)
            (top, height) = Measure(container, viewer);
        var before = new RefreshPlace(
            keys, viewer?.VerticalOffset ?? 0, viewer?.ViewportHeight ?? 0, top, height, anchor is not null);
        var current = new Refresh(
            new InventoryRefreshRestore(before, rows), viewer, anchor is null ? null : keyOf(anchor));
        current.Watch();
        return current;
    }

    // The read is over and the refresh button is on again. The first pass waits for the layout of the page, and the second
    // for the rows to settle after the list recycled them. A change of the list's height after that is corrected too, for a
    // short time.
    private void Settle(Refresh current) =>
        Enqueue(current, () =>
        {
            Pass(current);
            Enqueue(current, () =>
            {
                Pass(current);
                current.SettledAt = Environment.TickCount64;
            });
        });

    private void Enqueue(Refresh current, Action work, DispatcherQueuePriority priority = DispatcherQueuePriority.Low)
    {
        if (!page.DispatcherQueue.TryEnqueue(priority, () => AppShutdown.Run(page, work, current.End)))
            current.End();
    }

    private void Pass(Refresh current)
    {
        if (current.Ended || current.InPass || !current.Restore.TryStartPass() || current.Viewer is not { } viewer)
            return;
        current.InPass = true;
        try
        {
            list.UpdateLayout();
            var now = Read(current, viewer);
            var decision = current.Restore.Decide(now);
            if (decision.Offset is double target)
                viewer.ChangeView(null, target, null, true);
            current.Restore.RememberPass(now.ViewportHeight, now.Offset, decision.Offset ?? now.Offset);
            if (decision.RestoreFocus && current.AnchorKey is { } key)
                Enqueue(current, () => RestoreFocus(key));
        }
        finally
        {
            current.InPass = false;
        }
    }

    // A list that gets lower or higher after the passes, such as when a line above it settles late, is corrected again.
    private void OnLayoutUpdated()
    {
        if (active is not { Reading: false, Ended: false, InPass: false, CorrectionQueued: false, SettledAt: > 0 } current)
            return;
        AppShutdown.Run(page, () => Correct(current), current.End);
    }

    private void Correct(Refresh current)
    {
        if (current.Viewer is not { } viewer)
            return;
        var elapsed = Environment.TickCount64 - current.SettledAt;
        if (elapsed >= InventoryRefreshRestore.SettleMilliseconds)
        {
            current.End();
            return;
        }
        current.Restore.ObserveView(viewer.ViewportHeight, viewer.VerticalOffset);
        if (!current.Restore.ShouldCorrect(elapsed, viewer.ViewportHeight))
            return;
        current.CorrectionQueued = true;
        Enqueue(current, () =>
        {
            try { Pass(current); }
            finally { current.CorrectionQueued = false; }
        });
    }

    private RefreshNow Read(Refresh current, ScrollViewer viewer)
    {
        var keys = RowKeys();
        double? top = null;
        var height = 0d;
        var index = current.AnchorKey is { } key ? Array.IndexOf(keys, key) : -1;
        if (index >= 0 && list.ContainerFromIndex(index) is FrameworkElement container)
            (top, height) = Measure(container, viewer);
        return new(keys, viewer.VerticalOffset, viewer.ViewportHeight, viewer.ScrollableHeight, top, height);
    }

    // Where a row starts inside the view, and how high it is. A row that is not drawn has no place to measure.
    private static (double? Top, double Height) Measure(FrameworkElement container, ScrollViewer viewer) =>
        container.IsLoaded && viewer.IsLoaded && container.ActualHeight > 0
            ? (container.TransformToVisual(viewer).TransformPoint(default).Y, container.ActualHeight)
            : (null, 0);

    private bool Shows(object? row, ScrollViewer? viewer)
    {
        if (row is null || viewer is null || list.ContainerFromItem(row) is not FrameworkElement container)
            return false;
        var (top, height) = Measure(container, viewer);
        return InventoryRefreshRestore.Shows(top, height, viewer.ViewportHeight);
    }

    private string[] RowKeys() => list.Items.Select(keyOf).ToArray();

    // The row whose container, or an element in it such as its Details button, has the focus, selected or not. It holds the
    // place unless it is out of view and another row is selected (InventoryRefreshRestore.ChooseAnchor).
    private object? RowHoldingFocus()
    {
        if (list.XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not DependencyObject focused)
            return null;
        for (var node = focused; node is not null && !ReferenceEquals(node, list); node = VisualTreeHelper.GetParent(node))
            if (list.IndexFromContainer(node) is >= 0 and var index)
                return list.Items[index];
        return null;
    }

    // The focus goes to the row that holds the place only when it has nowhere else to be: on the list itself, or on a row that
    // is not selected, such as one out of view that the list put it on. A button, the search box or a selected row keeps it.
    private void RestoreFocus(string key)
    {
        if (!list.IsLoaded || list.XamlRoot is not { } root)
            return;
        var index = Array.IndexOf(RowKeys(), key);
        if (index < 0 || list.ContainerFromIndex(index) is not Control target || target.FocusState != FocusState.Unfocused)
            return;
        var focused = FocusManager.GetFocusedElement(root);
        var focusedIndex = focused is DependencyObject element ? list.IndexFromContainer(element) : -1;
        if (focusedIndex < 0 ? !ReferenceEquals(focused, list) : list.SelectedItems.Contains(list.Items[focusedIndex]))
            return;
        target.Focus(FocusState.Programmatic);
    }

    private void MarkInteraction(object sender, RoutedEventArgs e)
    {
        if (active is { Starting: false } current)
            current.Restore.MarkUserInteraction();
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                return match;
            if (FindDescendant<T>(child) is { } descendant)
                return descendant;
        }
        return null;
    }

    // One refresh: what the list looked like before it, and what the passes have done since.
    private sealed class Refresh
    {
        private readonly EventHandler<ScrollViewerViewChangedEventArgs> viewChanged;

        public Refresh(InventoryRefreshRestore restore, ScrollViewer? viewer, string? anchorKey)
        {
            Restore = restore;
            Viewer = viewer;
            AnchorKey = anchorKey;
            viewChanged = (_, args) =>
            {
                restore.ObserveViewChange(args.IsIntermediate);
                if (SettledAt > 0 && Viewer is { } view)
                    restore.ObserveView(view.ViewportHeight, view.VerticalOffset);
            };
        }

        public InventoryRefreshRestore Restore { get; }
        public ScrollViewer? Viewer { get; }
        public string? AnchorKey { get; }
        public bool Reading { get; set; } = true;
        public bool Starting { get; set; }
        public bool Ended { get; private set; }
        public bool InPass { get; set; }
        public bool CorrectionQueued { get; set; }
        public long SettledAt { get; set; }

        // A scroll that is still moving is the person's: the wheel, a touch, a drag of the scroll bar. After the two passes
        // the view is looked at too, because a scroll that nothing in the page made, such as a screen reader's, is theirs.
        public void Watch()
        {
            if (Viewer is not null)
                Viewer.ViewChanged += viewChanged;
        }

        public void End()
        {
            if (Ended)
                return;
            Ended = true;
            if (Viewer is not null)
                Viewer.ViewChanged -= viewChanged;
        }
    }
}
