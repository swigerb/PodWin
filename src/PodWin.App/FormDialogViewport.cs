using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

/// <summary>
/// Keeps a form dialog inside its window. The body is as tall as the form wants, up to the height that the XAML gives it,
/// and never taller than the window leaves room for. Then the buttons and the reason that Review is off stay in view,
/// and the fields scroll inside the body. It follows the window size and the text size while the dialog is open.
/// </summary>
internal sealed class FormDialogViewport : IDisposable
{
    private readonly ContentDialog dialog;
    private readonly FrameworkElement body;
    private readonly double cap;
    private readonly UISettings uiSettings = new();
    private XamlRoot? observedRoot;
    private double textScaleFactor = 1;

    public FormDialogViewport(ContentDialog dialog, FrameworkElement body)
    {
        this.dialog = dialog;
        this.body = body;
        cap = body.MaxHeight;
        dialog.Opened += Dialog_Opened;
    }

    public void Dispose()
    {
        dialog.Opened -= Dialog_Opened;
        Release();
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (observedRoot is not null || dialog.XamlRoot is not { } xamlRoot)
            return;
        observedRoot = xamlRoot;
        textScaleFactor = uiSettings.TextScaleFactor;
        xamlRoot.Changed += XamlRoot_Changed;
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        Apply();
    }

    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args) => Apply();

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        dialog.DispatcherQueue.TryEnqueue(() =>
        {
            textScaleFactor = sender.TextScaleFactor;
            Apply();
        });

    private void Apply()
    {
        if (observedRoot is null)
            return;
        var max = DialogBodyLayout.FormBodyMax(observedRoot.Size.Height, textScaleFactor, cap);
        if (Math.Abs(body.MaxHeight - max) > 0.0001)
            body.MaxHeight = max;
    }

    private void Release()
    {
        if (observedRoot is not null)
            observedRoot.Changed -= XamlRoot_Changed;
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;
        observedRoot = null;
    }
}
