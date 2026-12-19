using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    private const string sandboxDestination = "registry.npmjs.org";

    [Fact]
    public void SandboxDestinationsArgumentIsOptInAndRunsAlone()
    {
        var disabled = NativeSmokeRuntime.FromArguments([]);
        var enabled = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.SandboxDestinationsArgument]);

        Assert.False(disabled.IsSandboxDestinations);
        Assert.True(enabled.IsSandboxDestinations);
        foreach (var modifier in new[]
                 {
                     NativeSmokeRuntime.PseudoLocaleArgument,
                     NativeSmokeRuntime.RightToLeftArgument,
                     NativeSmokeRuntime.UnknownArchitectureArgument
                 })
        {
            Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
                [NativeSmokeRuntime.SandboxDestinationsArgument, modifier]));
        }
    }

    [Fact]
    public async Task SandboxDestinationsSeedsTwoRowsAndTracesOnlyCountsOfConfirmedChanges()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.SandboxDestinationsArgument]);
        var seeded = (await runtime.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes!;
        Assert.Equal(["pypi.org", "*.githubusercontent.com"], seeded.NetworkPolicy.AllowedHosts.ToArray());
        Assert.False(seeded.Enabled);
        Assert.Equal("", runtime.Trace);

        var added = new AgentSandboxSettings(
            seeded.Enabled, new NetworkPolicy([.. seeded.NetworkPolicy.AllowedHosts, sandboxDestination]),
            seeded.Limits, seeded.CpuCount, seeded.MemorySizeInMB);
        await runtime.SaveAsync(new AppSettings(AgentSandboxes: added), CancellationToken.None);
        var loaded = await runtime.LoadAsync(CancellationToken.None);
        Assert.Equal(["pypi.org", "*.githubusercontent.com", sandboxDestination],
            loaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(["settings:destinations:3"], runtime.Trace.Split(','));

        await runtime.SaveAsync(new AppSettings(AgentSandboxes: added), CancellationToken.None);
        Assert.Equal(["settings:destinations:3"], runtime.Trace.Split(','));

        await runtime.SaveAsync(new AppSettings(AgentSandboxes: seeded), CancellationToken.None);
        loaded = await runtime.LoadAsync(CancellationToken.None);
        Assert.Equal(["pypi.org", "*.githubusercontent.com"],
            loaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(["settings:destinations:3", "settings:destinations:2"], runtime.Trace.Split(','));
        Assert.DoesNotContain("pypi", runtime.Trace, StringComparison.Ordinal);
        Assert.DoesNotContain(sandboxDestination, runtime.Trace, StringComparison.Ordinal);

        var dark = NativeSmokeRuntime.FromArguments([]);
        Assert.Null((await dark.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes);
        await dark.SaveAsync(new AppSettings(AgentSandboxes: added), CancellationToken.None);
        Assert.DoesNotContain("destinations:", dark.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionBoundaryCannotExposeSandboxDestinationsFromTheSmokeArgument()
    {
        var project = XDocument.Parse(
            SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"));
        var productionRemovals = project
            .Descendants("Compile")
            .Where(element =>
                (string?)element.Attribute("Remove") == "NativeSmokeRuntime.cs")
            .ToArray();
        var removal = Assert.Single(productionRemovals);
        Assert.Equal("'$(Configuration)' != 'NativeSmoke'", (string?)removal.Parent!.Attribute("Condition"));
        Assert.False(SandboxEgressFeature.IsEnabled);

        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        var registration = "if (!SandboxEgressFeature.IsEnabled && " +
            "NativeSmokeRuntime.Instance.IsSandboxDestinations)\n" +
            "        {\n            services.AddSingleton<SandboxDestinationsViewModel>();\n        }";
        var registrationAt = services.IndexOf(registration, StringComparison.Ordinal);
        Assert.True(registrationAt >= 0, "The smoke-only destination registration was not found.");
        var smokeBranch = services.LastIndexOf("#if !PODWIN_UI_SMOKE", registrationAt, StringComparison.Ordinal);
        var branchElse = services.IndexOf("#else", smokeBranch, StringComparison.Ordinal);
        var branchEnd = services.IndexOf("#endif", branchElse, StringComparison.Ordinal);
        Assert.True(smokeBranch >= 0 && branchElse > smokeBranch && registrationAt > branchElse &&
            registrationAt < branchEnd, "The destination override escaped the NativeSmoke branch.");

        var productionServices = SourceTree.Read(
            @"src\PodWin.App\AppServices.Sandboxes.cs").ReplaceLineEndings("\n");
        Assert.Equal(1, Regex.Count(productionServices,
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);",
            RegexOptions.CultureInvariant));
        Assert.Matches(@"if \(SandboxEgressFeature\.IsEnabled\)\s*\{\s*" +
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);", productionServices);
        var page = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs");
        Assert.Contains(
            "DestinationCardVisibility = Destinations is null ? Visibility.Collapsed : Visibility.Visible;",
            page, StringComparison.Ordinal);
    }

    [Fact]
    public void SandboxDestinationsHarnessDispatchesConfirmationVisibilityRemovalAndTrace()
    {
        var startup = HarnessSource.ExpandedSourcePath();
        var script = File.ReadAllText(startup).ReplaceLineEndings("\n");
        Assert.Contains("[switch] $SandboxDestinations,", script, StringComparison.Ordinal);
        Assert.Contains(
            "if ($SandboxDestinations) { $startInfo.Arguments = '--native-smoke-sandbox-destinations' }",
            script, StringComparison.Ordinal);
        var argument = script.IndexOf(
            "if ($SandboxDestinations) { $startInfo.Arguments = '--native-smoke-sandbox-destinations' }",
            StringComparison.Ordinal);
        var launch = script.IndexOf("$process = Invoke-StartupProcess $startInfo",
            argument, StringComparison.Ordinal);
        var dispatch = script.IndexOf("Assert-SandboxDestinationsJourney", launch, StringComparison.Ordinal);
        Assert.True(argument < launch && launch < dispatch);

        var journey = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        var helper = FunctionBody(script, "function Add-SandboxDestinationViaUi(");
        var addOrder = new[]
        {
            "Set-UiValue 'SettingsSandboxDestinationInput' $Entry",
            "Invoke-Button 'SettingsSandboxDestinationAdd'",
            "'SandboxDestinationAddTitle'",
            "Visible-Name $title",
            "Invoke-Button 'PrimaryButton'",
        };
        AssertOrdered(helper, addOrder, "the add helper");

        // Each AC2 assertion must sit inside a Wait-ForUi predicate that throws on timeout.
        var countHelper = FunctionBody(script, "function Wait-SandboxDestinationCount(");
        Assert.Contains(
            "    $expectedCount = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationCount')) -f $Count, 64\n" +
            "    $null = Wait-ForUi {\n" +
            "        $element = By-Id 'SettingsSandboxDestinationCount'\n" +
            "        if ($element -and $element.Current.Name -ceq $expectedCount) { return $element }\n" +
            "    } \"the destination count $Count of 64\"\n",
            countHelper, StringComparison.Ordinal);
        var namesHelper = FunctionBody(script, "function Get-SandboxDestinationEntryNames {");
        Assert.Contains("'SettingsSandboxDestination_'", namesHelper, StringComparison.Ordinal);

        var seededRows =
            "    $null = Wait-ForUi {\n" +
            "        $names = @(Get-SandboxDestinationEntryNames)\n" +
            "        if ($names.Count -eq 2 -and $names[0] -ceq $seedName -and $names[1] -ceq $wildcardName) { return $names }\n" +
            "    } 'the two seeded destinations in order'\n";
        var wildcardPill =
            "    $null = Wait-ForUi {\n" +
            "        By-Id 'SettingsSandboxDestinationWildcard_wildcard_githubusercontent_com'\n" +
            "    } 'the wildcard destination pill'\n";
        var exactNoPill =
            "    if (By-Id 'SettingsSandboxDestinationWildcard_pypi_org') {\n" +
            "        throw 'The exact destination pypi.org showed a wildcard pill.'\n" +
            "    }\n";
        var addedNoPill =
            "    if (By-Id 'SettingsSandboxDestinationWildcard_registry_npmjs_org') {\n" +
            "        throw \"The exact destination '$entry' showed a wildcard pill.\"\n" +
            "    }\n";
        var addedTrace =
            "    $null = Wait-ForUi {\n" +
            "        $trace = @(Get-SandboxDestinationsTrace)\n" +
            "        if (($trace -join ',') -ceq 'settings:destinations:3') { return $trace }\n" +
            "    } 'the confirmed sandbox destination count trace'\n";
        var removedRow =
            "    $null = Wait-ForUi {\n" +
            "        -not (By-Id $removeId)\n" +
            "    } 'the removed sandbox destination row'\n";
        var removedTrace =
            "    $null = Wait-ForUi {\n" +
            "        $trace = @(Get-SandboxDestinationsTrace)\n" +
            "        if (($trace -join ',') -ceq 'settings:destinations:3,settings:destinations:2') { return $trace }\n" +
            "    } 'the sandbox destination removal count trace'\n";
        var ordered = new[]
        {
            "-f 'pypi.org'",
            "-f '*.githubusercontent.com'",
            seededRows,
            "    Wait-SandboxDestinationCount 2\n",
            wildcardPill,
            exactNoPill,
            "    Add-SandboxDestinationViaUi $entry\n",
            "SettingsSandboxDestinationsList",
            addedNoPill,
            "    Wait-SandboxDestinationCount 3\n",
            addedTrace,
            "    Invoke-Button $removeId\n",
            removedRow,
            "    Wait-SandboxDestinationCount 2\n",
            removedTrace,
        };
        AssertOrdered(journey, ordered, "the destinations journey");
        Assert.DoesNotContain("Wait-InViewport", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollIntoView", journey, StringComparison.Ordinal);
        Assert.Contains("$entry = 'registry.npmjs.org'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("destinations:confirmed", script, StringComparison.Ordinal);
        Assert.DoesNotContain("destinations:removed", script, StringComparison.Ordinal);
        Assert.Contains("'settings:destinations:'", FunctionBody(script, "function Get-SandboxDestinationsTrace {"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void SandboxDestinationsHarnessPinsNegativePathsTabOrderAndMinimumWindowContainment()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        static string Block(params string[] lines) => string.Join("\n", lines) + "\n";

        var idle = FunctionBody(script, "function Assert-SandboxDestinationsIdle(");
        Assert.Contains(Block(
            "    if ((By-Id 'CloseButton') -or (By-Id 'PrimaryButton')) {",
            "        throw \"A dialog was open after $Description.\"",
            "    }",
            "    Wait-SandboxDestinationCount 2",
            "    $trace = (@(Get-SandboxDestinationsTrace)) -join ','",
            "    if ($trace -cne $ExpectedTrace) {",
            "        throw \"$Description changed the destinations trace to '$trace'.\"",
            "    }"), idle, StringComparison.Ordinal);

        var rejected = FunctionBody(script, "function Assert-SandboxDestinationRejected(");
        Assert.Contains(Block(
            "    Set-UiValue 'SettingsSandboxDestinationInput' $Entry 'the invalid sandbox destination'",
            "    Invoke-Button 'SettingsSandboxDestinationAdd'",
            "    $expectedError = Get-ExpectedUiText (Get-ResourceValue $ErrorKey)",
            "    $null = Wait-ForUi {",
            "        $element = By-Id 'SettingsSandboxDestinationInputError'",
            "        if ($element -and $element.Current.Name -ceq $expectedError) { return $element }",
            "    } \"the $ErrorKey message\"",
            "    Assert-SandboxDestinationsIdle '' \"the invalid entry $Entry\""), rejected, StringComparison.Ordinal);

        var canceled = FunctionBody(script, "function Assert-SandboxDestinationCanceled(");
        Assert.Contains(Block(
            "    Set-UiValue 'SettingsSandboxDestinationInput' $Entry 'the cancelable sandbox destination'",
            "    Invoke-Button 'SettingsSandboxDestinationAdd'",
            "    $title = (Get-ExpectedUiText (Get-ResourceValue $TitleKey)) -f $TitleEntry",
            "    $null = Wait-ForUi { Visible-Name $title } \"the $TitleKey confirmation\"",
            "    Assert-FocusedId 'CloseButton' \"the $TitleKey default focus\"",
            "    Send-Chord @() $Key",
            "    $null = Wait-ForUi { -not (Visible-Name $title) } \"the $TitleKey confirmation to close\"",
            "    Assert-SandboxDestinationsIdle '' \"canceling $Entry\""), canceled, StringComparison.Ordinal);

        var tabs = FunctionBody(script, "function Assert-SandboxDestinationsTabOrder {");
        Assert.Contains(Block(
            "            if ($edit) { $edit.SetFocus() }",
            "            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement",
            "            if ($edit -and $focused -and [System.Windows.Automation.Automation]::Compare($focused, $edit)) {",
            "                return $focused",
            "            }"), tabs, StringComparison.Ordinal);
        Assert.Contains(Block(
            "    Send-Chord @() ([uint16] 0x09)",
            "    Assert-FocusedId 'SettingsSandboxDestinationAdd' 'Tab from the destination input'",
            "    Send-Chord @() ([uint16] 0x09)",
            "    Assert-FocusedId 'SettingsSandboxDestinationRemove_pypi_org' 'Tab from Add to the first row Remove'",
            "    Assert-SandboxDestinationsIdle '' 'Tab-only focus movement'"), tabs, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", tabs, StringComparison.Ordinal);

        var contained = FunctionBody(script, "function Assert-SandboxDestinationsContained(");
        Assert.Contains(Block(
            "    Set-DialogAppearance $Theme",
            "    $section = Wait-ForUi { By-Id 'SettingsSandboxDetails' } \"the $Theme sandbox settings section\"",
            "    $expander = $section.GetCurrentPattern(",
            "        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)",
            "    if ($expander.Current.ExpandCollapseState -ne",
            "        [System.Windows.Automation.ExpandCollapseState]::Expanded) {",
            "        $expander.Expand()",
            "    }",
            "    foreach ($id in @('SettingsSandboxDestinationInput', 'SettingsSandboxDestinationAdd',",
            "            'SettingsSandboxDestinationRemove_pypi_org')) {",
            "        $null = Wait-InViewport { By-Id $id } \"the $Theme minimum-window $id\"",
            "    }"), contained, StringComparison.Ordinal);

        var journey = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        var negatives = Block(
            "    Assert-SandboxDestinationRejected 'https://pypi.org/simple' 'SandboxDestinationErrorUrl'",
            "    Assert-SandboxDestinationRejected '192.0.2.1' 'SandboxDestinationErrorIpAddress'",
            "    Assert-SandboxDestinationRejected '2001:db8::1' 'SandboxDestinationErrorIpAddress'",
            "    Assert-SandboxDestinationCanceled '*.example.test' 'SandboxDestinationAddWildcardTitle' 'example.test' ([uint16] 0x1B)",
            "    Assert-SandboxDestinationCanceled 'crates.io' 'SandboxDestinationAddTitle' 'crates.io' ([uint16] 0x0D)",
            "    Assert-SandboxDestinationsTabOrder");
        var minimum = Block(
            "    Set-MinimumWindow",
            "    foreach ($theme in @('Light', 'Dark')) { Assert-SandboxDestinationsContained $theme }",
            "    Assert-SandboxDestinationsIdle 'settings:destinations:3,settings:destinations:2' 'the minimum-window theme checks'");
        AssertOrdered(journey,
        [
            "    Wait-SandboxDestinationCount 2\n",
            negatives,
            "    Add-SandboxDestinationViaUi $entry\n",
            "        if (($trace -join ',') -ceq 'settings:destinations:3,settings:destinations:2') { return $trace }\n",
            minimum,
            "    Write-Host \"PASS:",
        ], "the destinations journey");
    }

    private static void AssertOrdered(string body, string[] ordered, string what)
    {
        var cursor = 0;
        foreach (var expected in ordered)
        {
            var found = body.IndexOf(expected, cursor, StringComparison.Ordinal);
            Assert.True(found >= 0, $"{what} is missing or misorders: {expected}");
            cursor = found + expected.Length;
        }
    }
}
