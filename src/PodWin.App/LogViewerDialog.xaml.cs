using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using PodWin.App.Controls;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.App;

/// <summary>The local log of PodWin. It reads files and does nothing else until the person asks for it.</summary>
public sealed partial class LogViewerDialog : ContentDialog, IAsyncDisposable, IDialogViewport, IDialogMaxWidth
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly IUiStrings strings;
    private readonly Func<Task<bool>> openFolder;
    private readonly Func<WindowId> windowId;
    private readonly DialogViewport viewport;
    private readonly DialogRowRoom rowRoom;
    private LogEntryRow? lastOpened;

    /// <param name="openFolder">Opens the log folder and says whether that worked.</param>
    public LogViewerDialog(
        LogViewerViewModel viewModel, IUiStrings strings, Func<Task<bool>> openFolder, Func<WindowId> windowId)
    {
        ViewModel = viewModel;
        this.strings = strings;
        this.openFolder = openFolder;
        this.windowId = windowId;
        InitializeComponent();
        viewport = new DialogViewport(this, DialogBody, DialogHeader, LogColumns, DialogSectionsRow);
        rowRoom = new(DialogBody, DialogContent, null, null, EntryList);
        TableWidth.FollowHeading(LogColumns, EntryList);
        LevelBox.SelectedIndex = (int)viewModel.Level;
        AutomationProperties.SetAutomationId(this, "LogViewerDialog");
        Closed += (_, _) => EndLifetime();
    }

    public LogViewerViewModel ViewModel { get; }
    public double DialogMaxWidth => 760;

    DialogViewport IDialogViewport.Viewport => viewport;

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hidden(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await ViewModel.LoadAsync(cancellationToken);
            lastOpened = ViewModel.Selected;
            if (ViewModel.HasSelection)
                FocusLater(EntryScroll);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed while it was reading.
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            await ViewModel.RefreshAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed while it was reading.
        }
    }

    private void LevelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LevelBox.SelectedIndex >= 0)
            ViewModel.Level = (LogLevelFilter)LevelBox.SelectedIndex;
    }

    private void EntryList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args) =>
        AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is LogEntryRow row
                ? LogViewerViewModel.RowAccessibleName(row, strings)
                : "");

    private void EntryList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LogEntryRow row)
            return;
        lastOpened = row;
        ViewModel.Open(row);
        EntryScroll.ChangeView(null, 0, null, disableAnimation: true);
        FocusLater(EntryScroll);
    }

    // The focus goes back to the entry that was open, so a keyboard user continues where they were.
    private void Back_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseEntry();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (lastOpened is null || !ViewModel.Entries.Contains(lastOpened))
            {
                SearchBox.Focus(FocusState.Programmatic);
                return;
            }

            EntryList.ScrollIntoView(lastOpened);
            EntryList.UpdateLayout();
            if (EntryList.ContainerFromItem(lastOpened) is not ListViewItem item || !item.Focus(FocusState.Programmatic))
                EntryList.Focus(FocusState.Programmatic);
        });
    }

    // The part of the dialog that gets the focus has only just become visible.
    private void FocusLater(Control control) =>
        DispatcherQueue.TryEnqueue(() => control.Focus(FocusState.Programmatic));

    private void CopyDetails_Click(object sender, RoutedEventArgs e)
    {
#if PODWIN_UI_SMOKE
        ViewModel.CopyDetails(NativeSmokeRuntime.Instance);
#else
        ViewModel.CopyDetails(WindowsClipboardWriter.Instance);
#endif
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!await openFolder())
            ViewModel.ReportFolderFailed();
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var cancellationToken = lifetime.Token;
        try
        {
            var picker = new FileSavePicker(windowId())
            {
                ShowOverwritePrompt = true,
                SuggestedFileName = LogViewerViewModel.ExportFileName(DateTime.Now)
            };
            picker.FileTypeChoices.Add(strings.GetString("LogViewerExportFileType"), [".txt"]);
            var result = await picker.PickSaveFileAsync();
            if (!string.IsNullOrEmpty(result?.Path))
                await ViewModel.ExportAsync(result.Path, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed before the file was written.
        }
        catch (Exception exception) when (ContainerLogSave.IsExpectedFailure(exception))
        {
            ViewModel.ReportExportFailed();
        }
    }

    // The dialog can be disposed before or after its Closed event, and ending the reading twice is harmless.
    private void EndLifetime()
    {
        try
        {
            lifetime.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public ValueTask DisposeAsync()
    {
        EndLifetime();
        lifetime.Dispose();
        return ValueTask.CompletedTask;
    }
}
