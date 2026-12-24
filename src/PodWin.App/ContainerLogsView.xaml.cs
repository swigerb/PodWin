using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.Windows.Storage.Pickers;
using PodWin.App.Controls;
using PodWin.Core;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class ContainerLogsView : UserControl, IAsyncDisposable, INotifyPropertyChanged
{
    internal const double WideExportWidth = 680;
    private IUiStrings? strings;
    private readonly UISettings uiSettings = new();
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource? lifetime;
    private IReadOnlyList<PresentedLogLine> renderedLines = [];
    private string renderedSearch = "";
    private WindowId ownerWindowId;
    private bool refreshingOutput;
    private string copyLabelText = "";
    private string saveLabelText = "";
    private string copyButtonName = "";
    private string saveButtonName = "";
    private string filterNote = "";
    private Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>>? sourceFactory;
#if PODWIN_UI_SMOKE
    private FrameworkElement? nativeSmokeTimerStatusTarget;
    private bool nativeSmokeTimerRunning;
    private int nativeSmokeTimerTicks;
#endif

    private IUiStrings Strings => strings ?? throw new InvalidOperationException("The logs view has not been initialized.");

    public ContainerLogsView()
    {
        InitializeComponent();
        ViewModel = new ContainerLogsViewModel((options, cancellationToken) =>
            (sourceFactory ?? throw new InvalidOperationException("The logs view has not been initialized."))(options, cancellationToken));
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ExportGroup.SizeChanged += (_, args) => UpdateExportLayout(args.NewSize.Width);
#if PODWIN_UI_SMOKE
        refreshTimer.Tick += NativeSmokeRefreshTimer_Tick;
        PublishNativeSmokeTimerStatus();
#else
        refreshTimer.Tick += (_, _) => RefreshOutput();
#endif
        ActualThemeChanged += (_, _) => RefreshOutputForTheme();
    }

    public ContainerLogsViewModel ViewModel { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string StatusText => strings is null ? "" : strings.GetString(ViewModel.State switch
    {
        ContainerLogsState.Reading => "ContainerLogsStateReading",
        ContainerLogsState.Completed => "ContainerLogsStateCompleted",
        ContainerLogsState.Stopped => "ContainerLogsStateStopped",
        ContainerLogsState.Failed when ViewModel.Failure == ContainerLogsFailure.StopTimedOut =>
            "ContainerLogsStateStopTimedOut",
        ContainerLogsState.Failed => "ContainerLogsStateFailed",
        _ => "ContainerLogsStateIdle"
    });
    public string MatchCountText
    {
        get => strings is null
            ? ""
            : ContainerLogsViewModel.FormatMatchCount(ViewModel.Search, ViewModel.MatchCount, strings);
    }
    public Visibility MatchCountVisibility =>
        ViewModel.Search.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public string BufferText => strings is null ? "" : string.Format(CultureInfo.CurrentCulture,
        strings.GetString("ContainerLogsBufferLimitText"), ViewModel.DroppedLines, ViewModel.TruncatedLines);
    public Visibility BufferVisibility => ViewModel.IsBufferLimited ? Visibility.Visible : Visibility.Collapsed;
    public string StdoutToggleText => strings is null ? "" : strings.GetString("ContainerLogsStdoutLabel");
    public string StderrToggleText => strings is null ? "" : strings.GetString("ContainerLogsStderrLabel");
    public string StdoutToggleName => ToggleName(StdoutToggleText);
    public string StderrToggleName => ToggleName(StderrToggleText);
    public string LastStreamNote => strings is null ? "" : strings.GetString("ContainerLogsStreamLastNote");

    private string ToggleName(string label) => strings is null
        ? ""
        : string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerLogsStreamToggleName"), label);

    public void Initialize(
        Func<ContainerLogOptions, CancellationToken, Task<IContainerLogSource>> factory,
        WindowId windowId,
        IUiStrings uiStrings,
        CancellationToken appLifetime)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(uiStrings);
        if (sourceFactory is not null)
            throw new InvalidOperationException("The logs view is already initialized.");
        sourceFactory = factory;
        strings = uiStrings;
        ownerWindowId = windowId;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(appLifetime);
        uiSettings.TextScaleFactorChanged += TextScaleFactorChanged;
        Bindings.Update();
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(MatchCountText));
        OnPropertyChanged(nameof(MatchCountVisibility));
        OnPropertyChanged(nameof(BufferText));
        CaptureExportLabels();
        OnPropertyChanged(nameof(StdoutToggleText));
        OnPropertyChanged(nameof(StderrToggleText));
        OnPropertyChanged(nameof(StdoutToggleName));
        OnPropertyChanged(nameof(StderrToggleName));
        OnPropertyChanged(nameof(LastStreamNote));
        UpdateExportLabels();
        UpdateFilterNote();
        UpdateExportTooltips();
        UpdateExportLayout(ExportGroup.ActualWidth);
    }

    private void TextScaleFactorChanged(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() => UpdateExportLayout(ExportGroup.ActualWidth));

    private void UpdateExportLayout(double availableWidth)
    {
        var wide = ContainerLogsExportLayout.UseWideActions(
            availableWidth,
            uiSettings.TextScaleFactor,
            WideExportWidth);
        var stateChanged = VisualStateManager.GoToState(this, wide
            ? ContainerLogsExportLayout.WideStateName
            : ContainerLogsExportLayout.NarrowStateName, false);
        Debug.Assert(stateChanged);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ViewModel.NeedsPolling))
        {
            if (ViewModel.NeedsPolling)
                refreshTimer.Start();
            else
            {
                refreshTimer.Stop();
                if (StopButton.FocusState != FocusState.Unfocused)
                {
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (!ViewModel.NeedsPolling && FollowButton.IsEnabled &&
                            FollowButton.Visibility == Visibility.Visible)
                            FocusAndReveal(FollowButton, StateRow);
                    });
                }
            }
        }
