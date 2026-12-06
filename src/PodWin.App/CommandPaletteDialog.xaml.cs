using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Core;
using PodWin.Presentation;
using Windows.Foundation;
using Windows.System;

namespace PodWin.App;

public sealed partial class CommandPaletteDialog : ContentDialog
{
    private readonly MainViewModel main;
    private readonly Func<ICommandPaletteInventoryRefresh?> inventoryRefresh;
    private readonly CollectionViewSource groupedResults;
    private readonly double resultsMaxHeight;

    public CommandPaletteViewModel ViewModel { get; }
    public CommandPaletteResult? ActivatedResult { get; private set; }

    public CommandPaletteDialog(
        CommandPaletteViewModel viewModel,
        MainViewModel main,
        XamlRoot xamlRoot,
        Func<ICommandPaletteInventoryRefresh?> inventoryRefresh)
    {
        ViewModel = viewModel;
        this.main = main;
        this.inventoryRefresh = inventoryRefresh;
        InitializeComponent();
        groupedResults = (CollectionViewSource)Resources["GroupedResults"];
        resultsMaxHeight = ResultsList.MaxHeight;
        XamlRoot = xamlRoot;
        SearchInventory();
        Bindings.Update();
        ShowResults();
    }

    private void CommandPalette_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectAll();
        ScheduleViewportFit();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs args)
    {
        SearchInventory();
        ShowResults();
    }

    private void ShowResults()
    {
        ResultsList.MaxHeight = resultsMaxHeight;
        groupedResults.Source = ViewModel.ResultGroups;
        ResultsList.SelectedItem = ViewModel.SelectedResult;
        ScheduleViewportFit();
    }

    // Open and filter intentionally re-fit; resize and user scroll preserve the current viewport.
    private void ScheduleViewportFit() =>
        DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            EnsureTrailingHeaderHasAVisibleRow);

    private void EnsureTrailingHeaderHasAVisibleRow()
    {
        var viewportHeight = ResultsList.ActualHeight;
        if (viewportHeight <= 0)
            return;

        var groups = Descendants<ListViewHeaderItem>(ResultsList)
            .Select(header => new
            {
                Group = header.Content as CommandPaletteResultGroup,
                Bounds = GetBounds(header),
            })
            .Where(candidate => candidate.Group is not null)
            .Select(candidate =>
            {
                var firstRow = candidate.Group!.Items.Count == 0
                    ? null
                    : ResultsList.ContainerFromItem(candidate.Group.Items[0]) as ListViewItem;
                var firstRowBounds = firstRow is null ? (Rect?)null : GetBounds(firstRow);
                return new CommandPaletteGroupBounds(
                    new CommandPaletteHeaderBounds(candidate.Bounds.Top, candidate.Bounds.Bottom),
                    candidate.Group.Items.Count > 0,
                    firstRowBounds is { } bounds
                        ? new CommandPaletteRowBounds(bounds.Top, bounds.Bottom)
                        : null);
            })
            .ToList();
        var fittedHeight = CommandPaletteViewportPolicy.FitHeightBeforeOrphanedHeader(
            viewportHeight, groups);
        if (fittedHeight is { } height)
            ResultsList.MaxHeight = height;
    }

    private Rect GetBounds(FrameworkElement element) =>
        element.TransformToVisual(ResultsList).TransformBounds(
            new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
                yield return match;
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    private void SearchInventory() => ViewModel.Search(SearchBox.Text,
        main.Containers.InventoryState, main.Containers.InventoryItems, main.Images.InventoryItems,
        inventoryRefresh());

    private void Search_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Up or VirtualKey.Down && ViewModel.Results.Count > 0)
        {
            ViewModel.MoveSelection(args.Key == VirtualKey.Down ? 1 : -1);
            var selected = ViewModel.SelectedResult;
            ResultsList.SelectedItem = selected;
            if (selected is not null)
                ResultsList.ScrollIntoView(selected);
            if (selected is null || ResultsList.ContainerFromItem(selected) is not Control container ||
                !container.Focus(FocusState.Keyboard))
                ResultsList.Focus(FocusState.Keyboard);
            args.Handled = true;
        }
        else if (args.Key == VirtualKey.Enter)
        {
            ActivateSelection();
            args.Handled = true;
        }
    }

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs args) =>
        ViewModel.SelectedResult = ResultsList.SelectedItem as CommandPaletteResult;

    private void Results_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter)
        {
            ActivateSelection();
            args.Handled = true;
        }
    }

    private void PrimaryButton_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (!ViewModel.TryActivateSelected(out var result))
        {
            args.Cancel = true;
            return;
        }
        ActivatedResult = result;
    }

    private void ActivateSelection()
    {
        if (!ViewModel.TryActivateSelected(out var result))
            return;
        ActivatedResult = result;
        Hide();
    }
}
