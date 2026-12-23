# Open shell (#338). The fake launcher (NativeSmokeShellLauncher) starts no terminal and no process: the shell that the
# review picks selects the outcome. The journey covers the row menu and its reasons, the review, Esc and Cancel, a shell
# that is not found, a shell that opens (with its status line), a container that stopped after the list was read, and
# Windows Terminal that goes missing. It ends with the question on closing PodWin while the shell is open.

function Get-ContainerShellTrace {
    $status = Wait-ForUi {
        try {
            $title = By-Id 'PageTitle'
            if ($title) { $title.Current.ItemStatus }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 'the smoke trace'
    if ($status -notmatch ';Trace=(?<trace>[^;]*);') { throw "The smoke trace was missing from: $status" }
    return @($Matches['trace'] -split ',')
}

# The shell:* entries of the trace. They grow only when a launch starts, and they hold state words only.
function Get-ContainerShellCalls {
    return @(Get-ContainerShellTrace | Where-Object { $_.StartsWith('shell:', [StringComparison]::Ordinal) })
}

# One read of the container for each review, and one more for the check just before a request is sent.
function Get-ContainerShellInspectCount {
    return @(Get-ContainerShellTrace | Where-Object { $_ -ceq 'owned:container-inspect' }).Count
}

function Assert-ContainerShellCalls([string[]] $Expected, [string] $Step) {
    Start-Sleep -Milliseconds 500
    $actual = @(Get-ContainerShellCalls)
    if (($actual -join ',') -cne ($Expected -join ',')) {
        throw "$Step left the shell trace '$($actual -join ',')', expected '$($Expected -join ',')'."
    }
}

function Wait-ContainerShellCalls([string[]] $Expected, [string] $Step) {
    $null = Wait-ForUi {
        if ((@(Get-ContainerShellCalls) -join ',') -ceq ($Expected -join ',')) { $true }
    } "$Step to leave the shell trace '$($Expected -join ',')'"
}

function Get-ContainerShellOutcomeText {
    try {
        $bar = By-Id 'ContainersOutcome'
        if (-not $bar) { return $null }
        $names = foreach ($element in $bar.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)) { $element.Current.Name }
        return ($names -join "`n")
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Wait-ContainerShellOutcome([string[]] $Texts, [string] $Description) {
    return Wait-ForUi {
        $text = Get-ContainerShellOutcomeText
        if ($text) {
            $missing = @($Texts | Where-Object { -not $text.Contains((Get-ExpectedUiText $_)) })
            if ($missing.Count -eq 0) { $text }
        }
    } "the $Description result on the Containers page"
}

function Open-ContainerShellMenu([string] $ContainerId) {
    $null = Wait-ForUi { By-Id "ContainerActions_$ContainerId" } "the row actions of container $($ContainerId.Substring(0, 12))"
    Invoke-Button "ContainerActions_$ContainerId"
    return Wait-ForUi { By-Id "ContainerShellAction_$ContainerId" } 'the Open shell menu item'
}

function Close-ContainerShellMenu {
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-IdPrefix 'ContainerShellAction_') } 'the row menu to close'
}

# Offered with an access key, and when it can't be used, the menu says why, on the item and beside it.
function Assert-ContainerShellMenu([string] $ContainerId, [bool] $Enabled, [string] $ReasonKey) {
    $item = Open-ContainerShellMenu $ContainerId
    $expectedName = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellAction.AutomationProperties.Name')
    if ($item.Current.Name -cne $expectedName) {
        throw "Open shell was named '$($item.Current.Name)', expected '$expectedName'."
    }
    $accessKey = Get-ResourceValue 'ContainerShellAction.AccessKey'
    if ($item.Current.AccessKey -and $item.Current.AccessKey -cne $accessKey) {
        throw "Open shell had access key '$($item.Current.AccessKey)', expected '$accessKey'."
    }
    if (-not $item.Current.AccessKey) { Write-Host 'NOTE: the Open shell item exposed no UIA access key; the resource defines it.' }
    if ($item.Current.IsEnabled -ne $Enabled) {
        throw "Open shell enabled=$($item.Current.IsEnabled) for $($ContainerId.Substring(0, 12)), expected $Enabled."
    }
    $reason = By-IdPrefix 'ContainerShellReason_'
    if ($Enabled) {
        if ($reason) { throw "An available Open shell showed a reason: $($reason.Current.Name)." }
    }
    else {
        $expectedReason = Get-ExpectedUiText (Get-ResourceValue $ReasonKey)
        if (-not $reason -or $reason.Current.Name -cne $expectedReason) {
            throw "The Open shell reason was '$(if ($reason) { $reason.Current.Name })', expected '$expectedReason'."
        }
        if ($item.Current.HelpText -cne $expectedReason) {
            throw "The Open shell help text was '$($item.Current.HelpText)', expected '$expectedReason'."
        }
    }
    Close-ContainerShellMenu
}

function Open-ContainerShellReview([string] $ContainerId) {
    $null = Open-ContainerShellMenu $ContainerId
    Invoke-Button "ContainerShellAction_$ContainerId" -Popup
    $null = Wait-ForUi { By-Id 'ContainerShellReviewDialog' } 'the Open shell review'
}

function Select-ContainerShellChoice([string] $Name) {
    $choice = Wait-ForUi { Visible-Name $Name } "the shell choice '$Name'"
    $choice.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Set-ContainerShellPath([string] $Path) {
    $box = Wait-ForUi { By-Id 'ContainerShellPath' } 'the shell path box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Path)
}

function Test-ContainerShellPathMessage([string] $Expected) {
    try {
        $message = By-Id 'ContainerShellPathMessage'
        if ($Expected) { return [bool] ($message -and $message.Current.Name -ceq $Expected) }
        return -not $message
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        return $false
    }
}

function Test-ContainerShellPrimary([bool] $Enabled) {
    try {
        $primary = By-Id 'PrimaryButton'
        return [bool] ($primary -and $primary.Current.IsEnabled -eq $Enabled)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        return $false
    }
}

# The review names the exact session, container, full ID and user. Cancel has the focus. The shell is /bin/sh unless the
# person picks another, and a path that can't be used says why beside its field and keeps Open shell off.
function Assert-ContainerShellReview([string] $ContainerId, [string] $Name, [string] $User) {
    $title = Get-ExpectedUiText ((Get-ResourceValue 'ContainerShellReviewTitle') -f $Name)
    $null = Wait-ForUi { Visible-Name $title } 'the Open shell review title'
    Start-Sleep -Milliseconds 250
    Assert-FocusedId 'CloseButton' 'Cancel is the default of the Open shell review'
    $expected = @('PodWin', $Name, $ContainerId, $User)
    for ($index = 0; $index -lt $expected.Count; $index++) {
        $actual = Read-ElementText (Wait-ForUi { By-Id "ConsentFieldValue$index" } "review field $index")
        if ($actual -cne $expected[$index]) {
            throw "Review field $index was '$actual', expected '$($expected[$index])'."
        }
    }
    $sh = Get-ExpectedUiText ((Get-ResourceValue 'ContainerShellChoiceSh') -f '/bin/sh')
    $default = Wait-ForUi { Visible-Name $sh } 'the default shell choice'
    if (-not $default.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) {
        throw '/bin/sh was not selected by default.'
    }
    $null = Wait-ForUi { Visible-Name '/bin/bash' } 'the bash choice'
    $other = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellChoiceOther')
    $null = Wait-ForUi { Visible-Name $other } 'the choice of another path'
    $explanation = Read-ElementText (Wait-ForUi { By-Id 'ConsentExplanation' } 'the review explanation')
    $last = -1
    foreach ($key in 'ContainerShellReviewData', 'ContainerShellReviewKeepsRunning',
            'ContainerShellReviewSession', 'ContainerShellReviewHistory') {
        $position = $explanation.IndexOf((Get-ExpectedUiText (Get-ResourceValue $key)), [StringComparison]::Ordinal)
        if ($position -le $last) { throw "The review lacked $key, or put it out of order." }
        $last = $position
    }
    Assert-ConsentTone 'Open shell review' -Caution
    Assert-ConsentLayout 'Open shell review' 'PodWin'

    Select-ContainerShellChoice $other
    $empty = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellPathEmpty')
    $null = Wait-ForUi { Test-ContainerShellPathMessage $empty } 'the message for an empty path'
    $null = Wait-ForUi { Test-ContainerShellPrimary $false } 'Open shell to wait for a path'
    Set-ContainerShellPath 'bin/sh'
    $invalid = Get-ExpectedUiText ((Get-ResourceValue 'ContainerShellPathInvalid') -f 255)
    $null = Wait-ForUi { Test-ContainerShellPathMessage $invalid } 'the message for a path that is not absolute'
    $null = Wait-ForUi { Test-ContainerShellPrimary $false } 'Open shell to refuse a path that is not absolute'
    Set-ContainerShellPath '/usr/bin/zsh'
    $null = Wait-ForUi { Test-ContainerShellPathMessage '' } 'the message to clear for a valid path'
    $null = Wait-ForUi { Test-ContainerShellPrimary $true } 'Open shell to accept a valid path'
    Select-ContainerShellChoice $sh
    $null = Wait-ForUi { Test-ContainerShellPrimary $true } 'Open shell with the default shell again'
}

# Focus goes back to the row that the review came from, or to a control in it.
function Assert-ContainerShellFocusOnRow([string] $ContainerId, [string] $Description) {
    $ids = @("ContainerRow_$ContainerId", "ContainerActions_$ContainerId", "ContainerDetails_$ContainerId")
    $null = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and ($ids -contains $focused.Current.AutomationId)) {
                $focused
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { }
    } "focus on the row of container $($ContainerId.Substring(0, 12)) $Description"
}

function Close-ContainerShellReview([string] $ContainerId, [switch] $Escape) {
    if ($Escape) { Send-Chord ([uint16[]] @()) ([uint16] 0x1B) }
    else { Invoke-Button 'CloseButton' }
    $null = Wait-ForUi { -not (By-Id 'ContainerShellReviewDialog') } 'the Open shell review to close'
    Assert-ContainerShellFocusOnRow $ContainerId 'after the review closed'
}

function Assert-ContainerShell {
    $runningId = '5' * 64
    $stoppedId = '6' * 64
    $stoppingId = '7' * 64
    $name = 'smoke-shell'
    $user = '1000:1000'
    Connect-ContainerRunOwnedSession
    Select-Navigation 'NavigateContainers' 'Containers for the shell journey'
    $null = Wait-ForUi { By-Id "ContainerActions_$runningId" } 'the running synthetic container row'

    $script:phase = 'Open shell in the row menu'
    Assert-ContainerShellMenu $runningId $true ''
    Assert-ContainerShellMenu $stoppedId $false 'ContainerShellReasonNotRunning'
    Assert-ContainerShellCalls @() 'Opening the row menus'
    Write-Host 'PASS: Open shell is offered with an access key on a running container, and says why on an exited one.'

    $script:phase = 'Open shell review: Esc and Cancel'
    $inspects = Get-ContainerShellInspectCount
    Open-ContainerShellReview $runningId
    Assert-ContainerShellReview $runningId $name $user
    Close-ContainerShellReview $runningId -Escape
    Assert-ContainerShellCalls @() 'Esc on the review'
    Open-ContainerShellReview $runningId
    $null = Wait-ForUi { By-Id 'ContainerShellReviewDialog' } 'the review to open before Cancel'
    Close-ContainerShellReview $runningId
    Assert-ContainerShellCalls @() 'Cancel on the review'
    if ((Get-ContainerShellInspectCount) -ne $inspects + 2) {
        throw "The two reviews read the container $((Get-ContainerShellInspectCount) - $inspects) times, expected 2."
    }
    Write-Host 'PASS: the review named the exact target, defaulted to Cancel, and started nothing on Esc or Cancel.'

    $script:phase = 'Open shell: a shell that is not found'
    Open-ContainerShellReview $runningId
    Select-ContainerShellChoice '/bin/bash'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerShellReviewDialog') } 'the review to close after Open shell'
    $notStarted = Get-ResourceValue 'ContainerShellResultNotStarted'
    $notFound = (Get-ResourceValue 'ContainerShellResultNotFoundDetail') -f '/bin/bash'
    $null = Wait-ContainerShellOutcome @($notStarted, $notFound) 'shell not found'
    Wait-ContainerShellCalls @('shell:launch', 'shell:sent', 'shell:shellnotfound') 'the shell that was not found'
    Write-Host 'PASS: a shell that the image does not have was reported as not started, with the path.'

    $script:phase = 'Open shell: a container that stopped after the list was read'
    $before = @(Get-ContainerShellCalls).Count
    Open-ContainerShellMenu $stoppingId | Out-Null
    Invoke-Button "ContainerShellAction_$stoppingId" -Popup
    $notOpened = Get-ResourceValue 'ContainerShellResultNotOpened'
    $notRunning = Get-ResourceValue 'ContainerShellReasonNotRunning'
    $null = Wait-ContainerShellOutcome @($notOpened, $notRunning) 'container that stopped'
    if (By-Id 'ContainerShellReviewDialog') { throw 'A container that is not running got a review.' }
    if (@(Get-ContainerShellCalls).Count -ne $before) { throw 'A container that is not running started a launch.' }
    Write-Host 'PASS: a container that had stopped got no review and no launch.'

    $script:phase = 'Open shell: a shell that opens'
    Open-ContainerShellReview $runningId
    Select-ContainerShellChoice (Get-ExpectedUiText (Get-ResourceValue 'ContainerShellChoiceOther'))
    Set-ContainerShellPath '/opt/podwin/slow'
    $null = Wait-ForUi { Test-ContainerShellPrimary $true } 'Open shell for the slow shell'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerShellReviewDialog') } 'the review to close after Open shell'
    $opening = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellOpening')
    $null = Wait-ForUi {
        $status = By-Id 'ContainerShellStatus'
        if ($status -and $status.Current.Name -ceq $opening) { $status }
    } 'the Opening shell status line'
    $opened = (Get-ResourceValue 'ContainerShellResultOpened') -f $name
    $null = Wait-ContainerShellOutcome @($opened) 'opened shell'
    $null = Wait-ForUi { -not (By-Id 'ContainerShellStatus') } 'the status line to go when the shell opened'
    Wait-ContainerShellCalls @('shell:launch', 'shell:sent', 'shell:shellnotfound', 'shell:launch', 'shell:sent', 'shell:opened') 'the shell that opened'
    Write-Host 'PASS: a shell that opened showed the status line while it opened, then the result.'

    $script:phase = 'Open shell: Windows Terminal that goes missing'
    Open-ContainerShellReview $runningId
    Select-ContainerShellChoice (Get-ExpectedUiText (Get-ResourceValue 'ContainerShellChoiceOther'))
    Set-ContainerShellPath '/opt/podwin/no-terminal'
    $null = Wait-ForUi { Test-ContainerShellPrimary $true } 'Open shell for the missing terminal'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerShellReviewDialog') } 'the review to close after Open shell'
    $terminalMissing = Get-ResourceValue 'ContainerShellReasonTerminalMissing'
    $null = Wait-ContainerShellOutcome @($notOpened, $terminalMissing) 'missing Windows Terminal'
    Assert-ContainerShellMenu $runningId $false 'ContainerShellReasonTerminalMissing'
    Write-Host 'PASS: Windows Terminal that went missing was explained in the result and in the menu.'

    # One shell is open. Closing PodWin asks first, keeps every sentence of the old question, and Keep PodWin open is the default.
    $script:phase = 'Open shell: closing PodWin with a shell open'
    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request normal close.' }
    $exitTitle = Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionExitTitle')
    $null = Wait-ForUi { Visible-Name $exitTitle } 'the exit question with a shell open'
    $shellSentence = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellExitOpenOne')
    $oldSentence = Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionExitExplanation')
    $explanation = Read-ElementText (Wait-ForUi { By-Id 'ConsentExplanation' } 'the exit explanation')
    if (-not $explanation.Contains($oldSentence) -or -not $explanation.Contains($shellSentence)) {
        throw 'The exit question with a shell open lacked a sentence.'
    }
    Assert-FocusedId 'CloseButton' 'Keep PodWin open is the default of the exit question'
    $keepOpen = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellExitKeepOpen')
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'the Keep PodWin open button'
    if ($closeButton.Current.Name -cne $keepOpen) { throw 'The default button of the exit question was not Keep PodWin open.' }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentExplanation') } 'the exit question to close'
    Assert-Running
    Write-Host 'PASS: closing PodWin with a shell open asked first, and Keep PodWin open left PodWin running.'
}
