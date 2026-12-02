using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ContentDialogPresenter
{
    private static readonly ConditionalWeakTable<XamlRoot, PresentationState> states = new();
    private static readonly ConditionalWeakTable<XamlRoot, Func<CancellationToken, Task>> beforeShow = new();

    public static bool IsShowing(XamlRoot xamlRoot) =>
        states.TryGetValue(xamlRoot, out var state) && state.IsActive;

    public static void RegisterBeforeShow(
        XamlRoot xamlRoot, Func<CancellationToken, Task> callback) =>
        beforeShow.AddOrUpdate(xamlRoot, callback);

    public static void RegisterWindowLifecycle(XamlRoot xamlRoot, Func<bool> canInteract) =>
        states.GetValue(xamlRoot, static _ => new PresentationState()).RegisterWindowLifecycle(canInteract);

    public static async Task<bool> ShowOwnedAsync<T>(
        XamlRoot? xamlRoot, Func<T> create, Action<T>? prepare, CancellationToken cancellationToken)
        where T : ContentDialog, IAsyncDisposable
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (xamlRoot is null)
            return false;

        var state = states.GetValue(xamlRoot, static _ => new PresentationState());
        var gate = state.Gate;
        var shown = await gate.ShowOwnedAsync(create, async dialog =>
        {
            using var active = state.Begin(dialog);
            try
            {
                await BeforeShowAsync(xamlRoot, cancellationToken);
                DialogTheme.Apply(dialog, xamlRoot);
                cancellationToken.ThrowIfCancellationRequested();
                prepare?.Invoke(dialog);
                cancellationToken.ThrowIfCancellationRequested();
                using var registration = RegisterCancellation(active, xamlRoot, cancellationToken);
                if (active.CanShow(xamlRoot))
                    await dialog.ShowAsync();
            }
            finally
            {
                active.Complete();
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

    public static async Task<ContentDialogResult?> ShowAsync(ContentDialog dialog, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (dialog.XamlRoot is not { } xamlRoot)
            return null;

        var state = states.GetValue(xamlRoot, static _ => new PresentationState());
        var gate = state.Gate;
        if (!await gate.TryEnterAsync(cancellationToken))
            return null;

        using var active = state.Begin(dialog);
        try
        {
            await BeforeShowAsync(xamlRoot, cancellationToken);
            DialogTheme.Apply(dialog, xamlRoot);
            ApplyConfirmationButtonResources(dialog);
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = RegisterCancellation(active, xamlRoot, cancellationToken);
            if (!active.CanShow(xamlRoot))
                return ContentDialogResult.None;
            return await dialog.ShowAsync();
        }
        finally
        {
            gate.Exit();
            active.Complete();
        }
    }

    public static async Task HideActiveAndWaitAsync(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null || !states.TryGetValue(xamlRoot, out var state))
            return;
        await state.HideActiveAndWaitAsync(xamlRoot);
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
        if (dialog.DefaultButton != ContentDialogButton.Close ||
            string.IsNullOrWhiteSpace(dialog.PrimaryButtonText))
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
        ActivePresentation active, XamlRoot xamlRoot, CancellationToken cancellationToken) =>
        cancellationToken.Register(active.RequestHide, new DialogLifetime(xamlRoot));

    private sealed class PresentationState
    {
        private ActivePresentation? active;
        private Func<bool>? canInteract;

        public DialogGate Gate { get; } = new();

        public bool IsActive => Gate.IsActive || Volatile.Read(ref active) is not null;

        public void RegisterWindowLifecycle(Func<bool> callback) => canInteract = callback;

        public bool CanInteract => canInteract?.Invoke() != false;

        public ActivePresentation Begin(ContentDialog dialog)
        {
            var presentation = new ActivePresentation(dialog, this);
            if (Interlocked.CompareExchange(ref active, presentation, null) is not null)
                throw new InvalidOperationException("Only one ContentDialog can be active per XamlRoot.");
            return presentation;
        }

        public async Task HideActiveAndWaitAsync(XamlRoot xamlRoot)
        {
            var presentation = Volatile.Read(ref active);
            if (presentation is null)
                return;
            await presentation.HideAndWaitAsync(xamlRoot);
        }

        public void Clear(ActivePresentation presentation) =>
            Interlocked.CompareExchange(ref active, null, presentation);
    }

    private sealed class ActivePresentation : IDisposable
    {
        private readonly WeakReference<ContentDialog> dialog;
        private readonly PresentationState owner;
        private readonly TaskCompletionSource completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool hideRequested;
        private bool completed;

        public ActivePresentation(ContentDialog dialog, PresentationState owner)
        {
            this.dialog = new WeakReference<ContentDialog>(dialog);
            this.owner = owner;
        }

        public bool CanShow(XamlRoot xamlRoot)
        {
            if (IsHideRequested() || !owner.CanInteract)
                return false;
            return dialog.TryGetTarget(out var current) && current.XamlRoot == xamlRoot;
        }

        public async Task HideAndWaitAsync(XamlRoot xamlRoot)
        {
            RequestHide(new DialogLifetime(xamlRoot));
            await completion.Task;
        }

        public void RequestHide(object? state)
        {
            if (state is not DialogLifetime lifetime)
                return;

            lock (this)
            {
                if (completed)
                    return;
                hideRequested = true;
            }

            if (!dialog.TryGetTarget(out var current))
                return;
            current.DispatcherQueue.TryEnqueue(() =>
            {
                if (owner.CanInteract &&
                    IsAttached(current, lifetime.XamlRoot) &&
                    !completion.Task.IsCompleted)
                    current.Hide();
            });
        }

        public void Complete()
        {
            lock (this)
                completed = true;
            completion.TrySetResult();
        }

        public void Dispose() => owner.Clear(this);

        private bool IsHideRequested()
        {
            lock (this)
                return hideRequested;
        }

        private static bool IsAttached(ContentDialog dialog, XamlRoot xamlRoot) =>
            dialog.XamlRoot == xamlRoot &&
            xamlRoot.Content is FrameworkElement content &&
            content.XamlRoot == xamlRoot;
    }

    private sealed record DialogLifetime(XamlRoot XamlRoot);
}
