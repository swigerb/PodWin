using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace PodWin.App;

internal static class FocusRestorer
{
    // Keyboard focus shows the focus rectangle; the user reached the opener by keyboard and returns from a dialog.
    // A caller that knows how the opener had focus passes that state, so a mouse click does not leave a rectangle.
    public static void Restore(FocusRestoration state, Control target, FocusState focus = FocusState.Keyboard)
    {
        var token = state.Begin();
        // The callback is queued behind other work, so the window can be closing by the time that it runs.
        target.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(target, () =>
        {
            var root = target.XamlRoot;
            var loaded = target.IsLoaded && root is not null;
            var dialogOpen = root is not null && VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                .Any(popup => popup.Child is ContentDialog);
            var usable = target.IsEnabled && target.IsTabStop && target.Visibility == Visibility.Visible;
            if (state.ShouldRestore(token, loaded, usable, dialogOpen))
                target.Focus(focus);
        }));
    }

    // Focus goes back to the control that started an operation, while the bar of its result frames the page. It is never
    // asked for with keyboard focus: WinUI scrolls an element that gets that into view with 20 DIP around it, which moves
    // the page under the result, and the bar can take that for the person's scroll and stop. Programmatic focus scrolls
    // nothing, and WinUI still shows the focus rectangle when the last input was the keyboard. Every page with a result
    // bar gives focus back through here.
    public static void Return(FocusRestoration state, Control target) =>
        Restore(state, target, FocusState.Programmatic);

    public static void RestoreAfterDialog(
        Control? target,
        Func<XamlRoot?> xamlRoot,
        Func<bool> closing)
    {
        if (target is null || closing())
            return;

        target.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            var root = xamlRoot();
            if (root is null || closing() ||
                root.Content is not FrameworkElement content || content.XamlRoot != root)
                return;

            TryRestoreAfterDialogNow(target, root, IsParkedByWinUI, closing);
        });
    }

    // WinUI parks focus on the title bar control itself, or on nothing, when a dialog closes or the focused row goes.
    // Nobody tabs to the control, so neither is a choice. The log button in the footer is the control after the page, so WinUI
    // moves focus there when the focused row or button goes or turns off. A person who goes there presses a key or clicks,
    // which a page that waits for something long counts by itself (interactions).
    // Whoever needs to tell a parked focus from a chosen one asks here.
    public static bool IsParkedByWinUI(object? focused) =>
        focused is null or TitleBar or Button { Name: "LogsButton" };

    public static bool TryRestoreAfterDialogNow(
        Control? target,
        XamlRoot root,
        Func<object?, bool> isParked,
        Func<bool> closing)
    {
        if (target is null || closing() ||
            root.Content is not FrameworkElement content || content.XamlRoot != root)
            return false;

        var focused = FocusManager.GetFocusedElement(root);
        var focusedControl = focused as Control;
        var focusedFrameworkElement = focused as FrameworkElement;
        var focusedKind = focused switch
        {
            null => FocusedElementKind.None,
            Control => FocusedElementKind.Control,
            FrameworkElement => FocusedElementKind.FrameworkElement,
            _ => FocusedElementKind.Other,
        };
        var dialogOpen = VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
            .Any(popup => popup.Child is ContentDialog);
        var restore = FocusRestoration.ShouldRestoreAfterDialog(
            targetLoaded: target.IsLoaded && target.XamlRoot == root,
            targetUsable: IsUsable(target),
            otherDialogOpen: dialogOpen,
            currentFocusKind: focusedKind,
            currentFocusLoaded: focusedFrameworkElement?.IsLoaded ?? true,
            currentFocusAttachedToRoot: focusedFrameworkElement is null ||
                focusedFrameworkElement.XamlRoot == root,
            currentFocusUsable: focusedControl is null || IsUsable(focusedControl),
            currentFocusIsTarget: ReferenceEquals(focused, target),
            currentFocusIsParked: isParked(focused));

        if (restore)
            target.Focus(FocusState.Programmatic);
        return restore;
    }

    private static bool IsUsable(Control control) =>
        control.IsEnabled && control.IsTabStop && control.Visibility == Visibility.Visible;
}
