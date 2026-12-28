using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;
using Windows.Foundation;

namespace PodWin.App.Controls;

/// <summary>
/// Shows one result: what an operation did, whether the list was read again, and that read when it's still needed.
/// </summary>
public sealed partial class OutcomeBar : UserControl
{
    public static readonly DependencyProperty CanReadProperty = DependencyProperty.Register(
        nameof(CanRead), typeof(bool), typeof(OutcomeBar),
        new PropertyMetadata(false, static (sender, _) => ((OutcomeBar)sender).ApplyRefreshState()));

    private OutcomeBannerViewModel? outcome;
    private ShownOutcome? shown;
    private bool wrapsLongWords;

    // A result opens while the page around it still changes: panels close, the viewport gets its cap and focus returns.
    // So the scroll that shows the result is checked again for a moment, and for as long as the layout still changes on a
    // PC that lays it out late (RevealWindow). It ends at once when the person takes over: a key or a click in the page, or
    // the wheel in the viewer. Tab from the navigation pane, an access key and a click put the focus into the viewer
    // without a key that the viewer sees, and WinUI scrolls the element that gets the focus into view, which the bar
    // must not scroll away again, so the bar listens at the root of the window. What comes from outside the page may take the
    // person to another page, so it only pauses the reveal and the bar keeps what it owes. A pan or an assistive technology
    // that scrolls leaves only a view that moved. Focus that assistive technology moves through UI Automation is
    // programmatic, like the app's own Focus() calls, and raises no key or click, so nothing tells the two apart and it keeps
    // the reveal until the window runs out. A page that changes the room of its result later (ReframesResult) gets the result
    // shown again when that happens and when the page is back, until the person takes over, and it keeps listening for the
    // person for as long as the result is open: the one who scrolls away after the window ran out is not pulled back.
    private static readonly TimeSpan revealInterval = TimeSpan.FromMilliseconds(50);
    // WinUI removes a routed handler by the COM object that it was given, and every new delegate is a new COM object.
    // So the delegates that were added are the ones that are removed.
    private readonly PointerEventHandler revealPointerInput;
    private readonly KeyEventHandler revealKeyInput;
    private DispatcherQueueTimer? revealTimer;
    private RevealWindow? revealWindow;
    private ScrollViewer? revealViewer;
    private UIElement? revealRoot;
    // What the page was last told that the result needs (MeasureSpace, or the ResultChanged that the reveal raised).
    private ResultSpace? reportedSpace;
    private RevealLook? revealLook;
    private int revealGeneration;
    // A result is owed its reveal until it was shown for good. The bar of a cached page can get a result while the page is
    // away, or leave before the window ran out, and shows the result when it is back.
    private readonly PendingReveal pendingReveal = new();

    // What the bar saw and asked for at its last look, so that the next look can tell who moved the view.
    private readonly record struct RevealLook(
        double Offset, double? Requested, double Extent, double Viewport, object? Focus);

    public OutcomeBar()
    {
        revealPointerInput = RevealInput;
        revealKeyInput = RevealInput;
        InitializeComponent();
        RefreshFocusReturn.Attach(RefreshButton);
        // InfoBar announces that it opened only if its automation peer exists. It gets one when it has loaded, so a result
        // that the bar opens with while its page is built is not read again, and a result that opens later is.
        InfoBarVoice.Prepare(Bar);
        Bar.Loaded += (_, _) => WrapLongWords();
        // A bar that left the tree has nothing left to check while it is away, but it keeps what it owes. Unloaded can
        // also arrive late, after the bar was loaded again, so it counts only while the bar is out of the tree.
        Unloaded += (_, _) =>
        {
            if (!IsLoaded)
                StopReveal();
        };
        // Back in the tree, the bar tells its page that it can be measured and shows a result that it owes. Loaded may not
        // come before the window is gone either.
        Loaded += (_, _) => AppShutdown.Run(this, Resume);
    }

    /// <summary>Raised by <b>Refresh inventory</b>. The page reads its list. It must never repeat the operation.</summary>
    public event EventHandler? RefreshRequested;

    /// <summary>
    /// Raised after the bar opened, closed or showed another result, once the page has had its layout pass. A bar that
    /// closes is collapsed, and a collapsed element is not laid out, so it raises no SizeChanged. A page that shares its
    /// room with the result learns from this that the room it gave has to change.
    /// </summary>
    public event EventHandler? ResultChanged;

