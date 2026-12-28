function Test-HumanTrialScenario([string] $Scenario) {
    $Scenario -in @(
        'HumanTrialFull', 'HumanTrialDecline', 'HumanTrialBusy',
        'HumanTrialTimeout', 'HumanTrialStop', 'HumanTrialListenerOff', 'HumanTrialProbes')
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
        HumanTrialProbes = '--native-smoke-human-trial-probes'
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
    $actionName = Get-ResourceValue 'ImageTryInSandboxAction.AutomationProperties.Name'
    if ($action.Current.Name -cne $actionName) {
        throw "The human trial action was '$($action.Current.Name)', not '$actionName'."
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
            # The stop returns only after WSLc said that the container ended, so the result says so, and nothing is left to stop.
            $stopped = (Get-ResourceValue 'HumanSandboxTrialStopped') + ' ' + $retained
            Assert-HumanTrialStatus $stopped 'confirmed human trial stop'
            $null = Wait-ForUi {
                $candidate = By-Id 'HumanSandboxTrialStop'
                if ($candidate -and -not $candidate.Current.IsEnabled) { $candidate }
            } 'disabled Stop action after the human trial stop was confirmed'
        }
        'HumanTrialListenerOff' {
            Assert-HumanTrialStatus $succeeded 'listener-off human trial result'
            Assert-HumanTrialOutput
        }
        default { throw "Unknown human sandbox trial scenario '$Scenario'." }
    }
}

function Assert-HumanTrialExitCode([string] $Expected) {
    $null = Wait-ForUi {
        $candidate = By-Id 'HumanSandboxTrialExitCode'
        if ($candidate -and (Get-HumanTrialText $candidate).Trim() -ceq $Expected) { $candidate }
    } "human trial exit code $Expected"
}

# The five fixed commands of the review, by the names of Core's probe ids. The harness repeats the commands on purpose: the
# review has to show exactly these lists, and a change to one of them is a change that someone reviews.
function Get-HumanTrialProbeList {
    @(
        @{ Id = 'LinuxRelease'; Command = 'cat /etc/os-release' },
        @{ Id = 'KernelAndArchitecture'; Command = 'uname -a' },
        @{ Id = 'CurrentUser'; Command = 'id' },
        @{ Id = 'DiskSpace'; Command = 'df -h' },
        @{ Id = 'TopLevelFolders'; Command = 'ls -la /' }
    )
}

# What the review's list shows for one command: its name and the exact command, joined as the app joins them.
function Get-HumanTrialProbeChoice([string] $Id, [string] $Command) {
    (Get-ResourceValue 'HumanSandboxTrialProbeChoice') -f (Get-ResourceValue "HumanSandboxTrialProbe$Id"), $Command
}

# The third field of the review is the exact command. The review builds its fields again when the choice changes.
function Wait-HumanTrialCommand([string] $Expected, [string] $Description) {
    $null = Wait-ForUi {
        $field = By-Id 'ConsentFieldValue2'
        if ($field -and $field.Current.Name -ceq $Expected) { $field }
    } $Description
}

# The choice of command is the first control of the review: named, above the first field, and Cancel keeps the focus. The
# review is read whole at any size of text: its fields scroll, the keyboard reaches them, and the explanation ends inside the
# dialog. The first field is the image that the fake inventory offers.
function Assert-HumanTrialProbeReview([string] $Command, [string] $Description) {
    $combo = Wait-HumanTrialAppearance 'HumanSandboxTrialProbe' "$Description probe choice"
    $header = Get-ResourceValue 'HumanSandboxTrialProbeHeader'
    if ($combo.Current.Name -cne $header) {
        throw "The probe choice of the $Description was named '$($combo.Current.Name)', not '$header'."
    }
    $firstField = Wait-HumanTrialAppearance 'ConsentFieldLabel0' "$Description first field"
    if ($combo.Current.BoundingRectangle.Bottom -gt $firstField.Current.BoundingRectangle.Top) {
        throw "The probe choice is not above the first field of the $Description."
    }
    $null = Wait-ForUi {
        $close = By-Id 'CloseButton'
        if ($close -and $close.Current.HasKeyboardFocus) { $close }
    } "$Description Cancel focus"
    Wait-HumanTrialCommand $Command "$Description command"
    $probe = @(Get-HumanTrialProbeList | Where-Object { $_.Command -ceq $Command })[0]
    Assert-HumanTrialProbeFits $combo (Get-HumanTrialProbeChoice $probe.Id $probe.Command) $Description
    Assert-ConsentReadable "Sandbox trial $Description" 'smoke:latest'
}

