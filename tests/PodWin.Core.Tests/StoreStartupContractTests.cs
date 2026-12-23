using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PodWin.App.StoreStartup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Source contracts for the Store-only launch-at-sign-in setting. They prove the shipped artifacts agree with each
// other; they do not prove that Windows registers or honors the task, which needs a native packaged run.
public sealed class StoreStartupContractTests
{
    private static readonly XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly string[] userVisibleAttributes =
    [
        "Text", "Content", "Title", "Message", "Header", "PlaceholderText", "ToolTipService.ToolTip",
        "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.FullDescription"
    ];

    private static readonly string[] unsupportedStartupMechanisms =
    [
        @"Microsoft\.Win32", @"CurrentVersion\\+Run", "schtasks", @"SpecialFolder\.(Common)?Startup",
        @"Process\.Start|ProcessStartInfo", "LocalSettings", @"settings\.json"
    ];

    private static readonly string[] expectedSources =
    [
        "LaunchAtSignInSection.xaml", "LaunchAtSignInSection.xaml.cs", "LaunchAtSignInViewModel.cs",
        "NativeSmokeStartupTask.cs", "StartupTaskService.cs", "WindowsStartupTask.cs"
    ];

    [Fact]
    public void ManifestDeclaresOneStartupTaskWhoseIdMatchesTheIdTheAppOpens()
    {
        var (_, _, task) = DeclaredStartupTask();

        var declared = (string?)task.Attribute("TaskId");
        Assert.True(
            declared == StartupTaskService.TaskId,
            $"Package.appxmanifest declares TaskId '{declared}' but StartupTaskService opens '{StartupTaskService.TaskId}'; StartupTask.GetAsync would fail at run time.");
    }

    [Fact]
    public void ManifestStartupTaskIsOptInSoNothingStartsBeforeTheUserAgrees()
    {
        var (_, _, task) = DeclaredStartupTask();

        var enabled = (string?)task.Attribute("Enabled");
        Assert.True(
            enabled is not null && !XmlConvert.ToBoolean(enabled),
            $"Package.appxmanifest StartupTask Enabled is '{enabled}'; it must be false so PodWin starts at sign-in only after the user agrees in Settings.");
        Assert.False(
            string.IsNullOrWhiteSpace((string?)task.Attribute("DisplayName")),
            "Package.appxmanifest StartupTask needs a DisplayName; Windows shows it in Settings > Apps > Startup and Task Manager.");
    }

    [Fact]
    public void ManifestStartupTaskLaunchesTheSameExecutableAndEntryPointAsTheApp()
    {
        var (application, extension, _) = DeclaredStartupTask();
        var project = XDocument.Parse(Read("Contracts", "PodWin.App.csproj")).Root!;
        var assemblyName = Assert.Single(project.Descendants("AssemblyName")).Value;

        // The packaging build expands $targetnametoken$ only on the Application element. In the extension it stays
        // literal and MakeAppx rejects the package, so the extension names the assembly executable itself.
        Assert.Equal("$targetnametoken$.exe", (string?)application.Attribute("Executable"));
        Assert.Equal($"{assemblyName}.exe", (string?)extension.Attribute("Executable"));
        Assert.Equal((string?)application.Attribute("EntryPoint"), (string?)extension.Attribute("EntryPoint"));
    }

