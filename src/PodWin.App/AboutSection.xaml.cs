using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;
using System.Runtime.InteropServices;
using System.Reflection;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace PodWin.App;

public sealed partial class AboutSection : UserControl
{
    private readonly IUiStrings strings;
    private readonly CancellationToken appLifetime;
    private readonly UISettings uiSettings = new();
    private bool? linkGroupsUseThreeColumns;

    public AboutViewModel ViewModel { get; }

    // The note about agent sandboxes says what a sandbox can reach, so it has two texts and shows the one that is true: the same
    // one that the Settings card and the Agent Sandboxes page show, because it is chosen by the same availability.
    public AboutSection(IUiStrings strings, CancellationToken appLifetime, bool destinationsAvailable = false)
    {
        this.strings = strings;
        this.appLifetime = appLifetime;
        InitializeComponent();
        AgentNoteLegacy.Visibility = destinationsAvailable ? Visibility.Collapsed : Visibility.Visible;
        AgentNoteDestinations.Visibility = destinationsAvailable ? Visibility.Visible : Visibility.Collapsed;
        ViewModel = AboutViewModelFactory.Create(
            strings, new WindowsLegalDocumentLauncher(), WindowsClipboardWriter.Instance);
        Bindings.Update();
    }

    internal Rect? GetExpansionTargetBounds(ScrollViewer scrollViewer)
    {
        if (AboutPublisherAttribution.ActualWidth <= 0 ||
            AboutPublisherAttribution.ActualHeight <= 0 ||
            WslcSetupLink.ActualWidth <= 0 ||
            WslcSetupLink.ActualHeight <= 0 ||
            scrollViewer.Content is not UIElement content)
            return null;

        var attributionBounds = AboutPublisherAttribution.TransformToVisual(content).TransformBounds(
            new Rect(0, 0, AboutPublisherAttribution.ActualWidth,
                AboutPublisherAttribution.ActualHeight));
        var setupBounds = WslcSetupLink.TransformToVisual(content).TransformBounds(
            new Rect(0, 0, WslcSetupLink.ActualWidth, WslcSetupLink.ActualHeight));
        var lowestVisibleLink = setupBounds;
        AboutExpansionBounds? visibleStoreLink = null;
        FrameworkElement[] links =
        [
            UserGuideButton, WslcSetupLink, WebsiteLink, SupportLink, FeedbackLink,
            StoreLink, StoreWebLink, LicenseButton, NoticeButton, ThirdPartyNoticesButton
        ];
        foreach (var link in links)
        {
            if (link.Visibility != Visibility.Visible || link.ActualWidth <= 0 || link.ActualHeight <= 0)
                continue;

            var bounds = link.TransformToVisual(content).TransformBounds(
                new Rect(0, 0, link.ActualWidth, link.ActualHeight));
            if (bounds.Bottom > lowestVisibleLink.Bottom)
                lowestVisibleLink = bounds;
            if (link == StoreLink || link == StoreWebLink)
                visibleStoreLink = ToExpansionBounds(bounds);
        }

        var selected = AboutExpansionBounds.Resolve(
            ToExpansionBounds(attributionBounds),
            ToExpansionBounds(setupBounds),
            ToExpansionBounds(lowestVisibleLink),
            visibleStoreLink,
            scrollViewer.ViewportHeight);
        return new Rect(
            selected.Left,
            selected.Top,
            selected.Right - selected.Left,
            selected.Height);
    }

    private void AboutLinkGroupsGrid_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateLinkGroupLayout(e.NewSize.Width);

    private void AboutSection_Loaded(object sender, RoutedEventArgs e)
    {
        uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;
        UpdateLinkGroupLayoutForCurrentWidth();
    }

    private void AboutSection_Unloaded(object sender, RoutedEventArgs e) =>
        uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;

    private void TextScaleFactor_Changed(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(UpdateLinkGroupLayoutForCurrentWidth);

    private void UpdateLinkGroupLayoutForCurrentWidth()
    {
        if (AboutLinkGroupsGrid.ActualWidth > 0)
            UpdateLinkGroupLayout(AboutLinkGroupsGrid.ActualWidth);
    }

    private void UpdateLinkGroupLayout(double availableWidth)
    {
        var useThreeColumns = AboutLinkGroupLayout.UseThreeColumns(
            availableWidth, uiSettings.TextScaleFactor);
        if (linkGroupsUseThreeColumns == useThreeColumns)
            return;

        linkGroupsUseThreeColumns = useThreeColumns;
        AboutLinkGroupsGrid.ColumnDefinitions.Clear();
        AboutLinkGroupsGrid.RowDefinitions.Clear();
        for (var column = 0; column < (useThreeColumns ? 3 : 1); column++)
            AboutLinkGroupsGrid.ColumnDefinitions.Add(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var row = 0; row < (useThreeColumns ? 1 : 3); row++)
            AboutLinkGroupsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        FrameworkElement[] groups = [AboutHelpLinks, AboutResourceLinks, AboutLegalLinks];
        for (var index = 0; index < groups.Length; index++)
        {
            Grid.SetRow(groups[index], useThreeColumns ? 0 : index);
            Grid.SetColumn(groups[index], useThreeColumns ? index : 0);
        }
    }

    private static AboutExpansionBounds ToExpansionBounds(Rect bounds) =>
        new(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);

    // Same dialog and presenter as the shell's guide link: the presenter's per-root gate means this can
    // never stack a second modal dialog on top of one that is already open.
    private async void UserGuide_Click(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is not { } xamlRoot || appLifetime.IsCancellationRequested)
            return;

        try
        {
            using var dialog = new UserGuideDialog(strings)
            {
                XamlRoot = xamlRoot,
                RequestedTheme = DialogTheme.Of(xamlRoot)
            };
            await ContentDialogPresenter.ShowAsync(dialog, appLifetime);
        }
        catch (OperationCanceledException) when (appLifetime.IsCancellationRequested)
        {
            return;
        }

        if (!appLifetime.IsCancellationRequested &&
            xamlRoot.Content is FrameworkElement content &&
            content.XamlRoot == xamlRoot)
            UserGuideButton.Focus(FocusState.Programmatic);
    }
}

internal static class AboutViewModelFactory
{
    internal static AboutViewModel Create(
        IUiStrings strings,
        ILegalDocumentLauncher launcher,
        IClipboardTextWriter clipboard)
    {
#if PODWIN_STORE
        return new AboutViewModel(
            strings, launcher, AboutVersionChannel.Store, null, StorePackage.Version(), clipboard);
#else
        var informationalVersion = typeof(AboutSection).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return new AboutViewModel(
            strings, launcher, AboutVersionChannel.Direct, informationalVersion, null, clipboard);
#endif
    }
}
