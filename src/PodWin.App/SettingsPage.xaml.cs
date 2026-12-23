using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using PodWin.Presentation;
using System.Diagnostics;

namespace PodWin.App;

public sealed partial class SettingsPage : Page
{
    private DispatcherTimer? aboutRevealTimer;
    private Stopwatch? aboutRevealClock;
    private double? aboutRequestedOffset;
    private double? previousAboutTop;
    private double? previousAboutBottom;
    private double? previousAboutExtentHeight;
    private double? previousAboutScrollableHeight;
    private double? previousAboutViewportHeight;
    private int aboutStableChecks;
    private bool aboutRevealHandlersAttached;
    private int aboutRevealGeneration;
    private long? aboutExpansionPropertyToken;
    private ShellPages pages = null!;
    private bool ready;
    // WinUI removes a routed handler by the COM object that it was given, and every new delegate is a new COM object. So
    // the delegates that were added are the ones that are removed.
    private readonly PointerEventHandler aboutPointerInput;
    private readonly ManipulationStartedEventHandler aboutManipulationInput;
    private readonly KeyEventHandler aboutKeyInput;
    public static readonly DependencyProperty DestinationCardVisibilityProperty =
        DependencyProperty.Register(nameof(DestinationCardVisibility), typeof(Visibility),
            typeof(SettingsPage), new PropertyMetadata(Visibility.Collapsed));
    // The 1.6.0 sentence says that sandboxes run with networking disabled, so it shows only without destinations.
    public static readonly DependencyProperty LegacyDisclosureVisibilityProperty =
        DependencyProperty.Register(nameof(LegacyDisclosureVisibility), typeof(Visibility),
            typeof(SettingsPage), new PropertyMetadata(Visibility.Visible));
    public SettingsViewModel ViewModel { get; private set; } = null!;
    public SandboxDestinationsViewModel? Destinations { get; private set; }
    public Visibility DestinationCardVisibility
    {
        get => (Visibility)GetValue(DestinationCardVisibilityProperty);
        private set => SetValue(DestinationCardVisibilityProperty, value);
    }
    public Visibility LegacyDisclosureVisibility
    {
        get => (Visibility)GetValue(LegacyDisclosureVisibilityProperty);
        private set => SetValue(LegacyDisclosureVisibilityProperty, value);
    }
    public SettingsPage()
    {
        aboutPointerInput = AboutRevealUserInput;
        aboutManipulationInput = AboutRevealUserInput;
        aboutKeyInput = AboutRevealKeyInput;
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        Unloaded += SettingsPage_Unloaded;
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ready = false;
        pages = (ShellPages)e.Parameter;
        ViewModel = pages.Settings;
        Destinations = pages.AgentSandboxes.Destinations;
        DestinationCardVisibility = Destinations is null ? Visibility.Collapsed : Visibility.Visible;
        LegacyDisclosureVisibility = Destinations is null ? Visibility.Visible : Visibility.Collapsed;
        if (Destinations is not null)
        {
            Destinations.AttachConfirmation(new SandboxDestinationConfirmation(this));
            Destinations.PropertyChanged -= Destinations_PropertyChanged;
            Destinations.PropertyChanged += Destinations_PropertyChanged;
            Destinations.Refresh();
        }
        if (!pages.ChannelCapabilities.ShowsAgentSandboxSettings)
            SettingsSandboxDetails.Visibility = Visibility.Collapsed;
        AboutContent.Content ??= new AboutSection(pages.Strings, pages.AppLifetimeToken, Destinations is not null);
#if PODWIN_DIRECT
        DistributionContent.Content ??= new DirectUpdates.UpdatesSection(pages.Updates);
#else
        DistributionContent.Content ??= new StoreUpdates.StoreUpdatesCard();
#endif
#if PODWIN_STORE
        StartupContent.Content ??= new StoreStartup.LaunchAtSignInSection(pages.Strings);
#else
        StartupContent.Content ??= new DirectStartup.Views.StartupSection(pages.CreateStartupViewModel, pages.Strings);
#endif
        Bindings.Update();
        ready = true;
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ready = false;
        Destinations?.AttachConfirmation(null);
        if (Destinations is not null)
            Destinations.PropertyChanged -= Destinations_PropertyChanged;
        CancelAboutExpansionReveal();
    }
    private void Destinations_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SandboxDestinationsViewModel.CountText))
            return;
        // Let the x:Bind update the text first so the announcement reads the new count.
        DispatcherQueue.TryEnqueue(() =>
            (FrameworkElementAutomationPeer.FromElement(SandboxDestinationCount)
                ?? FrameworkElementAutomationPeer.CreatePeerForElement(SandboxDestinationCount))
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }
    private async void OpenLogsFolder_Click(object sender, RoutedEventArgs e) => await pages.OpenLogsFolderAsync();
    private async void Theme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || !ViewModel.CanEditAppearance || ThemePicker.SelectedIndex < 0 ||
            ThemePicker.SelectedIndex == (int)ViewModel.Appearance)
            return;
        await ViewModel.SetAppearanceAsync((Appearance)ThemePicker.SelectedIndex, CancellationToken.None);
    }
    private async void SandboxResources_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!ready)
            return;
        // Take the other value from the view model, not its box: when committed values are
        // re-published one property at a time, the other box can still hold a stale value.
        var cpu = sender == SandboxCpuBox ? args.NewValue : ViewModel.AgentSandboxCpuValue;
        var memory = sender == SandboxMemoryBox ? args.NewValue : ViewModel.AgentSandboxMemoryValue;
        await ViewModel.SetAgentSandboxResourcesAsync(cpu, memory, CancellationToken.None);
    }
    private async void SandboxOutputBudget_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!ready)
            return;
        await ViewModel.SetAgentSandboxOutputBudgetAsync(args.NewValue, CancellationToken.None);
    }
    private void SandboxDestinationInput_TextChanged(
        AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            Destinations?.UpdateSuggestions();
    }
    private void SandboxDestinationInput_SuggestionChosen(
        AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string suggestion)
            Destinations?.ChooseSuggestion(suggestion);
    }
    private void SettingsSection_Expanding(object sender, object args)
    {
        if (sender is not Expander section)
            return;
        if (ReferenceEquals(section, SettingsAboutDetails))
        {
            QueueAboutExpansionTargetIntoView();
            return;
        }
        QueueExpandedSectionIntoView(section, 4);
    }

    private void QueueAboutExpansionTargetIntoView()
    {
        CancelAboutExpansionReveal();
        var generation = aboutRevealGeneration;
        AttachAboutRevealInputHandlers();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Tick(() =>
        {
            if (generation != aboutRevealGeneration)
                return;
            if (!ready || !SettingsAboutDetails.IsLoaded)
            {
                CancelAboutExpansionReveal();
                return;
            }

            aboutExpansionPropertyToken = SettingsAboutDetails.RegisterPropertyChangedCallback(
                Expander.IsExpandedProperty, (_, _) =>
                {
                    if (!SettingsAboutDetails.IsExpanded)
                    {
                        CancelAboutExpansionReveal();
                        return;
                    }
                    if (aboutRevealTimer is null)
                        StartAboutExpansionReveal();
                });
            if (SettingsAboutDetails.IsExpanded)
                StartAboutExpansionReveal();
        }, CancelAboutExpansionReveal));
    }

    private void StartAboutExpansionReveal()
    {
        if (!ready || !SettingsAboutDetails.IsLoaded || !SettingsAboutDetails.IsExpanded ||
            AboutContent.Content is not AboutSection)
            return;

        aboutRevealClock = Stopwatch.StartNew();
        aboutRevealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        aboutRevealTimer.Tick += AboutRevealTimer_Tick;
        AttachAboutRevealInputHandlers();
        aboutRevealTimer.Start();
        RevealAboutExpansionTarget();
    }

    private void RevealAboutExpansionTarget(bool countStableCheck = false)
    {
        // A window that is closing takes its elements with it, and they answer nothing.
        if (AppShutdown.HasBegun)
        {
            CancelAboutExpansionReveal();
            return;
        }
        if (aboutRevealClock is null)
        {
            CancelAboutExpansionReveal();
            return;
        }
        if (!ready || !SettingsAboutDetails.IsLoaded || !SettingsAboutDetails.IsExpanded)
        {
            CancelAboutExpansionReveal();
            return;
        }
        if (AboutContent.Content is not AboutSection about ||
            about.GetExpansionTargetBounds(SettingsScrollViewer) is not { } bounds ||
            SettingsScrollViewer.ViewportHeight <= 0)
        {
            if (aboutRevealClock.Elapsed >= AboutRevealDecision.MaximumDuration)
                CancelAboutExpansionReveal();
            return;
        }

        var requestedOffset = ScrollRevealOffset.Calculate(
            bounds.Top,
            bounds.Bottom,
            SettingsScrollViewer.VerticalOffset,
            SettingsScrollViewer.ViewportHeight,
            SettingsScrollViewer.ScrollableHeight);
        if (AboutRevealDecision.TryGetDeadlineScrollTarget(
                aboutRevealClock.Elapsed,
                requestedOffset,
                SettingsScrollViewer.VerticalOffset,
                out var deadlineOffset))
        {
            SettingsScrollViewer.ChangeView(null, deadlineOffset, null, true);
            CancelAboutExpansionReveal();
            return;
        }
        if (aboutRevealClock.Elapsed >= AboutRevealDecision.MaximumDuration)
        {
            CancelAboutExpansionReveal();
            return;
        }

        if (!ObserveSettledAboutLayout(bounds, countStableCheck))
            return;

        var revealed = requestedOffset is null;
        if (revealed)
        {
            if (!AboutRevealDecision.ShouldContinue(
                    aboutRevealClock.Elapsed, true, aboutStableChecks, false))
            {
                CancelAboutExpansionReveal();
                return;
            }
        }

        if (!AboutRevealDecision.TryGetScrollTarget(
                requestedOffset, SettingsScrollViewer.VerticalOffset, out var offset))
            return;

        aboutRequestedOffset = offset;
        if (SettingsScrollViewer.ChangeView(null, offset, null, true))
            ResetAboutRevealLayoutStability();
        else
            aboutRequestedOffset = null;
    }

    private bool ObserveSettledAboutLayout(
        Windows.Foundation.Rect bounds,
        bool countStableCheck)
    {
        var settled = AreClose(previousAboutTop, bounds.Top) &&
            AreClose(previousAboutBottom, bounds.Bottom) &&
            AreClose(previousAboutExtentHeight, SettingsScrollViewer.ExtentHeight) &&
            AreClose(previousAboutScrollableHeight, SettingsScrollViewer.ScrollableHeight) &&
            AreClose(previousAboutViewportHeight, SettingsScrollViewer.ViewportHeight);

        previousAboutTop = bounds.Top;
        previousAboutBottom = bounds.Bottom;
        previousAboutExtentHeight = SettingsScrollViewer.ExtentHeight;
        previousAboutScrollableHeight = SettingsScrollViewer.ScrollableHeight;
        previousAboutViewportHeight = SettingsScrollViewer.ViewportHeight;
        aboutStableChecks = AboutRevealDecision.NextStableChecks(
            aboutStableChecks, settled, countStableCheck);
        return aboutStableChecks >= AboutRevealDecision.RequiredStableChecks;
    }

    private void ResetAboutRevealLayoutStability()
    {
        previousAboutTop = previousAboutBottom = previousAboutExtentHeight =
            previousAboutScrollableHeight = previousAboutViewportHeight = null;
        aboutStableChecks = 0;
    }

    private static bool AreClose(double? previous, double current)
    {
        return previous is { } value && Math.Abs(value - current) < 0.25;
    }

    private void AboutRevealTimer_Tick(object? sender, object e)
    {
        RevealAboutExpansionTarget(countStableCheck: true);
    }

    private void AboutRevealLayoutUpdated(object? sender, object e)
    {
        if (aboutRevealClock is null)
            return;
        RevealAboutExpansionTarget();
    }

    private void AboutRevealUserInput(object sender, object args)
    {
        CancelAboutExpansionReveal();
    }

    private void AboutRevealKeyInput(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down or
            Windows.System.VirtualKey.PageUp or Windows.System.VirtualKey.PageDown or
            Windows.System.VirtualKey.Home or Windows.System.VirtualKey.End or
            Windows.System.VirtualKey.Space)
            CancelAboutExpansionReveal();
    }

    private void AboutRevealViewChanging(object? sender, ScrollViewerViewChangingEventArgs args)
    {
        if (aboutRequestedOffset is not { } requested ||
            Math.Abs(args.NextView.VerticalOffset - requested) >= 0.75)
            CancelAboutExpansionReveal();
    }

    private void AboutRevealViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (aboutRequestedOffset is not { } requested)
        {
            CancelAboutExpansionReveal();
            return;
        }
        if (Math.Abs(SettingsScrollViewer.VerticalOffset - requested) >= 0.75)
        {
            CancelAboutExpansionReveal();
            return;
        }
        aboutRequestedOffset = null;
    }

    private void AttachAboutRevealInputHandlers()
    {
        if (aboutRevealHandlersAttached)
            return;
        aboutRevealHandlersAttached = true;
        SettingsScrollViewer.AddHandler(
            UIElement.PointerWheelChangedEvent, aboutPointerInput, true);
        SettingsScrollViewer.AddHandler(
            UIElement.PointerPressedEvent, aboutPointerInput, true);
        SettingsScrollViewer.AddHandler(
            UIElement.ManipulationStartedEvent, aboutManipulationInput, true);
        SettingsScrollViewer.AddHandler(
            UIElement.KeyDownEvent, aboutKeyInput, true);
        SettingsScrollViewer.ViewChanging += AboutRevealViewChanging;
        SettingsScrollViewer.ViewChanged += AboutRevealViewChanged;
        SettingsScrollViewer.LayoutUpdated += AboutRevealLayoutUpdated;
    }

    private void DetachAboutRevealInputHandlers()
    {
        if (!aboutRevealHandlersAttached)
            return;
        aboutRevealHandlersAttached = false;
        // The window that closes takes its handlers with it, and its elements answer nothing.
        if (AppShutdown.HasBegun)
            return;
        SettingsScrollViewer.RemoveHandler(
            UIElement.PointerWheelChangedEvent, aboutPointerInput);
        SettingsScrollViewer.RemoveHandler(
            UIElement.PointerPressedEvent, aboutPointerInput);
        SettingsScrollViewer.RemoveHandler(
            UIElement.ManipulationStartedEvent, aboutManipulationInput);
        SettingsScrollViewer.RemoveHandler(
            UIElement.KeyDownEvent, aboutKeyInput);
        SettingsScrollViewer.ViewChanging -= AboutRevealViewChanging;
        SettingsScrollViewer.ViewChanged -= AboutRevealViewChanged;
        SettingsScrollViewer.LayoutUpdated -= AboutRevealLayoutUpdated;
    }

    private void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        CancelAboutExpansionReveal();
    }

    private void CancelAboutExpansionReveal()
    {
        aboutRevealGeneration++;
        if (aboutExpansionPropertyToken is { } token)
        {
            aboutExpansionPropertyToken = null;
            // A window that is closing takes its elements and their callbacks with it, and they answer nothing.
            if (!AppShutdown.HasBegun)
                SettingsAboutDetails.UnregisterPropertyChangedCallback(
                    Expander.IsExpandedProperty, token);
        }

        if (aboutRevealTimer is not null)
        {
            aboutRevealTimer.Stop();
            aboutRevealTimer.Tick -= AboutRevealTimer_Tick;
            aboutRevealTimer = null;
        }
        aboutRevealClock = null;
        aboutRequestedOffset = null;
        ResetAboutRevealLayoutStability();
        DetachAboutRevealInputHandlers();
    }

    private void QueueExpandedSectionIntoView(Expander section, int remainingAttempts)
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(section, () =>
        {
            if (!section.IsExpanded)
            {
                if (remainingAttempts > 0)
                    QueueExpandedSectionIntoView(section, remainingAttempts - 1);
                return;
            }
            section.UpdateLayout();
            section.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = true,
                VerticalAlignmentRatio = 0
            });
        }));
    }
}

internal sealed class SandboxDestinationConfirmation(FrameworkElement owner) : IDestinationConfirmation
{
    public Task<bool> ConfirmAsync(ConsentContent content, CancellationToken token) =>
        owner.XamlRoot is { } root
            ? ContentDialogPresenter.ConfirmAsync(root, content, token)
            : Task.FromResult(false);
}
