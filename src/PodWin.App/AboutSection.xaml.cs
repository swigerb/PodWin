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

    public AboutViewModel ViewModel { get; }

    public AboutSection(IUiStrings strings, CancellationToken appLifetime)
    {
        this.strings = strings;
        this.appLifetime = appLifetime;
        InitializeComponent();
        ViewModel = AboutViewModelFactory.Create(
            strings, new WindowsLegalDocumentLauncher(), WindowsClipboardWriter.Instance);
        Bindings.Update();
    }

    internal Rect? GetExpansionTargetBounds(ScrollViewer scrollViewer)
    {
        if (WslcSetupLink.ActualWidth <= 0 || WslcSetupLink.ActualHeight <= 0 ||
            scrollViewer.Content is not UIElement content)
            return null;

        var bounds = WslcSetupLink.TransformToVisual(content).TransformBounds(
            new Rect(0, 0, WslcSetupLink.ActualWidth, WslcSetupLink.ActualHeight));
        bounds.Height += 4;
        return bounds;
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
        return new AboutViewModel(
            strings, launcher, AboutVersionChannel.Store, null, packageVersion, clipboard);
#else
        var informationalVersion = typeof(AboutSection).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return new AboutViewModel(
            strings, launcher, AboutVersionChannel.Direct, informationalVersion, null, clipboard);
#endif
    }
}
