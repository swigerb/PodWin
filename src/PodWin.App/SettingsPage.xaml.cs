using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
    // Counts the changes that were saved or asked for in the card of destinations, so that late work for an older one stops.
    private int destinationChangeGeneration;
    // Shows the row of a host that was just saved, and keeps it in view while WinUI scrolls for the box that has the focus.
    private ScrollReveal? destinationReveal;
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
            Destinations.ChangeEnded -= Destinations_ChangeEnded;
            Destinations.ChangeEnded += Destinations_ChangeEnded;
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
        destinationChangeGeneration++;
        destinationReveal?.Stop();
        Destinations?.AttachConfirmation(null);
        if (Destinations is not null)
        {
            Destinations.PropertyChanged -= Destinations_PropertyChanged;
            Destinations.ChangeEnded -= Destinations_ChangeEnded;
        }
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

    // A change that was saved shows where it landed, and the end of a change gives the keyboard focus back. Both are late work,
    // after the list has settled, and neither runs for a page that was left. The reveal does not run when the person scrolled
    // away meanwhile, and it never moves the focus. A page that got shorter or longer has moved its view by itself, so a view
    // that moved with it is not the scroll of the person.
    private void Destinations_ChangeEnded(object? sender, SandboxDestinationChange change)
    {
        var leftAt = SettingsScrollViewer.VerticalOffset;
        var leftExtent = SettingsScrollViewer.ExtentHeight;
        var leftViewport = SettingsScrollViewer.ViewportHeight;
        var generation = ++destinationChangeGeneration;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(this, () =>
        {
            if (generation != destinationChangeGeneration || !ready)
                return;
            // The layout of the change has run when the page is asked.
            SettingsScrollViewer.UpdateLayout();
            // Judged before anything here can scroll: the focus that is given back scrolls its target into view.
            var scrolledAway = ScrollRevealGuard.IsForeignScroll(
                SettingsScrollViewer.VerticalOffset, leftAt, requested: null,
                pageChanged: ScrollRevealGuard.PageChanged(
                    leftExtent, SettingsScrollViewer.ExtentHeight, leftViewport, SettingsScrollViewer.ViewportHeight),
                focusMoved: false);
            if (change.Kind is SandboxDestinationChangeKind.HostAdded or SandboxDestinationChangeKind.HostRemoved)
                GiveFocusBackAfterAHostChange(change);
            else
                GiveFocusBackAfterAChoice(change);
            if (change.Committed && !scrolledAway)
                BringChangeIntoView(change);
        }));
    }

    private void BringChangeIntoView(SandboxDestinationChange change)
    {
        // A removed host has no row left to show. The focus that goes to a neighbor brings that into view.
        if (Destinations is null || change.Kind == SandboxDestinationChangeKind.HostRemoved)
            return;
        if (change.Kind == SandboxDestinationChangeKind.HostAdded)
        {
            RevealNewHost(change.Key);
            return;
        }
        var index = Destinations.Presets.ToList().FindIndex(row => row.Key == change.Key);
        if (index < 0)
            return;
        SandboxPresetsList.UpdateLayout();
        (SandboxPresetsList.ContainerFromIndex(index) as FrameworkElement)?.StartBringIntoView(
            new BringIntoViewOptions { AnimationDesired = false });
    }

    // The row of a host that was just saved is shown by the reveal that the forms use. It looks after a layout pass and again a
    // few times, because WinUI scrolls for the caret of the box that has the focus a frame or two after the focus went there, and
    // that scroll takes the place of the one that brings the row into view: in a long list at large text the box is far above
    // the new row, and a single request left the view at the box. The reveal scrolls without animation and never moves the focus.
    // When the box and the row fit in the view together, it shows both.
    private void RevealNewHost(string entry)
    {
        destinationReveal ??= new ScrollReveal(this, SettingsScrollViewer);
        destinationReveal.Show(() => NewHostToReveal(entry));
    }

    private ScrollReveal.Target? NewHostToReveal(string entry)
    {
        if (Destinations is null || XamlRoot is null)
            return null;
        var index = Destinations.Items.ToList().FindIndex(item => item.Entry == entry);
        if (index < 0 || SandboxDestinationsList.ContainerFromIndex(index) is not FrameworkElement row)
            return null;
        // A person who moves the focus on has taken over, so the row is wanted while the focus stays where it was given back.
        var focus = FocusManager.GetFocusedElement(XamlRoot);
        return new ScrollReveal.Target(
            row, SandboxDestinationInput,
            () => row.IsLoaded && XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), focus));
    }

    // The dialog of a choice took the keyboard focus, and the buttons were off while its question was open, so WinUI could not
    // give the focus back and leaves it nowhere, also when the button that had it is gone now. It goes back to the button that
    // was pressed if that is still there (the notice's button for a review of the notice), then to the first preset action
    // that is left, then to the input for a destination.
    private void GiveFocusBackAfterAChoice(SandboxDestinationChange change)
    {
        // An action that has just appeared has not been measured yet, and a control that was not measured cannot take the focus.
        SandboxPresetsList.UpdateLayout();
        Control? pressed = null;
        Control? first = null;
        if (change.Kind == SandboxDestinationChangeKind.UpdateReviewed &&
            IsShownAndEnabled(SandboxPresetUpdateReviewButton, SandboxDestinationsCard))
            pressed = SandboxPresetUpdateReviewButton;
        foreach (var action in PresetActions())
        {
            first ??= action.Button;
            if (pressed is null && change.Kind == SandboxDestinationChangeKind.PresetChosen && action.Key == change.Key)
                pressed = action.Button;
        }
        foreach (var target in new Control?[] { pressed, first, SandboxDestinationInput })
            if (target is not null && target.Focus(FocusState.Programmatic))
                return;
    }

    // The dialog of an add took the keyboard focus, and the buttons were off while the host was saved or removed, so WinUI could
    // not give the focus back and leaves it nowhere. After a host was saved the focus goes to the box, which is empty now, so
    // that the next host can be typed. After an add that was not saved it goes back to the Add button that was pressed, and the
    // text is still in the box. After a removal the button that had the focus may be gone with its host: the view model names
    // the host whose Remove button takes the focus (the one that took its place, else the one before it), and when no host is
    // left the focus goes to the box.
    private void GiveFocusBackAfterAHostChange(SandboxDestinationChange change)
    {
        // A row that has just appeared has not been measured yet, and a control that was not measured cannot take the focus.
        SandboxDestinationsList.UpdateLayout();
        Control? remove = null;
        if (change.Kind == SandboxDestinationChangeKind.HostRemoved && Destinations is not null &&
            change.FocusEntry is { } entry)
        {
            var index = Destinations.Items.ToList().FindIndex(item => item.Entry == entry);
            if (index >= 0 && SandboxDestinationsList.ContainerFromIndex(index) is DependencyObject container &&
                FindButton(container) is { } button && IsShownAndEnabled(button, SandboxDestinationsCard))
                remove = button;
        }
        Control? add = change.Kind == SandboxDestinationChangeKind.HostAdded && !change.Committed &&
            IsShownAndEnabled(SandboxDestinationsAdd, SandboxDestinationsCard)
            ? SandboxDestinationsAdd
            : null;
        foreach (var target in new Control?[] { remove, add, SandboxDestinationInput })
            if (target is not null && target.Focus(FocusState.Programmatic))
                return;
    }

    // The preset actions that are shown and can be used, in the order of the list.
    private IEnumerable<(string Key, Button Button)> PresetActions()
    {
        if (Destinations is null)
            yield break;
        for (var index = 0; index < Destinations.Presets.Count; index++)
        {
            if (SandboxPresetsList.ContainerFromIndex(index) is DependencyObject container &&
                FindButton(container) is { } button && IsShownAndEnabled(button, SandboxDestinationsCard))
                yield return (Destinations.Presets[index].Key, button);
        }
    }

    private static Button? FindButton(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button)
                return button;
            if (FindButton(child) is { } found)
                return found;
        }
        return null;
    }

    // An element that is collapsed, or sits in a collapsed parent, or is turned off, cannot hold the focus.
    private static bool IsShownAndEnabled(DependencyObject element, DependencyObject boundary)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible } || current is Control { IsEnabled: false })
                return false;
            if (ReferenceEquals(current, boundary))
                return true;
        }
        return false;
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
