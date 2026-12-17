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

    public static bool IsShowing(XamlRoot xamlRoot) =>
        states.TryGetValue(xamlRoot, out var state) && state.IsActive;

    public static void RegisterBeforeShow(
        XamlRoot xamlRoot, Func<CancellationToken, Task> callback) =>
        beforeShow.AddOrUpdate(xamlRoot, callback);

    public static void RegisterWindowLifecycle(XamlRoot xamlRoot, Func<bool> canInteract) =>
        states.GetValue(xamlRoot, static _ => new DialogPresentationTracker()).RegisterWindowLifecycle(canInteract);

    public static async Task<bool> ShowOwnedAsync<T>(
        XamlRoot? xamlRoot, Func<T> create, Action<T>? prepare, CancellationToken cancellationToken)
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
                    action => dialog.DispatcherQueue.TryEnqueue(() => action()));
                await BeforeShowAsync(xamlRoot, cancellationToken);
                DialogTheme.Apply(dialog, xamlRoot);
                cancellationToken.ThrowIfCancellationRequested();
                prepare?.Invoke(dialog);
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(dialog.PrimaryButtonText))
                    ApplyConfirmationButtonResources(dialog);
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
        ShowAsyncCore(dialog, beforeShow: null, cancellationToken);

    public static Task<ContentDialogResult?> ShowAsync(
        ContentDialog dialog,
        Action beforeShow,
        CancellationToken cancellationToken = default) =>
        ShowAsyncCore(dialog, beforeShow, cancellationToken);

    private static async Task<ContentDialogResult?> ShowAsyncCore(
        ContentDialog dialog,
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

        DialogPresentationTracker.ActivePresentation? active = null;
        try
        {
            active = state.Begin(
                () => IsAttached(dialog, xamlRoot),
                dialog.Hide,
                action => dialog.DispatcherQueue.TryEnqueue(() => action()),
                closeConsent: IsCloseConsent(dialog));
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
        prepare?.Invoke(dialog);
        using var initialCloseFocus = InitialCloseFocus.Attach(dialog, cancellationToken);
        return await ShowAsync(dialog, cancellationToken) == ContentDialogResult.Primary;
    }

    private sealed class InitialCloseFocus : IDisposable
    {
        private ContentDialog? dialog;
        private readonly KeyEventHandler previewKeyDownHandler;
        private readonly PointerEventHandler pointerPressedHandler;
        private CancellationTokenRegistration cancellationRegistration;
        private bool opened;
        private bool closing;
        private bool closed;
        private bool userInteracted;
        private bool closeWasFocusedOnce;
        private int focusAssertions;
        private int canceled;
        private long openedAtTimestamp;

        public static InitialCloseFocus Attach(ContentDialog dialog, CancellationToken cancellationToken) =>
            new(dialog, cancellationToken);

        private InitialCloseFocus(ContentDialog dialog, CancellationToken cancellationToken)
        {
            this.dialog = dialog;
            previewKeyDownHandler = Dialog_PreviewKeyDown;
            pointerPressedHandler = Dialog_PointerPressed;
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
                Interlocked.Exchange(ref canceled, 1));
        }

        public void Dispose()
        {
            cancellationRegistration.Dispose();
            Detach();
        }

        private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            opened = true;
            openedAtTimestamp = Stopwatch.GetTimestamp();
            QueueAttempt();
        }

        private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            closing = true;
            Detach();
        }

        private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
        {
            closed = true;
            Detach();
        }

        private void Dialog_GotFocus(object sender, RoutedEventArgs args) => QueueAttempt();

        private void Dialog_LosingFocus(object sender, LosingFocusEventArgs args) => QueueAttempt();

        private void Dialog_LayoutUpdated(object? sender, object args) => QueueAttempt();

        private void Dialog_PreviewKeyDown(object sender, KeyRoutedEventArgs args) =>
            MarkUserInteraction();

        private void Dialog_PointerPressed(object sender, PointerRoutedEventArgs args) =>
            MarkUserInteraction();

        private void MarkUserInteraction()
        {
            userInteracted = true;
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
            if (focus == ConsentDialogFocus.Close)
                closeWasFocusedOnce = true;
            var elapsedSinceOpened = opened
                ? Stopwatch.GetElapsedTime(openedAtTimestamp)
                : TimeSpan.Zero;

            if (!ConsentDialogInitialFocusPolicy.ShouldMoveToClose(
                    opened, closing, closed, Volatile.Read(ref canceled) != 0,
                    userInteracted, focusAssertions, focus,
                    elapsedSinceOpened, closeWasFocusedOnce))
            {
                if (closing || closed || Volatile.Read(ref canceled) != 0 || userInteracted ||
                    opened && elapsedSinceOpened >
                        ConsentDialogInitialFocusPolicy.InitialFocusSettlingWindow &&
                    (focusAssertions != 0 || closeWasFocusedOnce) ||
                    focusAssertions >= ConsentDialogInitialFocusPolicy.MaximumFocusAssertions)
                    Detach();
                return;
            }

            if (FindCloseButton(current) is not { } closeButton)
                return;

            focusAssertions++;
            if (closeButton.Focus(FocusState.Programmatic))
                closeWasFocusedOnce = true;
            if (focusAssertions >= ConsentDialogInitialFocusPolicy.MaximumFocusAssertions)
                Detach();
        }

        private void Detach()
        {
            var current = Interlocked.Exchange(ref dialog, null);
            if (current is null)
                return;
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
