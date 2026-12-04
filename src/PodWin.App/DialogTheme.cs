using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
#if PODWIN_UI_SMOKE
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
#endif

namespace PodWin.App;

internal interface IDialogMaxWidth
{
    double DialogMaxWidth { get; }
}

internal static class DialogTheme
{
    private const double maxWidth = 720;

    public static ElementTheme Of(XamlRoot? xamlRoot) =>
        (xamlRoot?.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;

    public static void Apply(ContentDialog dialog, XamlRoot xamlRoot)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(xamlRoot);
        dialog.XamlRoot = xamlRoot;
        dialog.RequestedTheme = Of(xamlRoot);
        if (xamlRoot.Content is FrameworkElement content)
            dialog.FlowDirection = content.FlowDirection;
        dialog.Resources["ContentDialogMaxWidth"] = dialog is IDialogMaxWidth wide ? wide.DialogMaxWidth : maxWidth;
        (dialog as IDialogViewport)?.Viewport.Fit(xamlRoot);
#if PODWIN_UI_SMOKE
        DialogNativeSmokeGeometry.Attach(dialog);
#endif
    }
}

#if PODWIN_UI_SMOKE
internal sealed class DialogNativeSmokeGeometry
{
    private static readonly ConditionalWeakTable<ContentDialog, DialogNativeSmokeGeometry> probes = new();
    private readonly ContentDialog dialog;
    private FrameworkElement? backgroundElement;
    private FrameworkElement? closeButton;
    private XamlRoot? xamlRoot;

    public static void Attach(ContentDialog dialog) =>
        probes.GetValue(dialog, static owner => new DialogNativeSmokeGeometry(owner));

    private DialogNativeSmokeGeometry(ContentDialog dialog)
    {
        this.dialog = dialog;
        dialog.Opened += Dialog_Opened;
        dialog.Closed += Dialog_Closed;
    }

    private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        xamlRoot = dialog.XamlRoot;
        dialog.LayoutUpdated += Dialog_LayoutUpdated;
        Publish();
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        dialog.LayoutUpdated -= Dialog_LayoutUpdated;
        xamlRoot = null;
        backgroundElement = null;
        closeButton = null;
    }

    private void Dialog_LayoutUpdated(object? sender, object args) => Publish();

    private void Publish()
    {
        if (xamlRoot?.Content is not UIElement rootContent)
            return;
        backgroundElement = FindByName(dialog, "BackgroundElement");
        closeButton = FindByName(dialog, "CloseButton");
        if (backgroundElement is null || closeButton is null)
            return;

        var transform = backgroundElement.TransformToVisual(rootContent);
        var bounds = transform.TransformBounds(new Rect(0, 0, backgroundElement.ActualWidth, backgroundElement.ActualHeight));
        var status = FormattableString.Invariant(
            $"DialogCardLeft={bounds.X};DialogCardTop={bounds.Y};DialogCardWidth={backgroundElement.ActualWidth};DialogCardHeight={backgroundElement.ActualHeight};RasterizationScale={xamlRoot.RasterizationScale}");
        if (!string.Equals(AutomationProperties.GetItemStatus(closeButton), status, StringComparison.Ordinal))
            AutomationProperties.SetItemStatus(closeButton, status);
    }

    private static FrameworkElement? FindByName(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name)
                return element;
            if (FindByName(child, name) is { } descendant)
                return descendant;
        }
        return null;
    }

}
#endif