    [Theory]
    [InlineData("StoreStartup")]
    [InlineData("StoreUpdates")]
    public void DirectBuildsRemoveTheStoreOnlySources(string folder)
    {
        var project = XDocument.Parse(Read("Contracts", "PodWin.App.csproj")).Root!;
        var direct = Assert.Single(project.Elements("ItemGroup"),
            group => (string?)group.Attribute("Condition") == "'$(PodWinChannel)' == 'Direct'" &&
                group.Elements("Compile").Any(item =>
                    ((string?)item.Attribute("Remove"))?.StartsWith(folder + @"\", StringComparison.Ordinal) == true));

        Assert.Contains(direct.Elements("Compile"), item => (string?)item.Attribute("Remove") == folder + @"\**\*.cs");
        Assert.Contains(direct.Elements("Page"), item => (string?)item.Attribute("Remove") == folder + @"\**\*.xaml");
    }

    [Fact]
    public void DirectSettingsOffersTheUpdaterAndNeverTheStoreStartupSection()
    {
        var view = ChannelView(Read("Contracts", "SettingsPage.xaml.cs"), "PODWIN_DIRECT");

        Assert.Contains("DirectUpdates.UpdatesSection", view);
        Assert.DoesNotContain("StoreStartup", view);
        Assert.DoesNotContain("LaunchAtSignIn", view);
        Assert.DoesNotContain("StoreUpdates", view);
    }

    [Fact]
    public void StoreSettingsOffersTheStartupSectionAndNeverTheDirectUpdater()
    {
        var view = ChannelView(Read("Contracts", "SettingsPage.xaml.cs"), "PODWIN_STORE");

        Assert.Contains("StoreStartup.LaunchAtSignInSection", view);
        Assert.Contains("DistributionContent.Content ??= new StoreUpdates.StoreUpdatesCard()", view);
        Assert.DoesNotContain("DirectUpdates", view);
        Assert.DoesNotContain("UpdatesSection", view);
        Assert.DoesNotContain("pages.Updates", view);
    }

    [Fact]
    public void WindowsAdapterMapsEachStartupTaskStateToItsNamedStateAndAnythingElseToUnknown()
    {
        var source = Read("StoreStartup", "WindowsStartupTask.cs");
        var arms = Regex.Matches(source, @"StartupTaskState\.(?<windows>\w+)\s*=>\s*LaunchAtSignInState\.(?<ours>\w+)")
            .Select(match => (Windows: match.Groups["windows"].Value, Ours: match.Groups["ours"].Value))
            .ToList();

        Assert.All(arms, arm => Assert.True(
            arm.Windows == arm.Ours,
            $"WindowsStartupTask.cs maps StartupTaskState.{arm.Windows} to LaunchAtSignInState.{arm.Ours}."));
        Assert.Equal(
            Enum.GetNames<LaunchAtSignInState>().Where(name => name != nameof(LaunchAtSignInState.Unknown)).Order(),
            arms.Select(arm => arm.Windows).Order());
        Assert.Contains("_ => LaunchAtSignInState.Unknown", source);
    }

    [Fact]
    public void StartupIsRequestedOnlyThroughTheSupportedManifestTask()
    {
        var sources = StartupSources();

        Assert.Equal(expectedSources.Order(), sources.Select(source => source.Name).Order());
        foreach (var (name, text) in sources)
        {
            foreach (var pattern in unsupportedStartupMechanisms)
            {
                Assert.False(
                    Regex.IsMatch(text, pattern),
                    $"StoreStartup\\{name} matches '{pattern}'. Store startup uses the manifest StartupTask only: no registry Run key, scheduled task, Startup folder, separate launcher process (Process.Start), or PodWin-owned setting.");
            }
        }
    }

    [Fact]
    public void SignInLaunchTakesTheSameStartupPathAsAnyOtherLaunch()
    {
        // The consent dialog and docs promise that a sign-in launch behaves like opening PodWin yourself. That holds
        // only while the launch path has no branch for startup-task activation.
        foreach (var (folder, name) in new[] { ("StartupSources", "Program.cs"), ("StartupSources", "App.xaml.cs"), ("ShellSource", "MainWindow.xaml.cs") })
        {
            Assert.False(
                Regex.IsMatch(Read(folder, name), "StartupTask|LaunchAtSignIn|StoreStartup"),
                $"{name} now treats a sign-in launch differently. Update LaunchAtSignInConsentMessage and the start-at-sign-in docs, which say it behaves like any other launch.");
        }
    }

    [Fact]
    public void StartupTextUsesExactlyTheLocalizedResourcesThatAreDefined()
    {
        var requested = new List<string>();
        var unused = new UnusedStartupDependencies();
        _ = new LaunchAtSignInViewModel(new ResourceStrings(key =>
        {
            requested.Add(key);
            return key;
        }), unused, unused);
        _ = DistributionConsentText.StoreStartup(new ResourceStrings(key =>
        {
            requested.Add(key);
            return key;
        }));
        var used = requested.Where(key => key.StartsWith("LaunchAtSignIn", StringComparison.Ordinal))
            .Distinct().Order().ToList();
        var defined = XDocument.Parse(Read("Localization", "Resources.resw")).Root!.Elements("data")
            .Select(data => (string?)data.Attribute("name"))
            .OfType<string>()
            .Where(name => name.StartsWith("LaunchAtSignIn", StringComparison.Ordinal))
            .Order()
            .ToList();

        Assert.Equal(defined, used);
        Assert.All(used, key => Assert.False(
            string.IsNullOrWhiteSpace(LocalizationTests.English.GetString(key)),
            $"Resources.resw entry {key} is empty."));
    }

    [Fact]
    public void SectionXamlBindsEveryVisibleStringToTheViewModelAndUsesNoLiteralColor()
    {
        foreach (var element in SectionXaml().DescendantsAndSelf())
        {
            foreach (var attribute in element.Attributes())
            {
                if (userVisibleAttributes.Contains(attribute.Name.LocalName))
                {
                    Assert.True(
                        attribute.Value.StartsWith("{x:Bind ViewModel.", StringComparison.Ordinal),
                        $"LaunchAtSignInSection.xaml {element.Name.LocalName}.{attribute.Name.LocalName} holds '{attribute.Value}'; user-visible text must come from localized resources through the view model.");
                }

                Assert.False(
                    attribute.Value.StartsWith('#'),
                    $"LaunchAtSignInSection.xaml {element.Name.LocalName}.{attribute.Name.LocalName} hard-codes '{attribute.Value}'; use theme resources.");
            }
        }
    }

    [Fact]
    public void SectionXamlWiresOneSwitchToTheViewModelAndNamesItForAutomation()
    {
        var root = SectionXaml();
        var toggle = Named(root, "StartupToggle");

        Assert.DoesNotContain(root.Descendants(), element => element.Name.LocalName == "Button");
        Assert.Equal("ToggleSwitch", toggle.Name.LocalName);
        Assert.Null(toggle.Attribute("Header"));
        Assert.Equal("{x:Bind ViewModel.Heading}", (string?)toggle.Attribute("AutomationProperties.Name"));
        // x:Bind defaults to OneTime, so without OneWay the switch would never follow Windows or a declined consent.
        Assert.Equal("{x:Bind ViewModel.IsOn, Mode=OneWay}", (string?)toggle.Attribute("IsOn"));
        Assert.Equal("{x:Bind ViewModel.CanToggle, Mode=OneWay}", (string?)toggle.Attribute("IsEnabled"));
        Assert.Equal("OnToggled", (string?)toggle.Attribute("Toggled"));
        // The switch is disabled during a change, so it loses the focus and has to get it back. It gets back the focus
        // it had before the change; a mouse click leaves pointer focus, which shows no focus rectangle.
        AssertToggleRequestsOnlyUnreportedPositions(Read("StoreStartup", "LaunchAtSignInSection.xaml.cs"),
            "FocusRestorer.Restore(restoration, StartupToggle, focus);",
            "var focus = StartupToggle.FocusState == FocusState.Unfocused ? FocusState.Programmatic : StartupToggle.FocusState;");
    }

    // The restore keeps keyboard focus for every other caller. Only a caller that passes a focus state gets that one.
    [Fact]
    public void FocusRestorerKeepsKeyboardFocusUnlessACallerPassesTheFocusItHad()
    {
        var restorer = SourceTree.Read(@"src\PodWin.App\FocusRestorer.cs");
        var restore = Regex.Match(restorer, @"(?ms)^    public static void Restore\(.*?^    \}").Value;

        Assert.NotEmpty(restore);
        Assert.Contains("FocusRestoration state, Control target, FocusState focus = FocusState.Keyboard)", restore);
        Assert.Contains("target.Focus(focus);", restore);
        Assert.DoesNotContain("target.Focus(FocusState.Keyboard)", restore);
    }

    // Toggled also fires when x:Bind moves the switch, so the guard keeps that echo from becoming a request. Afterward
    // the switch is set from the view model in case the binding does not re-apply an unchanged value. Comments do not
    // count. beforeChange and afterward are statements that the handler may add around the request.
    internal static void AssertToggleRequestsOnlyUnreportedPositions(
        string source, string afterward = "", string beforeChange = "")
    {
        var start = source.IndexOf("private async void OnToggled(object sender, RoutedEventArgs e)", StringComparison.Ordinal);
        Assert.True(start >= 0, "OnToggled");
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal) + "\n    }".Length;
        var body = Regex.Replace(
            Regex.Replace(source[source.IndexOf('{', start)..end], @"//[^\r\n]*", ""), @"\s+", " ").Trim();
        var statements = new[]
            {
                "if (StartupToggle.IsOn == ViewModel.IsOn) return;", beforeChange,
                "await ViewModel.SetOnAsync(StartupToggle.IsOn);", "StartupToggle.IsOn = ViewModel.IsOn;", afterward,
            }
            .Where(statement => statement.Length > 0);
        Assert.Equal("{ " + string.Join(' ', statements) + " }", body);
    }

    [Fact]
    public void SectionXamlUpdatesStatusAndNoticeLiveAndAnnouncesTheStatusPolitely()
    {
        var root = SectionXaml();
        var status = Named(root, "StatusText");
        var notice = Named(root, "StartupNotice");

        // x:Bind defaults to OneTime, so without OneWay the status and notice would never follow the view model.
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal("Polite", (string?)status.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("InfoBar", notice.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.HasNotice, Mode=OneWay}", (string?)notice.Attribute("IsOpen"));
        Assert.Equal("{x:Bind ViewModel.Notice, Mode=OneWay}", (string?)notice.Attribute("Message"));
        Assert.Equal("Warning", (string?)notice.Attribute("Severity"));
        Assert.Equal("False", (string?)notice.Attribute("IsClosable"));
    }

    [Fact]
    public void SectionXamlKeepsStableUniqueAutomationIds()
    {
        var ids = SectionXaml().DescendantsAndSelf()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .OfType<string>()
            .ToList();

        Assert.Equal(
            ["LaunchAtSignInNotice", "LaunchAtSignInStatus", "LaunchAtSignInToggle"],
            ids.Order());
    }

    // Wiring only. What a visit's read and Cancel do is proved behaviorally in LaunchAtSignInViewModelTests.
    [Fact]
    public void SectionRefreshesOnLoadedAndOnlyEndsTheVisitOnUnloaded()
    {
        var source = Read("StoreStartup", "LaunchAtSignInSection.xaml.cs");

        Assert.Contains("Loaded += OnLoaded;", source);
        Assert.Contains("Unloaded += OnUnloaded;", source);
        Assert.StartsWith("await ViewModel.RefreshAsync(", HandlerBody(source, "OnLoaded"), StringComparison.Ordinal);
        Assert.Equal("ViewModel.Cancel()", HandlerBody(source, "OnUnloaded"));
    }

    [Fact]
    public void ConsentDialogDefaultsToCancelAndEnablesOnlyOnTheExplicitPrimaryAnswer()
    {
        var source = Read("StoreStartup", "LaunchAtSignInSection.xaml.cs");

        Assert.Contains("ContentDialogPresenter.ConfirmAsync(", source);
        Assert.Contains("DistributionConsentText.StoreStartup(strings)", source);
        Assert.DoesNotContain("ContentDialogPresenter.ShowAsync(", source);
        Assert.DoesNotContain("DefaultButton", source);
    }

    private static string Read(string folder, string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, folder, name));

    private static string HandlerBody(string source, string handler)
    {
        var start = source.IndexOf($"void {handler}(", StringComparison.Ordinal);
        Assert.True(start >= 0, handler);
        var body = source.IndexOf("=>", start, StringComparison.Ordinal) + 2;
        return source[body..source.IndexOf(';', body)].Trim();
    }

    private static XElement SectionXaml() => XDocument.Parse(Read("StoreStartup", "LaunchAtSignInSection.xaml")).Root!;

    private static XElement Named(XElement root, string name) =>
        Assert.Single(root.DescendantsAndSelf(), element => (string?)element.Attribute(xaml + "Name") == name);

    private static (XElement Application, XElement Extension, XElement Task) DeclaredStartupTask()
    {
        var package = XDocument.Parse(Read("Contracts", "Package.appxmanifest")).Root!;
        var application = Assert.Single(package.Descendants(foundation + "Application"),
            element => (string?)element.Attribute("Id") == "App");
        var declarations = package.Descendants()
            .Where(element => element.Name.LocalName == "Extension" && (string?)element.Attribute("Category") == "windows.startupTask")
            .ToList();
        Assert.True(
            declarations.Count == 1,
            $"Package.appxmanifest must declare exactly one windows.startupTask extension but declares {declarations.Count}.");

        var extension = declarations[0];
        Assert.True(
            extension.Parent is { } extensions && extensions.Name == foundation + "Extensions" && extensions.Parent == application,
            "Package.appxmanifest must declare the windows.startupTask extension under Application/Extensions.");
        var task = Assert.Single(extension.Elements(), element => element.Name.LocalName == "StartupTask");
        return (application, extension, task);
    }

    private static List<(string Name, string Text)> StartupSources() =>
        Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "StoreStartup"))
            .Select(path => (new FileInfo(path).Name, File.ReadAllText(path)))
            .ToList();

