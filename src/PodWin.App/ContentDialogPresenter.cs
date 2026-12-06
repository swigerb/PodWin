using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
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
        return await ShowAsync(dialog, cancellationToken) == ContentDialogResult.Primary;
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