    public OutcomeBannerViewModel? Outcome
    {
        get => outcome;
        set
        {
            if (ReferenceEquals(outcome, value))
                return;
            if (outcome is not null)
            {
                outcome.PropertyChanged -= Outcome_PropertyChanged;
                outcome.OpenResultChanged -= Outcome_OpenResultChanged;
            }
            outcome = value;
            if (outcome is not null)
            {
                outcome.PropertyChanged += Outcome_PropertyChanged;
                outcome.OpenResultChanged += Outcome_OpenResultChanged;
            }
            Apply();
        }
    }

    /// <summary>The page can read its list right now.</summary>
    public bool CanRead
    {
        get => (bool)GetValue(CanReadProperty);
        set => SetValue(CanReadProperty, value);
    }

    /// <summary>The automation ID of the banner. The button's ID adds "Refresh".</summary>
    public string OutcomeId
    {
        get => AutomationProperties.GetAutomationId(Bar);
        set
        {
            AutomationProperties.SetAutomationId(Bar, value);
            AutomationProperties.SetAutomationId(RefreshButton, value + "Refresh");
        }
    }

    public bool IsClosable
    {
        get => Bar.IsClosable;
        set => Bar.IsClosable = value;
    }

    /// <summary>False when the owner already shows the title, such as a dialog.</summary>
    public bool ShowsTitle { get; set; } = true;

    /// <summary>
    /// The toolbar that holds the buttons that made the result (<see cref="RevealButtons"/>). They are shown with the
    /// result when both fit in the scroll viewer. When they don't, the result comes first.
    /// </summary>
    public WrapRow? RevealWith { get; set; }

    /// <summary>
    /// The buttons of <see cref="RevealWith"/> that start the operations whose results this bar shows. The toolbar wraps
    /// with its width, so the line that holds them is not always its last one: the result is shown with the first line
    /// that holds one of them. Where none of them is shown, the last line stands for them.
    /// </summary>
    public IReadOnlyCollection<UIElement> RevealButtons { get; set; } = [];

    /// <summary>
    /// The page changes the room of its result after the reveal ran out, as the Images page does with the cap of its
    /// controls, and the Volumes page when the window shrinks. The bar then brings the result into view again when the page
    /// says that its room changed (<see cref="Reframe"/>) and when the page is back, for as long as the person has not
    /// taken over.
    /// </summary>
    public bool ReframesResult { get; set; }

    /// <summary>
    /// The room of the result changed: the page gave its viewport another cap, or its toolbar wrapped differently. A
    /// reveal that ran out looked at the layout before, so the result is brought into view again, unless the person took
    /// over or a key or click from outside the page holds it back. A reveal that still runs looks again by itself.
    /// </summary>
    public void Reframe()
    {
        if (ReframesResult && revealWindow is null && IsLoaded && pendingReveal.CanReframe(Bar.IsOpen, AppShutdown.HasBegun))
            StartReveal();
    }

    /// <summary>
    /// What the open result needs in its scroll viewer, with the buttons that made it and alone. Null while the
    /// result is closed or not laid out. What it says is what the page is taken to know: while the result is shown, the
    /// bar raises <see cref="ResultChanged"/> again when the space that it needs is no longer this.
    /// </summary>
    public ResultSpace? MeasureSpace()
    {
        if (!IsLoaded || Visibility != Visibility.Visible || !Bar.IsOpen || Bar.ActualHeight <= 0 ||
            FindViewer() is not { Content: UIElement content })
            return reportedSpace = null;
        return reportedSpace = SpaceOf(Bar.TransformToVisual(content).TransformPoint(default).Y, ButtonsTop(content));
    }

    // The room from the buttons that made the result to its bottom, and the result alone.
    private ResultSpace SpaceOf(double top, double? buttons) =>
        new(top + Bar.ActualHeight - Math.Min(top, buttons ?? top), Bar.ActualHeight);