# The choice is its name and its exact command, which is long next to a review of about 500 px at 200% text. The text wraps, so
# its item in the list grows to hold it: the text has to lie inside the item, whatever the size of the text. A text that the item
# clips would lie beyond it. A list that is closed and can't be edited shows UI Automation no text, so the list is opened for the
# measurement and closed again without choosing anything, and the focus goes back to Cancel, where the review opened. Only a
# screenshot shows the choice in the box of the closed list.
#
# The list is opened at once, right after the review opened, as UI Automation's Expand does it for a screen reader or Voice Access:
# no key and no click. The review has to keep it open, with the focus that it took. A list that is found closed twice, or that
# closed by the time its choice was measured, is that fault, and the message says so, where the wait for its choice would only
# run out.
function Assert-HumanTrialProbeFits($Combo, [string] $Choice, [string] $Description) {
    $list = $Combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $list.Expand()
    $looks = @{ Closed = 0 }
    try {
        $item = Wait-ForUi {
            $candidate = By-Name $Choice
            if ($candidate) { return $candidate }
            if ($list.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
                $looks.Closed++
                if ($looks.Closed -ge 2) { throw "The list of the $Description closed by itself right after it was opened." }
            }
        } "the choice '$Choice' in the open list of the $Description"
        $text = Wait-ForUi {
            $item.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Text))
        } "the text of the choice '$Choice' in the open list of the $Description"
        $outer = $item.Current.BoundingRectangle
        $inner = $text.Current.BoundingRectangle
        if ($inner.Left -lt $outer.Left - $dialogTolerance -or $inner.Right -gt $outer.Right + $dialogTolerance -or
            $inner.Top -lt $outer.Top - $dialogTolerance -or $inner.Bottom -gt $outer.Bottom + $dialogTolerance) {
            [Console]::Error.WriteLine("HumanTrialProbeCutOffFailed; $Description; Choice=$Choice; Text=$inner; Item=$outer; Tolerance=$dialogTolerance")
            throw "The choice in the open list of the $Description is cut off."
        }
        if ($list.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) {
            throw "The list of the $Description closed by itself while its choice was measured."
        }
    }
    finally {
        $list.Collapse()
    }
    $null = Wait-ForUi {
        $list.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed
    } "the list of the $Description to close after its choice was measured"
    (Wait-ForUi { By-Id 'CloseButton' } "Cancel of the $Description").SetFocus()
    $null = Wait-ForUi {
        $close = By-Id 'CloseButton'
        if ($close -and $close.Current.HasKeyboardFocus) { $close }
    } "$Description Cancel focus after the list closed"
}

function Select-HumanTrialProbe([string] $Id, [string] $Command) {
    $combo = Wait-HumanTrialAppearance 'HumanSandboxTrialProbe' 'human trial probe choice'
    $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    foreach ($probe in Get-HumanTrialProbeList) {
        $name = Get-HumanTrialProbeChoice $probe.Id $probe.Command
        $null = Wait-ForUi { By-Name $name } "the list of the review offers '$name'"
    }
    $target = Get-HumanTrialProbeChoice $Id $Command
    (Wait-ForUi { By-Name $target } "probe '$target'").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Wait-HumanTrialCommand $Command "the exact command of '$target'"
}

# One launch has one sandbox, so the journey reaches both sides of the choice with two reviews. The first review offers the
# default and the five commands, and the person picks Disk space and cancels. The second starts with that choice. The image of
# the fake has no shell and no df: the engine answers 126 with its own message, and that is a result, not an error. It shows
# the exit code and the message, offers Stop and says nothing failed.
function Assert-HumanSandboxTrialProbesJourney {
    $probes = @(Get-HumanTrialProbeList)
    $defaultProbe = $probes[0]
    $diskProbe = @($probes | Where-Object { $_.Id -ceq 'DiskSpace' })[0]

    Open-HumanSandboxTrialConsent
    $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' 'probes review'
    Assert-HumanTrialProbeReview $defaultProbe.Command 'probes review'
    Select-HumanTrialProbe $diskProbe.Id $diskProbe.Command
    Invoke-Button 'CloseButton'
    $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' 'probes canceled result dialog'
    Assert-HumanTrialStatus (Get-ResourceValue 'HumanSandboxTrialCanceled') 'canceled probes result'
    $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } 'canceled probes Stop action'
    if ($stop.Current.IsEnabled) { throw 'A canceled probes review exposed an enabled Stop action.' }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } 'probes canceled result dialog to close'

    Open-HumanSandboxTrialConsent
    $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' 'second probes review'
    Assert-HumanTrialProbeReview $diskProbe.Command 'second probes review'
    Invoke-Button 'PrimaryButton'
    $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' 'probes result dialog'
    Assert-HumanTrialStatus ((Get-ResourceValue 'HumanSandboxTrialProbeNotStarted') -f 'df') 'missing program result'
    Assert-HumanTrialExitCode '126'
    $null = Wait-ForUi {
        $candidate = By-Id 'HumanSandboxTrialStandardOutput'
        if ($candidate -and (Get-HumanTrialText $candidate).IndexOf(
            'executable file not found', [StringComparison]::Ordinal) -ge 0) { $candidate }
    } 'the message of the engine in the output of the missing program'
    $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } 'missing program Stop action'
    if (-not $stop.Current.IsEnabled) { throw 'The result of a missing program did not keep an enabled Stop action.' }
    Save-DetailsScreenshot 'human-trial-probes-result'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } 'probes result dialog to close'
    Write-Host 'PASS: HumanTrialProbes review, remembered choice and missing program journey.'
}

