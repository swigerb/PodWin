using System.Diagnostics;
using System.Text.Json;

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
            . ([scriptblock]::Create($resolver.Extent.Text))
            . ([scriptblock]::Create($setter.Extent.Text))
            $cases = ConvertFrom-Json $env:PODWIN_HUMAN_TRIAL_CASES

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
                $startInfo = [Diagnostics.ProcessStartInfo]::new()
                Set-HumanTrialLaunchArgument $startInfo $scenario
                $actual = @($startInfo.Arguments.Trim() -split '\s+')
                if ($actual.Count -ne 1 -or $actual[0] -cne $case.Argument) {
                    throw "-$($case.Switch) mapped to '$($startInfo.Arguments)', expected '$($case.Argument)'."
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
            function Get-ResourceValue([string] $Name) { $Name }
            function By-Id([string] $Id) {
                if ($script:trackAppearance) { $script:observedIds.Add($Id) }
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

            $cases = ConvertFrom-Json $env:PODWIN_HUMAN_TRIAL_CASES
            foreach ($case in $cases) {
                $script:observedIds = [Collections.Generic.List[string]]::new()
                $script:appearanceWaits = 0
                $script:failAt = 0
                $script:failResult = $false
                Assert-HumanSandboxTrialJourney $case.Scenario
                if ($script:appearanceWaits -ne 2) {
                    throw "$($case.Scenario) performed $($script:appearanceWaits) appearance waits, expected 2."
                }
                if (($script:observedIds -join ',') -cne
                    'IHumanSandboxTrialConfirmation,HumanSandboxTrialDialog') {
                    throw "$($case.Scenario) waited for '$($script:observedIds -join ',')'."
                }
                foreach ($failure in @(1, 2)) {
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
                $script:listenerStateName = 'MCP is unavailable'
                $script:resultVisible = $true
                $script:resultAppeared = $false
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
            function Invoke-Button(
                [string] $Id, [switch] $Prefix, [switch] $Popup) {
                $script:buttonCalls.Add($Id)
                if ($Id -ceq 'HumanSandboxTrialStop') {
                    $script:stop.Current.IsEnabled = $false
                }
                if ($Id -ceq 'CloseButton' -and $script:resultAppeared) {
                    $script:resultVisible = $false
                }
            }
            function Get-ResourceValue([string] $Name) {
                $values = @{
                    HumanSandboxTrialSucceeded = 'Succeeded'
                    HumanSandboxTrialCanceled = 'Canceled'
                    HumanSandboxTrialBusy = 'Busy'
                    HumanSandboxTrialTimedOut = 'Timed out'
                    HumanSandboxTrialStopped = 'Stopped'
                    HumanSandboxTrialStorageRetained = 'Storage retained'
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
                    New-Element $Prefix 'Try in sandbox'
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
                    'IHumanSandboxTrialConfirmation' { New-Element $Id }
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
                    'HumanTrialStop' { 'Stopped Storage retained' }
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
