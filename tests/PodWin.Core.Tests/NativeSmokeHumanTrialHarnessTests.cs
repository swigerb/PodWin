using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeHumanTrialHarnessTests
{
    private static readonly object[] cases =
    [
        new { Switch = "HumanTrialFull", Scenario = "HumanTrialFull",
            Argument = "--native-smoke-human-trial-full" },
        new { Switch = "HumanTrialDecline", Scenario = "HumanTrialDecline",
            Argument = "--native-smoke-human-trial-decline" },
        new { Switch = "HumanTrialBusy", Scenario = "HumanTrialBusy",
            Argument = "--native-smoke-human-trial-busy" },
        new { Switch = "HumanTrialTimeout", Scenario = "HumanTrialTimeout",
            Argument = "--native-smoke-human-trial-timeout" },
        new { Switch = "HumanTrialStop", Scenario = "HumanTrialStop",
            Argument = "--native-smoke-human-trial-stop" },
        new { Switch = "HumanTrialListenerOff", Scenario = "HumanTrialListenerOff",
            Argument = "--native-smoke-human-trial-listener-off" }
    ];

    // The journeys of the six trials share one shape: a consent dialog, then a result dialog. The probes journey has its own
    // test, and joins the others for the switch, the argument and the rejected combinations.
    private static readonly object[] allCases =
    [
        .. cases,
        new { Switch = "HumanTrialProbes", Scenario = "HumanTrialProbes",
            Argument = "--native-smoke-human-trial-probes" }
    ];

    // The hosted journeys at 100%, 200% text and in High Contrast are the closing route of a UI change, so every trial scenario has
    // to be in the list that they run. A scenario that is left out is never run there, and nothing says so.
    [Fact]
    public void TheHostedJourneysRunEveryHumanTrialScenarioOnce()
    {
        var workflow = WorkflowText.Load("ui-journeys.yml");
        var list = Regex.Match(workflow, @"(?ms)\$all = @\(\r?\n(?<body>.*?)^\s*\)\r?$");
        Assert.True(list.Success, "The list of the scenarios must be bounded.");
        var entries = Regex
            .Matches(list.Groups["body"].Value, "'(?<entry>[^']+)'")
            .Select(match => match.Groups["entry"].Value)
            .ToArray();

        var switches = JsonSerializer.SerializeToElement(allCases).EnumerateArray()
            .Select(item => $"-{item.GetProperty("Switch").GetString()}")
            .ToArray();
        Assert.Equal(7, switches.Length);
        foreach (var trial in switches)
            Assert.Single(entries, entry => entry == trial);
        Assert.Equal(entries.Length, entries.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task EveryHumanTrialSwitchMapsToOneArgumentAndRejectsInvalidCombinations()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }

            function Find-Definition([string] $Name) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $Name
                }, $true))
                if ($definition.Count -ne 1) {
                    throw "Expected one $Name definition; found $($definition.Count)."
                }
                $definition[0]
            }

            $resolver = Find-Definition 'Resolve-NativeSmokeScenario'
            $setter = Find-Definition 'Set-HumanTrialLaunchArgument'
            $router = Find-Definition 'Test-HumanTrialScenario'
            . ([scriptblock]::Create($resolver.Extent.Text))
            . ([scriptblock]::Create($setter.Extent.Text))
            . ([scriptblock]::Create($router.Extent.Text))
            $cases = ConvertFrom-Json $env:PODWIN_HUMAN_TRIAL_ALL_CASES

            foreach ($case in $cases) {
                $parameter = @($ast.ParamBlock.Parameters | Where-Object {
                    $_.Name.VariablePath.UserPath -ceq $case.Switch
                })
                if ($parameter.Count -ne 1 -or $parameter[0].StaticType -ne [switch]) {
                    throw "-$($case.Switch) must be declared exactly once as a switch."
                }
                $bound = @{}
                $bound[$case.Switch] = $true
                $scenario = Resolve-NativeSmokeScenario $bound
                if ($scenario -cne $case.Scenario) {
                    throw "-$($case.Switch) resolved to '$scenario', expected '$($case.Scenario)'."
                }
                # A scenario that the router does not know would launch and then run the next journey, and pass.
                if (-not (Test-HumanTrialScenario $scenario)) {
                    throw "-$($case.Switch) is not routed to the human sandbox trial journey."
                }
                $startInfo = [Diagnostics.ProcessStartInfo]::new()
                Set-HumanTrialLaunchArgument $startInfo $scenario
                $actual = @($startInfo.Arguments.Trim() -split '\s+')
                if ($actual.Count -ne 1 -or $actual[0] -cne $case.Argument) {
                    throw "-$($case.Switch) mapped to '$($startInfo.Arguments)', expected '$($case.Argument)'."
                }
            }

            foreach ($other in @('Default', 'OwnedSession', 'ImagePicker', 'ContainerActions')) {
                if (Test-HumanTrialScenario $other) {
                    throw "$other is routed to the human sandbox trial journey."
                }
            }

            foreach ($case in $cases) {
                foreach ($other in $cases | Where-Object { $_.Switch -cne $case.Switch }) {
                    $bound = @{}
                    $bound[$case.Switch] = $true
                    $bound[$other.Switch] = $true
                    try {
                        $null = Resolve-NativeSmokeScenario $bound
                    }
                    catch {
                        if ($_.Exception.Message -notlike 'Invalid native smoke scenario combination:*') {
                            throw "Unexpected rejection for $($case.Switch) + $($other.Switch): $($_.Exception.Message)"
                        }
                        continue
                    }
                    throw "Resolver accepted $($case.Switch) + $($other.Switch)."
                }
                foreach ($modifier in @('UnknownArchitecture', 'RightToLeft', 'Language')) {
                    $bound = @{}
                    $bound[$case.Switch] = $true
                    $bound[$modifier] = $true
                    try {
                        $null = Resolve-NativeSmokeScenario $bound
                    }
                    catch {
                        if ($_.Exception.Message -notlike 'Invalid native smoke scenario combination:*') {
                            throw "Unexpected rejection for $($case.Switch) + ${modifier}; $($_.Exception.Message)"
                        }
                        continue
                    }
                    throw "Resolver accepted $($case.Switch) + $modifier."
                }
                foreach ($orderedNames in @(
                    @($case.Switch, 'SandboxDestinations'),
                    @('SandboxDestinations', $case.Switch))) {
                    $bound = @{}
                    foreach ($name in $orderedNames) { $bound[$name] = $true }
                    try {
                        $null = Resolve-NativeSmokeScenario $bound
                    }
                    catch {
                        if ($_.Exception.Message -notlike
                            'Invalid native smoke scenario combination:*') {
                            throw "Unexpected rejection for $($orderedNames -join ' + '): $($_.Exception.Message)"
                        }
                        continue
                    }
                    throw "Resolver accepted $($orderedNames -join ' + ')."
                }
            }

            $setCalls = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Set-HumanTrialLaunchArgument'
            }, $true))
            $journeyCalls = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Assert-HumanSandboxTrialJourney'
            }, $true))
            if ($setCalls.Count -ne 1 -or $journeyCalls.Count -ne 1) {
                throw "Expected one launch dispatch and one journey dispatch; launch=$($setCalls.Count) journey=$($journeyCalls.Count)."
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryHumanTrialJourneyWaitsForConsentAndResultAndPropagatesFailure()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }

            function Find-Definition([string] $Name) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $Name
                }, $true))
                if ($definition.Count -ne 1) {
                    throw "Expected one $Name definition; found $($definition.Count)."
                }
                $definition[0]
            }

            $wait = Find-Definition 'Wait-HumanTrialAppearance'
            $journey = Find-Definition 'Assert-HumanSandboxTrialJourney'
            . ([scriptblock]::Create($wait.Extent.Text))
            . ([scriptblock]::Create($journey.Extent.Text))

            function Connect-HumanSandboxTrialImages {}
            function Open-HumanSandboxTrialConsent {}
            function Assert-HumanSandboxTrialResult {
                if ($script:failResult) { throw 'Injected result failure.' }
            }
            function Invoke-Button {}
            function Save-DetailsScreenshot([string] $Name) { $script:pictures += $Name }
            # The second trial after a stop has its own test. Here it has to be asked for after the stop trial and no other.
            function Assert-HumanTrialClosesFirstAfterStop { $script:closesFirstChecks++ }
            function Get-ResourceValue([string] $Name) { $Name }
            # The slot of the Busy scenario is held by the sandbox of the agent, so no review opens there unless the app is at
            # fault. Every other scenario shows its review.
            function By-Id([string] $Id) {
                if ($script:trackAppearance) { $script:observedIds.Add($Id) }
                if ($Id -ceq 'IHumanSandboxTrialConfirmation' -and $script:scenario -ceq 'HumanTrialBusy' -and
                    -not $script:reviewShows) { return }
                [pscustomobject]@{ Id = $Id }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $script:trackAppearance = $Description -notlike '* to close'
                if ($script:trackAppearance) { $script:appearanceWaits++ }
                if ($script:trackAppearance -and $script:failAt -eq $script:appearanceWaits) {
                    throw "Injected appearance failure: $Description"
                }
                & $Condition
            }
            function Assert-Refused([scriptblock] $Action, [string] $Message) {
                try { & $Action } catch { return }
                throw $Message
            }

            $cases = ConvertFrom-Json $env:PODWIN_HUMAN_TRIAL_CASES
            foreach ($case in $cases) {
                $script:scenario = $case.Scenario
                $script:reviewShows = $false
                $script:observedIds = [Collections.Generic.List[string]]::new()
                $script:appearanceWaits = 0
                $script:closesFirstChecks = 0
                $script:failAt = 0
                $script:failResult = $false
                $script:pictures = @()
                Assert-HumanSandboxTrialJourney $case.Scenario
                $expectedPicture = "human-trial-$($case.Scenario.Substring('HumanTrial'.Length).ToLowerInvariant())-result"
                if (($script:pictures -join ',') -cne $expectedPicture) {
                    throw "$($case.Scenario) saved the pictures '$($script:pictures -join ',')', not '$expectedPicture'."
                }
                # A trial that finds the slot held answers in its result before any review, so its journey waits for the result
                # only and then looks that no review is there. The others wait for the review and then for the result.
                $busy = $case.Scenario -ceq 'HumanTrialBusy'
                $expectedWaits = if ($busy) { 1 } else { 2 }
                if ($script:appearanceWaits -ne $expectedWaits) {
                    throw "$($case.Scenario) performed $($script:appearanceWaits) appearance waits, expected $expectedWaits."
                }
                $expectedClosesFirstChecks = if ($case.Scenario -ceq 'HumanTrialStop') { 1 } else { 0 }
                if ($script:closesFirstChecks -ne $expectedClosesFirstChecks) {
                    throw "$($case.Scenario) asked $($script:closesFirstChecks) times for the second trial, expected $expectedClosesFirstChecks."
                }
                $expectedIds = if ($busy) {
                    'HumanSandboxTrialDialog,IHumanSandboxTrialConfirmation'
                } else {
                    'IHumanSandboxTrialConfirmation,HumanSandboxTrialDialog'
                }
                if (($script:observedIds -join ',') -cne $expectedIds) {
                    throw "$($case.Scenario) waited for '$($script:observedIds -join ',')', not '$expectedIds'."
                }
                foreach ($failure in 1..$expectedWaits) {
                    $script:observedIds = [Collections.Generic.List[string]]::new()
                    $script:appearanceWaits = 0
                    $script:failAt = $failure
                    try {
                        Assert-HumanSandboxTrialJourney $case.Scenario
                    }
                    catch {
                        continue
                    }
                    throw "$($case.Scenario) swallowed appearance failure $failure."
                }
                if ($busy) {
                    # The app that opens a review for a trial that can't start would ask the person to confirm it.
                    $script:reviewShows = $true
                    $script:appearanceWaits = 0
                    $script:failAt = 0
                    Assert-Refused { Assert-HumanSandboxTrialJourney 'HumanTrialBusy' } 'A busy trial whose review opens was accepted.'
                    $script:reviewShows = $false
                }
                $script:appearanceWaits = 0
                $script:failAt = 0
                $script:failResult = $true
                try {
                    Assert-HumanSandboxTrialJourney $case.Scenario
                }
                catch {
                    $script:failResult = $false
                    continue
                }
                throw "$($case.Scenario) swallowed a result assertion failure."
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryHumanTrialJourneyExpandsSessionPickerBeforeUiSmokeWait()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }

            $connect = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Connect-HumanSandboxTrialImages'
            }, $true))
            if ($connect.Count -ne 1) {
                throw "Expected one Connect-HumanSandboxTrialImages definition; found $($connect.Count)."
            }

            $text = $connect[0].Extent.Text
            $picker = $text.IndexOf('Open-SessionPickerReady', [StringComparison]::Ordinal)
            $expand = $text.IndexOf('[System.Windows.Automation.ExpandCollapsePattern]::Pattern',
                [StringComparison]::Ordinal)
            $wait = $text.IndexOf("Wait-ForUi { By-Name 'UI smoke'", [StringComparison]::Ordinal)

            if ($picker -lt 0) { throw 'SessionPicker is not opened in the human-trial connection journey.' }
            if ($expand -lt 0) { throw 'The human-trial SessionPicker is not expanded.' }
            if ($wait -lt 0) { throw 'The human-trial UI smoke wait is missing.' }
            if (-not ($picker -lt $expand -and $expand -lt $wait)) {
                throw 'The SessionPicker expand must occur after opening the picker and before the UI smoke wait.'
            }
            if ([regex]::Matches($text,
                'ExpandCollapsePattern|Wait-ForUi\s*\{\s*By-Name\s*''UI smoke''').Count -lt 2) {
                throw 'The human-trial AST pin did not find one picker and one wait pattern.'
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryHumanTrialJourneyDrivesRealResultAndPreStepAssertions()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName UIAutomationClient
            Add-Type -AssemblyName UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $functionNames = @(
                'Test-HumanTrialScenario',
                'Set-HumanTrialLaunchArgument',
                'Wait-HumanTrialAppearance',
                'Connect-HumanSandboxTrialImages',
                'Open-HumanSandboxTrialConsent',
                'Assert-HumanTrialStatus',
                'Get-HumanTrialText',
                'Assert-HumanTrialOutput',
                'Assert-HumanSandboxTrialResult',
                'Assert-HumanSandboxTrialJourney')
            foreach ($functionName in $functionNames) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $functionName
                }, $true))
                if ($definition.Count -ne 1) {
                    throw "Expected one $functionName definition; found $($definition.Count)."
                }
                . ([scriptblock]::Create($definition[0].Extent.Text))
            }

            function New-Element(
                [string] $Id,
                [string] $Name = $Id,
                [string] $Text = '',
                [bool] $Enabled = $true,
                [bool] $Scrollable = $false) {
                $element = [pscustomobject]@{
                    Id = $Id
                    Text = $Text
                    HasScroll = $Scrollable
                    Current = [pscustomobject]@{
                        AutomationId = $Id
                        Name = $Name
                        IsEnabled = $Enabled
                    }
                }
                $range = [pscustomobject]@{ Text = $Text }
                $range | Add-Member ScriptMethod GetText {
                    param($MaximumLength)
                    $this.Text
                }
                $element | Add-Member NoteProperty TextPattern ([pscustomobject]@{
                    DocumentRange = $range
                })
                $element | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    if ($Pattern -eq [System.Windows.Automation.TextPattern]::Pattern) {
                        return $this.TextPattern
                    }
                    if ($Pattern -eq [System.Windows.Automation.SelectionItemPattern]::Pattern) {
                        return [pscustomobject]@{} | Add-Member ScriptMethod Select {
                            $script:selectedItems.Add($this.Id)
                        } -PassThru
                    }
                    if ($Pattern -eq [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                        return [pscustomobject]@{} | Add-Member ScriptMethod ScrollIntoView {
                            $script:scrollCalls++
                        } -PassThru
                    }
                    if ($Pattern -eq [System.Windows.Automation.ExpandCollapsePattern]::Pattern) {
                        return [pscustomobject]@{} | Add-Member ScriptMethod Expand {
                            $script:pickerExpandEvents.Add('expand')
                        } -PassThru
                    }
                    throw "Unsupported pattern request for $($this.Id)."
                }
                $element | Add-Member ScriptMethod GetSupportedPatterns {
                    if ($this.HasScroll) {
                        @([System.Windows.Automation.ScrollItemPattern]::Pattern)
                    } else {
                        @()
                    }
                }
                $element
            }

            function Reset-HumanTrial([string] $Scenario) {
                $script:selectedItems = [Collections.Generic.List[string]]::new()
                $script:buttonCalls = [Collections.Generic.List[string]]::new()
                $script:statusRequests = [Collections.Generic.List[string]]::new()
                $script:infoBarRequests = [Collections.Generic.List[string]]::new()
                $script:callAssertions = [Collections.Generic.List[string]]::new()
                $script:pickerExpandEvents = [Collections.Generic.List[string]]::new()
                $script:scrollCalls = 0
                $script:busyPreSteps = 0
                $script:closesFirstChecks = 0
                $script:stopStaysOn = $false
                $script:listenerStateName = 'MCP is unavailable'
                $script:resultVisible = $true
                $script:resultAppeared = $false
                # In the Busy scenario the sandbox of the agent holds the one slot. The slot is read before the review, so the trial
                # answers in its result and no review opens.
                $script:reviewShown = $Scenario -cne 'HumanTrialBusy'
                $script:stop = New-Element `
                    'HumanSandboxTrialStop' 'Stop the human trial' '' `
                    ($Scenario -in @('HumanTrialTimeout', 'HumanTrialStop'))
                $script:exitCode = New-Element `
                    'HumanSandboxTrialExitCode' 'Observed command exit code' '0'
                $script:standardOutput = New-Element `
                    'HumanSandboxTrialStandardOutput' 'Bounded standard output' "NAME=NativeSmoke`n"
            }

            function Assert-Running { }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $value = & $Condition
                if ($value) { return $value }
                throw "Timed out: $Description"
            }
            function Open-SessionPickerReady { New-Element 'SessionPicker' }
            function By-Name([string] $Name) {
                if ($Name -ceq 'UI smoke') {
                    $script:pickerExpandEvents.Add('wait')
                    New-Element 'SessionItem' $Name
                }
            }
            function Visible-Name([string] $Name) {
                if ($Name -ceq 'Connect to UI smoke?') { New-Element 'ConnectConsent' $Name }
            }
            function InfoBar-Message([string] $Id, [string] $Message) {
                $script:infoBarRequests.Add("$Id=$Message")
                if ($Id -ceq 'HumanSandboxTrialStatus') {
                    $script:statusRequests.Add($Message)
                }
                New-Element $Id $Message
            }
            function Save-DetailsScreenshot([string] $Name) {}
            function Invoke-Button(
                [string] $Id, [switch] $Prefix, [switch] $Popup) {
                $script:buttonCalls.Add($Id)
                if ($Id -ceq 'HumanSandboxTrialStop' -and -not $script:stopStaysOn) {
                    $script:stop.Current.IsEnabled = $false
                }
                if ($Id -ceq 'CloseButton' -and $script:resultAppeared) {
                    $script:resultVisible = $false
                }
            }
            # The second trial after a stop has its own test. Here it has to be asked for after the stop trial and no other.
            function Assert-HumanTrialClosesFirstAfterStop { $script:closesFirstChecks++ }
            function Get-ResourceValue([string] $Name) {
                $values = @{
                    HumanSandboxTrialSucceeded = 'Succeeded'
                    HumanSandboxTrialCanceled = 'Canceled'
                    HumanSandboxTrialBusy = 'Busy'
                    HumanSandboxTrialTimedOut = 'Timed out'
                    HumanSandboxTrialStopped = 'Stop confirmed'
                    HumanSandboxTrialStorageRetained = 'Storage retained'
                    'ImageTryInSandboxAction.AutomationProperties.Name' = 'Try in sandbox…'
                }
                $values[$Name]
            }
            function Assert-AgentOperationConsentJourney { $script:busyPreSteps++ }
            function Assert-Calls([int] $ExpectedCount, [string] $ExpectedTrace) {
                $script:callAssertions.Add("$ExpectedCount|$ExpectedTrace")
            }
            function Select-Navigation([string] $Id, [string] $Description) {
                $script:selectedItems.Add($Id)
            }
            function Find-RowByText($List, [string] $Text) {
                if ($List.Id -cne 'ImageInventory' -or $Text -cne 'smoke') {
                    throw "Unexpected row lookup: $($List.Id)/$Text"
                }
                New-Element 'SmokeImageRow' 'smoke' '' $true $true
            }
            function By-IdPrefix([string] $Prefix) {
                if ($Prefix -ceq 'ImageTryInSandboxAction_') {
                    New-Element $Prefix 'Try in sandbox…'
                }
            }
            function By-Id([string] $Id) {
                switch ($Id) {
                    'NavigateAgentSandboxes' { New-Element $Id }
                    'ImageInventory' { New-Element $Id }
                    'AgentMcpState' { New-Element $Id $script:listenerStateName }
                    'HumanSandboxTrialExitCode' { $script:exitCode }
                    'HumanSandboxTrialStandardOutput' { $script:standardOutput }
                    'HumanSandboxTrialStop' { $script:stop }
                    'IHumanSandboxTrialConfirmation' { if ($script:reviewShown) { New-Element $Id } }
                    'HumanSandboxTrialDialog' {
                        if ($script:resultVisible) {
                            $script:resultAppeared = $true
                            New-Element $Id
                        }
                    }
                }
            }

            $startupTrace = 'startup'
            $connectedTrace = 'connected'
            $cases = ConvertFrom-Json $env:PODWIN_HUMAN_TRIAL_CASES
            foreach ($case in $cases) {
                Reset-HumanTrial $case.Scenario
                Assert-HumanSandboxTrialJourney $case.Scenario
                if (($script:pickerExpandEvents -join ',') -cne 'expand,wait') {
                    throw "$($case.Scenario) did not expand SessionPicker before waiting for UI smoke."
                }

                $expectedStatus = switch ($case.Scenario) {
                    'HumanTrialFull' { 'Succeeded' }
                    'HumanTrialDecline' { 'Canceled' }
                    'HumanTrialBusy' { 'Busy' }
                    'HumanTrialTimeout' { 'Timed out Storage retained' }
                    'HumanTrialStop' { 'Stop confirmed Storage retained' }
                    'HumanTrialListenerOff' { 'Succeeded' }
                }
                if ($script:statusRequests -notcontains $expectedStatus) {
                    throw "$($case.Scenario) requested '$($script:statusRequests -join ',')', not '$expectedStatus'."
                }
                if ($case.Scenario -ceq 'HumanTrialDecline') {
                    if ($script:buttonCalls -notcontains 'CloseButton' -or
                        @($script:buttonCalls | Where-Object {
                            $_ -ceq 'PrimaryButton'
                        }).Count -ne 1) {
                        throw 'Decline must close trial consent after the one connection-confirm PrimaryButton.'
                    }
                }
                if ($case.Scenario -ceq 'HumanTrialBusy') {
                    if ($script:busyPreSteps -ne 1 -or
                        $script:callAssertions -notcontains
                            '2|startup,agent:sandbox:create,gate:Inventory,info,containers,images') {
                        throw 'Busy did not run the occupied-slot pre-step and expected trace.'
                    }
                    # No review opens, so nothing is confirmed after the connection: the one PrimaryButton is the connection's.
                    if (@($script:buttonCalls | Where-Object { $_ -ceq 'PrimaryButton' }).Count -ne 1) {
                        throw "Busy pressed '$($script:buttonCalls -join ',')'; only the connection may be confirmed."
                    }
                }
                if ($case.Scenario -ceq 'HumanTrialListenerOff' -and
                    $script:infoBarRequests -notcontains
                        'AgentMcpState=NativeSmoke: listener unavailable (fake only).') {
                    throw 'ListenerOff did not assert the MCP state InfoBar.'
                }
                if ($case.Scenario -ceq 'HumanTrialStop' -and
                    $script:buttonCalls -notcontains 'HumanSandboxTrialStop') {
                    throw 'Stop did not invoke HumanSandboxTrialStop.'
                }
                $expectedClosesFirstChecks = if ($case.Scenario -ceq 'HumanTrialStop') { 1 } else { 0 }
                if ($script:closesFirstChecks -ne $expectedClosesFirstChecks) {
                    throw "$($case.Scenario) asked $($script:closesFirstChecks) times for the second trial, expected $expectedClosesFirstChecks."
                }
            }

            # A busy trial whose review opens is a fault of the app: the person would be asked to confirm a trial that cannot start.
            Reset-HumanTrial 'HumanTrialBusy'
            $script:reviewShown = $true
            try {
                Assert-HumanSandboxTrialJourney 'HumanTrialBusy'
                throw 'Busy accepted a review.'
            }
            catch {
                if ($_.Exception.Message -ceq 'Busy accepted a review.') { throw }
            }

            # The sandbox stopped, so a Stop action that stays on would promise something that is done.
            Reset-HumanTrial 'HumanTrialStop'
            $script:stopStaysOn = $true
            try {
                Assert-HumanSandboxTrialResult 'HumanTrialStop'
                throw 'Stop accepted an enabled Stop action after the sandbox stopped.'
            }
            catch {
                if ($_.Exception.Message -ceq 'Stop accepted an enabled Stop action after the sandbox stopped.') { throw }
            }

            Reset-HumanTrial 'HumanTrialFull'
            $script:exitCode.TextPattern.DocumentRange.Text = '1'
            try {
                Assert-HumanSandboxTrialResult 'HumanTrialFull'
                throw 'Exit code 1 was accepted.'
            }
            catch {
                if ($_.Exception.Message -ceq 'Exit code 1 was accepted.') { throw }
            }

            Reset-HumanTrial 'HumanTrialFull'
            $script:standardOutput.TextPattern.DocumentRange.Text = 'unexpected output'
            try {
                Assert-HumanSandboxTrialResult 'HumanTrialFull'
                throw 'Missing output marker was accepted.'
            }
            catch {
                if ($_.Exception.Message -ceq 'Missing output marker was accepted.') { throw }
            }

            Reset-HumanTrial 'HumanTrialTimeout'
            $script:stop.Current.IsEnabled = $false
            try {
                Assert-HumanSandboxTrialResult 'HumanTrialTimeout'
                throw 'Timeout accepted a disabled Stop action.'
            }
            catch {
                if ($_.Exception.Message -ceq 'Timeout accepted a disabled Stop action.') { throw }
            }

            foreach ($scenario in @('HumanTrialDecline', 'HumanTrialBusy')) {
                Reset-HumanTrial $scenario
                $script:stop.Current.IsEnabled = $true
                try {
                    Assert-HumanSandboxTrialResult $scenario
                    throw "$scenario accepted an enabled Stop action."
                }
                catch {
                    if ($_.Exception.Message -ceq "$scenario accepted an enabled Stop action.") { throw }
                }
            }

            Reset-HumanTrial 'HumanTrialListenerOff'
            $script:listenerStateName = 'MCP is available'
            try {
                Connect-HumanSandboxTrialImages 'HumanTrialListenerOff'
                throw 'ListenerOff accepted the wrong MCP state.'
            }
            catch {
                if ($_.Exception.Message -ceq 'ListenerOff accepted the wrong MCP state.') { throw }
            }

            try {
                Assert-HumanSandboxTrialResult 'HumanTrialUnknown'
                throw 'Unknown scenario was accepted.'
            }
            catch {
                if ($_.Exception.Message -ceq 'Unknown scenario was accepted.') { throw }
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    // The probes journey in a stand-in for the app: a review that offers the five fixed commands, remembers the last choice, and
    // answers a missing program as a result. Every fault of the app that the journey is meant to catch has to fail it.
    [Fact]
    public async Task HumanTrialProbesJourneyChecksTheReviewTheRememberedChoiceAndTheMissingProgramResult()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName UIAutomationClient
            Add-Type -AssemblyName UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $functionNames = @(
                'Test-HumanTrialScenario', 'Wait-HumanTrialAppearance', 'Assert-HumanTrialStatus', 'Get-HumanTrialText',
                'Assert-HumanTrialExitCode', 'Get-HumanTrialProbeList', 'Get-HumanTrialProbeChoice',
                'Wait-HumanTrialCommand', 'Assert-HumanTrialProbeFits', 'Assert-HumanTrialProbeReview',
                'Select-HumanTrialProbe', 'Assert-HumanSandboxTrialProbesJourney', 'Assert-HumanSandboxTrialJourney')
            foreach ($functionName in $functionNames) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $functionName
                }, $true))
                if ($definition.Count -ne 1) {
                    throw "Expected one $functionName definition; found $($definition.Count)."
                }
                . ([scriptblock]::Create($definition[0].Extent.Text))
            }

            $dialogTolerance = 4.0
            $script:pictures = @()
            function Save-DetailsScreenshot([string] $Name) { $script:pictures += $Name }
            $script:probeData = @(
                @{ Id = 'LinuxRelease'; Name = 'Linux release'; Command = 'cat /etc/os-release' },
                @{ Id = 'KernelAndArchitecture'; Name = 'Kernel and architecture'; Command = 'uname -a' },
                @{ Id = 'CurrentUser'; Name = 'Current user'; Command = 'id' },
                @{ Id = 'DiskSpace'; Name = 'Disk space'; Command = 'df -h' },
                @{ Id = 'TopLevelFolders'; Name = 'Top-level folders'; Command = 'ls -la /' })
            $script:resources = @{
                HumanSandboxTrialProbeHeader = 'What to run'
                HumanSandboxTrialProbeChoice = '{0}: {1}'
                HumanSandboxTrialCanceled = 'Canceled'
                HumanSandboxTrialProbeMissing = "This image doesn't have {0}."
                HumanSandboxTrialProbeNotStarted = "This image couldn't start {0}. It may not have it."
                HumanSandboxTrialProbeLinuxRelease = 'Linux release'
                HumanSandboxTrialProbeKernelAndArchitecture = 'Kernel and architecture'
                HumanSandboxTrialProbeCurrentUser = 'Current user'
                HumanSandboxTrialProbeDiskSpace = 'Disk space'
                HumanSandboxTrialProbeTopLevelFolders = 'Top-level folders'
            }

            function New-Element(
                [string] $Id, [string] $Name = $Id, [string] $Text = '', [bool] $Enabled = $true,
                [bool] $Focused = $false, [double] $Top = 0, [double] $Bottom = 0,
                [double] $Left = 0, [double] $Right = 0) {
                $element = [pscustomobject]@{
                    Id = $Id
                    Current = [pscustomobject]@{
                        AutomationId = $Id
                        Name = $Name
                        IsEnabled = $Enabled
                        HasKeyboardFocus = $Focused
                        BoundingRectangle = [pscustomobject]@{ Top = $Top; Bottom = $Bottom; Left = $Left; Right = $Right }
                    }
                }
                $range = [pscustomobject]@{ Text = $Text }
                $range | Add-Member ScriptMethod GetText {
                    param($MaximumLength)
                    $this.Text
                }
                $element | Add-Member NoteProperty TextPattern ([pscustomobject]@{ DocumentRange = $range })
                $element | Add-Member ScriptMethod SetFocus { $script:focusPending = $this.Id }
                $element | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    if ($Pattern -eq [System.Windows.Automation.TextPattern]::Pattern) {
                        return $this.TextPattern
                    }
                    if ($Pattern -eq [System.Windows.Automation.ExpandCollapsePattern]::Pattern) {
                        $list = [pscustomobject]@{}
                        # As the drop-down of a combo box does, the open list takes the focus, and the box has it again when the
                        # list closes.
                        $list | Add-Member ScriptMethod Expand {
                            $script:expanded = $true
                            $script:focus = 'ChoiceItem'
                            $script:listLog.Add('expand')
                            # As the review did when it moved the focus back to Cancel: the focus leaves the list, and the list
                            # closes with it, at once.
                            if ($script:fault -ceq 'ClosesAtOnce') {
                                $script:expanded = $false
                                $script:focus = 'CloseButton'
                            }
                        }
                        $list | Add-Member ScriptMethod Collapse {
                            $script:listLog.Add('collapse')
                            if ($script:fault -cne 'ListStaysOpen') {
                                $script:expanded = $false
                                $script:focus = 'HumanSandboxTrialProbe'
                            }
                        }
                        $list | Add-Member ScriptProperty Current {
                            [pscustomobject]@{ ExpandCollapseState = if ($script:expanded) {
                                [System.Windows.Automation.ExpandCollapseState]::Expanded
                            } else { [System.Windows.Automation.ExpandCollapseState]::Collapsed } }
                        }
                        return $list
                    }
                    if ($Pattern -eq [System.Windows.Automation.SelectionItemPattern]::Pattern) {
                        return [pscustomobject]@{ Choice = $this.Id } | Add-Member ScriptMethod Select {
                            $script:selected = $this.Choice
                            $script:memory = $this.Choice
                            $script:expanded = $false
                            $script:focus = 'HumanSandboxTrialProbe'
                            $script:listLog.Add('select')
                        } -PassThru
                    }
                    throw "Unsupported pattern request for $($this.Id)."
                }
                $element
            }

            # An item of the open list. Its text is the child that the harness measures. A fault moves the text beyond the item, as
            # a clipped text would be, or leaves the item without a text.
            function New-ChoiceItem([string] $Id, [string] $Choice) {
                $item = New-Element $Id $Choice '' $true $false 40 80 0 400
                $item | Add-Member ScriptMethod FindFirst {
                    param($Scope, $Condition)
                    if ($script:fault -ceq 'NoSelectedText') { return $null }
                    if ($Condition.Property -ne [System.Windows.Automation.AutomationElement]::ControlTypeProperty -or
                        $Condition.Value -ne [System.Windows.Automation.ControlType]::Text.Id) { return $null }
                    $limit = if ($script:fault -ceq 'CutOffRight') { 700 } else { 380 }
                    $bottom = if ($script:fault -ceq 'CutOffBottom') { 140 } else { 75 }
                    # The list closes after its text was read, as it does when the review takes the focus back a moment late.
                    if ($script:fault -ceq 'ClosesWhenMeasured') { $script:expanded = $false }
                    return (New-Element 'ChoiceText' $this.Current.Name '' $true $false 45 $bottom 10 $limit)
                }
                $item
            }

            # A list that is closed and can't be edited shows UI Automation nothing: its box has no text in the tree. Open, it
            # holds the items.
            function New-Combo([string] $Id, [string] $Name, [double] $Bottom) {
                $combo = New-Element $Id $Name '' $true $false 0 $Bottom 0 400
                $combo | Add-Member ScriptMethod FindFirst {
                    param($Scope, $Condition)
                    if (-not $script:expanded) { return $null }
                    $selected = @($script:probeData | Where-Object { $_.Id -ceq $script:selected })[0]
                    $choice = '{0}: {1}' -f $selected.Name, $selected.Command
                    if ($Condition.Value -cne $choice) { return $null }
                    return (New-ChoiceItem $selected.Id $choice)
                }
                $combo
            }

            function Reset-Probes([string] $Fault) {
                $script:fault = $Fault
                $script:memory = 'LinuxRelease'
                $script:selected = 'LinuxRelease'
                $script:expanded = $false
                $script:focus = ''
                $script:focusPending = ''
                $script:screen = 'images'
                $script:resultKind = ''
                $script:reviewCount = 0
                $script:stopEnabled = $false
                $script:connected = 0
                $script:buttonCalls = [Collections.Generic.List[string]]::new()
                $script:readable = [Collections.Generic.List[string]]::new()
                $script:listLog = [Collections.Generic.List[string]]::new()
            }

            function Assert-Running { }
            # The reading of the review is checked by its own test. Here it has to be asked for, for each review, and the keyboard
            # starts from Cancel, where the review opened: from there the Tab key reaches the text.
            function Assert-ConsentReadable([string] $Label, [string] $FirstValue) {
                $script:readable.Add("$Label|$FirstValue")
                if ($script:fault -ceq 'Unreadable') { throw 'Injected: the review is cut off.' }
                if ($script:focus -cne 'CloseButton') {
                    throw "Injected: the review was read with the focus on '$($script:focus)' and not on Cancel."
                }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($look = 0; $look -lt 2; $look++) {
                    $value = & $Condition
                    if ($value) { return $value }
                    # UI Automation returns from SetFocus before the focus has moved, so a wait that asks for the focus finds it
                    # at its second look, and a check that does not wait for it does not.
                    if ($script:focusPending) { $script:focus = $script:focusPending; $script:focusPending = '' }
                }
                throw "Timed out: $Description"
            }
            function Get-ResourceValue([string] $Name) { $script:resources[$Name] }
            function Connect-HumanSandboxTrialImages([string] $Scenario) { $script:connected++ }
            function Open-HumanSandboxTrialConsent {
                $script:screen = 'review'
                $script:reviewCount++
                $script:selected = if ($script:fault -ceq 'NoMemory') { 'LinuxRelease' } else { $script:memory }
                $script:expanded = $false
                $script:focus = if ($script:fault -ceq 'NoCancelFocus') { 'HumanSandboxTrialProbe' } else { 'CloseButton' }
            }
            function Invoke-Button([string] $Id, [switch] $Prefix, [switch] $Popup) {
                $script:buttonCalls.Add($Id)
                if ($script:screen -ceq 'review' -and $Id -ceq 'CloseButton') {
                    $script:screen = 'result'
                    $script:resultKind = 'canceled'
                    $script:stopEnabled = $false
                    return
                }
                if ($script:screen -ceq 'review' -and $Id -ceq 'PrimaryButton') {
                    $script:screen = 'result'
                    $script:resultKind = if ($script:selected -ceq 'DiskSpace') { 'missing' } else { 'ok' }
                    $script:stopEnabled = ($script:fault -cne 'StopDisabled')
                    return
                }
                if ($script:screen -ceq 'result' -and $Id -ceq 'CloseButton') { $script:screen = 'images' }
            }
            function InfoBar-Message([string] $Id, [string] $Message) {
                $expected = switch ($script:resultKind) {
                    'canceled' { 'Canceled' }
                    'missing' {
                        if ($script:fault -ceq 'MissingAsError') { 'The command completed with observed exit code 126.' }
                        elseif ($script:fault -ceq 'WrongWords') { "This image doesn't have df." }
                        else { "This image couldn't start df. It may not have it." }
                    }
                    default { 'Succeeded' }
                }
                if ($Id -ceq 'HumanSandboxTrialStatus' -and $Message -ceq $expected) { New-Element $Id $Message }
            }
            function By-Name([string] $Name) {
                if ($script:screen -cne 'review' -or -not $script:expanded) { return }
                foreach ($probe in $script:probeData) {
                    if ($script:fault -ceq 'ListIncomplete' -and $probe.Id -ceq 'TopLevelFolders') { continue }
                    $choice = '{0}: {1}' -f $probe.Name, $probe.Command
                    if ($Name -ceq $choice) { return (New-ChoiceItem $probe.Id $choice) }
                }
            }
            function By-Id([string] $Id) {
                $review = $script:screen -ceq 'review'
                $resultShown = $script:screen -ceq 'result'
                switch ($Id) {
                    'IHumanSandboxTrialConfirmation' { if ($review) { return (New-Element $Id) } }
                    'HumanSandboxTrialProbe' {
                        if ($review -and $script:fault -cne 'NoChoice') {
                            $label = if ($script:fault -ceq 'ChoiceNotNamed') { 'Choice' } else { 'What to run' }
                            $bottom = if ($script:fault -ceq 'ChoiceBelow') { 200 } else { 40 }
                            return (New-Combo $Id $label $bottom)
                        }
                    }
                    'ConsentFieldLabel0' { if ($review) { return (New-Element $Id 'Image pull reference' '' $true $false 50 70) } }
                    'CloseButton' {
                        if ($review -or $resultShown) {
                            return (New-Element $Id 'Cancel' '' $true ($script:focus -ceq 'CloseButton'))
                        }
                    }
                    'ConsentFieldValue2' {
                        if ($review) {
                            $shown = if ($script:fault -ceq 'CommandStuck') { 'cat /etc/os-release' } else {
                                @($script:probeData | Where-Object { $_.Id -ceq $script:selected })[0].Command }
                            return (New-Element $Id $shown)
                        }
                    }
                    'HumanSandboxTrialDialog' { if ($resultShown) { return (New-Element $Id) } }
                    'HumanSandboxTrialExitCode' {
                        if ($resultShown) {
                            $code = if ($script:resultKind -ceq 'missing' -and $script:fault -cne 'ExitZero') { '126' } else { '0' }
                            return (New-Element $Id 'Observed command exit code' $code)
                        }
                    }
                    'HumanSandboxTrialStandardOutput' {
                        if ($resultShown) {
                            $output = if ($script:resultKind -ceq 'missing' -and $script:fault -cne 'OutputHidden') {
                                'OCI runtime exec failed: exec: "df": executable file not found in $PATH: unknown' } else { '' }
                            return (New-Element $Id 'Standard output' $output)
                        }
                    }
                    'HumanSandboxTrialStop' {
                        if ($resultShown) { return (New-Element $Id 'Stop sandbox' '' $script:stopEnabled) }
                    }
                }
            }

            # A closed list shows nothing to UI Automation, whatever the text that is asked for: only an open list holds its items.
            Reset-Probes ''
            $script:screen = 'review'
            $closed = By-Id 'HumanSandboxTrialProbe'
            $closedAsk = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'Linux release: cat /etc/os-release')
            if ($closed.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $closedAsk)) {
                throw 'The stand-in shows the text of a closed list.'
            }
            $script:expanded = $true
            if (-not $closed.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $closedAsk)) {
                throw 'The stand-in shows nothing in an open list.'
            }

            Reset-Probes ''
            Assert-HumanSandboxTrialJourney 'HumanTrialProbes'
            if (($script:pictures -join ',') -cne 'human-trial-probes-result') { throw "The journey saved the pictures '$($script:pictures -join ',')'." }
            if ($script:connected -ne 1) { throw "The journey connected $($script:connected) times." }
            if ($script:reviewCount -ne 2) { throw "The journey opened $($script:reviewCount) reviews, expected 2." }
            if (($script:buttonCalls -join ',') -cne 'CloseButton,CloseButton,PrimaryButton,CloseButton') {
                throw "The journey pressed '$($script:buttonCalls -join ',')'."
            }
            if ($script:memory -cne 'DiskSpace') { throw 'The journey did not choose Disk space.' }
            # Each review measures its choice in the open list and closes the list again. Only the pick of Disk space chooses.
            $expectedList = 'expand,collapse,expand,select,expand,collapse'
            if (($script:listLog -join ',') -cne $expectedList) {
                throw "The list did '$($script:listLog -join ',')', not '$expectedList'."
            }
            if ($script:expanded) { throw 'The journey left the list open.' }
            $expectedReadable = 'Sandbox trial probes review|smoke:latest,Sandbox trial second probes review|smoke:latest'
            if (($script:readable -join ',') -cne $expectedReadable) {
                throw "The journey checked the reading of '$($script:readable -join ',')', not '$expectedReadable'."
            }

            foreach ($fault in @(
                    'NoChoice', 'ChoiceNotNamed', 'ChoiceBelow', 'NoCancelFocus', 'CommandStuck', 'NoMemory',
                    'MissingAsError', 'ExitZero', 'StopDisabled', 'ListIncomplete', 'Unreadable', 'WrongWords',
                    'OutputHidden', 'NoSelectedText', 'CutOffRight', 'CutOffBottom', 'ListStaysOpen',
                    'ClosesAtOnce', 'ClosesWhenMeasured')) {
                Reset-Probes $fault
                try { Assert-HumanSandboxTrialJourney 'HumanTrialProbes' }
                catch { continue }
                throw "The probes journey accepted the fault '$fault'."
            }

            # A list that the review closes by itself, right after a screen reader or Voice Access opened it, fails the journey with
            # its own words, and not with a wait for the choice that only runs out.
            foreach ($case in @(
                    @{ Fault = 'ClosesAtOnce'; Message = 'closed by itself right after it was opened' },
                    @{ Fault = 'ClosesWhenMeasured'; Message = 'closed by itself while its choice was measured' })) {
                Reset-Probes $case.Fault
                $message = ''
                try { Assert-HumanSandboxTrialJourney 'HumanTrialProbes' }
                catch { $message = $_.Exception.Message }
                if ($message -notlike "*$($case.Message)*") {
                    throw "The fault '$($case.Fault)' failed the journey with '$message', not with '$($case.Message)'."
                }
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    // The check that finds a review which is cut off. After the keyboard has read the text and the layout is measured, the explanation
    // has to end inside the content area of the dialog: by the margin that every harness check allows, not beyond it.
    [Fact]
    public async Task AConsentThatEndsBelowTheContentAreaOfItsDialogFailsTheReadabilityCheck()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $definition = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Assert-ConsentReadable'
            }, $true))
            if ($definition.Count -ne 1) { throw "Expected one Assert-ConsentReadable definition; found $($definition.Count)." }
            . ([scriptblock]::Create($definition[0].Extent.Text))

            $dialogTolerance = 4.0
            $script:calls = [Collections.Generic.List[string]]::new()
            function Read-ConsentTextWithKeyboard([string] $Label) { $script:calls.Add("keyboard:$Label") }
            function Assert-ConsentLayout([string] $Label, [string] $FirstValue) { $script:calls.Add("layout:$Label|$FirstValue") }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $value = & $Condition
                if ($value) { return $value }
                throw "Timed out: $Description"
            }
            function Get-DialogParts {
                [pscustomobject]@{ Host = [pscustomobject]@{ Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Bottom = 500.0 } } } }
            }
            function By-Id([string] $Id) {
                if ($Id -ceq 'ConsentExplanation') {
                    [pscustomobject]@{ Current = [pscustomobject]@{
                        BoundingRectangle = [pscustomobject]@{ Bottom = $script:explanationBottom } } }
                }
            }

            foreach ($bottom in @(120.0, 500.0, 504.0)) {
                $script:explanationBottom = $bottom
                $script:calls.Clear()
                Assert-ConsentReadable 'Review' 'smoke:latest'
                if (($script:calls -join ',') -cne 'keyboard:Review,layout:Review|smoke:latest') {
                    throw "The check ran '$($script:calls -join ',')'."
                }
            }
            foreach ($bottom in @(504.5, 560.0, 900.0)) {
                $script:explanationBottom = $bottom
                try { Assert-ConsentReadable 'Review' 'smoke:latest' }
                catch {
                    if ($_.Exception.Message -notlike 'Review is cut off:*') {
                        throw "Unexpected failure: $($_.Exception.Message)"
                    }
                    continue
                }
                throw "A consent that ends at $bottom, below its content area at 500, was accepted."
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    // The layout check of a consent has to measure one that scrolls: what is in view is then the end of it. The first field is out
    // of view, and a row at the top edge can show its value without its label. It must still fail a consent that does not scroll
    // and misses a label, a wrong first field, a label that runs into its value, and an explanation above the fields.
    [Fact]
    public async Task TheConsentLayoutCheckMeasuresAScrolledConsentAndStillCatchesALayoutFault()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName WindowsBase
            Add-Type -AssemblyName UIAutomationClient
            Add-Type -AssemblyName UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            foreach ($functionName in @('Get-RectMargins', 'Assert-RectInside', 'Assert-ConsentLayout')) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $functionName
                }, $true))
                if ($definition.Count -ne 1) { throw "Expected one $functionName definition; found $($definition.Count)." }
                . ([scriptblock]::Create($definition[0].Extent.Text))
            }

            $dialogTolerance = 4.0
            $RightToLeft = $false
            $script:dialogMargins = [Collections.Generic.List[double]]::new()
            function New-Text([string] $Id, [string] $Name, [double] $Left, [double] $Top, [double] $Right, [double] $Bottom) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = $Id; Name = $Name
                    BoundingRectangle = [System.Windows.Rect]::new($Left, $Top, $Right - $Left, $Bottom - $Top) } }
            }
            function New-Label([int] $Row, [double] $Right = 250) {
                New-Text "ConsentFieldLabel$Row" "Label $Row" 110 (100 + 50 * $Row) $Right (140 + 50 * $Row)
            }
            function New-Value([int] $Row) {
                New-Text "ConsentFieldValue$Row" "Value $Row" 270 (100 + 50 * $Row) 590 (140 + 50 * $Row)
            }
            function New-Explanation([double] $Top = 500) { New-Text 'ConsentExplanation' 'Explanation' 110 $Top 590 600 }

            function Get-DialogParts {
                [pscustomobject]@{
                    Host = [pscustomobject]@{ Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(100, 50, 500, 400) } }
                    Root = [pscustomobject]@{ Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(0, 0, 800, 700) } } }
            }
            function Get-DialogElements($Root, $Types) {
                $script:looks++
                if ($script:changes.ContainsKey($script:looks)) { $script:changes[$script:looks] } else { $script:visible }
            }
            function Scroll-ConsentContentToEnd([string] $Label) { $script:scrolls++; $script:visible = $script:endVisible }
            function Get-ConsentScroll { if ($script:scrollable) { [pscustomobject]@{} } }
            function By-Id([string] $Id) {
                if ($Id -ceq 'ConsentFieldValue0' -and $null -ne $script:firstName) {
                    [pscustomobject]@{ Current = [pscustomobject]@{ Name = $script:firstName } }
                }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($try = 0; $try -lt 3; $try++) {
                    $value = & $Condition
                    if ($value) { return $value }
                }
                throw "Timed out: $Description"
            }

            function Test-Layout([hashtable] $Case) {
                $script:visible = $Case.Initial
                $script:endVisible = $Case.End
                $script:scrollable = $Case.Scrollable
                $script:firstName = if ($Case.ContainsKey('First')) { $Case.First } else { 'smoke:latest' }
                $script:scrolls = 0
                $script:looks = 0
                $script:changes = if ($Case.ContainsKey('Changes')) { $Case.Changes } else { @{} }
                Assert-ConsentLayout 'Consent' 'smoke:latest'
                $script:scrolls
            }
            function Expect-Pass([string] $Name, [hashtable] $Case, [int] $Scrolls) {
                $scrolled = Test-Layout $Case
                if ($scrolled -ne $Scrolls) { throw "$Name scrolled $scrolled times, expected $Scrolls." }
            }
            function Expect-Failure([string] $Name, [hashtable] $Case, [string] $Pattern) {
                try { $null = Test-Layout $Case }
                catch {
                    if ($_.Exception.Message -notlike $Pattern) {
                        throw "$Name failed with '$($_.Exception.Message)', expected '$Pattern'."
                    }
                    return
                }
                throw "$Name was accepted."
            }

            $firstRows = 0..3
            $lastRows = 3..7
            $everything = @(0..7 | ForEach-Object { New-Label $_ }) + @(0..7 | ForEach-Object { New-Value $_ }) + @(New-Explanation)
            $top = @($firstRows | ForEach-Object { New-Label $_ }) + @($firstRows | ForEach-Object { New-Value $_ })
            $end = @($lastRows | ForEach-Object { New-Label $_ }) + @($lastRows | ForEach-Object { New-Value $_ }) + @(New-Explanation)
            $endLabelCut = @(4..7 | ForEach-Object { New-Label $_ }) + @($lastRows | ForEach-Object { New-Value $_ }) + @(New-Explanation)

            Expect-Pass 'A consent that fits' @{ Initial = $everything; End = $everything; Scrollable = $false } 0
            Expect-Pass 'A consent that scrolls to its end' @{ Initial = $top; End = $end; Scrollable = $true } 1
            Expect-Pass 'A scrolled consent whose top row shows only its value' @{ Initial = $top; End = $endLabelCut; Scrollable = $true } 1

            # Look 1 decides on the scroll, and looks 2 and 3 are the first pair that has to agree.
            $moving = @($everything | Where-Object { $_.Current.AutomationId -ne 'ConsentExplanation' }) + @(New-Explanation 300)
            Expect-Pass 'A consent that still moves at the first look' @{
                Initial = $everything; End = $everything; Scrollable = $false; Changes = @{ 2 = $moving } } 0
            Expect-Pass 'A consent whose explanation is gone for one look' @{
                Initial = $everything; End = $everything; Scrollable = $false; Changes = @{ 3 = $top } } 0

            Expect-Failure 'A consent that fits but shows a value without its label' @{
                Initial = @(1..7 | ForEach-Object { New-Label $_ }) + @(0..7 | ForEach-Object { New-Value $_ }) + @(New-Explanation)
                End = $everything; Scrollable = $false } '*field labels and*field values*'
            Expect-Failure 'A scrolled consent with a wrong first field' @{
                Initial = $top; End = $end; Scrollable = $true; First = 'other' } "*first field value is 'other'*"
            Expect-Failure 'A consent that fits with a wrong first field' @{
                Initial = $everything; End = $everything; Scrollable = $false; First = 'other' } '*first field value is*'
            Expect-Failure 'A consent without its first field' @{
                Initial = $everything; End = $everything; Scrollable = $false; First = $null } "*first field value is ''*"
            Expect-Failure 'A scrolled consent with a label that runs into its value' @{
                Initial = $top
                End = @($lastRows | ForEach-Object { New-Label $_ 300 }) + @($lastRows | ForEach-Object { New-Value $_ }) + @(New-Explanation)
                Scrollable = $true } '*ConsentFieldLabel3 ends at*'
            Expect-Failure 'A scrolled consent with its explanation above its fields' @{
                Initial = $top
                End = @($lastRows | ForEach-Object { New-Label $_ }) + @($lastRows | ForEach-Object { New-Value $_ }) + @(New-Explanation 300)
                Scrollable = $true } '*explanation starts at*'
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    // The second trial after a stop, in a stand-in for the app: the stopped sandbox of the first trial holds
    // the slot, so the review of the second trial names it as the sandbox that closes first, Cancel lets go of nothing, and only
    // the confirmed review runs the trial. Every fault that the check is meant to catch has to fail it.
    [Fact]
    public async Task ASecondTrialAfterAStopNamesTheStoppedSandboxAndClosesItOnlyWhenItsReviewIsConfirmed()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName UIAutomationClient
            Add-Type -AssemblyName UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            foreach ($functionName in @(
                    'Wait-HumanTrialAppearance', 'Assert-HumanTrialStatus', 'Get-HumanTrialText', 'Assert-HumanTrialOutput',
                    'Get-HumanTrialClosesFirstId', 'Assert-HumanTrialClosesFirstAfterStop')) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $functionName
                }, $true))
                if ($definition.Count -ne 1) {
                    throw "Expected one $functionName definition; found $($definition.Count)."
                }
                . ([scriptblock]::Create($definition[0].Extent.Text))
            }

            $script:resources = @{
                HumanSandboxTrialFieldClosesFirst = 'Closes first'
                HumanSandboxTrialValueClosesFirst = 'Stopped sandbox {0}. Its storage stays on this PC. You can remove it under Agent Sandboxes > Retained sandbox data.'
                HumanSandboxTrialCanceled = 'Canceled'
                HumanSandboxTrialSucceeded = 'Succeeded'
                HumanSandboxTrialBusy = 'Another sandbox operation is using the slot.'
            }

            function New-Element([string] $Id, [string] $Name = $Id, [bool] $Enabled = $true, [string] $Text = '') {
                $element = [pscustomobject]@{ Id = $Id; Current = [pscustomobject]@{
                    AutomationId = $Id; Name = $Name; IsEnabled = $Enabled } }
                $range = [pscustomobject]@{ Text = $Text }
                $range | Add-Member ScriptMethod GetText {
                    param($MaximumLength)
                    $this.Text
                }
                $element | Add-Member NoteProperty TextPattern ([pscustomobject]@{ DocumentRange = $range })
                $element | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    if ($Pattern -eq [System.Windows.Automation.TextPattern]::Pattern) { return $this.TextPattern }
                    throw "Unsupported pattern request for $($this.Id)."
                }
                $element
            }
            function Reset-Second([string] $Fault) {
                $script:fault = $Fault
                $script:screen = 'images'
                $script:resultKind = ''
                $script:reviews = 0
                $script:released = $false
                $script:buttons = [Collections.Generic.List[string]]::new()
                $script:readable = [Collections.Generic.List[string]]::new()
            }
            function Assert-ConsentReadable([string] $Label, [string] $FirstValue) {
                $script:readable.Add("$Label|$FirstValue")
                if ($script:fault -ceq 'Unreadable') { throw 'Injected: the review is cut off.' }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $value = & $Condition
                if ($value) { return $value }
                throw "Timed out: $Description"
            }
            function Get-ResourceValue([string] $Name) { $script:resources[$Name] }
            function Open-HumanSandboxTrialConsent {
                $script:reviews++
                if ($script:fault -ceq 'RefusesBeforeReview') {
                    $script:screen = 'result'
                    $script:resultKind = 'busy'
                }
                else { $script:screen = 'review' }
            }
            function InfoBar-Message([string] $Id, [string] $Message) {
                $expected = switch ($script:resultKind) {
                    'canceled' { 'Canceled' }
                    'busy' { 'Another sandbox operation is using the slot.' }
                    default { 'Succeeded' }
                }
                if ($script:screen -ceq 'result' -and $Id -ceq 'HumanSandboxTrialStatus' -and $Message -ceq $expected) {
                    New-Element $Id $Message
                }
            }
            function Invoke-Button([string] $Id, [switch] $Prefix, [switch] $Popup) {
                $script:buttons.Add($Id)
                if ($script:screen -ceq 'review' -and $Id -ceq 'CloseButton') {
                    $script:screen = 'result'
                    $script:resultKind = 'canceled'
                    if ($script:fault -ceq 'CancelReleases') { $script:released = $true }
                    return
                }
                if ($script:screen -ceq 'review' -and $Id -ceq 'PrimaryButton') {
                    $script:screen = 'result'
                    $script:resultKind = if ($script:fault -ceq 'StaysHeld') { 'busy' } else { 'ok' }
                    if ($script:fault -cne 'StaysHeld') { $script:released = $true }
                    return
                }
                if ($script:screen -ceq 'result' -and $Id -ceq 'CloseButton' -and $script:fault -cne 'NeverCloses') {
                    $script:screen = 'images'
                }
            }
            function By-Id([string] $Id) {
                $review = $script:screen -ceq 'review'
                $resultShown = $script:screen -ceq 'result'
                # Once the sandbox was let go of, the slot is free and a review has nothing to close first.
                $closes = $review -and -not $script:released -and $script:fault -cne 'NoField'
                switch ($Id) {
                    'IHumanSandboxTrialConfirmation' { if ($review) { return (New-Element $Id) } }
                    'ConsentFieldLabel9' {
                        if ($closes) { return (New-Element $Id $(if ($script:fault -ceq 'WrongLabel') { 'Also closes' } else { 'Closes first' })) }
                    }
                    'ConsentFieldValue9' {
                        if ($closes) {
                            $short = if ($script:fault -ceq 'OtherIdAfterCancel' -and $script:reviews -gt 1) { '99999999' } else { '0123abcd' }
                            $format = $script:resources.HumanSandboxTrialValueClosesFirst
                            $shown = switch ($script:fault) {
                                'FullId' { $format -f '0123abcd-1111-2222-3333-444455556666' }
                                'NoStorageSentence' { "Stopped sandbox $short." }
                                default { $format -f $short }
                            }
                            return (New-Element $Id $shown)
                        }
                    }
                    'HumanSandboxTrialDialog' { if ($resultShown) { return (New-Element $Id) } }
                    'HumanSandboxTrialStop' {
                        if ($resultShown) {
                            $enabled = if ($script:resultKind -ceq 'ok') { $script:fault -cne 'StopDisabled' }
                                elseif ($script:resultKind -ceq 'canceled') { $script:fault -ceq 'CanceledStopEnabled' }
                                else { $false }
                            return (New-Element $Id 'Stop sandbox' $enabled)
                        }
                    }
                    'HumanSandboxTrialExitCode' { if ($resultShown) { return (New-Element $Id 'Observed command exit code' $true '0') } }
                    'HumanSandboxTrialStandardOutput' {
                        if ($resultShown) {
                            $output = if ($script:fault -ceq 'NoOutput') { '' } else { "NAME=NativeSmoke`n" }
                            return (New-Element $Id 'Standard output' $true $output)
                        }
                    }
                }
            }

            Reset-Second ''
            Assert-HumanTrialClosesFirstAfterStop
            if (($script:buttons -join ',') -cne 'CloseButton,CloseButton,PrimaryButton,CloseButton') {
                throw "The check pressed '$($script:buttons -join ',')'."
            }
            if ($script:reviews -ne 2) { throw "The check opened $($script:reviews) reviews, expected 2." }
            if (-not $script:released) { throw 'The confirmed review did not let go of the sandbox.' }
            if ($script:screen -cne 'images') { throw 'The check left the result dialog open.' }
            if (($script:readable -join ',') -cne 'Sandbox trial that closes the last sandbox first|smoke:latest') {
                throw "The check read '$($script:readable -join ',')'."
            }

            foreach ($fault in @(
                    'RefusesBeforeReview', 'NoField', 'WrongLabel', 'FullId', 'NoStorageSentence', 'CancelReleases',
                    'OtherIdAfterCancel', 'Unreadable', 'StaysHeld', 'NoOutput', 'StopDisabled', 'CanceledStopEnabled',
                    'NeverCloses')) {
                Reset-Second $fault
                try { Assert-HumanTrialClosesFirstAfterStop }
                catch { continue }
                throw "The check accepted the fault '$fault'."
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HumanTrialBranchReturnsAfterJourney()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $branch = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.IfStatementAst] -and
                    $node.Clauses[0].Item1.Extent.Text -match 'Test-HumanTrialScenario'
            }, $true))
            if ($branch.Count -ne 1) { throw "Expected one HumanTrial branch, found $($branch.Count)." }
            $statements = $branch[0].Clauses[0].Item2.Statements
            if (-not $statements -or
                $statements[-1] -isnot [Management.Automation.Language.ReturnStatementAst]) {
                throw 'The HumanTrial branch must return immediately after its journey.'
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    private static async Task<PowerShellResult> RunPowerShellAsync(string script)
    {
        var powershell = Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        Assert.True(File.Exists(powershell), $"PowerShell was not found at {powershell}.");
        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedSourcePath();
        start.Environment["PODWIN_HUMAN_TRIAL_CASES"] = JsonSerializer.Serialize(cases);
        start.Environment["PODWIN_HUMAN_TRIAL_ALL_CASES"] = JsonSerializer.Serialize(allCases);
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
        })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(cancellation.Token);
        return new(process.ExitCode, await output, await error);
    }

    private sealed record PowerShellResult(int ExitCode, string Output, string Error)
    {
        public string Failure => $"PowerShell failed:\n{Error}\n{Output}";
    }
}
