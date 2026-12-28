# Open shell (#338). The fake launcher (NativeSmokeShellLauncher) starts no terminal and no process: the shell that the
# review picks selects the outcome. The journey covers the row menu and its reasons, the access key (it opens the review when
# the menu is open), the same item in Container details, the review, Esc and Cancel, the focus that comes back to the row
# or to the Details button, a shell that is not found, a shell that opens (with its status line), a container that stopped
# after the list was read, and Windows Terminal that goes missing. With the shell open it asks the question of Disconnect
# (Cancel keeps PodWin connected, Disconnect closes the connection and leaves the shell open) and the question on closing
# PodWin.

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

# UI Automation may expose the access key of a menu item, and what it exposes has to end in the key of the resource
# ("H", "Alt+H"). Whether it exposes any is not what makes the key work: Invoke-ContainerShellAccessKey presses it.
function Assert-ContainerShellExposedAccessKey($Item, [string] $Description) {
    $accessKey = Get-ResourceValue 'ContainerShellAction.AccessKey'
    $exposedKey = [string] $Item.Current.AccessKey
    if ($exposedKey -and -not $exposedKey.EndsWith($accessKey, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Description had access key '$exposedKey', expected '$accessKey'."
    }
}

# An access key works in access key mode, which a person enters by tapping Alt. The keys of a menu are a scope of their own,
# and WinUI enters that scope only in that mode, for the element that has the focus: the first item of the open menu. So in an
# open menu the plain key does nothing, and the chord Alt+key looks only at the keys of the main window. Neither opens the
# review, and neither says whether the item has a key. The smoke build exposes AccessKeyManager.EnterDisplayMode as a toggle,
# which the access key tips journey uses as its Alt tap, and this journey uses it the same way. Where the toggle can't be
# reached, Alt is tapped.
function Enter-ContainerShellAccessKeyMode {
    Initialize-KeyboardInput
    $toggle = Wait-ForUiOptional { By-Id 'NativeSmokeAccessKeyToggle' } 3000
    if ($toggle) { $toggle.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    else { Send-Chord ([uint16[]] @()) ([uint16] 0x12) }
}

# The access key opens the review while the menu is open: the mode is entered, the key tip of the item is waited for (it shows
# that the keys are those of the menu), and then the plain key is pressed, as a person does. A menu item without the key, or
# with another one, opens nothing, and this fails.
function Invoke-ContainerShellAccessKey([string] $Description) {
    $key = Get-ResourceValue 'ContainerShellAction.AccessKey'
    if ($key -cnotmatch '^[A-Z0-9]$') { throw "$Description has the access key '$key', which is not one letter or digit." }
    Enter-ContainerShellAccessKeyMode
    $tip = Wait-ForUiOptional { Get-AccessKeyTipWindows | Where-Object { $_.Keys -ccontains $key } | Select-Object -First 1 } 3000
    Send-Chord ([uint16[]] @()) ([uint16] [char] $key)
    $review = Wait-ForUiOptional { By-Id 'ContainerShellReviewDialog' } 10000
    if (-not $review) {
        $shown = @(Get-AccessKeyTipWindows | ForEach-Object { $_.Keys } | Sort-Object -Unique) -join ','
        [Console]::Error.WriteLine("ContainerShellAccessKeyFailed; Key=$key; KeyTipSeen=$($null -ne $tip); KeyTips=$shown")
        throw "${Description}: the access key $key opened no Open shell review."
    }
    return $review
}

# Offered with an access key, and when it can't be used, the menu says why, on the item and beside it.
function Assert-ContainerShellMenu([string] $ContainerId, [bool] $Enabled, [string] $ReasonKey) {
    $item = Open-ContainerShellMenu $ContainerId
    $expectedName = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellAction.AutomationProperties.Name')
    if ($item.Current.Name -cne $expectedName) {
        throw "Open shell was named '$($item.Current.Name)', expected '$expectedName'."
    }
    Assert-ContainerShellExposedAccessKey $item 'Open shell in the row menu'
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

# At large text the review scrolls, and the choice can lie above the part that shows, as it does once the path box has the focus. A
# person scrolls to it before choosing it, so this does too, with the scroll of the viewer and without moving the focus.
function Select-ContainerShellChoice([string] $Name) {
    $choice = Wait-InViewport { By-Name $Name } "the shell choice '$Name'" -PreserveFocus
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

# The review names the exact session, container, full ID and user, and Cancel has the focus.
function Assert-ContainerShellReviewTarget([string] $ContainerId, [string] $Name, [string] $User, [string] $Description) {
    $title = Get-ExpectedUiText ((Get-ResourceValue 'ContainerShellReviewTitle') -f $Name)
    $null = Wait-ForUi { Visible-Name $title } "the Open shell review title $Description"
    Start-Sleep -Milliseconds 250
    Assert-FocusedId 'CloseButton' "Cancel is the default of the Open shell review $Description"
    $expected = @('PodWin', $Name, $ContainerId, $User)
    for ($index = 0; $index -lt $expected.Count; $index++) {
        $actual = Read-ElementText (Wait-ForUi { By-Id "ConsentFieldValue$index" } "review field $index $Description")
        if ($actual -cne $expected[$index]) {
            throw "Review field $index $Description was '$actual', expected '$($expected[$index])'."
        }
    }
}

# The review names the exact session, container, full ID and user. Cancel has the focus. The shell is /bin/sh unless the
# person picks another, and a path that can't be used says why beside its field and keeps Open shell off.
function Assert-ContainerShellReview([string] $ContainerId, [string] $Name, [string] $User) {
    Assert-ContainerShellReviewTarget $ContainerId $Name $User 'from the row menu'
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
    # The review is as tall as it gets here, with the longest reason beside the path. At 200% text this is the check that the
    # choices, the path, its reason, the explanation and both buttons fit. This journey keeps the default appearance, so the
    # label only names it and the background is not measured.
    Assert-DialogGeometry 'Open shell review' 'Default' `
        -Ids @('ContainerShellChoices', 'ContainerShellPath', 'ContainerShellPathMessage', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton')
    # What runs is exactly what the review shows: a space at an end, or a control character such as a tab, is refused with
    # its own reason beside the field, and Open shell stays off.
    Set-ContainerShellPath ' /usr/bin/zsh'
    $spaces = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellPathSpaces')
    $null = Wait-ForUi { Test-ContainerShellPathMessage $spaces } 'the message for a space at the start of the path'
    $null = Wait-ForUi { Test-ContainerShellPrimary $false } 'Open shell to refuse a space at the start of the path'
    Set-ContainerShellPath "/usr/bin/zsh`t"
    $control = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellPathControl')
    $null = Wait-ForUi { Test-ContainerShellPathMessage $control } 'the message for a tab at the end of the path'
    $null = Wait-ForUi { Test-ContainerShellPrimary $false } 'Open shell to refuse a tab at the end of the path'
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

# After the review, the focus is back where it came from: the row (or a control in it), or the Details button when the
# review was opened from Container details.
function Close-ContainerShellReview([string] $ContainerId, [switch] $Escape, [switch] $FromDetails) {
    if ($Escape) { Send-Chord ([uint16[]] @()) ([uint16] 0x1B) }
    else { Invoke-Button 'CloseButton' }
    $null = Wait-ForUi { -not (By-Id 'ContainerShellReviewDialog') } 'the Open shell review to close'
    if ($FromDetails) {
        Assert-FocusedId "ContainerDetails_$ContainerId" 'the Details button after the review closed'
    }
    else {
        Assert-ContainerShellFocusOnRow $ContainerId 'after the review closed'
    }
}

# Container details has the same item in its Actions menu. The dialog opens from the Details button of the row.
function Open-ContainerShellDetailsMenu([string] $ContainerId) {
    $short = $ContainerId.Substring(0, 12)
    $null = Wait-ForUi { By-Id "ContainerDetails_$ContainerId" } "the Details button of container $short"
    Invoke-Button "ContainerDetails_$ContainerId"
    $null = Wait-ForUi { By-Id 'ContainerDetailsTabs' } "Container details of container $short"
    Invoke-Button 'ContainerDetailsActions'
    return Wait-ForUi { By-Id 'ContainerDetailsShell' } 'the Open shell item in Container details'
}

# The dialog closes with its header button while the Actions menu is open, as the Start journey closes it. A key sent to a menu
# inside a dialog is not what this journey is about.
function Close-ContainerShellDetails {
    Invoke-Button 'ContainerDetailsHeaderClose'
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'Container details to close'
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsShell') } 'the Actions menu of Container details to close with it'
}

# Like the row menu: the same name and key, and when it can't be used, the reason is on the item and beside it.
function Assert-ContainerShellDetailsMenu([string] $ContainerId, [bool] $Enabled, [string] $ReasonKey) {
    $short = $ContainerId.Substring(0, 12)
    $item = Open-ContainerShellDetailsMenu $ContainerId
    $expectedName = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellAction.AutomationProperties.Name')
    if ($item.Current.Name -cne $expectedName) {
        throw "Open shell in Container details was named '$($item.Current.Name)', expected '$expectedName'."
    }
    Assert-ContainerShellExposedAccessKey $item 'Open shell in Container details'
    if ($item.Current.IsEnabled -ne $Enabled) {
        throw "Open shell in Container details was enabled=$($item.Current.IsEnabled) for $short, expected $Enabled."
    }
    $reason = By-Id 'ContainerDetailsShellReason'
    if ($Enabled) {
        if ($reason) { throw "An available Open shell in Container details showed a reason: $($reason.Current.Name)." }
    }
    else {
        $expectedReason = Get-ExpectedUiText (Get-ResourceValue $ReasonKey)
        if (-not $reason -or $reason.Current.Name -cne $expectedReason) {
            throw "The Open shell reason in Container details was '$(if ($reason) { $reason.Current.Name })', expected '$expectedReason'."
        }
        if ($item.Current.HelpText -cne $expectedReason) {
            throw "The Open shell help text in Container details was '$($item.Current.HelpText)', expected '$expectedReason'."
        }
    }
    Close-ContainerShellDetails
}

# The Details button opens Container details, its Actions menu opens the review (by the access key, or by choosing the item),
# and Esc or Cancel closes the review with the focus back on the Details button.
function Assert-ContainerShellFromDetails([string] $ContainerId, [string] $Name, [string] $User, [switch] $AccessKey) {
    $how = if ($AccessKey) { 'by its access key' } else { 'by choosing it' }
    $null = Open-ContainerShellDetailsMenu $ContainerId
    if ($AccessKey) { $null = Invoke-ContainerShellAccessKey 'Open shell in Container details' }
    else { Invoke-Button 'ContainerDetailsShell' -Popup }
    $null = Wait-ForUi { By-Id 'ContainerShellReviewDialog' } "the Open shell review from Container details $how"
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'Container details to close before the review'
    Assert-ContainerShellReviewTarget $ContainerId $Name $User "from Container details $how"
    Close-ContainerShellReview $ContainerId -Escape:$AccessKey -FromDetails
}

# One shell is open. Disconnect asks first and says what happens to the shell. Cancel is the default and keeps PodWin
# connected. Disconnect then closes the connection, and the shell stays open.
function Assert-ContainerShellDisconnect([string] $ContainerId) {
    $title = Get-ExpectedUiText ((Get-ResourceValue 'ContainerShellDisconnectTitle') -f 'PodWin')
    $sentence = Get-ExpectedUiText (Get-ResourceValue 'ContainerShellDisconnectOne')
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    $null = Wait-ForUi { Visible-Name $title } 'the Disconnect question with a shell open'
    $explanation = Read-ElementText (Wait-ForUi { By-Id 'ConsentExplanation' } 'the Disconnect explanation')
    if (-not $explanation.Contains($sentence)) { throw "The Disconnect question lacked '$sentence'; it said '$explanation'." }
    Assert-FocusedId 'CloseButton' 'Cancel is the default of the Disconnect question'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentExplanation') } 'the Disconnect question to close after Cancel'
    Assert-RunningOwnedSessionFlyout 'PodWin after Cancel on the Disconnect question' 'Connected · PodWin session'
    Assert-SessionFlyoutActions -Present 'ObserveOwnedSessionButton', 'DisconnectButton', 'TerminateOwnedSessionButton' `
        -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' 'PodWin after Cancel on the Disconnect question'
    Close-SessionFlyout
    $null = Wait-ForUi { By-Id "ContainerActions_$ContainerId" } 'the container rows after Cancel on Disconnect'

    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    $null = Wait-ForUi { Visible-Name $title } 'the Disconnect question to confirm'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentExplanation') } 'the Disconnect question to close after Disconnect'
    Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning') 'PodWin after Disconnect with a shell open'
    Assert-SessionFlyoutActions -Present 'ObserveOwnedSessionButton', 'ConnectButton', 'TerminateOwnedSessionButton' `
        -Absent 'DisconnectButton', 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' 'PodWin after Disconnect with a shell open'
    Close-SessionFlyout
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
    Save-DetailsScreenshot 'container-shell-review'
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

    # The access key works in the access key mode of the open menu, and fails here when the item has none. Container details has
    # the same item: choosing it, or pressing its key, closes the dialog and opens the review, and Esc or Cancel gives the focus
    # back to the Details button.
    $script:phase = 'Open shell: the access key and Container details'
    $null = Open-ContainerShellMenu $runningId
    $null = Invoke-ContainerShellAccessKey 'Open shell in the row menu'
    Assert-ContainerShellReviewTarget $runningId $name $user 'from the access key in the row menu'
    Close-ContainerShellReview $runningId -Escape
    Assert-ContainerShellFromDetails $runningId $name $user -AccessKey
    Assert-ContainerShellFromDetails $runningId $name $user
    Assert-ContainerShellDetailsMenu $runningId $true ''
    Assert-ContainerShellDetailsMenu $stoppedId $false 'ContainerShellReasonNotRunning'
    Assert-ContainerShellCalls @() 'The access key, Container details and their reviews'
    Write-Host 'PASS: the access key opened the review from the row menu and from Container details, and Esc and Cancel returned the focus.'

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
    Save-DetailsScreenshot 'container-shell-opened'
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

    # One shell is open now, so Disconnect asks. Cancel keeps PodWin connected, and Disconnect leaves the shell open.
    $script:phase = 'Open shell: Disconnect with a shell open'
    Assert-ContainerShellDisconnect $runningId
    Assert-ContainerShellCalls @('shell:launch', 'shell:sent', 'shell:shellnotfound', 'shell:launch', 'shell:sent', 'shell:opened', 'shell:launch', 'shell:unavailable') 'Disconnect with a shell open'
    Write-Host 'PASS: Disconnect with a shell open asked first, Cancel kept PodWin connected, and Disconnect left the shell open.'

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
