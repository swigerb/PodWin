function Test-HumanTrialScenario([string] $Scenario) {
    $Scenario -in @(
        'HumanTrialFull', 'HumanTrialDecline', 'HumanTrialBusy',
        'HumanTrialTimeout', 'HumanTrialStop', 'HumanTrialListenerOff')
}

function Set-HumanTrialLaunchArgument(
    [System.Diagnostics.ProcessStartInfo] $StartInfo, [string] $Scenario) {
    $arguments = @{
        HumanTrialFull = '--native-smoke-human-trial-full'
        HumanTrialDecline = '--native-smoke-human-trial-decline'
        HumanTrialBusy = '--native-smoke-human-trial-busy'
        HumanTrialTimeout = '--native-smoke-human-trial-timeout'
        HumanTrialStop = '--native-smoke-human-trial-stop'
        HumanTrialListenerOff = '--native-smoke-human-trial-listener-off'
    }
    if ($arguments.ContainsKey($Scenario)) {
        $StartInfo.Arguments = $arguments[$Scenario]
    }
}

function Wait-HumanTrialAppearance([string] $AutomationId, [string] $Description) {
    $element = Wait-ForUi {
        $candidate = By-Id $AutomationId
        if ($candidate) { $candidate }
    } $Description
    if (-not $element) { throw "$Description never appeared." }
    $element
}

function Connect-HumanSandboxTrialImages([string] $Scenario) {
    if ($Scenario -ceq 'HumanTrialBusy') {
        Assert-AgentOperationConsentJourney
    }
    (Open-SessionPickerReady).GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'human trial fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'human trial connection consent'
    Invoke-Button 'PrimaryButton'
    $expectedTrace = if ($Scenario -ceq 'HumanTrialBusy') {
        "$startupTrace,agent:sandbox:create,gate:Inventory,info,containers,images"
    } else {
        $connectedTrace
    }
    Assert-Calls 2 $expectedTrace

    if ($Scenario -ceq 'HumanTrialListenerOff') {
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } 'Agent Sandboxes navigation').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            InfoBar-Message 'AgentMcpState' 'NativeSmoke: listener unavailable (fake only).'
        } 'human trial MCP listener-off state'
        $null = Wait-ForUi {
            $state = By-Id 'AgentMcpState'
            if ($state -and $state.Current.Name -ceq 'MCP is unavailable') { $state }
        } 'human trial listener-off detail'
    }

    Select-Navigation 'NavigateImages' 'Images for human sandbox trial'
    $null = Wait-ForUi { By-Id 'ImageInventory' } 'human trial image inventory'
}

function Open-HumanSandboxTrialConsent {
    $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'human trial image list'
    $smokeImage = Wait-ForUi {
        $row = Find-RowByText $imageList 'smoke'
        if ($row) { $row }
    } 'human trial smoke image row'
    if ($smokeImage.GetSupportedPatterns() -contains
        [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $smokeImage.GetCurrentPattern(
            [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    Invoke-Button 'ImagesRowActions_' -Prefix
    $action = Wait-ForUi {
        $candidate = By-IdPrefix 'ImageTryInSandboxAction_'
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    } 'enabled Try in sandbox action'
    if ($action.Current.Name -cne 'Try in sandbox') {
        throw "The human trial action was '$($action.Current.Name)', not 'Try in sandbox'."
    }
    Invoke-Button 'ImageTryInSandboxAction_' -Prefix -Popup
}

function Assert-HumanTrialStatus([string] $Expected, [string] $Description) {
    $null = Wait-ForUi {
        InfoBar-Message 'HumanSandboxTrialStatus' $Expected
    } $Description
}

function Get-HumanTrialText($Element) {
    $Element.GetCurrentPattern(
        [System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)
}

function Assert-HumanTrialOutput {
    $null = Wait-ForUi {
        $candidate = By-Id 'HumanSandboxTrialExitCode'
        if ($candidate -and (Get-HumanTrialText $candidate).Trim() -ceq '0') { $candidate }
    } 'human trial exit code'
    $null = Wait-ForUi {
        $candidate = By-Id 'HumanSandboxTrialStandardOutput'
        if ($candidate -and (Get-HumanTrialText $candidate).IndexOf(
            'NAME=NativeSmoke', [StringComparison]::Ordinal) -ge 0) { $candidate }
    } 'human trial standard output'
}

function Assert-HumanSandboxTrialResult([string] $Scenario) {
    $succeeded = Get-ResourceValue 'HumanSandboxTrialSucceeded'
    $retained = Get-ResourceValue 'HumanSandboxTrialStorageRetained'
    switch ($Scenario) {
        'HumanTrialFull' {
            Assert-HumanTrialStatus $succeeded 'successful human trial result'
            Assert-HumanTrialOutput
        }
        'HumanTrialDecline' {
            Assert-HumanTrialStatus (Get-ResourceValue 'HumanSandboxTrialCanceled') `
                'declined human trial result'
            $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } `
                'declined human trial Stop action'
            if ($stop.Current.IsEnabled) {
                throw 'A declined human trial exposed an enabled Stop action.'
            }
        }
        'HumanTrialBusy' {
            Assert-HumanTrialStatus (Get-ResourceValue 'HumanSandboxTrialBusy') `
                'busy human trial result'
            $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } `
                'busy human trial Stop action'
            if ($stop.Current.IsEnabled) {
                throw 'A busy human trial exposed an enabled Stop action.'
            }
        }
        'HumanTrialTimeout' {
            $timedOut = (Get-ResourceValue 'HumanSandboxTrialTimedOut') + ' ' + $retained
            Assert-HumanTrialStatus $timedOut 'timed-out human trial result'
            $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } 'timed-out human trial Stop action'
            if (-not $stop.Current.IsEnabled) {
                throw 'A timed-out human trial did not retain an enabled Stop action.'
            }
        }
        'HumanTrialStop' {
            Assert-HumanTrialStatus $succeeded 'stoppable human trial result'
            Assert-HumanTrialOutput
            Invoke-Button 'HumanSandboxTrialStop'
            $stopped = (Get-ResourceValue 'HumanSandboxTrialStopped') + ' ' + $retained
            Assert-HumanTrialStatus $stopped 'stopped human trial result'
            $stop = Wait-ForUi {
                $candidate = By-Id 'HumanSandboxTrialStop'
                if ($candidate -and -not $candidate.Current.IsEnabled) { $candidate }
            } 'disabled Stop action after the human trial stops'
        }
        'HumanTrialListenerOff' {
            Assert-HumanTrialStatus $succeeded 'listener-off human trial result'
            Assert-HumanTrialOutput
        }
        default { throw "Unknown human sandbox trial scenario '$Scenario'." }
    }
}

function Assert-HumanSandboxTrialJourney([string] $Scenario) {
    Connect-HumanSandboxTrialImages $Scenario
    Open-HumanSandboxTrialConsent
    $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' `
        "$Scenario consent dialog"
    if ($Scenario -ceq 'HumanTrialDecline') {
        Invoke-Button 'CloseButton'
    } else {
        Invoke-Button 'PrimaryButton'
    }
    $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' `
        "$Scenario result dialog"
    Assert-HumanSandboxTrialResult $Scenario
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } `
        "$Scenario result dialog to close"
    Write-Host "PASS: $Scenario human sandbox trial consent and result journey."
}
