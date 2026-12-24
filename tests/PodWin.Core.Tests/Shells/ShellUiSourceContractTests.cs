using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests.Shells;

// Source guards for the interface of Open shell (#338). They read the sources and never run them.
public sealed class ShellUiSourceContractTests
{
    private const string launcherPath = @"src\PodWin.App\ContainerShells\WindowsContainerShellLauncher.cs";

    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    // The files that hold the words of Open shell, or pick the key of a word.
    private static readonly string[] textFiles =
    [
        @"src\PodWin.Presentation\OpenShellText.cs",
        @"src\PodWin.Presentation\ContainersViewModel.Shell.cs",
        @"src\PodWin.Presentation\ContainerShellTypes.cs",
        @"src\PodWin.App\ShellReviewDialog.cs",
        @"src\PodWin.App\ShellChoiceView.xaml.cs"
    ];

    // Names for tools, and the two shells that the review offers by name. They are not words for people.
    private static readonly string[] notWords = ["ContainerShellReviewDialog", "/bin/sh", "/bin/bash", "", " ", "…", @"\n\n"];

    private static readonly Regex stringLiteral = new(@"""((?:[^""\\\r\n]|\\.)*)""", RegexOptions.CultureInvariant);
    private static readonly Regex resourceKey = new(@"^(ContainerShell|ContainersAction|ConsentField|ShellDialog)\w*$", RegexOptions.CultureInvariant);

    [Fact]
    public void OnlyTheWindowsLauncherOfTheAppReachesTheWindowsShellCode() =>
        Assert.Equal(
            [launcherPath],
            ShellSourceScan.FilesWhere(@"src\PodWin.App", text => ShellSourceContractTests.SmokeForbidden.IsMatch(text)));

    [Fact]
    public void TheInterfaceTestBuildLeavesOutTheWindowsLauncherAndEveryOtherBuildLeavesOutTheFake()
    {
        var project = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj")).Root!;
        var removals = project.Elements("ItemGroup").SelectMany(group => group.Elements("Compile")
            .Select(item => (Condition: (string?)group.Attribute("Condition") ?? "", Remove: (string?)item.Attribute("Remove") ?? "")))
            .Where(item => item.Remove.Length > 0).ToArray();

        Assert.Contains(("'$(Configuration)' == 'NativeSmoke'", @"ContainerShells\**\*.cs"), removals);
        Assert.Contains(("'$(Configuration)' != 'NativeSmoke'", "NativeSmokeShellLauncher.cs"), removals);
        Assert.True(File.Exists(Path.Combine(SourceTree.Root(), launcherPath)));
        Assert.True(File.Exists(Path.Combine(SourceTree.Root(), @"src\PodWin.App\NativeSmokeShellLauncher.cs")));
    }

    [Fact]
    public void EverySentenceOfOpenShellIsAResourceKeyAndEveryKeyIsInTheEnglishResources()
    {
        var sentences = new List<string>();
        var missing = new List<string>();
        foreach (var path in textFiles)
        {
            var code = Regex.Replace(SourceTree.Read(path), @"//[^\r\n]*", "");
            foreach (var value in stringLiteral.Matches(code).Select(match => match.Groups[1].Value))
            {
                if (notWords.Contains(value))
                    continue;
                if (!resourceKey.IsMatch(value))
                    sentences.Add($"{path}: {value}");
                else if (LocalizationTests.English.GetString(value).Length == 0)
                    missing.Add($"{path}: {value}");
            }
        }

        Assert.Empty(sentences);
        Assert.Empty(missing);
    }

    [Fact]
    public void OnlyTheShellLaunchLogWritesToTheDiagnosticsAndItWritesAnEventAndAReasonOnly()
    {
        var writers = ShellSourceScan.FilesWhere(
            @"src\PodWin.Presentation", text => Regex.IsMatch(text, @"ShellLaunchState|ShellLaunchReason") &&
                Regex.IsMatch(SourceTree.StripCommentsAndLiterals(text), @"\bdiagnostics\.Record\(|LocalDiagnostics"));
        Assert.Equal([@"src\PodWin.Presentation\ShellLaunchDiagnostics.cs"], writers);

        foreach (var path in textFiles.Append(launcherPath).Append(@"src\PodWin.Presentation\OpenShellList.cs"))
            Assert.DoesNotMatch(
                @"\bILogger|\bLogger\b|Console\.|Debug\.|Trace\.|EventLog|LocalDiagnostics|\.Record\(", SourceTree.ReadCode(path));

        var code = SourceTree.ReadCode(@"src\PodWin.Presentation\ShellLaunchDiagnostics.cs");
        Assert.Equal(
            ["operation", "reason==ShellLaunchReason.None?null:(int)reason"],
            ShellSourceScan.InvocationArguments(code, "diagnostics.Record").Select(value => Regex.Replace(value, @"\s+", "")));
    }

    [Fact]
    public void TheReviewOpensWithCancelAsTheDefaultAndRefusesAPathThatTheRuleRefuses()
    {
        var dialog = Regex.Replace(SourceTree.Read(@"src\PodWin.App\ShellReviewDialog.cs"), @"\s+", " ");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", dialog, StringComparison.Ordinal);
        Assert.Contains("ContentDialogPresentationKind.Consent", dialog, StringComparison.Ordinal);
        Assert.Contains("IsPrimaryButtonEnabled = model.IsValid", dialog, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = !model.IsValid", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("ContentDialogButton.Primary", dialog, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRowMenuAndTheDetailsMenuOfferOpenShellWithAnAccessKeyAndAReasonItem()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml"));
        var details = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainerDetailsDialog.xaml"));

