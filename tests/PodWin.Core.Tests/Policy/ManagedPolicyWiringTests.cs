using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Policy;

/// <summary>
/// How the app puts the policy together: one registry key behind one seam, one shared <see cref="ManagedPolicy"/>, a fake
/// key in the smoke build, and a page that reads when it opens and then only when someone asks.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ManagedPolicyWiringTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void TheAppReadsThePolicyThroughOneSeamAndSharesOneReadingWithTheMainModel()
    {
        var services = new ServiceCollection();
        services.AddPolicyServices();
        var production = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IWslPolicyRegistry));
        // The registration of the real key is checked here and never built: no test reads the real registry.
        Assert.Equal(typeof(WindowsPolicyRegistry), production.ImplementationType);

        var fake = new FakePolicyRegistry().Key("", FakePolicyRegistry.DWord("AllowWSLContainer", 0));
        services.AddSingleton<IWslPolicyRegistry>(fake);
        services.AddSingleton<ICommandRunner>(new NeverRunner());
        services.AddSingleton<IRuntimePrerequisites, FakeRuntimePrerequisites>();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton(LocalizationTests.English);
        services.AddSingleton<WslcClient>();
        services.AddSingleton<MainViewModel>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var model = provider.GetRequiredService<MainViewModel>();
        var shared = provider.GetRequiredService<ManagedPolicy>();

        Assert.Same(shared, model.Policy);
        Assert.Empty(fake.Reads);
        model.EnvironmentPage.Managed.Refresh(report: false);
        Assert.Equal(["", WslPolicyReader.RegistryAllowlistKeyName], fake.Reads);
        Assert.Equal(WslPolicyState.Blocked, shared.Snapshot!.Containers.State);
        Assert.True(model.EnvironmentPage.Managed.IsVisible);
    }

    [Fact]
    public void TheAppCompositionAddsThePolicyServices()
    {
        var composition = SourceTree.Read(@"src\PodWin.App\AppServices.cs");

        Assert.Contains("services.AddPolicyServices();", composition, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSmokeRunnerOfTheAppIsTheScenarioWrapperAroundTheSmokeRuntime()
    {
        var composition = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");

        // Only the smoke branch compiles this line, and without the wrapper no scenario can make WSLc refuse a call after discovery.
        // It keeps the text AddSingleton<ICommandRunner> that NativeRuntimeSandboxRowTests uses to find the smoke branch.
        Assert.Contains(
            "#if PODWIN_UI_SMOKE\n        services.AddSingleton<ICommandRunner>(NativeSmokePolicy.WrapRunner(NativeSmokeRuntime.Instance));",
            composition, StringComparison.Ordinal);
    }

    [Fact]
    public void NoTimerAndNoWatcherReadsThePolicy()
    {
        var sources = new[]
        {
            @"src\PodWin.Core\Policy\WindowsPolicyRegistry.cs", @"src\PodWin.Core\Policy\WslPolicyReader.cs",
            @"src\PodWin.Presentation\ManagedPolicy.cs", @"src\PodWin.Presentation\ManagedPolicyViewModel.cs",
            @"src\PodWin.Presentation\ManagedSetupNotice.cs", @"src\PodWin.App\AppServices.Policy.cs",
            @"src\PodWin.App\EnvironmentPage.xaml.cs", @"src\PodWin.App\NativeSmokePolicy.cs"
        };
        var forbidden = new[]
        {
            "DispatcherTimer", "System.Threading.Timer", "PeriodicTimer", "new Timer", "FileSystemWatcher",
            "RegNotifyChangeKeyValue", "ManagementEventWatcher", "RegistryMonitor", "DispatcherQueueTimer"
        };

        foreach (var source in sources)
        {
            var code = SourceTree.ReadCode(source);
            Assert.All(forbidden, word => Assert.DoesNotContain(word, code, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void TheOnlyCallersOfThePolicyReadInTheWholeSourceAreThePageAndTheDiscovery()
    {
        // Any new caller is a new moment at which PodWin reads the policy, whatever it uses to wait, so the callers of
        // ManagedPolicy.Refresh and of the model's Refresh are counted in every source file of the app.
        var root = SourceTree.Root();
        var callers = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal) && !path.Contains(@"\bin\", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path))
            .Select(relative => (File: relative, Calls: Regex.Count(SourceTree.ReadCode(relative), @"(?:[Pp]olicy|Managed)\.Refresh\(")))
            .Where(source => source.Calls > 0)
            .OrderBy(source => source.File, StringComparer.Ordinal)
            .ToArray();

        // The page: when it opens and when the person chooses Refresh. The main model: discovery. The section's model:
        // the one place that calls the policy itself.
        Assert.Equal(
            [
                (@"src\PodWin.App\EnvironmentPage.xaml.cs", 2),
                (@"src\PodWin.Presentation\MainViewModel.cs", 1),
                (@"src\PodWin.Presentation\ManagedPolicyViewModel.cs", 1)
            ],
            callers);
    }

    [Fact]
    public void TheLimitsOfTheGuideNameTheMomentsAtWhichPodWinReadsThePolicy()
    {
        var guide = Regex.Replace(SourceTree.Read(@"docs\user-guide.rst"), @"\s+", " ");

        // The callers above are the page, when it opens and on Refresh, and discovery. Pull image reads when it opens.
        Assert.Contains(
            "PodWin shows three of your organization's WSL policies and can't change them. It reads them only when " +
            "**Environment** opens, when you select **Refresh** in **Managed by your organization**, when you open " +
            "**Pull image**, and when it checks for sessions.",
            guide, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEnvironmentPageReadsThePolicyWhenItOpensAndNowhereElse()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\EnvironmentPage.xaml.cs");
        var opens = Regex.Match(code, @"(?s)protected override void OnNavigatedTo\(.*?\n    \}");

        Assert.True(opens.Success);
        Assert.Contains("ViewModel.Managed.Refresh(report: false);", opens.Value, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(code, @"Managed\.Refresh\("));
        Assert.Contains("private void ManagedPolicyRefresh_Click(object sender, RoutedEventArgs e) => ViewModel.Managed.Refresh();", code, StringComparison.Ordinal);
    }

    [Fact]
    public void DiscoveryReadsThePolicyBeforeItAsksWslc()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.Presentation\MainViewModel.cs");

        var read = code.IndexOf("Policy.Refresh();", StringComparison.Ordinal);
        var check = code.IndexOf("prerequisites.CheckAsync(", StringComparison.Ordinal);
        Assert.True(read > 0 && read < check);
        Assert.Equal(1, Regex.Count(code, @"Policy\.Refresh\("));
    }

    [Fact]
    public void TheEnvironmentSectionHidesItselfLaysTheListOutInThePageAndWrapsLongNames()
    {
        var page = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "EnvironmentPage.xaml"));
        var section = Assert.Single(page.Descendants(presentation + "Border"),
            element => Id(element) == "EnvironmentManagedSection");
        var list = Assert.Single(page.Descendants(presentation + "ListView"),
            element => Id(element) == "EnvironmentManagedRegistryList");
        var template = Assert.Single(list.Descendants(presentation + "TextBlock"));
        var refresh = Assert.Single(page.Descendants(presentation + "Button"), element => Id(element) == "EnvironmentManagedRefresh");
        var copy = Assert.Single(page.Descendants(presentation + "Button"), element => Id(element) == "EnvironmentManagedCopyList");

        Assert.Contains("ViewModel.Managed.IsVisible", (string?)section.Attribute("Visibility"), StringComparison.Ordinal);
        // The page has one viewport and no element of it has a size (ResponsivePageSourceContractTests), so a long list
        // lays out in full and the page scrolls. The list has no scroller of its own.
        Assert.Null(list.Attribute("MaxHeight"));
        Assert.Equal("Disabled", (string?)list.Attribute("ScrollViewer.VerticalScrollMode"));
        Assert.Equal("Wrap", (string?)template.Attribute("TextWrapping"));
        Assert.Null(template.Attribute("TextTrimming"));
        Assert.Equal("True", (string?)template.Attribute("IsTextSelectionEnabled"));
        Assert.Equal("None", (string?)list.Attribute("SelectionMode"));
        Assert.Equal("ManagedPolicyRefresh_Click", (string?)refresh.Attribute("Click"));
        Assert.Equal("ManagedPolicyCopyList_Click", (string?)copy.Attribute("Click"));
        Assert.Contains("ViewModel.Managed.RefreshAccessibleName", (string?)refresh.Attribute("AutomationProperties.Name"), StringComparison.Ordinal);
        Assert.Contains("ViewModel.Managed.CopyListAccessibleName", (string?)copy.Attribute("AutomationProperties.Name"), StringComparison.Ordinal);
        // A name that is typed in XAML is not translated.
        Assert.DoesNotContain(page.Descendants(), element => ((string?)element.Attribute(xaml + "Uid"))?.StartsWith("Managed", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void EachPolicyRowIsOneTabStopNamedByTheSentenceOfTheModelAndCopyListGoesWithTheList()
    {
        var page = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "EnvironmentPage.xaml"));
        var rows = Assert.Single(page.Descendants(presentation + "ItemsControl"), element => Id(element) == "EnvironmentManagedRows");
        var row = Assert.Single(rows.Descendants(presentation + "ListViewItem"));
        var copy = Assert.Single(page.Descendants(presentation + "Button"), element => Id(element) == "EnvironmentManagedCopyList");
        var withList = Assert.IsType<XElement>(copy.Parent);

        // A row is a list item with the whole sentence as its name, and the keyboard stops on it and not on the control around it.
        Assert.Equal("{x:Bind PolicyAutomationId}", Id(row));
        Assert.Equal("{x:Bind AccessibleName}", (string?)row.Attribute("AutomationProperties.Name"));
        Assert.Equal("True", (string?)row.Attribute("IsTabStop"));
        Assert.Equal("False", (string?)rows.Attribute("IsTabStop"));
        // Copy list sits with the list, and both are away while no list is set, where the button could do nothing.
        Assert.Contains("ViewModel.Managed.HasRegistries", (string?)withList.Attribute("Visibility"), StringComparison.Ordinal);
        Assert.Contains(withList.Elements(presentation + "ListView"), list => Id(list) == "EnvironmentManagedRegistryList");
    }

    [Fact]
    public void TheStatusLineOfTheSectionSpeaksThroughTheSharedHelperLikeTheOtherCopyStatusLines()
    {
        var page = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "EnvironmentPage.xaml"));
        var status = Assert.Single(page.Descendants(presentation + "TextBlock"), element => Id(element) == "EnvironmentManagedStatus");

        // A TextBlock never raises the live-region event, so LiveSetting alone would say nothing.
        Assert.Equal("Polite", LiveRegionSource.Announces(status));
        Assert.Null(status.Attribute("AutomationProperties.LiveSetting"));
        Assert.Contains("ViewModel.Managed.IsStatusVisible", (string?)status.Attribute("Visibility"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSetupCardChangesOneLineOfApplyingTheCardAndTheFirstStepsTextBindingOnly()
    {
        var code = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var shell = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml");

        Assert.Equal(1, Regex.Count(code, @"ManagedSetupNotice\."));
        Assert.Contains(
            "                : FirstRunPrerequisiteState.NeedsAttention;\n" +
            "        // The organization may have turned off WSL containers. The first step says so, and no session action is offered.\n" +
            "        prerequisites = ManagedSetupNotice.Gate(prerequisites, viewModel.ManagedSetup.Update());\n",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "Text=\"{x:Bind presentation:ManagedSetupNotice.Choose(viewModel.ManagedSetup.IsBlocked, viewModel.ManagedSetup.Message, firstRun.PrerequisiteStatus), Mode=OneWay}\"",
            shell, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(shell, @"ManagedSetupNotice"));
    }

    [Fact]
    public void AWslcRefusalAtCreateSessionIsHandedToThePolicyBeforeTheCardAppliesItAndNowhereElseInTheShell()
    {
        var code = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var report = Regex.Match(code, @"(?s)private void ReportSessionFlow\(SessionLaunchFlowState state\)\n    \{.*?\n    \}\n");

        Assert.True(report.Success);
        Assert.Contains(
            "        if (sessionFlow.RefusedByPolicy)\n" +
            "        {\n" +
            "            viewModel.Policy.NoteAnswer(WslcContainersAnswer.Refused);\n" +
            "            ApplyFirstRunSetup();\n" +
            "        }\n",
            report.Value, StringComparison.Ordinal);
        // The only other answer of WSLc that the policy hears is the one of discovery, in the main model.
        Assert.Equal(1, Regex.Count(code, @"Policy\.NoteAnswer\("));
    }

    [Fact]
    public void TheSmokeBuildDefaultsToNoPolicyAndTheScenariosEachHaveTheirOwn()
    {
        var none = new WslPolicyReader(NativeSmokePolicy.CreateRegistry([])).Read();
        var picker = new WslPolicyReader(NativeSmokePolicy.CreateRegistry([NativeSmokeImagePicker.ScenarioArgument])).Read();
        var managed = new WslPolicyReader(NativeSmokePolicy.CreateRegistry([NativeSmokePolicy.ManagedArgument])).Read();

        Assert.Equal(WslPolicyState.NotConfigured, none.Containers.State);
        Assert.Equal(WslPolicyState.NotConfigured, none.PrivilegedContainers.State);
        Assert.Equal(RegistryAllowlistState.NotConfigured, none.Registries.State);
        Assert.Equal(["mcr.microsoft.com", "docker.io", "example.invalid"], picker.Registries.Entries.Select(entry => entry.Value));
        Assert.Equal(WslPolicyState.NotConfigured, picker.Containers.State);
        Assert.Equal(WslPolicyState.Blocked, managed.Containers.State);
        Assert.Equal(new WslPolicyValue(WslPolicyState.CouldNotRead, WslPolicyReadFailure.WrongType), managed.PrivilegedContainers);
        Assert.Equal(200, managed.Registries.Entries.Length);
        Assert.Equal(253, managed.Registries.Entries[0].Value.Length);
        Assert.Equal(NativeSmokeManagedPolicyRegistry.Registries, managed.Registries.Entries.Select(entry => entry.Value));
        Assert.Equal(200, NativeSmokeManagedPolicyRegistry.Registries.Distinct().Count());
    }

    [Fact]
    public void TheSmokeClipboardTakesOnlyTheListsOfTheScenariosAndOnlyPrivately()
    {
        var clipboard = new NativeSmokePolicyClipboard();

        Assert.False(clipboard.TrySetText(NativeSmokeManagedPolicyRegistry.ListText, new(IsAllowedInHistory: true, IsRoamable: false)));
        Assert.False(clipboard.TrySetText("anything else", ClipboardWriteOptions.Private));
        Assert.Equal(0, clipboard.Writes);

        Assert.True(clipboard.TrySetText(NativeSmokeManagedPolicyRegistry.ListText, ClipboardWriteOptions.Private));
        Assert.True(clipboard.TrySetText("mcr.microsoft.com" + Environment.NewLine + "docker.io", ClipboardWriteOptions.Private));
        Assert.Equal(2, clipboard.Writes);
        Assert.Equal("mcr.microsoft.com" + Environment.NewLine + "docker.io", clipboard.Text);
    }

    [Fact]
    public async Task TheManagedScenarioLetsTheFirstDiscoveryThroughAndRefusesEveryLaterCallAsWslcDoes()
    {
        var inner = new RecordingRunner();
        string[] discovery = ["info", "--format", "json"];
        string[] other = ["--session", "UI smoke", "container", "list"];

        Assert.Same(inner, NativeSmokePolicy.WrapRunner(inner, []));
        var runner = NativeSmokePolicy.WrapRunner(inner, [NativeSmokePolicy.ManagedArgument]);

        var first = await runner.RunAsync(discovery, CancellationToken.None);
        var second = await runner.RunAsync(discovery, CancellationToken.None);
        var unrelated = await runner.RunAsync(other, CancellationToken.None);
        var inspect = await runner.RunAsync(["--session", "UI smoke", "image", "list", "--format", "json"], CancellationToken.None);

        Assert.Equal(0, first.ExitCode);
        // WSLc refuses every call once the policy took effect, not only discovery, so no later step can pass by luck.
        Assert.All(new[] { second, unrelated, inspect }, refused =>
        {
            Assert.Equal(1, refused.ExitCode);
            Assert.Equal(WslcCommandFailureKind.ContainersBlockedByPolicy,
                new WslcCommandException(refused.ExitCode, refused.StandardError).FailureKind);
        });
        Assert.Equal([discovery], inner.Calls);

        // Before the first discovery nothing is refused: the scenario starts the way it did before the policy took effect.
        var earlyInner = new RecordingRunner();
        var early = NativeSmokePolicy.WrapRunner(earlyInner, [NativeSmokePolicy.ManagedArgument]);
        Assert.Equal(0, (await early.RunAsync(other, CancellationToken.None)).ExitCode);
        Assert.Equal([other], earlyInner.Calls);
    }

    [Fact]
    public void TheSmokePayloadGateAndTheProjectKeepTheFakesOutOfProduction()
    {
        var gate = SourceTree.Read(@"tools\Test-UiSmokePayload.ps1");
        var project = SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj");

        foreach (var type in new[]
                 {
                     "NativeSmokePolicy", "NativeSmokePolicyRegistry", "NativeSmokeManagedPolicyRegistry",
                     "NativeSmokeContainersRefusingRunner", "NativeSmokePolicyClipboard"
                 })
            Assert.Contains($"'{type}'", gate, StringComparison.Ordinal);
        Assert.Contains("<Compile Remove=\"NativeSmokePolicy.cs\" />", project, StringComparison.Ordinal);
        var smokeOnly = SourceTree.Read(@"src\PodWin.App\AppServices.Policy.cs").ReplaceLineEndings("\n");
        Assert.Contains("#if PODWIN_UI_SMOKE\n        NativeSmokePolicy.Register(services);\n#else", smokeOnly, StringComparison.Ordinal);
    }

    private static string? Id(XElement element) => (string?)element.Attribute("AutomationProperties.AutomationId");

    private sealed class NeverRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The test never runs WSLc.");
    }

    private sealed class RecordingRunner : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add([.. arguments]);
            return Task.FromResult(new CommandResult(0, "{}", ""));
        }
    }
}
