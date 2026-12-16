using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class AppDependencyInjectionContractTests
{
    // Files allowed to build the string loader: only the container composition root.
    private static readonly string[] resourceLoaderAllowlist = ["AppServices.cs"];

    // No file may read Application.Current: App.xaml.cs hosts the Application subclass itself and is not allowlisted by default.
    private static readonly string[] applicationCurrentAllowlist = [];

    private static DirectoryInfo Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine([directory.FullName, "PodWin.slnx"])))
                return directory;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }

    private static IEnumerable<FileInfo> AppSources() =>
        new DirectoryInfo(Path.Combine([Root().FullName, "src", "PodWin.App"]))
            .EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Where(file => !file.FullName.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"));

    private static string[] Offenders(string pattern, string[] allowlist) =>
        AppSources().Where(file => !allowlist.Contains(file.Name))
            .Where(file => Regex.IsMatch(File.ReadAllText(file.FullName), pattern))
            .Select(file => file.Name).Order().ToArray();

    [Fact]
    public void AppSourceNeverUsesApplicationCurrent() =>
        Assert.Empty(Offenders(@"\bApplication\s*\.\s*Current\b", applicationCurrentAllowlist));

    [Fact]
    public void AppSourceConstructsResourceLoadersOnlyInTheCompositionRoot() =>
        Assert.Empty(Offenders(@"new\s+(?:Microsoft\.Windows\.ApplicationModel\.Resources\.)?ResourceLoader\b", resourceLoaderAllowlist));

    [Fact]
    public void AppSourceConstructsResourceStringsOnlyInTheCompositionRoot() =>
        Assert.Empty(Offenders(@"new\s+ResourceStrings\b", resourceLoaderAllowlist));

    [Fact]
    public void AppSourceHasNoServiceLocatorMethod() =>
        Assert.Empty(Offenders(@"\bT\s+GetRequiredService<T>\s*\(", []));

    [Fact]
    public void CompositionRootRegistersTheSingleStringsAndConnectionServices()
    {
        var services = File.ReadAllText(Path.Combine([Root().FullName, "src", "PodWin.App", "AppServices.cs"]));
        Assert.Single(Regex.Matches(services, @"new\s+ResourceLoader\s*\("));
        Assert.Contains("AddSingleton<IUiStrings>", services, StringComparison.Ordinal);
        Assert.Contains("new ConnectionService(", services, StringComparison.Ordinal);
    }

    [Fact]
    public void UiCodeNeverConstructsConnectionServiceOrDisposesContainerSingletons()
    {
        Assert.Empty(Offenders(@"new\s+ConnectionService\s*\(", ["AppServices.cs"]));
        var window = File.ReadAllText(Path.Combine([Root().FullName, "src", "PodWin.App", "MainWindow.xaml.cs"]));
        Assert.DoesNotMatch(@"\b(?:navigation|connection|viewModel|settings)\s*\.\s*Dispose(?:Async)?\s*\(", window);
        Assert.DoesNotMatch(@"connection\s*=\s*new\s*\(", window);
    }

    [Fact]
    public void SessionFlyoutUsesTheServiceGraphAndAWindowBoundPresenterFactory()
    {
        var app = Path.Combine([Root().FullName, "src", "PodWin.App"]);
        var services = File.ReadAllText(Path.Combine(app, "AppServices.cs"));
        var sessionServices = File.ReadAllText(Path.Combine(app, "AppServices.Sessions.cs"));
        var window = File.ReadAllText(Path.Combine(app, "MainWindow.xaml.cs"));
        var presenter = File.ReadAllText(Path.Combine(app, "Shell", "SessionFlyoutPresenter.cs"));

        Assert.Contains("AddSingleton<SessionStatusViewModel>()", sessionServices,
            StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton(provider => new OwnedSessionRequestDefaults(",
            sessionServices, StringComparison.Ordinal);
        Assert.Contains("AddSingleton<PodWin.App.Shell.SessionFlyoutPresenterFactory>()",
            services, StringComparison.Ordinal);
        Assert.Contains(
            "SessionStatusViewModel sessionStatus, SessionFlyoutPresenterFactory sessionFlyoutFactory",
            window, StringComparison.Ordinal);
        Assert.Contains("sessionFlyout = sessionFlyoutFactory.Create(", window,
            StringComparison.Ordinal);
        Assert.DoesNotMatch(@"new\s+SessionStatusViewModel\s*\(", window);
        Assert.DoesNotMatch(@"sessionFlyout\s*=\s*new\b", window);
        Assert.Contains(
            "public sealed class SessionFlyoutPresenterFactory(", presenter,
            StringComparison.Ordinal);
        Assert.Contains("ISessionStorage sessionStorage", presenter, StringComparison.Ordinal);
        Assert.Contains("OwnedSessionRequestDefaults requestDefaults", presenter,
            StringComparison.Ordinal);
        Assert.Contains("SettingsViewModel settings", presenter, StringComparison.Ordinal);
    }

    [Fact]
    public void GuardActuallyDetectsTheForbiddenPatterns()
    {
        Assert.Matches(@"\bApplication\s*\.\s*Current\b", "var app = (App)Application.Current;");
        Assert.Matches(@"new\s+(?:Microsoft\.Windows\.ApplicationModel\.Resources\.)?ResourceLoader\b", "new ResourceStrings(new ResourceLoader().GetString)");
    }

    [Fact]
    public void ImageDetailsUseTheOwnedDialogLifetime()
    {
        var app = Path.Combine([Root().FullName, "src", "PodWin.App"]);
        var page = File.ReadAllText(Path.Combine(app, "ImagesPage.xaml.cs"));
        Assert.Contains("ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => new ImageDetailsDialog(", page, StringComparison.Ordinal);
        Assert.DoesNotContain("ContentDialogPresenter.ShowAsync(", page, StringComparison.Ordinal);
        var dialog = File.ReadAllText(Path.Combine(app, "ImageDetailsDialog.xaml.cs"));
        Assert.Contains("ContentDialog, IAsyncDisposable", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("Dialog_Closed", dialog, StringComparison.Ordinal);
        Assert.Null(XDocument.Load(Path.Combine(app, "ImageDetailsDialog.xaml")).Root!.Attribute("Closed"));
    }

    [Fact]
    public void RunFormUsesTheOwnedDialogLifetime()
    {
        var app = Path.Combine([Root().FullName, "src", "PodWin.App"]);
        var page = File.ReadAllText(Path.Combine(app, "ImagesPage.xaml.cs"));
        Assert.Contains("ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => dialog = new ContainerRunDialog(", page,
            StringComparison.Ordinal);
        var dialog = File.ReadAllText(Path.Combine(app, "ContainerRunDialog.xaml.cs"));
        Assert.Contains("ContentDialog, IAsyncDisposable", dialog, StringComparison.Ordinal);
        Assert.Null(XDocument.Load(Path.Combine(app, "ContainerRunDialog.xaml")).Root!.Attribute("Closed"));
    }
}
