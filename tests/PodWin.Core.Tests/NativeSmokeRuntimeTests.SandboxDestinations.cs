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
        // The shipped composition registers the card's view model by the one answer that the dialogs and the reading of an agent
        // request ask, and that answer is the switch unless a caller passes another.
        Assert.Matches(@"if \(destinations\.IsAvailable\)\s*\{\s*" +
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);", productionServices);
        Assert.Contains("destinations ??= new SandboxDestinationsAvailability(static () => SandboxEgressFeature.IsEnabled);",
            productionServices, StringComparison.Ordinal);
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
            "    Assert-SandboxDestinationShown $entry $removeId\n",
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

    // What was just saved is brought into view by the page itself, so the check that looks for it must not scroll or focus
    // anything: a helper that scrolls to the row would show it in view whatever the page did.
    [Fact]
    public async Task TheCheckThatASavedRowIsInViewLooksAndScrollsNothingAndFailsWhenTheRowIsNotThere()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var inView = FunctionBody(script, "function Assert-SandboxChangeInView(");
        foreach (var scrolling in new[]
            { "Wait-InViewport", "ScrollIntoView", "ScrollVertical", "ScrollPattern", "SetFocus", "Invoke-PointerWheel", "Send-Chord" })
            Assert.DoesNotContain(scrolling, inView, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-SandboxChangeInView", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
                for ($attempt = 0; $attempt -lt 3; $attempt++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                $null
            }
            function Test-UiElementUnavailable($Exception) { $false }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label) {
                [pscustomobject]@{ Element = $Element; Rect = [System.Windows.Rect]::new(0, 100, 800, 500); Viewers = @() }
            }
            function New-Element([System.Windows.Rect] $Bounds, [bool] $Offscreen = $false) {
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $Bounds; IsOffscreen = $Offscreen } }
            }
            function Case([string] $Name, [scriptblock] $Find) {
                try { Assert-SandboxChangeInView $Find 'the row'; "$Name=passed" } catch { "$Name=failed" }
            }
            Case 'inside' { New-Element ([System.Windows.Rect]::new(10, 200, 100, 40)) }
            Case 'touching the bottom' { New-Element ([System.Windows.Rect]::new(10, 560, 100, 40)) }
            Case 'below the viewport' { New-Element ([System.Windows.Rect]::new(10, 700, 100, 40)) }
            Case 'half hidden' { New-Element ([System.Windows.Rect]::new(10, 580, 100, 40)) }
            Case 'flagged off screen' { New-Element ([System.Windows.Rect]::new(10, 200, 100, 40)) $true }
            Case 'missing' { $null }
            """);

        Assert.True(run.ExitCode == 0, $"The in-view probe failed: {run.Output}\n{run.Error}");
        var cases = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains('=')).ToDictionary(line => line.Split('=')[0], line => line.Split('=')[1]);
        Assert.Equal("passed", cases["inside"]);
        Assert.Equal("passed", cases["touching the bottom"]);
        Assert.Equal("failed", cases["below the viewport"]);
        Assert.Equal("failed", cases["half hidden"]);
        Assert.Equal("failed", cases["flagged off screen"]);
        Assert.Equal("failed", cases["missing"]);
    }

    // After each choice the focus is checked, and what was saved is looked for before anything scrolls to it.
    [Fact]
    public void SandboxDestinationsHarnessChecksTheFocusAfterEachChoiceAndLooksForWhatWasSavedBeforeItScrolls()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        var added = journey.IndexOf("    Add-SandboxDestinationViaUi $entry\n", StringComparison.Ordinal);
        var looked = journey.IndexOf("    Assert-SandboxChangeInView { By-Id $removeId }", added, StringComparison.Ordinal);
        var scrolled = journey.IndexOf("Wait-InViewport", added, StringComparison.Ordinal);
        Assert.True(added >= 0 && looked > added && (scrolled < 0 || looked < scrolled),
            "the new row is looked for right after the add, before anything in the journey scrolls");

        AssertOrdered(FunctionBody(script, "function Assert-SandboxPresetsJourney {"),
        [
            "Assert-FocusedId 'SettingsSandboxPresetChoose_PackageRegistries' 'the keyboard focus after canceling Package Registries Only'",
            "Assert-SandboxChangeInView { By-Id 'SettingsSandboxPresetState_PackageRegistries' }",
            "Assert-FocusedId 'SettingsSandboxPresetChoose_DenyAll' 'the keyboard focus after Package Registries Only was allowed'",
            "Assert-SandboxChangeInView { By-Id 'SettingsSandboxDestinationRemove_example_com' }",
            "Assert-SandboxChangeInView { By-Id 'SettingsSandboxPresetState_DenyAll' }",
            "Assert-FocusedId 'SettingsSandboxPresetChoose_PackageRegistries' 'the keyboard focus after Deny All'",
            "Assert-FocusedId 'SettingsSandboxPresetChoose_Custom' 'the keyboard focus after canceling the review of the kept list'",
            "Assert-SandboxChangeInView { By-Id 'SettingsSandboxPresetState_Custom' }",
            "Assert-FocusedId 'SettingsSandboxPresetChoose_DenyAll' 'the keyboard focus after the kept list was allowed'"
        ], "the presets journey");
        Assert.Contains("Assert-FocusedId 'SettingsSandboxPresetUpdateReview'",
            FunctionBody(script, "function Assert-SandboxPresetUpdateNotice("), StringComparison.Ordinal);

        // The dialog of a changed list is longer than the window at its smallest at every size, so it must be gated; one wheel notch
        // must not open the gate, and everything that a person has to read or press is inside the dialog. The dialogs of Package
        // Registries Only and of the saved list can fit at 100% text: they are gated at 200% text only.
        var read = FunctionBody(script, "function Read-SandboxPresetConfirmation(");
        AssertOrdered(read,
        [
            "Wait-ConsentReadGate $Label $Primary -RequireGated:$RequireGated",
            "Assert-ConsentGateHoldsAfterOneNotch $Label $Primary",
            "Scroll-ConsentTextWithWheel $Label",
            "Assert-ConsentReadGateOpen $Label $gate $Primary",
            "Assert-ConsentDialogContained $Label $Theme"
        ], "the preset confirmation");
        Assert.Contains("[bool] $RequireGated = $true", read, StringComparison.Ordinal);
        var open = FunctionBody(script, "function Assert-ConsentReadGateOpen(");
        Assert.Contains("Assert-ConsentTextEndInView $Label", open, StringComparison.Ordinal);
        var contained = FunctionBody(script, "function Assert-ConsentDialogContained(");
        foreach (var id in new[] { "ConsentReadToEnd", "ConsentHostsHeading", "ConsentHost$index", "ConsentHostsNote", "'PrimaryButton'", "'CloseButton'" })
            Assert.Contains(id, contained, StringComparison.Ordinal);
    }

    // Measured in High Contrast at 100% text (#368): the text ended 0.35 pixels below a viewport of 459, WinUI rounded the extent
    // up to 460, and the gate opened as designed. The harness must read that as a text that fits, and 2 pixels as one that scrolls.
    [Fact]
    public async Task TheReadGateCheckAllowsTheOnePixelThatTheAppAllowsAndNoMore()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ScrollOverflow", "Get-ConsentScroll", "Wait-ConsentReadGate"],
            """
            function Get-ResourceValue([string] $Key) { 'Hint {0}' }
            function Get-ConsentReadFacts { 'facts' }
            function Get-NativeScale { [pscustomobject]@{ Rasterization = $script:scale } }
            function Write-Host { }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $value = & $Condition
                if ($value) { return $value }
                throw 'timed out'
            }
            function By-Id([string] $Id) {
                switch ($Id) {
                    'PrimaryButton' { [pscustomobject]@{ Current = [pscustomobject]@{ IsEnabled = $script:enabled } } }
                    'ConsentReadToEnd' { if (-not $script:enabled) { [pscustomobject]@{ Current = [pscustomobject]@{ Name = 'Hint Allow' } } } }
                    'ConsentContentScroll' {
                        $viewer = [pscustomobject]@{ Current = [pscustomobject]@{
                            BoundingRectangle = [pscustomobject]@{ Height = $script:viewport } } }
                        $viewer | Add-Member ScriptMethod TryGetCurrentPattern {
                            param($Kind, $Result)
                            $Result.Value = [pscustomobject]@{ Current = [pscustomobject]@{
                                VerticallyScrollable = $script:extent -gt $script:viewport
                                VerticalViewSize = 100 * $script:viewport / $script:extent } }
                            $true
                        } -PassThru
                    }
                }
            }
            function Case([string] $Name, [double] $Viewport, [double] $Extent, [bool] $Enabled, [double] $Scale = 1) {
                $script:viewport = $Viewport; $script:extent = $Extent; $script:enabled = $Enabled; $script:scale = $Scale
                $state = try { Wait-ConsentReadGate 'Label' 'Allow' } catch { $_.Exception.Message }
                "$Name=$state"
            }
            Case 'no overflow, on' 459 459 $true
            Case 'one pixel, on' 459 460 $true
            Case 'one pixel, off' 459 460 $false
            Case 'two pixels, on' 459 461 $true
            Case 'two pixels, off' 459 461 $false
            Case 'one pixel at 200 percent display, on' 918 920 $true 2
            Case 'one and a half at 200 percent display, on' 918 921 $true 2
            Case 'one and a half at 200 percent display, off' 918 921 $false 2
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(
        [
            "no overflow, on=fits",
            "one pixel, on=fits",
            "one pixel, off=timed out",
            "two pixels, on=timed out",
            "two pixels, off=gated",
            "one pixel at 200 percent display, on=fits",
            "one and a half at 200 percent display, on=timed out",
            "one and a half at 200 percent display, off=gated"
        ], run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public void TheReadGateCheckFollowsTheToleranceOfTheGate() =>
        Assert.Contains(FormattableString.Invariant($"(Get-ScrollOverflow $viewer $pattern) -gt {ConsentReadGate.EndTolerance + 0.05})"),
            FunctionBody(File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n"), "function Get-ConsentScroll {"),
            StringComparison.Ordinal);

    // A failure after the measurement of a dialog was reported under the name of that dialog (#368).
    [Fact]
    public void APhaseOfADialogEndsWithTheCheckOfThatDialog()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        foreach (var function in new[] { "function Assert-DialogGeometry(", "function Read-SandboxPresetConfirmation(" })
        {
            var body = FunctionBody(script, function);
            AssertOrdered(body, ["$phaseBefore = $script:phase", "$script:phase = \"", "$script:phase = $phaseBefore"], function);
        }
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

        Assert.DoesNotContain("function Assert-SandboxDestinationsContained", script, StringComparison.Ordinal);

        var journey = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        var negatives = Block(
            "    Assert-SandboxDestinationRejected 'https://pypi.org/simple' 'SandboxDestinationErrorUrl'",
            "    Assert-SandboxDestinationRejected '192.0.2.1' 'SandboxDestinationErrorIpAddress'",
            "    Assert-SandboxDestinationRejected '2001:db8::1' 'SandboxDestinationErrorIpAddress'",
            "    Assert-SandboxDestinationCanceled '*.example.test' 'SandboxDestinationAddWildcardTitle' 'example.test' ([uint16] 0x1B)",
            "    Assert-SandboxDestinationCanceled 'crates.io' 'SandboxDestinationAddTitle' 'crates.io' ([uint16] 0x0D)",
            "    Assert-SandboxDestinationsTabOrder");
        var finish = Block(
            "    Assert-SandboxDestinationsIdle 'settings:destinations:3,settings:destinations:2' 'the completed add and remove journey'",
            "    Write-Host \"PASS: seeded two destinations; invalid input, wildcard Escape and default Enter saved nothing and gave the focus back to Add; Tab order held; added $entry and found the focus in the empty box; removed it and found the focus on the Remove button of the host before it; the smoke trace records only the counts 3 then 2.\"");
        // Minimum-window containment failed natively (D12) with no established cause, and the owner has asked for it again
        // (344 review, journey points 1 to 4): the journey runs at the smallest window, which Test-Startup.ps1 sets for it, and
        // in both themes. The hosted runs are the proof.
        Assert.DoesNotContain("Set-MinimumWindow", journey, StringComparison.Ordinal);
        Assert.Contains("if ($RetainedStorage -or $SandboxDestinations) { Set-MinimumWindow }",
            script, StringComparison.Ordinal);
        Assert.Contains(
            "    foreach ($theme in 'Light', 'Dark') {\n        Set-DialogAppearance $theme\n        Assert-SandboxPresetUpdateNotice $theme\n    }\n",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "    foreach ($theme in 'Light', 'Dark') {\n        Set-DialogAppearance $theme\n        Assert-SandboxCardNetworkRow $theme\n    }\n",
            journey, StringComparison.Ordinal);
        AssertOrdered(journey,
        [
            "    Wait-SandboxDestinationCount 2\n",
            negatives,
            "    Add-SandboxDestinationViaUi $entry\n",
            "        if (($trace -join ',') -ceq 'settings:destinations:3,settings:destinations:2') { return $trace }\n",
            finish,
        ], "the destinations journey");
    }

    // After a host was added the focus is in the empty box, and after the last host was removed it is on the Remove button of the
    // host before it. Both are asked for in the first part of the journey, and the canceled add gives the focus back to Add.
    [Fact]
    public void TheJourneyChecksTheFocusAfterAnAddAfterARemovalAndAfterACanceledAdd()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-SandboxDestinationsJourney {");
        AssertOrdered(journey,
        [
            "    Add-SandboxDestinationViaUi $entry\n",
            "    Assert-SandboxChangeInView { By-Id $removeId }",
            "    Assert-SandboxDestinationBoxReady ",
            "    Assert-SandboxDestinationShown $entry $removeId\n",
            "    Invoke-Button $removeId\n",
            "    Assert-FocusedId 'SettingsSandboxDestinationRemove_wildcard_githubusercontent_com' ",
            "    Wait-SandboxDestinationCount 2\n",
        ], "the destinations journey");

        var box = FunctionBody(script, "function Assert-SandboxDestinationBoxReady(");
        Assert.Contains("Assert-FocusWithin 'SettingsSandboxDestinationInput' $Description", box, StringComparison.Ordinal);
        Assert.Contains("$script:sandboxBoxText.Length -eq 0", box, StringComparison.Ordinal);
        Assert.Contains("Wait-ForUiOptional", box, StringComparison.Ordinal);

        var canceled = FunctionBody(script, "function Assert-SandboxDestinationCanceled(");
        AssertOrdered(canceled,
        [
            "    Assert-SandboxDestinationsIdle '' \"canceling $Entry\"\n",
            "    Assert-FocusedId 'SettingsSandboxDestinationAdd' "
        ], "the canceled add");
    }

    [Fact]
    public async Task TheBoxForTheNextHostMustHaveTheFocusAndBeEmpty()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-SandboxDestinationBoxReady"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:focusFails = $false
            $script:restores = 0
            function Restore-PodWinForegroundForUiCheck([string] $Description) { $script:restores++; $true }
            function Assert-FocusWithin([string] $HostId, [string] $Description) {
                if ($HostId -cne 'SettingsSandboxDestinationInput') { throw "asked for $HostId" }
                if ($script:restores -lt 1) { throw 'The foreground was not asked for before the focus was read.' }
                if ($script:focusFails) { throw 'The focused UIA element was not within SettingsSandboxDestinationInput.' }
            }
            function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
                for ($attempt = 0; $attempt -lt 3; $attempt++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                $null
            }
            function Test-UiElementUnavailable($Exception) { $false }
            function New-Box([string] $Text) {
                $edit = [pscustomobject]@{ Text = $Text }
                $edit | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                    param($Pattern, $Reference)
                    $Reference.Value = [pscustomobject]@{ Current = [pscustomobject]@{ Value = $this.Text } }
                    $true
                }
                $root = [pscustomobject]@{ Edit = $edit }
                $root | Add-Member -MemberType ScriptMethod -Name FindFirst -Value { param($Scope, $Condition) $this.Edit }
                $root
            }
            function By-Id([string] $Id) { if ($Id -ceq 'SettingsSandboxDestinationInput') { $script:box } }
            function Case([string] $Name, [string] $Text, [bool] $FocusFails = $false) {
                $script:box = New-Box $Text
                $script:focusFails = $FocusFails
                $script:restores = 0
                try { Assert-SandboxDestinationBoxReady 'the box'; "$Name=passed" } catch { "$Name=failed" }
            }
            Case 'empty and focused' ''
            Case 'text left in the box' 'example.com'
            Case 'focus elsewhere' '' $true
            """);

        Assert.True(run.ExitCode == 0, $"The box probe failed: {run.Output}\n{run.Error}");
        var cases = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains('=')).ToDictionary(line => line.Split('=')[0], line => line.Split('=')[1]);
        Assert.Equal("passed", cases["empty and focused"]);
        Assert.Equal("failed", cases["text left in the box"]);
        Assert.Equal("failed", cases["focus elsewhere"]);
    }

    // The dialog of the changed list is longer than the window at every size and always requires its gate. The dialogs of Package
    // Registries Only and of the saved list fit the smallest window at 100% text (the hosted run of ec41c01e showed it for both), so
    // they require it at 200% text only.
    [Fact]
    public async Task OnlyTheDialogOfTheChangedListRequiresItsGateAtEverySizeAndTheOtherTwoRequireItAtTwoHundredPercentTextOnly()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var open = FunctionBody(script, "function Open-SandboxRegistriesConfirmation(");
        AssertOrdered(open,
        [
            "$mustBeGated = Test-PresetConfirmationMustBeGated",
            "Invoke-Button 'SettingsSandboxPresetChoose_PackageRegistries'",
            "-Measure:$Measure -RequireGated $mustBeGated"
        ], "the plain preset dialog");
        Assert.DoesNotContain("-RequireGated", FunctionBody(script, "function Assert-SandboxPresetUpdateNotice("),
            StringComparison.Ordinal);
        AssertOrdered(FunctionBody(script, "function Assert-SandboxPresetsJourney {"),
        [
            "$keptMustBeGated = Test-PresetConfirmationMustBeGated",
            "foreach ($round in 'cancel', 'allow')",
            "Read-SandboxPresetConfirmation 'the confirmation of the kept list'",
            "-RequireGated $keptMustBeGated"
        ], "the kept list");

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-PresetConfirmationMustBeGated"],
            """
            function Case([string] $Name, [double] $Text) {
                function Get-NativeScale { [pscustomobject]@{ Text = $Text } }
                "$Name=$(Test-PresetConfirmationMustBeGated)"
            }
            Case 'at 100 percent text' 1.0
            Case 'at 125 percent text' 1.25
            Case 'at 150 percent text' 1.5
            Case 'at 200 percent text' 2.0
            """);

        Assert.True(run.ExitCode == 0, $"The gate probe failed: {run.Output}\n{run.Error}");
        var cases = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains('=')).ToDictionary(line => line.Split('=')[0], line => line.Split('=')[1]);
        Assert.Equal("False", cases["at 100 percent text"]);
        Assert.Equal("False", cases["at 125 percent text"]);
        Assert.Equal("False", cases["at 150 percent text"]);
        Assert.Equal("True", cases["at 200 percent text"]);
    }

    // The saved list holds a wildcard, so its dialog says what a wildcard allows. The dialog of the preset holds exact names only
    // and does not.
    [Fact]
    public async Task TheWildcardNoteIsRequiredInTheKeptListDialogAndForbiddenInThePresetDialog()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        Assert.Contains(
            "Assert-ConsentExplanationHas 'the confirmation of the kept list' (Get-ResourceValue 'SandboxCustomWildcardNote') $true",
            FunctionBody(script, "function Assert-SandboxPresetsJourney {"), StringComparison.Ordinal);
        Assert.Contains(
            "Assert-ConsentExplanationHas 'the Package Registries Only confirmation' (Get-ResourceValue 'SandboxCustomWildcardNote') $false",
            FunctionBody(script, "function Open-SandboxRegistriesConfirmation("), StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ConsentExplanationHas"],
            """
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function By-Id([string] $Id) {
                if ($Id -ceq 'ConsentExplanation') { [pscustomobject]@{ Current = [pscustomobject]@{ Name = $script:text } } }
            }
            function Case([string] $Name, [string] $Text, [bool] $Expected) {
                $script:text = $Text
                try { Assert-ConsentExplanationHas 'the dialog' 'Entries that start with *.' $Expected; "$Name=passed" } catch { "$Name=failed" }
            }
            Case 'said and expected' ('Programs may reach them.' + "`n`n" + 'Entries that start with *. allow every subdomain.') $true
            Case 'said and forbidden' ('Programs may reach them.' + "`n`n" + 'Entries that start with *. allow every subdomain.') $false
            Case 'not said and expected' 'Programs may reach them.' $true
            Case 'not said and forbidden' 'Programs may reach them.' $false
            """);

        Assert.True(run.ExitCode == 0, $"The explanation probe failed: {run.Output}\n{run.Error}");
        var cases = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains('=')).ToDictionary(line => line.Split('=')[0], line => line.Split('=')[1]);
        Assert.Equal("passed", cases["said and expected"]);
        Assert.Equal("failed", cases["said and forbidden"]);
        Assert.Equal("failed", cases["not said and expected"]);
        Assert.Equal("passed", cases["not said and forbidden"]);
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
