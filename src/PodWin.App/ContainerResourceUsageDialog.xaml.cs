using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
    private readonly DialogViewport viewport;

    public ContainerResourceUsageDialog(ContainerResourceUsageViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewport = new(this, DialogBody, DialogHeader, null, null);
        foreach (var seconds in intervalSeconds)
            IntervalBox.Items.Add(viewModel.LiveIntervalText(seconds));
        IntervalBox.SelectedIndex = Math.Max(0, Array.IndexOf(intervalSeconds, viewModel.LiveIntervalSeconds));
        // Any input to this dialog is input to PodWin, which keeps the ten-minute limit of a live run away.
        DialogBody.AddHandler(KeyDownEvent, new KeyEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        DialogBody.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        DialogBody.AddHandler(PointerMovedEvent, new PointerEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        DialogBody.AddHandler(PointerWheelChangedEvent, new PointerEventHandler((_, _) => ViewModel.NoteLiveInput()), true);
        // A live run ends with the dialog, unless the dialog is only out of the way for a confirmation or a refresh.
        Closed += (_, _) =>
        {
            if (!RefreshRequested && !LiveRequested)
                ViewModel.StopLive(LiveStopReason.DialogClosed);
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
        // The binding also sets the switch when a run starts or ends. Only a change of the person is a request.
        var isOn = ((ToggleSwitch)sender).IsOn;
        if (isOn == ViewModel.IsLive)
            return;
        if (isOn)
        {
            LiveRequested = true;
            Hide();
        }
        else
        {
            ViewModel.StopLive(LiveStopReason.Person);
        }
    }

    private void IntervalBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IntervalBox.SelectedIndex is >= 0 and var index && index < intervalSeconds.Length)
            ViewModel.LiveIntervalSeconds = intervalSeconds[index];
    }

    private void LivePause_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsLivePaused)
            ViewModel.ResumeLive();
        else
            ViewModel.PauseLive();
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

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
