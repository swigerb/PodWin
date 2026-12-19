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
    public async Task SandboxDestinationsUsesTheFakeStoreAndTracesOnlyConfirmedChanges()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.SandboxDestinationsArgument]);
        var current = AgentSandboxSettings.DisabledDefaults;
        var added = new AgentSandboxSettings(
            current.Enabled, new NetworkPolicy([sandboxDestination]), current.Limits,
            current.CpuCount, current.MemorySizeInMB);

        await runtime.SaveAsync(new AppSettings(AgentSandboxes: added), CancellationToken.None);
        var loaded = await runtime.LoadAsync(CancellationToken.None);
        Assert.Collection(loaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts,
            entry => Assert.Equal(sandboxDestination, entry));
        Assert.Contains($"destinations:confirmed:{sandboxDestination}", runtime.Trace.Split(','));

        await runtime.SaveAsync(new AppSettings(AgentSandboxes: current), CancellationToken.None);
        loaded = await runtime.LoadAsync(CancellationToken.None);
        Assert.Empty(loaded.Settings.AgentSandboxes!.NetworkPolicy.AllowedHosts);
        Assert.Contains($"destinations:removed:{sandboxDestination}", runtime.Trace.Split(','));

        var dark = NativeSmokeRuntime.FromArguments([]);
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
        var ordered = new[]
        {
            "Set-UiValue 'SettingsSandboxDestinationInput' $entry",
            "Invoke-Button 'SettingsSandboxDestinationAdd'",
            "Visible-Name $title",
            "Invoke-Button 'PrimaryButton'",
            "SettingsSandboxDestinationsList",
            "destinations:confirmed:$entry",
            "Invoke-Button $removeId",
            "destinations:removed:$entry",
        };
        var cursor = 0;
        foreach (var expected in ordered)
        {
            var found = journey.IndexOf(expected, cursor, StringComparison.Ordinal);
            Assert.True(found >= 0, $"The destinations journey is missing or misorders: {expected}");
            cursor = found + expected.Length;
        }
        Assert.Contains("registry.npmjs.org", journey, StringComparison.Ordinal);
        Assert.Contains("Get-SandboxDestinationsTrace", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void SandboxDestinationsEvidenceRunsAtMinimumSizeOnlyWhenCapturingEvidence()
    {
        var script = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var minimum = script.IndexOf(
            "if ($SandboxDestinations -and $EvidenceDirectory) { Set-MinimumWindow }",
            StringComparison.Ordinal);
        var dispatch = script.IndexOf("Assert-SandboxDestinationsJourney\n", minimum, StringComparison.Ordinal);
        Assert.True(minimum > 0 && dispatch > minimum,
            "The destinations evidence capture must resize to the minimum window before the journey.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SandboxDestinationsJourneyCapturesLightThenDarkCardOnlyWhilePopulated(bool withEvidence)
    {
        var evidenceDirectory = withEvidence ? "'C:\\evidence'" : "$null";
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Expand-SandboxDestinationsSection",
                "Save-SandboxDestinationsCardEvidence",
                "Assert-SandboxDestinationsJourney"
            ],
            $$"""
            $EvidenceDirectory = {{evidenceDirectory}}
            $script:log = [Collections.Generic.List[string]]::new()
            $script:populated = $false
            $script:removed = $false
            $removeId = 'SettingsSandboxDestinationRemove_registry_npmjs_org'

            function Initialize-KeyboardInput {}
            function Select-Navigation($Id, $Description) {}
            function Wait-InViewport([scriptblock] $Condition, [string] $Description, [switch] $PreserveFocus) { & $Condition }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function Set-UiValue($Id, $Value, $Description) {}
            function Assert-FocusedId($Id, $Description) {}
            function Visible-Name($Name) { [pscustomobject]@{ Name = $Name } }
            function Get-ResourceValue($Key) { '{0}' }
            function Get-ExpectedUiText($Text) { $Text }
            function Set-DialogAppearance($Theme) { $script:log.Add("theme:$Theme") }
            function Save-DetailsScreenshot($Name) {
                $script:log.Add("shot:${Name};populated=$($script:populated)")
            }
            function Invoke-Button($Id) {
                $script:log.Add("invoke:$Id")
                if ($Id -ceq 'PrimaryButton') { $script:populated = $true }
                if ($Id -ceq $removeId) { $script:populated = $false; $script:removed = $true }
            }
            function Get-SandboxDestinationsTrace {
                $trace = @()
                if ($script:populated -or $script:removed) { $trace += 'destinations:confirmed:registry.npmjs.org' }
                if ($script:removed) { $trace += 'destinations:removed:registry.npmjs.org' }
                $trace
            }
            function By-Id([string] $Id) {
                $enabled = [pscustomobject]@{ Current = [pscustomobject]@{ IsEnabled = $true; IsOffscreen = $false } }
                switch -CaseSensitive ($Id) {
                    'SettingsSandboxDetails' {
                        $section = [pscustomobject]@{}
                        $section | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                            param($Pattern)
                            [pscustomobject]@{ Current = [pscustomobject]@{
                                ExpandCollapseState = [System.Windows.Automation.ExpandCollapseState]::Expanded } }
                        }
                        return $section
                    }
                    'SettingsSandboxDestinationsList' {
                        $text = [pscustomobject]@{ Current = [pscustomobject]@{ Name = 'registry.npmjs.org' } }
                        $list = [pscustomobject]@{}
                        $list | Add-Member -MemberType ScriptMethod -Name FindAll -Value {
                            param($Scope, $Condition)
                            @($text)
                        }.GetNewClosure()
                        return $list
                    }
                    $removeId { if ($script:populated) { return $enabled } return $null }
                    default { return $enabled }
                }
            }

            Assert-SandboxDestinationsJourney
            Write-Output ('LOG=' + ($script:log -join '|'))
            """);

        Assert.True(run.ExitCode == 0, $"Journey behavior fake failed: {run.Output}\n{run.Error}");
        const string removeId = "SettingsSandboxDestinationRemove_registry_npmjs_org";
        var expected = withEvidence
            ? "invoke:SettingsSandboxDestinationAdd|invoke:PrimaryButton|theme:Light|shot:sandbox-destinations-card-light;populated=True|" +
              "theme:Dark|shot:sandbox-destinations-card-dark;populated=True|invoke:" + removeId
            : "invoke:SettingsSandboxDestinationAdd|invoke:PrimaryButton|invoke:" + removeId;
        Assert.True(run.Output.Contains("LOG=" + expected, StringComparison.Ordinal), run.Output);
    }
}
