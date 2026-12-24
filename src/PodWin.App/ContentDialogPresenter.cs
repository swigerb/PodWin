using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ContentDialogPresenter
{
    private static readonly TimeSpan hideTimeout = TimeSpan.FromSeconds(3);
    private static readonly ConditionalWeakTable<XamlRoot, DialogPresentationTracker> states = new();
    private static readonly ConditionalWeakTable<XamlRoot, Func<CancellationToken, Task>> beforeShow = new();

    // Whether a dialog is open now. The asker may already have left the window, and then there is none.
    public static bool IsShowing(XamlRoot? xamlRoot) =>
        xamlRoot is not null && states.TryGetValue(xamlRoot, out var state) && state.IsActive;

    // A voice that waits for a dialog asks this instead. A dialog that opens another one leaves a moment with none open, so
    // the voice speaks only after no dialog has been open for the pause that every status line waits.
    public static bool IsShowingOrJustClosed(XamlRoot? xamlRoot) =>
        xamlRoot is not null && states.TryGetValue(xamlRoot, out var state) &&
        state.IsActiveWithin(StatusLineAnnouncement.Pause);

    // The dialog on screen gives the result of what finished behind it, so what the page shows for it is said.
    public static bool IsGivingResult(XamlRoot? xamlRoot) =>
        xamlRoot is not null && states.TryGetValue(xamlRoot, out var state) && state.ActiveGivesResult;

    public static void RegisterBeforeShow(
        XamlRoot xamlRoot, Func<CancellationToken, Task> callback) =>
        beforeShow.AddOrUpdate(xamlRoot, callback);

    public static void RegisterWindowLifecycle(XamlRoot xamlRoot, Func<bool> canInteract) =>
        states.GetValue(xamlRoot, static _ => new DialogPresentationTracker()).RegisterWindowLifecycle(canInteract);

    public static async Task<bool> ShowOwnedAsync<T>(
        XamlRoot? xamlRoot, Func<T> create, Action<T>? prepare, CancellationToken cancellationToken,
        bool givesResult = false, ContentDialogPresentationKind kind = ContentDialogPresentationKind.Standard)
        where T : ContentDialog, IAsyncDisposable
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (xamlRoot is null)
            return false;

        var state = states.GetValue(xamlRoot, static _ => new DialogPresentationTracker());
        var gate = state.Gate;
        var shown = await gate.ShowOwnedAsync(create, async dialog =>
        {
            DialogPresentationTracker.ActivePresentation? active = null;
            try
            {
                active = state.Begin(
                    () => IsAttached(dialog, xamlRoot),
                    dialog.Hide,
                    action => dialog.DispatcherQueue.TryEnqueue(() => action()),
                    givesResult: givesResult);
                await BeforeShowAsync(xamlRoot, cancellationToken);
                DialogTheme.Apply(dialog, xamlRoot);
                cancellationToken.ThrowIfCancellationRequested();
                prepare?.Invoke(dialog);
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(dialog.PrimaryButtonText))
                    ApplyConfirmationButtonResources(dialog);
                // A dialog of a kind that holds the focus on Cancel has it there when it opens, however long WinUI takes to give its
                // first focus to the first control of the content. The dialog of Load archive has a scrolling area that takes it.
                using var initialCloseFocus = ContentDialogInitialCloseFocusAttachment.Attach(
                    kind,
                    dialog.DefaultButton == ContentDialogButton.Close,
                    () => InitialCloseFocus.Attach(dialog, cancellationToken));
                using var registration = RegisterCancellation(active, cancellationToken);
                if (active.CanShow)
                    await dialog.ShowAsync();
            }
            finally
            {
                active?.Dispose();
            }
        }, cancellationToken);
#if PODWIN_UI_SMOKE
        if (shown && !cancellationToken.IsCancellationRequested)
        {
            if (typeof(T) == typeof(ContainerDetailsDialog))
                NativeSmokeRuntime.Instance.RecordDetailsClosed();
            else if (typeof(T) == typeof(VolumeDetailsDialog))
                NativeSmokeRuntime.Instance.RecordVolumeDetailsClosed();
        }
