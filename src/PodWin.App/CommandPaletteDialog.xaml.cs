using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using PodWin.Core;
using PodWin.Presentation;
using Windows.System;

namespace PodWin.App;

public sealed partial class CommandPaletteDialog : ContentDialog
{
    private readonly MainViewModel main;
    private readonly Func<ICommandPaletteInventoryRefresh?> inventoryRefresh;
    private readonly CollectionViewSource groupedResults;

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
        XamlRoot = xamlRoot;
        SearchInventory();
        Bindings.Update();
        ShowResults();
    }

    private void CommandPalette_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectAll();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs args)
    {
        SearchInventory();
        ShowResults();
    }

    private void ShowResults()
    {
        groupedResults.Source = ViewModel.ResultGroups;
        ResultsList.SelectedItem = ViewModel.SelectedResult;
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