        XElement Item(XDocument document, string uid) => Assert.Single(
            document.Descendants(presentation + "MenuFlyoutItem"), item => (string?)item.Attribute(xaml + "Uid") == uid);

        Assert.Equal("RowShell_Click", (string?)Item(page, "ContainerShellAction").Attribute("Click"));
        Assert.Equal("Shell_Click", (string?)Item(details, "ContainerShellAction").Attribute("Click"));
        foreach (var reason in new[] { Item(page, "ContainerShellUnavailableReason"), Item(details, "ContainerShellUnavailableReason") })
        {
            Assert.Equal("False", (string?)reason.Attribute("IsEnabled"));
            Assert.Equal("Collapsed", (string?)reason.Attribute("Visibility"));
        }
        Assert.Equal("H", LocalizationTests.English.GetString("ContainerShellAction.AccessKey"));
        Assert.Equal("Open shell…", LocalizationTests.English.GetString("ContainerShellAction.Text"));
        Assert.Equal("Open shell in container", LocalizationTests.English.GetString("ContainerShellAction.AutomationProperties.Name"));
    }

    [Fact]
    public void TheRealHostSwitchComesFromTheQualificationAndTheInterfaceTestBuildGetsItsFake()
    {
        var services = Regex.Replace(SourceTree.Read(@"src\PodWin.App\AppServices.cs"), @"\s+", " ");

        Assert.Contains(
            "SupportsOpenShell => #if PODWIN_UI_SMOKE true; #else " +
            "PodWin.Core.Shells.ShellQualification.IsHostQualified(DistributionChannel, HostArchitecture.Current()); #endif",
            services, StringComparison.Ordinal);
        Assert.Contains(
            "services.AddSingleton<IContainerShellLauncher>(NativeSmokeRuntime.Instance.CreateShellLauncher());",
            services, StringComparison.Ordinal);
        Assert.Contains("new ContainerShells.WindowsContainerShellLauncher(", services, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(services, @"IContainerShellLauncher>\("));
    }

    [Fact]
    public void TheReviewGivesTheFocusBackToTheRowThatOpenedIt()
    {
        var code = Regex.Replace(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs"), @"\s+", " ");

        Assert.Contains("await pages.OpenShellAsync(row, XamlRoot); RestoreFocusAfterShell(row);", code, StringComparison.Ordinal);
        Assert.Contains("FindItemByIdentity(row.Id)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDetailsDialogOnlyAsksThePageToOpenTheReviewAfterItClosed()
    {
        var code = Regex.Replace(SourceTree.Read(@"src\PodWin.App\ContainerDetailsDialog.xaml.cs"), @"\s+", " ");
        var click = Regex.Match(code, @"private void Shell_Click\(.*?\) \{(?<body>.*?)\} private ").Groups["body"].Value;

        Assert.Contains("containers.RequestShell(row); Hide();", click, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"OpenShellAsync|Launcher|LaunchAsync", click);
    }

    [Fact]
    public void ThePathFieldTakesTheSpacesOffAnEndThroughTheModelWhenItLosesTheFocusAndTrimsNothingElse()
    {
        var view = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ShellChoiceView.xaml"));
        var box = Assert.Single(
            view.Descendants(presentation + "TextBox"), item => (string?)item.Attribute(xaml + "Name") == "PathBox");
        var code = Regex.Replace(SourceTree.ReadCode(@"src\PodWin.App\ShellChoiceView.xaml.cs"), @"\s+", " ");

        Assert.Equal("PathBox_LostFocus", (string?)box.Attribute("LostFocus"));
        Assert.Contains("ShellReviewModel.WithoutOuterSpaces(PathBox.Text)", code, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.Trim(Start|End)?\(", code);
        Assert.DoesNotMatch(@"\.Trim(Start|End)?\(", SourceTree.ReadCode(@"src\PodWin.Presentation\ContainerShellTypes.cs"));
    }

    // The decisions are in Presentation and have their own tests. What a source guard can still tell is that the window and the
    // flyout call those decisions with the list of shells and with the session that closes, and decide nothing of their own.
    [Fact]
    public void TheWindowAndTheFlyoutAskDisconnectAndSwitchThroughTheTestedDecisions()
    {
        var window = Regex.Replace(SourceTree.ReadCode(@"src\PodWin.App\MainWindow.xaml.cs"), @"\s+", " ");
        var flyout = Regex.Replace(SourceTree.ReadCode(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs"), @"\s+", " ");

        Assert.Equal(1, Regex.Count(window, Regex.Escape("SessionConsentText.DisconnectQuestion(strings, session, openShells)")));
        Assert.Equal(1, Regex.Count(window, Regex.Escape("SessionConsentText.ConnectOrSwitch(strings, selected, current, openShells)")));
        Assert.DoesNotMatch(@"SessionConsentText\.(Disconnect|Switch|Connect)\(", window);
        Assert.Equal(2, Regex.Count(flyout, Regex.Escape("DisconnectFlow.RunAsync(DisconnectQuestion(), Disconnect)")));
        Assert.DoesNotMatch(@"if \(confirmed\)", flyout);
    }
}