#if PODWIN_UI_SMOKE
        if (args.PropertyName == nameof(ViewModel.NeedsPolling))
        {
            nativeSmokeTimerRunning = ViewModel.NeedsPolling;
            PublishNativeSmokeTimerStatus();
        }
#endif
        if (args.PropertyName is nameof(ViewModel.State) or nameof(ViewModel.Failure))
            OnPropertyChanged(nameof(StatusText));
        if (args.PropertyName is nameof(ViewModel.MatchCount) or nameof(ViewModel.Lines) or nameof(ViewModel.Search))
        {
            OnPropertyChanged(nameof(MatchCountText));
            OnPropertyChanged(nameof(MatchCountVisibility));
        }
        if (args.PropertyName is nameof(ViewModel.DroppedLines) or nameof(ViewModel.TruncatedLines))
        {
            OnPropertyChanged(nameof(BufferText));
            OnPropertyChanged(nameof(BufferVisibility));
        }
        if (args.PropertyName is nameof(ViewModel.ShowStdout) or nameof(ViewModel.ShowStderr) or
            nameof(ViewModel.IsFiltered))
            UpdateExportLabels();
        if (args.PropertyName is nameof(ViewModel.FilterHidesAllLines) or nameof(ViewModel.ShowsTerminalHint))
            UpdateFilterNote();
        if (args.PropertyName is nameof(ViewModel.Lines) or nameof(ViewModel.Search))
            RefreshOutput();
        if (args.PropertyName == nameof(ViewModel.ExportErrorMessage))
            SetStatus(ActionStatus, ExportGroup, ViewModel.ExportErrorMessage);
        if (args.PropertyName == nameof(ViewModel.SecretsAcknowledged))
            UpdateExportTooltips();
        if (args.PropertyName == nameof(ViewModel.Wrap))
            Output.TextWrapping = ViewModel.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
    }

#if PODWIN_UI_SMOKE
    internal void AttachNativeSmokeTimerProbe(FrameworkElement statusTarget)
    {
        ArgumentNullException.ThrowIfNull(statusTarget);
        nativeSmokeTimerStatusTarget = statusTarget;
        PublishNativeSmokeTimerStatus();
    }

    private void NativeSmokeRefreshTimer_Tick(object? sender, object? args)
    {
        nativeSmokeTimerRunning = true;
        nativeSmokeTimerTicks++;
        RefreshOutput();
        PublishNativeSmokeTimerStatus();
    }

    private void PublishNativeSmokeTimerStatus()
    {
        string status = FormattableString.Invariant(
            $"LogTimerTicks={nativeSmokeTimerTicks};LogTimerRunning={nativeSmokeTimerRunning}");
        AutomationProperties.SetItemStatus(OutputScroll, status);
        if (nativeSmokeTimerStatusTarget is not null)
            AutomationProperties.SetItemStatus(nativeSmokeTimerStatusTarget, status);
    }
