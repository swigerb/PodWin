using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public sealed partial class ContainerResourceUsageDialog : ContentDialog, IAsyncDisposable, IDialogViewport
{
    public const string ConsentAutomationId = "ContainerResourceUsageConsent";
    public const string LiveConsentAutomationId = "ContainerResourceUsageLiveConsent";
    private static readonly int[] intervalSeconds =
    [
        ContainerResourceUsageViewModel.ShortLiveIntervalSeconds,
        ContainerResourceUsageViewModel.LongLiveIntervalSeconds
    ];
    private readonly CancellationTokenSource lifetime = new();
    private readonly ContentLoadedGate contentLoaded = new();
    private readonly RuntimeSession? startLive;
    private readonly DialogViewport viewport;
    private readonly DialogRowRoom rowRoom;

    /// <param name="startLive">
    /// The session that the person just confirmed for live usage, when this dialog reopens after that confirmation. The
    /// run starts here, once the status line is on screen.
    /// </param>
    public ContainerResourceUsageDialog(ContainerResourceUsageViewModel viewModel, RuntimeSession? startLive = null)
    {
        ViewModel = viewModel;
        this.startLive = startLive;
        InitializeComponent();
        DialogBody.Loaded += (_, _) => contentLoaded.Loaded();
        viewport = new(this, DialogBody, DialogHeader, null, null, hasDialogButtons: false);
        rowRoom = new(DialogBody, DialogContent, DialogActions, UsageDetails, SnapshotList, LiveList);
        TableWidth.FollowHeading(UsageColumns, SnapshotList, LiveList);
        foreach (var seconds in intervalSeconds)
            IntervalBox.Items.Add(viewModel.LiveIntervalText(seconds));
        IntervalBox.SelectedIndex = Math.Max(0, Array.IndexOf(intervalSeconds, viewModel.LiveIntervalSeconds));
        // Any input to this dialog is input to PodWin, which keeps the ten-minute limit of a live run away.
        DialogBody.AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        DialogBody.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        DialogBody.AddHandler(PointerMovedEvent, new PointerEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        DialogBody.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        // A live run ends with the dialog, unless the dialog is only out of the way for a confirmation or a refresh.
        // A run that the person confirmed starts only while the dialog is open, so closing ends the wait for it too.
        Closed += (_, _) =>
        {
            EndLifetime();
            ViewModel.DialogClosed(steppedAside: RefreshRequested || LiveRequested);
        };
    }

    public ContainerResourceUsageViewModel ViewModel { get; }
    public bool RefreshRequested { get; private set; }

    /// <summary>The person turned live usage on. The confirmation needs the dialog out of the way.</summary>
    public bool LiveRequested { get; private set; }

    public static Visibility Visible(bool value) =>
        value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Hidden(bool value) =>
        value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleText(string value) =>
        string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    DialogViewport IDialogViewport.Viewport => viewport;

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRequested = true;
        Hide();
    }

    private void LiveToggle_Toggled(object sender, RoutedEventArgs e)
    {
        // The binding also sets the switch when a run starts or ends. Only a move of the person is a request.
        if (!ViewModel.SwitchMoved(((ToggleSwitch)sender).IsOn))
            return;
        LiveRequested = true;
        Hide();
    }

    private void IntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IntervalBox.SelectedIndex is >= 0 and var index && index < intervalSeconds.Length)
            ViewModel.LiveIntervalSeconds = intervalSeconds[index];
    }

    private void LivePause_Click(object sender, RoutedEventArgs e) => ViewModel.TogglePauseLive();

    // The status line takes the text that it finds when it loads for old news, so the run that the person confirmed
    // starts after the content has loaded. "Live usage is on" is then a change of the line, and it is said. The wait can
    // end with the window closing or the dialog closing, and then nothing starts.
    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (startLive is not { } target)
            return;
        var cancellationToken = lifetime.Token;
        try
        {
            await contentLoaded.WaitAsync(cancellationToken);
            // The dialog can close in the moment between the end of the wait and here, and a run needs a dialog to stop it.
            cancellationToken.ThrowIfCancellationRequested();
            if (AppShutdown.HasBegun)
                return;
#if PODWIN_UI_SMOKE
            NativeSmokeRuntime.Instance.NoteLiveUsageStarting();
            if (!ViewModel.StartLive(target))
                NativeSmokeRuntime.Instance.NoteLiveUsageEnded();
#else
            ViewModel.StartLive(target);
#endif
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The dialog closed before the run started, and a run without a dialog has nobody to stop it.
        }
    }

    private void CopySnapshot_Click(object sender, RoutedEventArgs e)
    {
#if PODWIN_UI_SMOKE
        ViewModel.CopySnapshot(NativeSmokeRuntime.Instance);
#else
        ViewModel.CopySnapshot(WindowsClipboardWriter.Instance);
#endif
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Hide();

    // The dialog can be disposed before or after its Closed event, and ending the wait twice is harmless.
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