#endif
        return shown;
    }

    public static Task<ContentDialogResult?> ShowAsync(
        ContentDialog dialog,
        CancellationToken cancellationToken = default) =>
        ShowAsyncCore(
            dialog,
            ContentDialogPresentationKind.Standard,
            beforeShow: null,
            cancellationToken);

    public static Task<ContentDialogResult?> ShowAsync(
        ContentDialog dialog,
        ContentDialogPresentationKind kind,
        CancellationToken cancellationToken = default) =>
        ShowAsyncCore(dialog, kind, beforeShow: null, cancellationToken);

    public static Task<ContentDialogResult?> ShowAsync(
        ContentDialog dialog,
        Action beforeShow,
        CancellationToken cancellationToken = default) =>
        ShowAsyncCore(
            dialog,
            ContentDialogPresentationKind.Standard,
            beforeShow,
            cancellationToken);

    private static async Task<ContentDialogResult?> ShowAsyncCore(
        ContentDialog dialog,
        ContentDialogPresentationKind kind,
        Action? beforeShow,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (dialog.XamlRoot is not { } xamlRoot)
            return null;

        var state = states.GetValue(xamlRoot, static _ => new DialogPresentationTracker());
        var gate = state.Gate;
        if (!await gate.TryEnterAsync(cancellationToken))
            return null;

        using var initialCloseFocus = ContentDialogInitialCloseFocusAttachment.Attach(
            kind,
            dialog.DefaultButton == ContentDialogButton.Close,
            () => InitialCloseFocus.Attach(dialog, cancellationToken));
        DialogPresentationTracker.ActivePresentation? active = null;
        try
        {
            active = state.Begin(
                () => IsAttached(dialog, xamlRoot),
                dialog.Hide,
                action => dialog.DispatcherQueue.TryEnqueue(() => action()),
                closeConsent: IsCloseConsent(dialog),
                givesResult: kind == ContentDialogPresentationKind.Result);
            await BeforeShowAsync(xamlRoot, cancellationToken);
            DialogTheme.Apply(dialog, xamlRoot);
            ApplyConfirmationButtonResources(dialog);
            cancellationToken.ThrowIfCancellationRequested();
            beforeShow?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = RegisterCancellation(active, cancellationToken);
            if (!active.CanShow)
                return ContentDialogResult.None;
            return await dialog.ShowAsync();
        }
        finally
        {
            active?.Dispose();
            gate.Exit();
        }
    }

    public static void Seal(XamlRoot? xamlRoot)
    {
        if (xamlRoot is not null)
            states.GetValue(xamlRoot, static _ => new DialogPresentationTracker()).Seal();
    }

    public static async Task HideActiveAndWaitAsync(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null || !states.TryGetValue(xamlRoot, out var state))
            return;
        await state.HideActiveAndWaitAsync(hideTimeout);
    }

    public static void Resume(XamlRoot? xamlRoot)
    {
        if (xamlRoot is not null && states.TryGetValue(xamlRoot, out var state))
            state.Resume();
    }

    public static async Task<bool> ConfirmAsync(XamlRoot? xamlRoot, ConsentContent content,
        CancellationToken cancellationToken, Action<ContentDialog>? prepare = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (xamlRoot is null)
            return false;

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = DialogTheme.Of(xamlRoot),
            // A TextBlock title wraps unbroken tokens at character boundaries; the default
            // string title presenter wraps only at word boundaries and clips long names.
            Title = content.Tone == ConsentTone.Caution
                ? new ConsentDialogTitle(content.Title)
                : new TextBlock { Text = content.Title, TextWrapping = TextWrapping.Wrap },
            Content = ConsentLayout.Build(content),
            PrimaryButtonText = content.PrimaryButton,
            CloseButtonText = content.CloseButton,
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetName(dialog, content.Title);
        // Closed never fires for a dialog that never opens, so this owner releases the description on every exit.
        using var description = ConsentDescription.Attach(dialog, content);
        prepare?.Invoke(dialog);
        // A text that must be read to its end keeps the primary button off until it was. Cancel is never touched.
        using var readToEnd = ConsentReadToEnd.AttachIfRequired(dialog, content);
        return await ShowAsync(
            dialog, ContentDialogPresentationKind.Consent, cancellationToken) ==
            ContentDialogResult.Primary;
    }

    // The tag is read with the dialog and with its primary button, as it is read with a button on a page.
    // ConsentConsequence decides what each says. WinUI creates the buttons when it applies the template, and a single walk
    // when the dialog opened left the Destroy consent of -AgentOperationConsent with its tag but without the description
    // on its primary button. So this asks for the button again after every layout pass until the dialog closes, and it
    // writes only when the description differs. LayoutUpdated reaches every layout pass in the process, and a dialog that
    // never opens never raises Closed, so the owner disposes this on every exit or it keeps describing that dialog.
    private sealed class ConsentDescription : IDisposable
    {
        private readonly ContentDialog dialog;
        private readonly ConsentContent content;
        private int unsubscribed;
#if PODWIN_UI_SMOKE
        private int writes;
#endif

        public static ConsentDescription? Attach(ContentDialog dialog, ConsentContent content)
        {
            if (!ConsentConsequence.ShowsLine(content))
                return null;
            AutomationProperties.SetHelpText(dialog, ConsentConsequence.DialogDescription(content));
            return new ConsentDescription(dialog, content);
        }

        private ConsentDescription(ContentDialog dialog, ConsentContent content)
        {
            this.dialog = dialog;
            this.content = content;
            dialog.Opened += Dialog_Opened;
            dialog.LayoutUpdated += Dialog_LayoutUpdated;
            dialog.Closed += Dialog_Closed;
        }

        public void Dispose() => Unsubscribe();

        private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args) => Describe();

        private void Dialog_LayoutUpdated(object? sender, object args) => Describe();

        private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args) => Unsubscribe();

        // Closed and Dispose both end it, in either order, and the second finds nothing left to remove.
        private void Unsubscribe()
        {
            if (Interlocked.Exchange(ref unsubscribed, 1) != 0)
                return;
            dialog.Opened -= Dialog_Opened;
            dialog.LayoutUpdated -= Dialog_LayoutUpdated;
            dialog.Closed -= Dialog_Closed;
        }

        private void Describe() => ConsentConsequence.DescribePrimaryButton(
            content,
            name => FindButton(dialog, dialog.Content as DependencyObject, name),
            button => AutomationProperties.GetHelpText(button),
            (button, text) =>
            {
                AutomationProperties.SetHelpText(button, text);
#if PODWIN_UI_SMOKE
                // The scenarios read this to tell a description that the app never wrote from one that UI Automation
                // does not show; each new write on a button of this dialog raises the count.
                AutomationProperties.SetItemStatus(button, FormattableString.Invariant($"ConsentDescribed={++writes}"));
#endif
            });

        private static Button? FindButton(DependencyObject parent, DependencyObject? content, string name)
        {
            if (ReferenceEquals(parent, content))
                return null;
            if (parent is Button button &&
                (button.Name == name || AutomationProperties.GetAutomationId(button) == name))
                return button;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
                if (FindButton(VisualTreeHelper.GetChild(parent, index), content, name) is { } match)
                    return match;
            return null;
        }
    }

    private sealed class InitialCloseFocus : IDisposable
    {
        private ContentDialog? dialog;
        private readonly KeyEventHandler previewKeyDownHandler;
        private readonly PointerEventHandler pointerPressedHandler;
        private readonly ConsentDialogInitialFocusTracker focusTracker;
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer expiryTimer;
        private CancellationTokenRegistration cancellationRegistration;
        private long openedAtTimestamp;

        public static InitialCloseFocus Attach(ContentDialog dialog, CancellationToken cancellationToken) =>
            new(dialog, cancellationToken);

        private InitialCloseFocus(ContentDialog dialog, CancellationToken cancellationToken)
        {
            this.dialog = dialog;
            previewKeyDownHandler = Dialog_PreviewKeyDown;
            pointerPressedHandler = Dialog_PointerPressed;
            focusTracker = new(() => Stopwatch.GetElapsedTime(openedAtTimestamp));
            expiryTimer = dialog.DispatcherQueue.CreateTimer();
            expiryTimer.Interval =
                ConsentDialogInitialFocusPolicy.AbsoluteFocusExpiry;
            expiryTimer.IsRepeating = false;
            expiryTimer.Tick += ExpiryTimer_Tick;
            dialog.Opened += Dialog_Opened;
            dialog.Closing += Dialog_Closing;
            dialog.Closed += Dialog_Closed;
            dialog.GotFocus += Dialog_GotFocus;
            dialog.LosingFocus += Dialog_LosingFocus;
            dialog.LayoutUpdated += Dialog_LayoutUpdated;
            dialog.AddHandler(UIElement.PreviewKeyDownEvent,
                previewKeyDownHandler, handledEventsToo: true);
            dialog.AddHandler(UIElement.PointerPressedEvent,
                pointerPressedHandler, handledEventsToo: true);
            cancellationRegistration = cancellationToken.Register(() =>
                focusTracker.Canceled());
        }

        public void Dispose()
        {
            cancellationRegistration.Dispose();
            Detach();
        }

        private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            openedAtTimestamp = Stopwatch.GetTimestamp();
            focusTracker.Opened();
            QueueAttempt();
        }

        private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            focusTracker.Closing();
            Detach();
        }

        private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
        {
            focusTracker.Closed();
            Detach();
        }

        private void Dialog_GotFocus(object sender, RoutedEventArgs args) => QueueAttempt();

        private void Dialog_LosingFocus(object sender, LosingFocusEventArgs args) => QueueAttempt();

        private void Dialog_LayoutUpdated(object? sender, object args) => QueueAttempt();

        private void Dialog_PreviewKeyDown(object sender, KeyRoutedEventArgs args) =>
            MarkUserInteraction();

        private void Dialog_PointerPressed(object sender, PointerRoutedEventArgs args) =>
            MarkUserInteraction();

        private void ExpiryTimer_Tick(
            Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
        {
            focusTracker.Expire();
            Detach();
        }

        private void MarkUserInteraction()
        {
            focusTracker.UserInteracted();
            Detach();
        }

        private void QueueAttempt() =>
            dialog?.DispatcherQueue.TryEnqueue(Attempt);

        private void Attempt()
        {
            var current = dialog;
            if (current is null)
                return;

            var focus = ClassifyFocus(current);
            var closeButton = FindCloseButton(current);
            var action = focusTracker.Advance(focus, closeButton is not null);
            StartExpiryTimerIfNeeded();
            switch (action)
            {
                case ConsentDialogInitialFocusAction.Detach:
                    Detach();
                    return;
                case ConsentDialogInitialFocusAction.Wait:
                    return;
                case ConsentDialogInitialFocusAction.FocusClose:
                    if (closeButton is not null)
                    {
                        bool detach = focusTracker.CompleteFocusAttempt(
                            closeButton.Focus(FocusState.Programmatic));
                        StartExpiryTimerIfNeeded();
                        if (detach)
                            Detach();
                    }
                    return;
            }
        }

        private void StartExpiryTimerIfNeeded()
        {
            if (focusTracker.TryStartExpiryTimer())
                expiryTimer.Start();
        }

        private void Detach()
        {
            var current = Interlocked.Exchange(ref dialog, null);
            if (current is null)
                return;
            expiryTimer.Stop();
            expiryTimer.Tick -= ExpiryTimer_Tick;
            current.Opened -= Dialog_Opened;
            current.Closing -= Dialog_Closing;
            current.Closed -= Dialog_Closed;
            current.GotFocus -= Dialog_GotFocus;
            current.LosingFocus -= Dialog_LosingFocus;
            current.LayoutUpdated -= Dialog_LayoutUpdated;
            current.RemoveHandler(UIElement.PreviewKeyDownEvent,
                previewKeyDownHandler);
            current.RemoveHandler(UIElement.PointerPressedEvent,
                pointerPressedHandler);
        }

        private static ConsentDialogFocus ClassifyFocus(ContentDialog dialog)
        {
            if (IsControlOpen(dialog))
                return ConsentDialogFocus.OpenControl;
            var focused = FocusManager.GetFocusedElement(dialog.XamlRoot) as DependencyObject;
            if (focused is null)
                return ConsentDialogFocus.None;
            if (ReferenceEquals(focused, dialog))
                return ConsentDialogFocus.Dialog;
            if (FindCloseButton(dialog) is { } close && ReferenceEquals(focused, close))
                return ConsentDialogFocus.Close;
            if (dialog.Content is DependencyObject content &&
                IsDescendantOrSelf(focused, content))
                return ConsentDialogFocus.Content;
            // A footer button focused after Close is an intentional AT or programmatic move.
            if (IsDescendantOrSelf(focused, dialog))
                return ConsentDialogFocus.Footer;
            return ConsentDialogFocus.Elsewhere;
        }

        // The dialog never opens a list when it starts, so a list that is open in its content was opened by a person. A key or
        // the pointer is what the dialog sees of that. UI Automation's Expand, which Voice Access, a screen reader or a test
        // calls, sends neither, and the focus that the list then takes is not a stray move: pulling it back to Close would
        // close the list. A list is open when its combo box says so, or when a popup that belongs to the content is open.
        private static bool IsControlOpen(ContentDialog dialog)
        {
            if (dialog.Content is not DependencyObject content || dialog.XamlRoot is null)
                return false;
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot))
                if (IsDescendantOrSelf(popup, content))
                    return true;
            return HasOpenDropDown(content);
        }

        private static bool HasOpenDropDown(DependencyObject parent)
        {
            if (parent is ComboBox { IsDropDownOpen: true })
                return true;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
                if (HasOpenDropDown(VisualTreeHelper.GetChild(parent, index)))
                    return true;
            return false;
        }

        private static bool IsDescendantOrSelf(DependencyObject element, DependencyObject ancestor)
        {
            for (DependencyObject? current = element; current is not null;
                 current = VisualTreeHelper.GetParent(current))
                if (ReferenceEquals(current, ancestor))
                    return true;
            return false;
        }

        private static Button? FindCloseButton(ContentDialog dialog) =>
            FindCloseButton(dialog, dialog.Content as DependencyObject);

        private static Button? FindCloseButton(DependencyObject parent, DependencyObject? content)
        {
            var closeButtonName = string.Concat(
                nameof(ContentDialogButton.Close), nameof(Button));
            if (ReferenceEquals(parent, content))
                return null;
            if (parent is Button button &&
                (button.Name == closeButtonName ||
                 AutomationProperties.GetAutomationId(button) == closeButtonName))
                return button;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
                if (FindCloseButton(VisualTreeHelper.GetChild(parent, index), content) is { } match)
                    return match;
            return null;
        }
    }

    private static void ApplyConfirmationButtonResources(ContentDialog dialog)
    {
        if (dialog.DefaultButton != ContentDialogButton.Close)
            return;

        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("ms-appx:///Styles/ConsentDialogResources.xaml")
        });
    }

    private static async Task BeforeShowAsync(XamlRoot xamlRoot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (beforeShow.TryGetValue(xamlRoot, out var callback))
        {
            await callback(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static CancellationTokenRegistration RegisterCancellation(
        DialogPresentationTracker.ActivePresentation active, CancellationToken cancellationToken) =>
        cancellationToken.Register(active.RequestHide);

    private static bool IsAttached(ContentDialog dialog, XamlRoot xamlRoot) =>
        dialog.XamlRoot == xamlRoot &&
        xamlRoot.Content is FrameworkElement content &&
        content.XamlRoot == xamlRoot;

    private static bool IsCloseConsent(ContentDialog dialog) =>
        AutomationProperties.GetAutomationId(dialog) == nameof(IWindowCloseHost.ConfirmExitAsync);
}