#endif

    private void RefreshOutput()
    {
        if (refreshingOutput)
            return;
        refreshingOutput = true;
        try
        {
            if (ViewModel.State == ContainerLogsState.Reading)
                ViewModel.Refresh();
            var lines = ViewModel.Lines;
            var search = ViewModel.Search;
            var plan = LogRenderPlan.Create(renderedLines, renderedSearch, lines, search);
            if (plan.IsEmpty)
                return;

            Output.TextWrapping = ViewModel.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            plan.ApplyTo(Output.Blocks, lines, CreateParagraph);
            renderedLines = lines;
            renderedSearch = search;
            if (!ViewModel.PauseAutoScroll)
            {
                OutputScroll.UpdateLayout();
                OutputScroll.ChangeView(null, OutputScroll.ScrollableHeight, null, true);
            }
        }
        finally { refreshingOutput = false; }
    }

    private void RefreshOutputForTheme()
    {
        if (strings is null)
            return;
        renderedSearch = ViewModel.Search + "\0";
        RefreshOutput();
    }

    private Paragraph CreateParagraph(PresentedLogLine item)
    {
        var paragraph = new Paragraph();
        foreach (var segment in LogLineSegments.Create(
                     item,
                     Strings.GetString("ContainerLogsStdoutLabel"),
                     Strings.GetString("ContainerLogsStderrLabel")))
        {
            switch (segment.Kind)
            {
                case LogLineSegmentKind.StandardOutput:
                    var stdout = new Bold();
                    stdout.Inlines.Add(new Run
                    {
                        Text = segment.Text,
                        Foreground = StdoutPrefixBrush.Foreground
                    });
                    paragraph.Inlines.Add(stdout);
                    break;
                case LogLineSegmentKind.StandardError:
                    var stderr = new Bold();
                    stderr.Inlines.Add(new Run
                    {
                        Text = segment.Text,
                        Foreground = StderrPrefixBrush.Foreground
                    });
                    paragraph.Inlines.Add(stderr);
                    break;
                case LogLineSegmentKind.Match:
                    var match = new Bold();
                    match.Inlines.Add(new Run
                    {
                        Text = segment.Text,
                        Foreground = SearchMatchBrush.Foreground
                    });
                    paragraph.Inlines.Add(match);
                    break;
                default:
                    paragraph.Inlines.Add(new Run { Text = segment.Text });
                    break;
            }
        }
        return paragraph;
    }

    private async void Follow_Click(object sender, RoutedEventArgs args)
    {
        bool startedFromPrompt = ReferenceEquals(sender, FollowPromptButton);
        SetOptionsStatus("");
        SetActionStatus("");
        if (!double.IsFinite(TailInput.Value) || TailInput.Value is < 0 or > int.MaxValue ||
            Math.Truncate(TailInput.Value) != TailInput.Value)
        {
            OptionsExpander.IsExpanded = true;
            SetOptionsStatus(Strings.GetString("ContainerLogsInvalidTail"), TailInput);
            TailInput.Focus(FocusState.Programmatic);
            return;
        }
        DateTimeOffset? since = null;
        if (!string.IsNullOrWhiteSpace(SinceInput.Text))
        {
            if (!DateTimeOffset.TryParse(SinceInput.Text, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                OptionsExpander.IsExpanded = true;
                SetOptionsStatus(Strings.GetString("ContainerLogsInvalidSince"), SinceInput);
                SinceInput.Focus(FocusState.Programmatic);
                return;
            }
            since = parsed;
        }
        try
        {
            ViewModel.Options = new(true, (int)TailInput.Value, since, TimestampsInput.IsChecked == true);
            // The person asked for this stream, so the state line says what became of it, also when a failed check reads the
            // same as the failure that it replaced: the line is read once it has been still for a pause, and Failed, Following
            // and Failed again within that pause would be silent.
            await LiveText.Confirming(
                () => ViewModel.StartAsync(lifetime?.Token ?? CancellationToken.None), StateLabel);
            RefreshOutput();
            if (startedFromPrompt && ViewModel.State != ContainerLogsState.Idle)
            {
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    Button target = StopButton.IsEnabled && StopButton.Visibility == Visibility.Visible
                        ? StopButton
                        : FollowButton;
                    if (target.IsEnabled && target.Visibility == Visibility.Visible)
                        FocusAndReveal(target, StateRow);
                });
            }
        }
        catch (OperationCanceledException) when (lifetime?.IsCancellationRequested == true) { }
        catch (Exception)
        {
            OptionsExpander.IsExpanded = true;
            SetOptionsStatus(Strings.GetString("ContainerLogsStartFailed"));
        }
    }

    private async void Stop_Click(object sender, RoutedEventArgs args)
    {
        try { await ViewModel.StopAsync(); }
        catch (TimeoutException) { }
        RefreshOutput();
    }

    // Checked and Unchecked also fire when assistive technology uses the toggle pattern, which raises no Click.
    private void StdoutToggle_Changed(object sender, RoutedEventArgs args)
    {
        ViewModel.ShowStdout = StdoutToggle.IsChecked == true;
        SyncStreamToggles();
    }

    private void StderrToggle_Changed(object sender, RoutedEventArgs args)
    {
        ViewModel.ShowStderr = StderrToggle.IsChecked == true;
        SyncStreamToggles();
    }

    // The view model keeps one stream on, so the toggles show what it decided.
    private void SyncStreamToggles()
    {
        if (StdoutToggle.IsChecked != ViewModel.ShowStdout)
            StdoutToggle.IsChecked = ViewModel.ShowStdout;
        if (StderrToggle.IsChecked != ViewModel.ShowStderr)
            StderrToggle.IsChecked = ViewModel.ShowStderr;
    }

    private void Copy_Click(object sender, RoutedEventArgs args)
    {
        if (!RequireSecretsAcknowledgment())
            return;
        if (ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,
            () => ViewModel.BuildCopyText(true), ClipboardCopy.ForLogs()))
            SetActionStatus(Strings.GetString("ContainerLogsCopied"));
        else
            SetActionStatus(Strings.GetString("ContainerLogsClipboardUnavailable"));
    }

    private async void Save_Click(object sender, RoutedEventArgs args)
    {
        if (!RequireSecretsAcknowledgment())
            return;
        try
        {
            var picker = new FileSavePicker(ownerWindowId);
            picker.ShowOverwritePrompt = true;
            picker.FileTypeChoices.Add(Strings.GetString("ContainerLogsTextFileType"), [".txt"]);
            picker.SuggestedFileName = "container-logs";
            PickFileResult? result = await picker.PickSaveFileAsync();
            string? path = result?.Path;
            if (string.IsNullOrEmpty(path))
                return;
            if (!ViewModel.HasLines)
                return;
            string text = ViewModel.BuildSaveText(true);
            ContainerLogSaveOutcome outcome = await ContainerLogSave.TrySaveAsync(path, text);
            SetActionStatus(Strings.GetString(ContainerLogSave.StatusResourceName(outcome)));
        }
        catch (Exception ex) when (ContainerLogSave.IsExpectedFailure(ex))
        {
            SetActionStatus(Strings.GetString("ContainerLogsSaveFailed"));
        }
    }

    private bool RequireSecretsAcknowledgment()
    {
        if (ViewModel.SecretsAcknowledged)
            return true;
        SetActionStatus(Strings.GetString("ContainerLogsAcknowledgeWarning"), true);
        SecretsAcknowledgment.Focus(FocusState.Programmatic);
        SecretsAcknowledgment.StartBringIntoView();
        return false;
    }

    // With the control that code has just focused, the note and the control are shown together when they fit, and the
    // control alone when they do not (see FocusReveal). The note's own request would scroll to the note and could leave the
    // focused control behind, so this is the only request.
    private void SetOptionsStatus(string text, Control? focused = null) =>
        SetStatus(OptionsStatus, focused is null ? OptionsStatus : OptionsContent, text, focused);

    private void SetActionStatus(string text, bool requiresSecretsAcknowledgment = false) =>
        ViewModel.SetExportErrorMessage(text, requiresSecretsAcknowledgment);

    private void UpdateExportTooltips()
    {
        var tooltip = ViewModel.SecretsAcknowledged
            ? null
            : Strings.GetString("ContainerLogsExportAcknowledgmentTooltip");
        ToolTipService.SetToolTip(CopyLogsButton, tooltip);
        ToolTipService.SetToolTip(SaveLogsButton, tooltip);
    }

    // The x:Uid resources give the unfiltered text and names; remember them to restore them.
    private void CaptureExportLabels()
    {
        copyLabelText = CopyLabel.Text;
        saveLabelText = SaveLabel.Text;
        copyButtonName = AutomationProperties.GetName(CopyLogsButton);
        saveButtonName = AutomationProperties.GetName(SaveLogsButton);
    }

    // Copy and Save use the lines on screen, so their names say so while a stream is hidden.
    private void UpdateExportLabels()
    {
        if (strings is null)
            return;
        CopyLabel.Text = ViewModel.CopyActionText(strings, copyLabelText);
        SaveLabel.Text = ViewModel.SaveActionText(strings, saveLabelText);
        AutomationProperties.SetName(CopyLogsButton, ViewModel.CopyActionName(strings, copyButtonName));
        AutomationProperties.SetName(SaveLogsButton, ViewModel.SaveActionName(strings, saveButtonName));
    }

    // The note appears and disappears with the filter. It is announced once, when it appears or changes.
    private void UpdateFilterNote()
    {
        if (strings is null)
            return;
        var text = ViewModel.FilterNote(strings);
        if (string.Equals(text, filterNote, StringComparison.Ordinal))
            return;
        filterNote = text;
        SetStatus(FilterNote, FilterNote, text);
    }

    private void SetStatus(TextBlock status, FrameworkElement bringTarget, string text, Control? focused = null)
    {
        status.Text = text;
        status.Visibility = string.IsNullOrEmpty(text) ?
            Visibility.Collapsed : Visibility.Visible;
        if (string.IsNullOrEmpty(text))
            return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!string.Equals(status.Text, text, StringComparison.Ordinal))
                return;
            bringTarget.UpdateLayout();
            status.UpdateLayout();
            if (status.Visibility != Visibility.Visible || status.ActualHeight <= 0)
                return;
            if (focused is null)
                bringTarget.StartBringIntoView();
            else
                RevealFocus(focused, bringTarget);
            (FrameworkElementAutomationPeer.FromElement(status)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(status))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }

    // WinUI does not scroll a dialog to a focus that code sets, so every place in this view that moves the focus by code asks
    // for it. The focused control comes into view, and the region around it with the state line or the note that says why
    // when the whole region fits. See FocusReveal.
    private static void FocusAndReveal(Control focus, FrameworkElement region)
    {
        if (focus.Focus(FocusState.Programmatic))
            RevealFocus(focus, region);
    }

    private static void RevealFocus(Control focus, FrameworkElement region)
    {
        // A callback that was queued can run after the dialog or the window is gone, and an element that left the tree has
        // no layout. A window that is closing answers nothing.
        if (AppShutdown.HasBegun || focus.XamlRoot is null || region.XamlRoot is null)
            return;
        region.UpdateLayout();
        var target = FocusReveal.Choose(region.ActualHeight, ViewportHeightOf(region)) == RevealTarget.Region
            ? region
            : focus;
        // Without options the view animates, and an animation ends where the layout was when it began.
        target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    // The scrolled part of the dialog that holds the element: the Logs section, and not the output box inside the view.
    private static double ViewportHeightOf(FrameworkElement element)
    {
        for (var parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element); parent is not null;
             parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer scroll)
                return scroll.ViewportHeight;
        }
        return double.NaN;
    }

    public async ValueTask DisposeAsync()
    {
        refreshTimer.Stop();
        uiSettings.TextScaleFactorChanged -= TextScaleFactorChanged;
        if (lifetime is not null)
            await lifetime.CancelAsync();
        await ViewModel.DisposeAsync();
        lifetime?.Dispose();
        lifetime = null;
    }

    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new(name));
}
