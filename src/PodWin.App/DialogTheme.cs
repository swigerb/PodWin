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
    // The Windows 11 template puts 25 DIP more around the content than the old one: the padding above the footer and the line that
    // separates it. A dialog that just fit under the 756 DIP at which the template stops, such as the command palette at 200% text,
    // would scroll as a whole. The template stops 25 DIP higher, so those dialogs keep the room that they had. Every dialog gets this
    // one height, because the code of the app can't tell a class that had the old template from a plain ContentDialog without
    // reflection, which it doesn't use. A consent dialog, which had the new template already, may be up to 25 DIP taller than it was
    // in a window that is tall enough, and a window that is shorter than this still decides, as it did.
    private const double maxHeight = 781;
    // Declared in MainWindow.xaml, the window that every dialog opens in.
    private const string styleKey = "PodWinContentDialogStyle";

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
        ApplyWindows11Look(dialog, xamlRoot);
        (dialog as IDialogViewport)?.Viewport.Fit(xamlRoot);
#if PODWIN_UI_SMOKE
        DialogNativeSmokeGeometry.Attach(dialog);
#endif
    }

    // WinUI applies its implicit ContentDialog style, the Windows 11 look, to ContentDialog and not to a class that derives from it,
    // so such a dialog kept the old template: square corners, one flat area and no footer. Every dialog passes through Apply on its
    // way to the screen, so every dialog gets the style here, and a dialog that is added later gets it too. There is no check of
    // what kind of dialog it is: a plain ContentDialog gets the template that its implicit style has, and a dialog that has a style
    // of its own keeps it. Code of the app can't read the application resources, so the window declares the style. A dialog that
    // sizes itself with a viewport sets its own height afterwards.
    private static void ApplyWindows11Look(ContentDialog dialog, XamlRoot xamlRoot)
    {
        if (dialog.Style is null &&
            xamlRoot.Content is FrameworkElement { Resources: var resources } &&
            resources.TryGetValue(styleKey, out var style) && style is Style windows11)
            dialog.Style = windows11;
        dialog.Resources["ContentDialogMaxHeight"] = maxHeight;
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
        // An InfoBar in the content has a part of the same name, and it comes first in the tree. The footer has the button.
        closeButton = FindByName(dialog, "CommandSpace") is { } footer ? FindByName(footer, "CloseButton") : null;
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
