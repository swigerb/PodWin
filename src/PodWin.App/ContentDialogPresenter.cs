using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ContentDialogPresenter
{
    private static readonly ConditionalWeakTable<XamlRoot, DialogGate> gates = new();
    private static readonly ConditionalWeakTable<XamlRoot, Func<CancellationToken, Task>> beforeShow = new();

    public static bool IsShowing(XamlRoot xamlRoot) =>
        gates.TryGetValue(xamlRoot, out var gate) && gate.IsActive;

    public static void RegisterBeforeShow(
        XamlRoot xamlRoot, Func<CancellationToken, Task> callback) =>
        beforeShow.AddOrUpdate(xamlRoot, callback);

    public static async Task<bool> ShowOwnedAsync<T>(
        XamlRoot? xamlRoot, Func<T> create, Action<T>? prepare, CancellationToken cancellationToken)
        where T : ContentDialog, IAsyncDisposable
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (xamlRoot is null)
            return false;

        var gate = gates.GetValue(xamlRoot, static _ => new DialogGate());
        var shown = await gate.ShowOwnedAsync(create, async dialog =>
        {
            await BeforeShowAsync(xamlRoot, cancellationToken);
            DialogTheme.Apply(dialog, xamlRoot);
            using var registration = cancellationToken.Register(() =>
                dialog.DispatcherQueue.TryEnqueue(dialog.Hide));
            cancellationToken.ThrowIfCancellationRequested();
            prepare?.Invoke(dialog);
            cancellationToken.ThrowIfCancellationRequested();
            await dialog.ShowAsync();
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

        var gate = gates.GetValue(xamlRoot, static _ => new DialogGate());
        if (!await gate.TryEnterAsync(cancellationToken))
            return null;

        try
        {
            await BeforeShowAsync(xamlRoot, cancellationToken);
            DialogTheme.Apply(dialog, xamlRoot);
            ApplyConfirmationButtonResources(dialog);
            using var registration = cancellationToken.Register(() =>
                dialog.DispatcherQueue.TryEnqueue(dialog.Hide));
            cancellationToken.ThrowIfCancellationRequested();
            return await dialog.ShowAsync();
        }
        finally
        {
            gate.Exit();
        }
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
}