    // Evaluates only "#if SYMBOL", "#if !SYMBOL", "#else" and "#endif" so an unrecognized directive fails loudly
    // instead of being silently misread.
    internal static string ChannelView(string source, params string[] symbols)
    {
        var view = new List<string>();
        var open = new Stack<(bool Parent, bool Met)>();
        var active = true;
        foreach (var line in source.ReplaceLineEndings("\n").Split('\n'))
        {
            var text = line.Trim();
            if (!text.StartsWith('#'))
            {
                if (active)
                    view.Add(line);
                continue;
            }

            if (text.StartsWith("#if ", StringComparison.Ordinal))
            {
                var condition = text[4..].Trim();
                var negated = condition.StartsWith('!');
                var name = negated ? condition[1..].Trim() : condition;
                Assert.True(
                    Regex.IsMatch(name, @"^[A-Za-z_]\w*$"),
                    $"SettingsPage.xaml.cs uses a preprocessor condition this test does not evaluate: {text}");
                var met = symbols.Contains(name, StringComparer.Ordinal) != negated;
                open.Push((active, met));
                active = active && met;
            }
            else if (text == "#else")
            {
                var (parent, met) = open.Pop();
                open.Push((parent, met));
                active = parent && !met;
            }
            else if (text == "#endif")
            {
                active = open.Pop().Parent;
            }
            else
            {
                Assert.Fail($"SettingsPage.xaml.cs uses a preprocessor directive this test does not evaluate: {text}");
            }
        }

        Assert.Empty(open);
        return string.Join('\n', view);
    }

    private sealed class UnusedStartupDependencies : ILaunchAtSignInService, ILaunchAtSignInConsent
    {
        public Task<LaunchAtSignInState> GetStateAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<LaunchAtSignInState> EnableAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<LaunchAtSignInState> DisableAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ConfirmEnableAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