    /// <summary>
    /// For a page whose list closed with the focused row. Focus would land on the search box above and scroll this
    /// result out of view, and its button is the only next step. Focus moves only while <paramref name="isStillWanted"/>
    /// says that the person hasn't chosen another place since the operation began. It runs when focus would move, as late
    /// work: nothing happens if the window is closing.
    /// </summary>
    public void FocusRefresh(Func<bool> isStillWanted) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        AppShutdown.Run(this, () =>
        {
            if (isStillWanted() && RefreshButton is { Visibility: Visibility.Visible, IsEnabled: true })
                RefreshButton.Focus(FocusState.Programmatic);
        });
    });

    private void Outcome_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OutcomeBannerViewModel.Current))
            Apply();
        else if (e.PropertyName == nameof(OutcomeBannerViewModel.CanReadSession))
            ApplyRefreshState();
    }

    private void Apply()
    {
        // The window is closing for good. Nothing it shows matters, and a result that arrives now would touch a closed tree.
        if (AppShutdown.HasBegun)
            return;
        if (outcome?.Current is not { } current)
        {
            var wasShown = shown is not null;
            shown = null;
            EndReveal();
            reportedSpace = null;
            Bar.IsOpen = false;
            Visibility = Visibility.Collapsed;
            if (wasShown)
                RaiseResultChanged();
            return;
        }
        var next = ShownOutcome.Of(current, ShowsTitle);
        var isNewResult = OutcomeReveal.IsNewResult(shown, next);
        shown = next;
        // InfoBar reads its title and message aloud when it opens, so they must be set first.
        Bar.Severity = current.Severity switch
        {
            OutcomeSeverity.Success => InfoBarSeverity.Success,
            OutcomeSeverity.Warning => InfoBarSeverity.Warning,
            OutcomeSeverity.Error => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational
        };
        Bar.Title = next.Title;
        Bar.Message = current.Message;
        RefreshButton.Visibility = current.OffersRefresh ? Visibility.Visible : Visibility.Collapsed;
        ApplyRefreshState();
        Visibility = Visibility.Visible;
        WrapLongWords();
        if (Bar.IsOpen)
        {
            // The open result became another one. That can be long after it opened: pressing Refresh inventory ends the
            // window that follows an opening, and the result that it brings has another height, and no button, and
            // focus goes back to the toolbar. So it is brought into view again, whenever it happens.
            if (isNewResult)
            {
                StartReveal();
                RaiseResultChanged();
            }
            return;
        }
        Bar.IsOpen = true;
        StartReveal();
        RaiseResultChanged();
    }

    private void RaiseResultChanged() =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            AppShutdown.Run(this, () => ResultChanged?.Invoke(this, EventArgs.Empty)));

    private void ApplyRefreshState()
    {
        if (!AppShutdown.HasBegun)
            RefreshButton.IsEnabled = CanRead && outcome?.CanReadSession == true;
    }

    // The result is the only next step, so it is shown whole when it fits. When it doesn't, it starts at the top of the
    // viewport. The scroll doesn't animate: an animation heads for the offset that was right when it began, and the next
    // scroll replaces it. Focus stays where it is. A bar that is away from the window can't show anything: it owes the
    // result, and starts when it loads.
    private void StartReveal()
    {
        StopReveal();
        if (AppShutdown.HasBegun)
            return;
        pendingReveal.Owe();
        if (!IsLoaded)
            return;
        var generation = revealGeneration;
        revealWindow = new();
        revealTimer = DispatcherQueue.CreateTimer();
        revealTimer.Interval = revealInterval;
        revealTimer.Tick += RevealTimer_Tick;
        revealTimer.Start();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Tick(() =>
        {
            if (generation == revealGeneration)
                RevealOnce(settleLayout: true);
        }, StopReveal));
    }

    // Ends the checks and keeps what the bar owes: the bar left the window, or a new window starts. A page that changes the room
    // of its result keeps listening for the person while the result is open (KeepsWatching): the person who scrolls away after
    // the window ran out must not be pulled back by the next change of room.
    private void StopReveal()
    {
        revealGeneration++;
        if (revealTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= RevealTimer_Tick;
        }
        revealTimer = null;
        revealWindow = null;
        revealLook = null;
        if (!KeepsWatching)
            UnwatchInput();
    }

    // A window that is closing is asked nothing: its elements may be gone, and this runs as the stop of a late tick.
    private bool KeepsWatching =>
        !AppShutdown.HasBegun && pendingReveal.KeepsWatching(ReframesResult, Bar.IsOpen, IsLoaded);

    // Over for good: the result went. Nothing is left to show when the bar is back, and nobody is listened to.
    private void EndReveal()
    {
        StopReveal();
        pendingReveal.Pay();
        UnwatchInput();
    }

    // The person scrolled, clicked or typed in the page, or the view moved by itself: it is theirs now. Nothing shows the
    // result again, not a new room and not the page's return, until another result opens, and nobody is listened to.
    private void TakeOver()
    {
        pendingReveal.TakeOver();
        StopReveal();
    }

    // The bar is back in the window. A page that comes back lays itself out before its bar has loaded, and a bar that has
    // not loaded answers no measure, so the page measured no result and took back the room that it had given it. The page
    // measures again now, before the reveal looks at the viewport.
    private void Resume()
    {
        if (shown is not null)
            RaiseResultChanged();
        ResumeReveal();
    }

    // A result that came while the bar was away, and one whose window it left before the window ran out, was never shown
    // whole. One that was shown, or that the person took over, is not shown again, except by a page that changes the room of
    // its result: the viewer of a cached page can be back at its start, and the result cut off at the cap that the page gave it.
    private void ResumeReveal()
    {
        if (pendingReveal.StartsOnReturn(Bar.IsOpen, AppShutdown.HasBegun))
        {
            StartReveal();
            return;
        }
        pendingReveal.Return();
        Reframe();
    }

    // A tick of the window that is closing ends the reveal and touches nothing: Unloaded may not come before the window
    // is gone. A tick of a bar that is out of the tree still ends the window on time, but pays nothing: only a window
    // that ran out with the bar on screen showed the result. Each tick looks first, so that a PC that was busy for longer
    // than the minimum still gets its last look at what the layout became before the window is asked.
    private void RevealTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        AppShutdown.Tick(() =>
        {
            if (revealWindow is null)
            {
                StopReveal();
                return;
            }
            if (!Bar.IsOpen)
            {
                EndReveal();
                return;
            }
            RevealOnce(settleLayout: false);
            // The look may have ended the reveal: the person took over.
            if (revealWindow?.IsOver() == true)
            {
                StopReveal();
                pendingReveal.WindowRanOut(IsLoaded);
            }
        }, StopReveal);
    }

    // Looks at the view and corrects it, and tells the window what the layout looked like.
    private void RevealOnce(bool settleLayout)
    {
        if (!IsLoaded || XamlRoot is null || !Bar.IsOpen || FindViewer() is not { } viewer)
            return;
        WatchInput(viewer);
        if (settleLayout)
            UpdateLayout();
        if (viewer.Content is not UIElement content || Bar.ActualHeight <= 0)
            return;
        var focus = FocusManager.GetFocusedElement(XamlRoot);
        // The page's own changes move the view too: a content that grows or shrinks, a viewport that gets its cap and
        // focus that scrolls into view. WinUI does that when its layout next runs, so also for a moment after the window
        // began and after a look that found the focus elsewhere (RevealWindow.FocusSettle). Only a view that moved without
        // any of them was moved by the person.
        if (revealLook is { } previous && !ReferenceEquals(focus, previous.Focus))
            revealWindow?.FocusMoved();
        if (revealLook is { } look && ScrollRevealGuard.IsForeignScroll(
                viewer.VerticalOffset, look.Offset, look.Requested,
                pageChanged: Math.Abs(viewer.ExtentHeight - look.Extent) >= 0.5 ||
                    Math.Abs(viewer.ViewportHeight - look.Viewport) >= 0.5,
                focusMoved: revealWindow?.FocusScrollMayStillCome() == true))
        {
            TakeOver();
            return;
        }
        var top = Bar.TransformToVisual(content).TransformPoint(default).Y;
        var buttons = ButtonsTop(content);
        // The page gave the controls the room that the result needed when it measured it. A layout that was not final then,
        // or a toolbar that grew since, leaves the result cut off at a cap that is too small, and nothing but this look sees
        // it: the result did not change size. So the page is told whenever what the result needs is not what it was told.
        var space = SpaceOf(top, buttons);
        if (ResultChanged is not null && ImagesVerticalBudget.SpaceChanged(reportedSpace, space))
        {
            reportedSpace = space;
            RaiseResultChanged();
        }
        var offset = ScrollRevealOffset.CalculateWhole(
            top, top + Bar.ActualHeight, viewer.VerticalOffset, viewer.ViewportHeight, viewer.ScrollableHeight, buttons);
        if (offset is { } requested)
            viewer.ChangeView(null, requested, null, disableAnimation: true);
        revealLook = new(viewer.VerticalOffset, offset, viewer.ExtentHeight, viewer.ViewportHeight, focus);
        revealWindow?.Saw(
            new(viewer.ExtentHeight, viewer.ViewportHeight, top, Bar.ActualHeight, buttons), scrolled: offset is not null);
    }

    // Where the toolbar line with the buttons that made the result starts, in the content of the viewer.
    private double? ButtonsTop(UIElement content) =>
        RevealWith is { IsLoaded: true, Visibility: Visibility.Visible } toolbar &&
        (toolbar.FirstLineTopOf(RevealButtons) ?? toolbar.LastLineTop) is { } line
            ? toolbar.TransformToVisual(content).TransformPoint(new Point(0, line)).Y
            : null;

    private ScrollViewer? FindViewer()
    {
        for (var node = VisualTreeHelper.GetParent(this); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer viewer)
                return viewer;
        return null;
    }

    // Whoever scrolls or types in the viewer has taken over, so the bar stops helping. So does whoever presses a key or a
    // pointer anywhere in the window: the root hears them all, also the ones that a control handled (handledEventsToo), the
    // way a page counts the input of the person (NetworksPage). A dialog is a popup, outside the root, and has its own viewer.
    // Input from outside the page, such as the navigation pane, may take the person to another page, where the result is
    // still owed when they are back. It only pauses the reveal then, and the input of the page itself ends it for good.
    private void WatchInput(ScrollViewer viewer)
    {
        if (ReferenceEquals(revealViewer, viewer))
            return;
        UnwatchInput();
        revealViewer = viewer;
        viewer.AddHandler(PointerPressedEvent, revealPointerInput, true);
        viewer.AddHandler(PointerWheelChangedEvent, revealPointerInput, true);
        viewer.AddHandler(KeyDownEvent, revealKeyInput, true);
        if (XamlRoot?.Content is { } root)
        {
            revealRoot = root;
            root.AddHandler(PointerPressedEvent, revealPointerInput, true);
            root.AddHandler(KeyDownEvent, revealKeyInput, true);
        }
    }

    private void UnwatchInput()
    {
        var viewer = revealViewer;
        var root = revealRoot;
        revealViewer = null;
        revealRoot = null;
        // The window that closes takes its handlers with it, and its elements answer nothing.
        if (AppShutdown.HasBegun)
            return;
        if (viewer is not null)
        {
            viewer.RemoveHandler(PointerPressedEvent, revealPointerInput);
            viewer.RemoveHandler(PointerWheelChangedEvent, revealPointerInput);
            viewer.RemoveHandler(KeyDownEvent, revealKeyInput);
        }
        if (root is not null)
        {
            root.RemoveHandler(PointerPressedEvent, revealPointerInput);
            root.RemoveHandler(KeyDownEvent, revealKeyInput);
        }
    }

    private void RevealInput(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && PageScope() is { } scope && VisualTree.IsWithin(source, scope))
            TakeOver();
        else
        {
            StopReveal();
            pendingReveal.Pause();
        }
    }

    // The page that holds the bar. A bar that is not on a page, such as the bar of a dialog, has its viewer.
    private DependencyObject? PageScope()
    {
        for (var node = VisualTreeHelper.GetParent(this); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is Page page)
                return page;
        return revealViewer;
    }

    // InfoBar breaks its title and message only between words, so a container ID or a long image reference is cut off at
    // the edge. Both let a word that doesn't fit wrap anywhere. The text parts exist once the template is applied.
    private void WrapLongWords()
    {
        if (wrapsLongWords)
            return;
        Bar.ApplyTemplate();
        var wrapped = 0;
        foreach (var text in TextBlocks(Bar).Where(text => text.Name is "Title" or "Message"))
        {
            text.TextWrapping = TextWrapping.Wrap;
            wrapped++;
        }
        wrapsLongWords = wrapped == 2;
    }

    private static IEnumerable<TextBlock> TextBlocks(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is TextBlock text)
                yield return text;
            foreach (var descendant in TextBlocks(child))
                yield return descendant;
        }
    }

    private void Outcome_OpenResultChanged(object? sender, EventArgs e)
    {
        if (outcome?.Current is { } current)
            InfoBarVoice.SayChange(Bar, current.Title, current.Message, InfoBarVoice.OperationOutcome);
    }

    // Outcome changes close the bar too. Only the close button is the user's own choice.
    private void Bar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
            outcome?.Dismiss();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);
}