# The last field of a review that closes the sandbox of the last trial first: its label, and its text, which is the text of the app
# with the first eight hex digits of the sandbox ID in place of {0}, as the list of retained sandbox data shows an ID. The field
# is the ninth: the eight that every review has come before it. It returns the short ID, so that a later review can be compared
# with it.
function Get-HumanTrialClosesFirstId([string] $Description) {
    $label = Wait-HumanTrialAppearance 'ConsentFieldLabel8' "$Description field that names the sandbox that closes first"
    $expectedLabel = Get-ResourceValue 'HumanSandboxTrialFieldClosesFirst'
    if ($label.Current.Name -cne $expectedLabel) {
        throw "The last field of the $Description is '$($label.Current.Name)', not '$expectedLabel'."
    }
    $value = Wait-HumanTrialAppearance 'ConsentFieldValue8' "$Description sandbox that closes first"
    $pattern = '^' + [regex]::Escape((Get-ResourceValue 'HumanSandboxTrialValueClosesFirst')).Replace('\{0}', '(?<id>[0-9a-f]{8})') + '$'
    if ($value.Current.Name -cmatch $pattern) { return $Matches['id'] }
    throw "The sandbox that the $Description closes first reads '$($value.Current.Name)', which is not the text of the app with an ID of eight hex digits."
}

# The sandbox of the first trial stopped, as on a real PC, and it still holds the one slot. A second trial is no refusal: its review names that sandbox in its last field, "Closes first", and
# says that its storage stays. Cancel lets go of nothing, so the next review names the same sandbox. Confirm lets it go and runs
# the new trial. The fake has one slot, so a result proves that the first sandbox was closed before the second was created.
function Assert-HumanTrialClosesFirstAfterStop {
    Open-HumanSandboxTrialConsent
    $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' 'review of the second human trial'
    $closing = Get-HumanTrialClosesFirstId 'review of the second human trial'
    Assert-ConsentReadable 'Sandbox trial that closes the last sandbox first' 'smoke:latest'
    Invoke-Button 'CloseButton'
    $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' 'result of the canceled second human trial'
    Assert-HumanTrialStatus (Get-ResourceValue 'HumanSandboxTrialCanceled') 'canceled second human trial'
    $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } 'canceled second human trial Stop action'
    if ($stop.Current.IsEnabled) { throw 'A canceled second human trial exposed an enabled Stop action.' }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } 'canceled second human trial result dialog to close'

    Open-HumanSandboxTrialConsent
    $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' 'review of the second human trial after Cancel'
    $again = Get-HumanTrialClosesFirstId 'review of the second human trial after Cancel'
    if ($again -cne $closing) {
        throw "Cancel let go of the sandbox ${closing}: the next review names ${again}."
    }
    Invoke-Button 'PrimaryButton'
    $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' 'result of the second human trial'
    Assert-HumanTrialStatus (Get-ResourceValue 'HumanSandboxTrialSucceeded') 'result of the second human trial'
    Assert-HumanTrialOutput
    $stop = Wait-ForUi { By-Id 'HumanSandboxTrialStop' } 'second human trial Stop action'
    if (-not $stop.Current.IsEnabled) { throw 'The second human trial did not keep an enabled Stop action.' }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } 'second human trial result dialog to close'
}

function Assert-HumanSandboxTrialJourney([string] $Scenario) {
    Connect-HumanSandboxTrialImages $Scenario
    if ($Scenario -ceq 'HumanTrialProbes') {
        Assert-HumanSandboxTrialProbesJourney
        return
    }
    Open-HumanSandboxTrialConsent
    if ($Scenario -ceq 'HumanTrialBusy') {
        # The agent's sandbox is running and holds the one slot. The slot is read before the review, so the result comes first
        # and no review ever opens: a review would ask the person to confirm a trial that can't start.
        $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' "$Scenario result dialog"
        if (By-Id 'IHumanSandboxTrialConfirmation') {
            throw 'A busy human trial showed its review although a running sandbox holds the slot.'
        }
    } else {
        $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' `
            "$Scenario consent dialog"
        if ($Scenario -ceq 'HumanTrialDecline') {
            Invoke-Button 'CloseButton'
        } else {
            Invoke-Button 'PrimaryButton'
        }
        $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' `
            "$Scenario result dialog"
    }
    Assert-HumanSandboxTrialResult $Scenario
    Save-DetailsScreenshot "human-trial-$($Scenario.Substring('HumanTrial'.Length).ToLowerInvariant())-result"
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } `
        "$Scenario result dialog to close"
    if ($Scenario -ceq 'HumanTrialStop') {
        Assert-HumanTrialClosesFirstAfterStop
    }
    Write-Host "PASS: $Scenario human sandbox trial consent and result journey."
}
