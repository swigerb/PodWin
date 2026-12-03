using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class DialogThemeContractTests
{
    private static DirectoryInfo Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine([directory.FullName, "PodWin.slnx"])))
                return directory;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([Root().FullName, .. parts]));

    private static IEnumerable<FileInfo> AppSources() =>
        new DirectoryInfo(Path.Combine([Root().FullName, "src", "PodWin.App"]))
            .EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Where(file => !file.FullName.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"));

    [Fact]
    public void AppearanceAlsoUpdatesTheNativeCaptionThemeWithoutFixedColors()
    {
        var source = Source("src", "PodWin.App", "MainWindow.xaml.cs");
        var appearance = source[source.IndexOf("private void ApplyAppearance()", StringComparison.Ordinal)..];
        Assert.Contains("AppWindow.TitleBar.PreferredTheme = Root.RequestedTheme switch", appearance);
        Assert.Contains("ElementTheme.Light => Microsoft.UI.Windowing.TitleBarTheme.Light", appearance);
        Assert.Contains("ElementTheme.Dark => Microsoft.UI.Windowing.TitleBarTheme.Dark", appearance);
        Assert.Contains("_ => Microsoft.UI.Windowing.TitleBarTheme.UseDefaultAppMode", appearance);
    }

    [Fact]
    public void PresenterAppliesTheXamlRootThemeToEveryDialog()
    {
        var text = Source("src", "PodWin.App", "ContentDialogPresenter.cs");
        Assert.Equal(2, Regex.Count(text, @"DialogTheme\.Apply\(dialog, xamlRoot\);"));
        Assert.DoesNotContain("dialog.XamlRoot = xamlRoot;", text);
        Assert.Contains("(xamlRoot?.Content as FrameworkElement)?.ActualTheme",
            Source("src", "PodWin.App", "DialogTheme.cs"));
    }

    [Fact]
    public void PresenterCopiesTheXamlRootFlowDirectionToEveryDialog()
    {
        var theme = Source("src", "PodWin.App", "DialogTheme.cs");
        Assert.Matches(
            @"if \(xamlRoot\.Content is FrameworkElement content\)\s*dialog\.FlowDirection = content\.FlowDirection;",
            theme);

        var presenter = Source("src", "PodWin.App", "ContentDialogPresenter.cs");
        Assert.Equal(2, Regex.Count(presenter, @"DialogTheme\.Apply\(dialog, xamlRoot\);"));
    }

    [Fact]
    public void NoDialogIsShownOutsideThePresenter()
    {
        foreach (var file in AppSources().Where(file => file.Name != "ContentDialogPresenter.cs"))
            Assert.False(Regex.IsMatch(File.ReadAllText(file.FullName),
                    @"(?<!ContentDialogPresenter)(?<!paletteHost)\.ShowAsync\("),
                file.FullName);
    }

    [Fact]
    public void NoDialogThemeComesFromTheWindowRequestedTheme()
    {
        foreach (var file in AppSources())
        {
            var text = File.ReadAllText(file.FullName);
            Assert.False(text.Contains("RequestedTheme = Root.RequestedTheme", StringComparison.Ordinal)
                || text.Contains("RequestedTheme = Root.ActualTheme", StringComparison.Ordinal), file.FullName);
        }
    }

    [Fact]
    public void NetworkReadConfirmationFollowsAppearance()
    {
        Assert.Matches(@"ContentDialogPresenter\.ConfirmAsync\(\s*XamlRoot,",
            Source("src", "PodWin.App", "NetworksPage.xaml.cs"));
    }

    [Fact]
    public void SandboxConsentDialogFollowsTheWindowTheme()
    {
        var sandbox = Source("src", "PodWin.App", "AgentSandboxes", "WinUiSandboxConsent.cs");

        Assert.Matches(@"await ContentDialogPresenter\.ConfirmAsync\(xamlRoot, content, token\);\s*token\.ThrowIfCancellationRequested\(\);",
            sandbox);
        Assert.Contains("ReferenceEquals(root?.Invoke(), xamlRoot)", sandbox);
    }

    [Fact]
    public void EveryCodeCreatedDialogSetsATheme()
    {
        var appRoot = Path.Combine([Root().FullName, "src", "PodWin.App"]);
        foreach (var file in new DirectoryInfo(appRoot).EnumerateFiles("*.cs", SearchOption.AllDirectories))
        {
            var segments = file.FullName.Split(Path.DirectorySeparatorChar);
            if (segments.Contains("obj") || segments.Contains("bin"))
                continue;
            var text = File.ReadAllText(file.FullName);
            for (var index = text.IndexOf("new ContentDialog", StringComparison.Ordinal);
                index >= 0;
                index = text.IndexOf("new ContentDialog", index + 1, StringComparison.Ordinal))
            {
                var end = text.IndexOf("};", index, StringComparison.Ordinal);
                Assert.True(end > index, file.FullName);
                Assert.True(text[index..end].Contains("RequestedTheme ="), file.FullName);
            }
        }
    }
}
