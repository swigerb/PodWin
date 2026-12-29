using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class SessionEventsDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    private readonly IUiStrings strings;
    private readonly RuntimeSession target;
    private readonly DialogViewport viewport;
    private readonly DialogRowRoom rowRoom;
    private bool disposed;

    public SessionEventsViewModel ViewModel { get; }
    public string CapNote => strings.GetString("SessionEventsCapNote");
    public event Action<Exception>? OperationFailed;

    public SessionEventsDialog(
        XamlRoot xamlRoot, RuntimeSession target, IRuntimeEventSource source, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        this.target = target;
        this.strings = strings;
        ViewModel = new(target, source, strings, action =>
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => action()));
        InitializeComponent();
        viewport = new DialogViewport(this, DialogBody, DialogHeader, EventColumns, DialogSectionsRow);
        rowRoom = new(DialogBody, DialogContent, null, EventDetails, EventList);
        TableWidth.FollowHeading(EventColumns, EventList);
        XamlRoot = xamlRoot;
        RequestedTheme = DialogTheme.Of(xamlRoot);
        Title = string.Format(System.Globalization.CultureInfo.CurrentCulture,
            strings.GetString("SessionEventsTitle"), target.Name);
        PrimaryButtonText = strings.GetString("SessionEventsStart");
        CloseButtonText = strings.GetString("SessionEventsClose");
        SecondaryButtonText = strings.GetString("SessionEventsCopy");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(this, "SessionEventsDialog");
        ViewModel.PropertyChanged += (_, _) =>
        {
            PrimaryButtonText = ViewModel.IsRunning
                ? strings.GetString("SessionEventsStop")
                : strings.GetString("SessionEventsStart");
            KeepConsentTextOutOfTheRowsWay();
        };
    }

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hidden(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    // Segoe Fluent Icons: Play while paused, Pause while watching.
    public static string PauseGlyph(bool paused) => paused ? "\uE768" : "\uE769";

    DialogViewport IDialogViewport.Viewport => viewport;

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args) =>
        EventList.Focus(FocusState.Programmatic);

    // What Start agrees to stands at the top until the first start, and under the table from then on. It is never hidden, and
    // the first events get its room at the top.
    private void KeepConsentTextOutOfTheRowsWay()
    {
        if (ViewModel.HasStarted && DialogHeader.Children.Remove(ConsentText))
            DialogFooter.Children.Insert(0, ConsentText);
    }

    private void EventList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer,
            !args.InRecycleQueue && args.Item is SessionEventRow row
                ? SessionEventsViewModel.RowAccessibleName(row, strings)
                : "");

    private async void PrimaryButton_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        try
        {
            if (ViewModel.IsRunning)
                await ViewModel.StopAsync();
            else
                await ViewModel.StartAsync(target);
        }
        catch (Exception exception)
        {
            ViewModel.ReportStoppedAfterTeardownFailure();
            OperationFailed?.Invoke(exception);
        }
        PrimaryButtonText = ViewModel.IsRunning
            ? strings.GetString("SessionEventsStop")
            : strings.GetString("SessionEventsStart");
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.TogglePause();
#if PODWIN_UI_SMOKE
        NativeSmokeRuntime.Instance.NoteEventsPauseChanged(ViewModel.IsPaused);
#endif
    }

    private void SecondaryButton_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
#if PODWIN_UI_SMOKE
        ViewModel.CopyEvents(NativeSmokeRuntime.Instance);
#else
        ViewModel.CopyEvents(WindowsClipboardWriter.Instance);
#endif
    }

    public async Task TargetChangedAsync() => await ViewModel.TargetChangedAsync();

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        await ViewModel.DisposeAsync();
    }
}
