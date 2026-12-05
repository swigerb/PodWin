using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App.Shell;

internal sealed class ShellCommandPaletteHost
{
    private readonly CommandPaletteViewModel commandPalette;
    private readonly MainViewModel main;
    private readonly NavigationViewModel navigation;
    private readonly PodWinChannelCapabilities channelCapabilities;
    private readonly IUiStrings strings;
    private readonly Action openSessionControls;
    private readonly Func<XamlRoot?> xamlRoot;
    private readonly Frame contentFrame;
    private readonly DispatcherQueue dispatcherQueue;
    private readonly CancellationToken lifetimeToken;
    private readonly Func<bool> closing;
    private readonly Action<ContainerSummary> showContainer;

    public ShellCommandPaletteHost(
        CommandPaletteViewModel commandPalette,
        MainViewModel main,
        NavigationViewModel navigation,
        PodWinChannelCapabilities channelCapabilities,
        IUiStrings strings,
        Action openSessionControls,
        Func<XamlRoot?> xamlRoot,
        Frame contentFrame,
        DispatcherQueue dispatcherQueue,
        Func<bool> closing,
        Action<ContainerSummary> showContainer,
        CancellationToken lifetimeToken)
    {
        this.commandPalette = commandPalette;
        this.main = main;
        this.navigation = navigation;
        this.channelCapabilities = channelCapabilities;
        this.strings = strings;
        this.openSessionControls = openSessionControls;
        this.xamlRoot = xamlRoot;
        this.contentFrame = contentFrame;
        this.dispatcherQueue = dispatcherQueue;
        this.lifetimeToken = lifetimeToken;
        this.closing = closing;
        this.showContainer = showContainer;
    }

    public bool TryNavigateShortcut(int number) =>
        NavigationShortcuts.TryNavigate(
            navigation, number, channelCapabilities.IsNavigationAvailable);

    public async Task ShowAsync()
    {
        if (closing())
            return;

        var root = xamlRoot();
        if (root is null)
            return;

        var previousFocus = FocusManager.GetFocusedElement(root) as Control;
        var dialog = new CommandPaletteDialog(
            commandPalette, main, root, () => contentFrame.Content as ICommandPaletteInventoryRefresh)
        {
            RequestedTheme = DialogTheme.Of(root)
        };
        await ContentDialogPresenter.ShowAsync(dialog, lifetimeToken);

        if (dialog.ActivatedResult is { } result)
        {
            await ActivatePaletteResultAsync(result, previousFocus);
            return;
        }

        FocusRestorer.RestoreAfterDialog(previousFocus, xamlRoot, closing);
    }

    private async Task ActivatePaletteResultAsync(CommandPaletteResult result, Control? previousFocus)
    {
        switch (result.Kind)
        {
            case CommandPaletteResultKind.Navigation when result.Destination is { } destination:
                if (channelCapabilities.IsNavigationAvailable(destination))
                    navigation.NavigateCommand.Execute(destination);
                break;
            case CommandPaletteResultKind.Container when result.Container is { } container:
                ShowContainer(container);
                break;
            case CommandPaletteResultKind.Image when result.Image is { } image:
                navigation.NavigateCommand.Execute(NavigationDestination.Images);
                dispatcherQueue.TryEnqueue(() =>
                {
                    if (contentFrame.Content is ImagesPage page)
                        page.FocusPaletteResult(image);
                });
                break;
            case CommandPaletteResultKind.Action when
                result.Action == CommandPaletteAction.OpenSessionControls:
                openSessionControls();
                break;
            case CommandPaletteResultKind.Action when
                result.Action == CommandPaletteAction.OpenUserGuide:
                await OpenUserGuideAsync(previousFocus);
                break;
            case CommandPaletteResultKind.Action when
                result.Action == CommandPaletteAction.RefreshInventory:
                var refreshRoot = xamlRoot();
                if (refreshRoot is not null)
                {
                    var focusParkedByPalette = FocusManager.GetFocusedElement(refreshRoot);
                    FocusRestorer.TryRestoreAfterDialogNow(
                        previousFocus,
                        refreshRoot,
                        focused => ReferenceEquals(focused, focusParkedByPalette),
                        closing);
                }
                await CommandPaletteViewModel.TryExecuteInventoryRefreshAsync(
                    contentFrame.Content as ICommandPaletteInventoryRefresh);
                break;
            default:
                throw new InvalidOperationException("The selected command palette result is incomplete.");
        }
    }

    private async Task OpenUserGuideAsync(Control? previousFocus)
    {
        var root = xamlRoot();
        if (root is null || closing() || lifetimeToken.IsCancellationRequested)
            return;

        try
        {
            var focusParkedByPalette = FocusManager.GetFocusedElement(root);
            var windowContent = root.Content as FrameworkElement;
            var windowTitleBar = FindWindowTitleBar(windowContent);
            using var dialog = new UserGuideDialog(strings)
            {
                XamlRoot = root,
                RequestedTheme = DialogTheme.Of(root)
            };
            Action handoffFocus = () =>
            {
                if (previousFocus is not null &&
                    FocusRestoration.ShouldHandoffBeforeDialog(
                        targetLoaded: previousFocus.IsLoaded,
                        targetAttachedToRoot: previousFocus.XamlRoot == root,
                        targetUsable: previousFocus.IsEnabled &&
                            previousFocus.IsTabStop &&
                            previousFocus.Visibility == Visibility.Visible))
                {
                    previousFocus.Focus(FocusState.Programmatic);
                }
            };
            void RestoreOnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
            {
                sender.Closed -= RestoreOnClosed;
                var firstFocusableAtClose = windowContent is null
                    ? null
                    : FocusManager.FindFirstFocusableElement(windowContent);
                FocusRestorer.TryRestoreAfterDialogNow(
                    previousFocus,
                    root,
                    focused => ReferenceEquals(focused, focusParkedByPalette) ||
                        ReferenceEquals(focused, firstFocusableAtClose) ||
                        ReferenceEquals(focused, windowTitleBar),
                    closing);
            }
            dialog.Closed += RestoreOnClosed;
            await ContentDialogPresenter.ShowAsync(dialog, handoffFocus, lifetimeToken);
        }
        catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested)
        {
            return;
        }
    }
    private static TitleBar? FindWindowTitleBar(DependencyObject? element)
    {
        if (element is TitleBar titleBar)
            return titleBar;
        if (element is null)
            return null;

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var result = FindWindowTitleBar(VisualTreeHelper.GetChild(element, index));
            if (result is not null)
                return result;
        }

        return null;
    }

    private void ShowContainer(ContainerSummary container) => showContainer(container);
}
