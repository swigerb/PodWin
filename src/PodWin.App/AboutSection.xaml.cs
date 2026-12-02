using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;
using System.Runtime.InteropServices;
using System.Reflection;
using Windows.Foundation;

namespace PodWin.App;

public sealed partial class AboutSection : UserControl
{
    private readonly IUiStrings strings;
    private readonly CancellationToken appLifetime;
    private bool? legalLinksVertical;
    private double legalSeparatorWidth;

    public AboutViewModel ViewModel { get; }

    public AboutSection(IUiStrings strings, CancellationToken appLifetime)
    {
        this.strings = strings;
        this.appLifetime = appLifetime;
        InitializeComponent();
        ViewModel = AboutViewModelFactory.Create(strings, new WindowsLegalDocumentLauncher());
        Bindings.Update();
    }

    private void LegalLinksRow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not StackPanel links || e.NewSize.Width <= 0)
            return;

        static double MeasureWidth(FrameworkElement element)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize.Width;
        }

        var measuredSeparatorWidth = MeasureWidth(FirstLegalSeparator) + MeasureWidth(SecondLegalSeparator);
        if (measuredSeparatorWidth > 0)
            legalSeparatorWidth = measuredSeparatorWidth;
        var horizontalWidth = MeasureWidth(LicenseButton) + MeasureWidth(NoticeButton) +
            MeasureWidth(ThirdPartyNoticesButton) + legalSeparatorWidth +
            links.Spacing * (links.Children.Count - 1);
        var shouldStack = horizontalWidth > e.NewSize.Width;
        if (legalLinksVertical == shouldStack)
            return;

        legalLinksVertical = shouldStack;
        links.Orientation = shouldStack ? Orientation.Vertical : Orientation.Horizontal;
        FirstLegalSeparator.Visibility = shouldStack ? Visibility.Collapsed : Visibility.Visible;
        SecondLegalSeparator.Visibility = shouldStack ? Visibility.Collapsed : Visibility.Visible;
    }

    internal bool BringExpansionTargetIntoView(ScrollViewer scrollViewer)
    {
        if (GetExpansionTargetBounds(scrollViewer) is not { } linkBounds ||
            scrollViewer.ViewportHeight <= 0)
            return false;

        var requestedOffset = ScrollRevealOffset.Calculate(
            linkBounds.Top,
            linkBounds.Bottom,
            scrollViewer.VerticalOffset,
            scrollViewer.ViewportHeight,
            scrollViewer.ScrollableHeight);
        if (requestedOffset is null)
            return true;

        return Math.Abs(requestedOffset.Value - scrollViewer.VerticalOffset) < 0.5 ||
            scrollViewer.ChangeView(null, requestedOffset.Value, null, true);
    }

    internal Rect? GetExpansionTargetBounds(ScrollViewer scrollViewer)
    {
        if (WslcSetupLink.ActualWidth <= 0 || WslcSetupLink.ActualHeight <= 0 ||
            scrollViewer.Content is not UIElement content)
            return null;

        return WslcSetupLink.TransformToVisual(content).TransformBounds(
            new Rect(0, 0, WslcSetupLink.ActualWidth, WslcSetupLink.ActualHeight));
    }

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

        if (!appLifetime.IsCancellationRequested)
            UserGuideButton.Focus(FocusState.Programmatic);
    }
}

internal static class AboutViewModelFactory
{
    internal static AboutViewModel Create(IUiStrings strings, ILegalDocumentLauncher launcher)
    {
#if PODWIN_STORE
        string? packageVersion;
        try
        {
            var version = Windows.ApplicationModel.Package.Current.Id.Version;
            packageVersion = AboutVersionFormatter.FromPackageVersion(
                version.Major, version.Minor, version.Build, version.Revision);
        }
        catch (InvalidOperationException)
        {
            packageVersion = null;
        }
        catch (COMException)
        {
            packageVersion = null;
        }
        return new AboutViewModel(strings, launcher, AboutVersionChannel.Store, null, packageVersion);
#else
        var informationalVersion = typeof(AboutSection).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return new AboutViewModel(strings, launcher, AboutVersionChannel.Direct, informationalVersion, null);
#endif
    }
}
