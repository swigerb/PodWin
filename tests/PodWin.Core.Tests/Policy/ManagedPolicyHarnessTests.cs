using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Core.Policy;

namespace PodWin.Core.Tests.Policy;

/// <summary>
/// The -ManagedPolicy journey needs a VM, so it can't run with the tests. These tests tie it to what the app and its fake
/// really have: the ids it looks for exist, the texts it reads exist, its numbers are the numbers of the fake, and its
/// launch argument is the one that the app reads.
/// </summary>
public sealed class ManagedPolicyHarnessTests
{
    private static readonly Lazy<string> appText = new(() => string.Join('\n',
        new[] { @"src\PodWin.App", @"src\PodWin.Presentation" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), folder), "*.*", SearchOption.AllDirectories))
            .Where(path => path.EndsWith(".xaml", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
            .Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal) && !path.Contains(@"\bin\", StringComparison.Ordinal))
            .Select(File.ReadAllText)));

    // The functions of the journey, as the expanded harness has them: from the first of them to the end of the last.
    private static string Journey()
    {
        var harness = HarnessSource.ReadSource();
        var start = harness.IndexOf("function Get-ManagedPolicyLongestRegistry", StringComparison.Ordinal);
        Assert.True(start >= 0, "The harness has no -ManagedPolicy journey.");
        var last = harness.IndexOf("function Assert-ManagedPolicyNotConfigured", start, StringComparison.Ordinal);
        Assert.True(last > start, "The last function of the journey is missing.");
        var journey = harness.IndexOf("function Assert-ManagedPolicyJourney", start, StringComparison.Ordinal);
        Assert.True(journey > start && journey < last, "The journey function is missing or comes after the visit that says Not configured.");
        var end = harness.IndexOf("\nfunction ", last + 10, StringComparison.Ordinal);
        return harness[start..(end < 0 ? harness.Length : end)];
    }

    private static string WithoutResourceKeys(string text) =>
        Regex.Replace(text, @"Get-ResourceValue '[A-Za-z.]+'", "Get-ResourceValue ''");

    [Fact]
    public void EveryIdTheJourneyLooksForIsInThePageOrTheViewModel()
    {
        var ids = Regex.Matches(WithoutResourceKeys(Journey()), @"'(?<id>(?:Environment|FirstRun|Navigate)[A-Za-z]*)'")
            .Select(match => match.Groups["id"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.Contains("EnvironmentManagedRefresh", ids);
        Assert.Contains("EnvironmentManagedCopyList", ids);
        Assert.Contains("EnvironmentManagedContainers", ids);
        Assert.Contains("FirstRunCheckAgain", ids);
        Assert.Contains("FirstRunSessionAction", ids);
        Assert.All(ids, id => Assert.Contains($"\"{id}\"", appText.Value, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryTextTheJourneyReadsIsAnEnglishResource()
    {
        var resources = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .Select(element => (string)element.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        // A key is passed to a function or to a loop as often as it is read directly, so every quoted name counts.
        var keys = Regex.Matches(Journey(), @"'(?<key>(?:Managed|Wslc|DiscoveryNotice|FirstRunAction)[A-Za-z.]*)'")
            .Select(match => match.Groups["key"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.True(keys.Length >= 15, "The journey reads the texts of the section, the card and the notice.");
        Assert.All(keys, key => Assert.Contains(key, resources));
    }

    [Fact]
    public void TheJourneyExpectsWhatTheFakePolicyHolds()
    {
        var journey = Journey();
        var labels = Regex.Matches(journey, @"\('(?<letter>[a-d])' \* (?<count>\d+)\)")
            .Select(match => new string(match.Groups["letter"].Value[0], int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture)));
        var counts = Regex.Matches(journey, @"ManagedPolicyRegistriesAllowedMany'\) -f (?<count>\d+)")
            .Select(match => int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture))
            .ToArray();
        var pickerList = new WslPolicyReader(NativeSmokePolicy.CreateRegistry([NativeSmokeImagePicker.ScenarioArgument]))
            .Read().Registries.Entries.Length;

        Assert.Equal(NativeSmokeManagedPolicyRegistry.LongestRegistry, string.Join('.', labels));
        Assert.Equal(253, NativeSmokeManagedPolicyRegistry.LongestRegistry.Length);
        // The row of the list says how many registries the fake holds: 200 in this scenario, and in the visit at the end of
        // the -ImagePicker journey the ones of that fixture.
        Assert.Equal([NativeSmokeManagedPolicyRegistry.RegistryCount, pickerList], counts);
        Assert.Contains($"'{NativeSmokeManagedPolicyRegistry.Registries[1]}'", journey, StringComparison.Ordinal);
        // The last name of the list is the one that the journey scrolls the page to.
        Assert.Contains("'registry-{0:D3}.contoso.invalid' -f 200", journey, StringComparison.Ordinal);
        Assert.Equal(
            string.Format(CultureInfo.InvariantCulture, "registry-{0:D3}.contoso.invalid", 200),
            NativeSmokeManagedPolicyRegistry.Registries[NativeSmokeManagedPolicyRegistry.Registries.Count - 1]);
    }

    [Fact]
    public void TheJourneyReadsThePageTheWayUiAutomationSeesItAt200PercentTextInTheSmallestWindow()
    {
        var journey = Journey();
        var reader = journey[journey.IndexOf("function Show-ManagedPolicyElement", StringComparison.Ordinal)..];
        reader = reader[..reader.IndexOf("\nfunction ", 10, StringComparison.Ordinal)];

        // An element that is off screen has no rectangle, so nothing scrolls toward it: the page is read down a screen at a
        // time until some of the element shows, and only then is the element put in view.
        Assert.Contains("IsOffscreen", reader, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.ScrollAmount]::LargeIncrement", reader, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport $Find $Description", reader, StringComparison.Ordinal);
        // Visible-Name finds nothing that is off screen, so a wait on it could never scroll to what it waits for.
        Assert.DoesNotContain("Visible-Name", journey, StringComparison.Ordinal);
        // A list of 200 rows and a name of 253 characters are taller than the viewport at 200% text, so neither is ever
        // required to lie wholly inside it.
        Assert.DoesNotContain("Wait-InViewport { By-Id 'EnvironmentManagedRegistryList' }", journey, StringComparison.Ordinal);
        Assert.Contains("{ Find-ManagedPolicyRegistryText $longest } 'the text of the longest registry name, at the top of the list' -FromTop -SomeOfIt", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-InViewport {\n        $element = By-Id 'FirstRunPrerequisiteStatus'", journey.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        // The list has no scroll bar of its own: the page scrolls, and a scroll bar on the list is a failure.
        Assert.Contains("$own.Current.VerticallyScrollable", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("does not scroll inside the page", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void TheJourneyReadsTheWrapOfTheLongNameFromItsTextAndNotFromItsListItem()
    {
        var journey = HarnessSource.StripComments(Journey());
        var finder = journey[journey.IndexOf("function Find-ManagedPolicyRegistryText", StringComparison.Ordinal)..];
        finder = finder[..finder.IndexOf("\nfunction ", 10, StringComparison.Ordinal)];

        // The hosted run at 100% text failed with the whole name on screen and wrapped to three lines: the list item of the
        // long name (a ListViewItem has a minimum height) was about 57 DIP tall and the item of a short name 40, which is 1.4
        // times and not the 1.5 that was asked. The text of a name has no minimum height, so the journey measures the text:
        // the element of the type Text that has the name of the registry.
        Assert.Contains("[System.Windows.Automation.ControlType]::Text", finder, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.AutomationElement]::NameProperty, $Name", finder, StringComparison.Ordinal);
        Assert.Contains("$first = Wait-ManagedPolicyRegistryTextAtRest $longest", journey, StringComparison.Ordinal);
        Assert.Contains("$short = Show-ManagedPolicyElement { Find-ManagedPolicyRegistryText 'registry-002.contoso.invalid' }", journey, StringComparison.Ordinal);
        // A short name that the edge cuts off reads shorter, and then a long name that did not wrap would pass the comparison.
        Assert.DoesNotContain("'the text of the second registry of the list' -SomeOfIt", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Name 'registry-002.contoso.invalid'", journey, StringComparison.Ordinal);
        Assert.Contains("if ($firstBounds.Height -lt $shortHeight * 1.5)", journey, StringComparison.Ordinal);
        // The list item of the long name is only focused, so that the page shows the name, and the text is measured where it
        // rests: its rectangle is the same on three reads in a row.
        Assert.Contains("Show-Element $item", journey, StringComparison.Ordinal);
        Assert.Contains("$seen.Reads -ge 3", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePolicyReadByDiscoveryTakesAwayTheLineThatSaidWhenRefreshReadIt()
    {
        var journey = Journey().ReplaceLineEndings("\n");
        var refresh = journey.IndexOf("Invoke-Button 'EnvironmentManagedRefresh'\n    $readPrefix", StringComparison.Ordinal);
        var discover = journey.IndexOf("Invoke-Button 'EnvironmentDiscoverButton'", StringComparison.Ordinal);
        var gone = journey.IndexOf("if (-not (By-Id 'EnvironmentManagedStatus')) { $true }", StringComparison.Ordinal);

        Assert.True(refresh > 0 && refresh < discover && discover < gone, "Refresh, then discovery, then the line is gone.");
    }

    [Fact]
    public void TheImagePickerJourneyEndsWithTheVisitThatSaysNotConfigured()
    {
        var harness = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var picker = harness[harness.IndexOf("function Assert-ImagePickerJourney", StringComparison.Ordinal)..];
        picker = picker[..picker.IndexOf("\nfunction ", 10, StringComparison.Ordinal)];

        Assert.Contains(
            "    Assert-ImagePickerNoDispatch $pullTrace 'the whole image picker journey'\n" +
            "    # The policy of this fixture sets only a list of registries, so Environment is where the other two say Not configured.\n" +
            "    $script:phase = 'Environment says Not configured for the policies that are not set'\n" +
            "    Assert-ManagedPolicyNotConfigured\n" +
            "    Assert-ImagePickerNoDispatch $pullTrace 'the visit to Environment'\n",
            picker, StringComparison.Ordinal);
        var picked = new WslPolicyReader(NativeSmokePolicy.CreateRegistry([NativeSmokeImagePicker.ScenarioArgument])).Read();
        Assert.Equal(WslPolicyState.NotConfigured, picked.Containers.State);
        Assert.Equal(WslPolicyState.NotConfigured, picked.PrivilegedContainers.State);
        Assert.Equal(RegistryAllowlistState.Configured, picked.Registries.State);
    }

    [Fact]
    public void BothScenariosAreInTheListThatRunsAfterEveryPushAndTheCostPageCountsItsJobsRight()
    {
        var workflow = File.ReadAllText(Path.Combine(SourceTree.Root(), ".github", "workflows", "ui-journeys.yml"));

        Assert.Contains("'-ManagedPolicy', '-ManagedPolicy -MinimumSize'", workflow, StringComparison.Ordinal);
        // Both of them pass the plan's own check of a scenario.
        Assert.Matches("^-[A-Z][A-Za-z]+( +-?[A-Za-z0-9.-]+)*$", "-ManagedPolicy");
        Assert.Matches("^-[A-Z][A-Za-z]+( +-?[A-Za-z0-9.-]+)*$", "-ManagedPolicy -MinimumSize");

        // The plan splits the list into jobs of at most $size scenarios for each of the three modes of a push (100% text, 200%
        // text and 200% text in High Contrast), and a push adds one job at 100% text in High Contrast. The cost page says how many jobs that is, beside the four of Build and test.
        var list = Regex.Match(workflow, @"\$all = @\((?<body>.*?)\n {10}\)", RegexOptions.Singleline).Groups["body"].Value;
        var scenarios = Regex.Matches(list, @"'(?<name>[^']+)'").Select(match => match.Groups["name"].Value).ToArray();
        var size = int.Parse(Regex.Match(workflow, @"\$size = (?<size>\d+)").Groups["size"].Value, CultureInfo.InvariantCulture);
        var modes = Regex.Match(workflow, @"MODES: \$\{\{ inputs\.modes \|\| '(?<modes>[^']+)'").Groups["modes"].Value.Split(',');
        var contrast = Regex.Match(workflow,
            @"if \(\$env:GITHUB_EVENT_NAME -ceq 'push'\) \{\s+\$contrast = (?<list>[^\n]+)\n\s+\$jobs \+= @\{ mode = 'HighContrast'; part = 1;");
        var extra = Regex.Matches(contrast.Groups["list"].Value, "'([^']+)'").Select(match => match.Groups[1].Value).ToArray();
        Assert.Contains("-SandboxDestinations", extra);
        Assert.DoesNotContain("HighContrast", modes);
        Assert.All(extra, name => Assert.Contains(name, scenarios));
        Assert.True(extra.Length <= size);
        var jobs = modes.Length * (int)Math.Ceiling(scenarios.Length / (double)size) + 1;
        var cost = Regex.Replace(File.ReadAllText(Path.Combine(SourceTree.Root(), "docs", "ci-cost.rst")), @"\s+", " ");

        Assert.Equal(scenarios.Length, scenarios.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains($"Its {jobs} jobs run beside the four of ``Build and test``", cost, StringComparison.Ordinal);
        Assert.True(jobs + 4 <= 20, "GitHub Free runs 20 jobs at once, and the cost page says that none of them waits.");
    }

    [Fact]
    public void TheScenarioIsSelectedLaunchedAndDispatchedByTheHarness()
    {
        var harness = HarnessSource.ReadSource();

        Assert.Contains("[switch] $ManagedPolicy,", harness, StringComparison.Ordinal);
        Assert.Contains(".PARAMETER ManagedPolicy", harness, StringComparison.Ordinal);
        Assert.Contains("'ManagedPolicy+MinimumSize' = 'ManagedPolicy'", harness, StringComparison.Ordinal);
        Assert.Contains($"if ($ManagedPolicy) {{ $startInfo.Arguments = '{NativeSmokePolicy.ManagedArgument}' }}", harness, StringComparison.Ordinal);
        Assert.Matches(@"\$phase = 'managed by your organization journey'\s+Assert-ManagedPolicyJourney\s+return", harness);
    }

    [Fact]
    public void TheDefaultEnvironmentVisitProvesThatTheSectionIsHidden()
    {
        var harness = HarnessSource.ReadSource();
        var actions = harness[harness.IndexOf("function Assert-EnvironmentActions {", StringComparison.Ordinal)..];

        Assert.Contains("(By-Id 'EnvironmentManagedRefresh') -or (By-Id 'EnvironmentManagedRows')", actions, StringComparison.Ordinal);
        Assert.Contains("Environment showed Managed by your organization although no policy is set.", actions, StringComparison.Ordinal);
    }

    [Fact]
    public void TheJourneyChecksTheCardOnBothSidesOfWslcsAnswerWithTheExactTrace()
    {
        var journey = Journey();

        // Create session first, while WSLc accepts although the policy says Blocked.
        Assert.True(
            journey.IndexOf("'FirstRunSessionAction'", StringComparison.Ordinal) <
            journey.IndexOf("'EnvironmentDiscoverButton'", StringComparison.Ordinal));
        // The refused discovery is the one that WSLc never saw: the gate is traced and the CLI call is not.
        Assert.Contains("$refusedTrace = \"$startupTrace,gate:Discover\"", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 \"$refusedTrace,gate:Discover\"", journey, StringComparison.Ordinal);
        // After a refusal the card offers no session and no storage action, and exactly one action: Check again. Each is
        // waited for, because the card applies the answer a moment after the notice shows.
        Assert.Contains("Wait-ManagedPolicyButtonAbsentOrDisabled 'FirstRunSessionAction'", journey, StringComparison.Ordinal);
        Assert.Contains("Wait-ManagedPolicyButtonAbsentOrDisabled 'FirstRunStorageAction'", journey, StringComparison.Ordinal);
        Assert.Contains("if ($enabled.Count -eq 1) { $enabled[0] }", journey, StringComparison.Ordinal);
        Assert.Contains("$action.Current.AutomationId -cne 'FirstRunCheckAgain'", journey, StringComparison.Ordinal);
        Assert.Contains("'FirstRunCheckAgain'", journey, StringComparison.Ordinal);

        // WSLc's acceptance stands until WSLc says otherwise: neither the first look at the card nor reading the policy
        // again may turn it into a refusal. A comment checks nothing, so the code without its comments is searched.
        var code = HarnessSource.StripComments(journey);
        Assert.Contains(
            "if (By-Name $blocked) { throw 'The setup card said that containers are turned off before WSLc refused anything.' }",
            code, StringComparison.Ordinal);
        Assert.Contains(
            "if (By-Name $blocked) { throw 'Reading the policy again turned the acceptance of WSLc into a refusal.' }",
            code, StringComparison.Ordinal);
    }
}
