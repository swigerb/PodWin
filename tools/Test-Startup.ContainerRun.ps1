function Open-ContainerRunDialog([string] $Reference) {
    $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'the image inventory list'
    $repository = $Reference.Substring(0, $Reference.LastIndexOf(':'))
    $row = Wait-ForUi {
        foreach ($item in Get-RealizedListItems $imageList) {
            if ((Get-RowTexts $item) -contains $repository) {
                Scroll-ElementIntoView $item "the $repository row"
                return $item
            }
        }
    } "the synthetic image row $repository"
    $more = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
        $_.Current.AutomationId.StartsWith('ImagesRowActions_', [StringComparison]::Ordinal)
    })[0]
    if (-not $more) { throw "The $repository row did not expose its More button." }
    # A hosted-runner window can light-dismiss the menu, so reopen it (at most 3 attempts) while the item is absent.
    $runItem = $null
    for ($attempt = 1; $attempt -le 3 -and -not $runItem; $attempt++) {
        $more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $menuDeadline = [DateTime]::UtcNow.AddSeconds(5)
        do {
            $runItem = By-IdPrefix 'ImageRunAction_'
            if (-not $runItem) { Start-Sleep -Milliseconds 200 }
        } while (-not $runItem -and [DateTime]::UtcNow -lt $menuDeadline)
    }
    Invoke-Button 'ImageRunAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ContainerRunDialog' } 'the Run image form'
}

function Initialize-ContainerRunForm($Scenario, [string] $Name) {
    Open-ContainerRunDialog $Scenario.Image
    $needsName = Get-ResourceValue 'ContainerRunErrorNameRequired'
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $needsName } 'the reason that Review is disabled in a new Run form'
    $nameBox = Wait-ForUi { By-Id 'ContainerRunName' } 'the container name box'
    $nameBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Name)
    if ($Scenario.ContainsKey('Port')) { Set-ContainerRunPort $Scenario.Port }
    Assert-ContainerRunShellNote $Scenario
}

# Only an image that is known to start a shell has the note, and only while Arguments is empty. PodWin never fills them in.
function Assert-ContainerRunShellNote($Scenario) {
    $isShell = $Scenario.Image.EndsWith('/run-shell:fixture', [StringComparison]::Ordinal)
    if (-not $isShell) {
        if (By-Id 'ContainerRunArgumentsNote') { throw "The $($Scenario.Name) form said that its image starts a shell." }
        return
    }
    $note = Get-ResourceValue 'ContainerRunArgumentsShellNote'
    $null = Wait-ForUi { $text = By-Id 'ContainerRunArgumentsNote'; $text -and $text.Current.Name -ceq $note } 'the note of an image that starts a shell'
    $box = Wait-ForUi { By-Id 'ContainerRunArguments' } 'the empty Arguments box'
    $typed = $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($typed) { throw "The form filled in the arguments of a shell image: $typed" }
    if ($Scenario.ContainsKey('Arguments')) {
        Set-ContainerRunArguments ($Scenario.Arguments -join "`r`n")
        $null = Wait-ForUi { -not (By-Id 'ContainerRunArgumentsNote') } 'the note to go once Arguments has a command'
    }
}

function Set-ContainerRunPort([int] $Port) {
    $publish = Wait-ForUi { By-Id 'ContainerRunPublish' } 'the publish port switch'
    $publish.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    foreach ($id in 'ContainerRunHostPort', 'ContainerRunContainerPort') {
        $box = Wait-ForUi { By-Id $id } "$id"
        $box.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($Port)
    }
}

# Like a person, works in the focused box, so the form may scroll to keep that box's message in view.
function Set-ContainerRunArguments([string] $Text) {
    $box = Wait-ForUi { By-Id 'ContainerRunArguments' } 'the Arguments box'
    $box.SetFocus()
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

function Test-ContainerRunText([string] $Id, [string] $Message) {
    try {
        $element = By-Id $Id
        [bool] ($element -and $element.Current.Name -ceq $Message -and -not $element.Current.IsOffscreen)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

# Runs inside one already-open, baseline-valid form: a blank interior line must disable Review and name the line both
# under Arguments and next to Review, without scrolling. Restoring valid text must clear all three.
function Assert-ContainerRunArgumentsField {
    $message = (Get-ResourceValue 'ContainerRunErrorCommandArgumentEmpty') -f 2
    $valid = "sh`r`n-c`r`necho ok"
    Set-ContainerRunArguments $valid
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } 'Review enabled for valid multi-line Arguments'
    foreach ($id in 'ContainerRunArgumentsError', 'ContainerRunReviewHint') {
        if (Test-ContainerRunText $id $message) { throw "Valid multi-line Arguments showed the blank-line message in $id." }
    }
    Set-ContainerRunArguments "sh`r`n`r`n-c`r`necho ok"
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and -not $review.Current.IsEnabled) { $review } } 'Review disabled for an empty Arguments line'
    foreach ($id in 'ContainerRunArgumentsError', 'ContainerRunReviewHint') {
        $null = Wait-ForUi { Test-ContainerRunText $id $message } "the blank-line message in $id"
    }
    Set-ContainerRunArguments $valid
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } 'Review re-enabled after restoring valid Arguments'
    foreach ($id in 'ContainerRunArgumentsError', 'ContainerRunReviewHint') {
        $null = Wait-ForUi { -not (Test-ContainerRunText $id $message) } "the blank-line message in $id to clear"
    }
}

function Assert-ContainerRunReview($Scenario, [string] $Name) {
    $null = Wait-ForUi { By-Id 'ContainerRunReviewDialog' } 'the Run exact-target review'
    $port = if ($Scenario.ContainsKey('Port')) {
        (Get-ResourceValue 'ContainerRunPortExplicit') -f $Scenario.Port, $Scenario.Port
    }
    else { Get-ResourceValue 'ContainerRunPortNone' }
    foreach ($text in @($Scenario.Image, $Name,
            (Get-ResourceValue 'ContainerRunNetworkBridged'),
            $port,
            (Get-ResourceValue 'ContainerRunConsentExplanation'))) {
        $null = Wait-ForUi { Visible-Name $text } "review text '$text'"
    }
    $command = if ($Scenario.ContainsKey('Arguments')) { $Scenario.Arguments -join "`r`n" }
    else { Get-ResourceValue 'ContainerRunCommandImageDefault' }
    Assert-ContainerRunReviewTexts @($command) 'the arguments of the review'
}

function Get-ContainerRunDialogText {
    try {
        $dialog = By-Id 'ContainerRunResultDialog'
        if (-not $dialog) { return $null }
        $names = foreach ($element in $dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)) { $element.Current.Name }
        return ($names -join "`n")
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# Returns the owned:run-* entries of the smoke trace; it grows only when a Run is dispatched.
function Get-ContainerRunCalls {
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
    return @($Matches['trace'] -split ',' | Where-Object { $_.StartsWith('owned:run-', [StringComparison]::Ordinal) })
}

function Assert-ContainerRunCalls([int] $Baseline, [string] $Step) {
    Start-Sleep -Milliseconds 500
    $calls = @(Get-ContainerRunCalls)
    if ($calls.Count -ne $Baseline) {
        throw "$Step changed state: $($calls.Count) owned:run calls, expected $Baseline ($($calls -join ','))."
    }
}

function Assert-ContainerRunDispatched([int] $Confirmed, [string] $Step) {
    $calls = @(Get-ContainerRunCalls)
    $dispatches = @($calls | Where-Object { $_ -ceq 'owned:run-list' }).Count
    if ($dispatches -ne $Confirmed) {
        throw "$Step dispatched $dispatches Run operations in total, expected $Confirmed ($($calls -join ','))."
    }
    return $calls.Count
}

# What the fake WSLc says about a Run that it can't create or start (NativeSmokeRuntime.RunWslcText).
function Get-ContainerRunWslcText { "Synthetic runtime failure: C:\PodWinTest\empty can't be shared with sandbox 5f2c9d10-7a41-4c1e-9b0e-2f6d8c3a1b90" }

# The exit code, the failed step and the error code are in the result exactly when the scenario has them.
function Assert-ContainerRunFacts($Scenario, [string] $Text) {
    $step = if ($Scenario['Step']) { Get-ResourceValue "LogStep$($Scenario['Step'])" }
    foreach ($fact in @(
        @('ContainerRunOutcomeExitedQuicklyCodeMessage', $Scenario['ExitCode']),
        @('ContainerRunOutcomeFailedStep', $step),
        @('ContainerRunOutcomeErrorCode', $Scenario['Code'])
    )) {
        $format = Get-ResourceValue $fact[0]
        if ($null -ne $fact[1]) {
            if (-not $Text.Contains($format -f $fact[1])) { throw "The $($Scenario.Name) outcome lacked $($fact[0]) with $($fact[1])." }
        }
        elseif ($Text.Contains(($format -split '\{0\}')[0])) { throw "The $($Scenario.Name) outcome had $($fact[0])." }
    }
}

# The parts of a dialog reach UI Automation one after the other: the text without its title was read twice in twelve runs. So
# the text counts once it says all that it should, or when the time is up. What is wrong with it then is named below.
function Assert-ContainerRunOutcome($Scenario) {
    $idPattern = [regex]::Escape(((Get-ResourceValue 'ContainerRunOutcomeContainerId') -split '\{0\}')[0]) + '[0-9a-f]{64}'
    $openInBrowser = Get-ResourceValue 'ContainerRunResultOpenInBrowser'
    $text = Wait-ForUi { Get-ContainerRunDialogText } "the $($Scenario.Name) outcome dialog"
    Set-OutcomeSeen
    $seen = @{ Text = $text }
    $null = Wait-ForUiOptional {
        $now = Get-ContainerRunDialogText
        if ($now) { $seen.Text = $now }
        @($Scenario.Texts | Where-Object { -not $seen.Text.Contains((Get-ResourceValue $_)) }).Count -eq 0 -and
            [bool] ($seen.Text -match $idPattern) -eq [bool] $Scenario.Id -and
            $seen.Text.Contains($openInBrowser) -eq [bool] $Scenario.Link
    } ($TimeoutSeconds * 1000)
    $text = $seen.Text
    foreach ($key in $Scenario.Texts) {
        if (-not $text.Contains((Get-ResourceValue $key))) { throw "The $($Scenario.Name) outcome lacked $key." }
    }
    Assert-ContainerRunFacts $Scenario $text
    # The title of a failed create or start, or of a lost session, comes with the words of WSLc, whole. No other result has them.
    $failed = @('ContainerRunOutcomeCreateFailedTitle', 'ContainerRunOutcomeMayBeCreatedTitle', 'ContainerRunOutcomeCreatedStartFailedTitle',
        'ContainerRunOutcomeUnknownTitle' | Where-Object { $Scenario.Texts -ccontains $_ }).Count -gt 0
    $said = Get-ResourceValue 'ContainerRunOutcomeWslcSaid'
    if ($failed -and -not $text.Contains($said -f (Get-ContainerRunWslcText))) { throw "The $($Scenario.Name) outcome lacked the words of the runtime." }
    if (-not $failed -and $text.Contains(($said -split '\{0\}')[0])) { throw "The $($Scenario.Name) outcome had words of the runtime." }
    if ([bool] ($text -match $idPattern) -ne [bool] $Scenario.Id) {
        throw "The $($Scenario.Name) outcome container ID presence was wrong."
    }
    if ($Scenario.Id) { Assert-OutcomeIdDrawn 'ContainerRunOutcome' '[0-9a-f]{64}' "$($Scenario.Name) run" }
    $hasLink = $text.Contains($openInBrowser)
    if ($hasLink -ne [bool] $Scenario.Link) { throw "The $($Scenario.Name) outcome link presence was $hasLink." }
    foreach ($forbidden in 'Delete', 'Retry', 'Run again') {
        if ($text.Contains($forbidden)) { throw "The $($Scenario.Name) outcome offered $forbidden." }
    }
    if ($Scenario.ContainsKey('RefreshFails')) { Assert-ContainerRunRefreshRecovery $Scenario }
    elseif ($Scenario.ContainsKey('Unread')) {
        $null = Wait-InViewport { By-Id 'ContainerRunOutcomeRefresh' } 'Refresh inventory in a failed create whose list was not read' -PreserveFocus
        $calls = @(Get-ContainerRunCalls).Count
        Invoke-Button 'ContainerRunOutcomeRefresh'
        $null = Wait-ForUi {
            $now = Get-ContainerRunDialogText
            $now -and $now.Contains((Get-ResourceValue 'ContainerRunOutcomeTraceNone')) -and
                -not $now.Contains((Get-ResourceValue 'ContainerRunOutcomeTraceNotRead')) -and
                -not (By-Id 'ContainerRunOutcomeRefresh')
        } 'the failed create compared with the list that Refresh inventory read'
        Assert-ContainerRunCalls $calls 'Refresh inventory in the failed create'
    }
    elseif (By-Id 'ContainerRunOutcomeRefresh') { throw "The $($Scenario.Name) outcome asked for a refresh that already worked." }
    if ($Scenario.ContainsKey('View')) {
        Invoke-Button 'SecondaryButton'
        $null = Wait-ForUi { -not (By-Id 'ContainerRunResultDialog') } "View in Containers to close the $($Scenario.Name) outcome"
        # The page shows only the container of the result: its filter holds the full ID.
        $filterName = Get-ResourceValue 'ContainerFilter.AutomationProperties.Name'
        $null = Wait-ForUi {
            $edit = Get-FilterEdit 'ContainerFilter' $filterName
            $edit -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -match '^[0-9a-f]{64}$'
        } 'the container of the result in Containers'
        Set-UiValue 'ContainerFilter' '' 'the container filter after View in Containers'
        Select-Navigation 'NavigateImages' 'Images after View in Containers'
        return
    }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunResultDialog') } "the $($Scenario.Name) outcome dialog to close"
}

# The container runs, but the list could not be read. The dialog says both and reads the list once on request.
function Assert-ContainerRunRefreshRecovery($Scenario) {
    $running = Get-ResourceValue 'ContainerRunOutcomeRunningTitle'
    $warning = (Get-ResourceValue 'OutcomeRefreshFailedTitle') -f $running
    $null = Wait-ForUi {
        $text = Get-ContainerRunDialogText
        $text -and $text.Contains($warning)
    } 'the run result with a failed refresh in its title'
    $null = Wait-ForUi { Test-OutcomeSeverity (By-Id 'ContainerRunOutcome') 'Warning' } 'the run result shown as a warning'
    $null = Wait-InViewport { By-Id 'ContainerRunOutcomeRefresh' } 'Refresh inventory in the run result' -PreserveFocus
    Save-DetailsScreenshot 'container-run-refresh-failed'
    $calls = @(Get-ContainerRunCalls).Count
    Invoke-Button 'ContainerRunOutcomeRefresh'
    $null = Wait-ForUi {
        $text = Get-ContainerRunDialogText
        $text -and $text.Contains((Get-ResourceValue 'OutcomeRefreshed')) -and -not $text.Contains($warning) -and
            (Test-OutcomeSeverity (By-Id 'ContainerRunOutcome') 'Success') -and -not (By-Id 'ContainerRunOutcomeRefresh')
    } 'the run result confirmed by Refresh inventory'
    Assert-ContainerRunCalls $calls 'Refresh inventory in the run result'
    Write-Host 'PASS: the run result named the failed refresh, then read the list once without another Run.'
}

function Connect-ContainerRunOwnedSession {
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Run journey create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'Run journey create consent title'
    Invoke-Button 'PrimaryButton'
    # The badge says the state and the name of the session, in the language of the run, as the status button of the title bar does.
    $connected = (Get-ResourceValue 'SessionStatusConnected') -f (Get-ResourceValue 'SessionStatusOwnedName')
    Assert-RunningOwnedSessionFlyout 'Run journey owned session' $connected
    Close-SessionFlyout
}

# ---- The groups of the Run form: more ports, environment values, folders and volumes, the advanced fields and presets ----

# The controls of a row have the id ContainerRun<Part><Number>, and a row's number starts at 1 (RunRowIds in PodWin.Presentation).
function Get-ContainerRunRowId([string] $Part, [int] $Number) { "ContainerRun$Part$Number" }

# Next to Review, the message of a row names its row first (RunFormMessages).
function Get-ContainerRunRowLine([string] $LabelKey, [int] $Number, [string] $Text) {
    (Get-ResourceValue 'ContainerRunRowMessage') -f ((Get-ResourceValue $LabelKey) -f $Number), $Text
}

# Brings an element of the form into the visible part of the form, and returns it once it has stayed there. A request for the focus
# is not enough: while the form is still scrolling to the row that was just added, the request leaves the element below the visible
# part for good, and a wait that only looks never sees it come. The element is looked up again on each try, because a row can be
# replaced while the form settles. A control that takes the focus has it when it returns, as when a person works in it.
function Wait-ContainerRunFormElement([string] $Id, [string] $Description, [switch] $Enabled) {
    $find = {
        try {
            $element = By-Id $Id
            if ($element -and (-not $Enabled -or $element.Current.IsEnabled)) { $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    for ($attempt = 1; ; $attempt++) {
        try { return Wait-InViewport $find $Description }
        catch {
            if ($attempt -ge 3 -or -not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

# A button of the scrolling part of the form: it is brought into view first, then invoked. Invoke-Button asks for the focus once and
# then only waits, which is not enough there. The buttons below the form (Review and Cancel) don't scroll and use Invoke-Button.
function Invoke-ContainerRunButton([string] $Id) {
    $button = Wait-ContainerRunFormElement $Id "the $Id button in the form" -Enabled
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# What takes the keyboard in a control: the control itself, or for a number box the text box inside it. A number box is not
# focusable, and UI Automation reports its text box as the focused element. Nothing when no part can take the focus.
function Get-ContainerRunFocusTarget($Element) {
    if ($Element.Current.IsKeyboardFocusable) { return $Element }
    $edit = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)
    $part = $Element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $edit)
    if ($part -and $part.Current.IsKeyboardFocusable) { return $part }
}

# Like a person, works in the focused box, so the form scrolls to keep that box's message in view.
function Set-ContainerRunField([string] $Id, [string] $Text) {
    $box = Wait-ContainerRunFormElement $Id "the $Id box"
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

# The same for a number box, which gets its focus through its text box. The value goes in through the number box, as the number
# of a spin box, so that it is a number when it arrives.
function Set-ContainerRunNumber([string] $Id, [int] $Number) {
    $box = Wait-ContainerRunFormElement $Id "the $Id box"
    $target = Get-ContainerRunFocusTarget $box
    if (-not $target) { throw "The $Id box has no part that can take the keyboard focus." }
    $target.SetFocus()
    $box.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($Number)
}

# A box that is replaced while the form settles has no value to read. That is nothing, like a box that is not there yet.
function Get-ContainerRunField([string] $Id) {
    $box = Wait-ForUi { By-Id $Id } "the $Id box"
    try { $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Get-ContainerRunNumber([string] $Id) {
    $box = Wait-ForUi { By-Id $Id } "the $Id box"
    try { [int] $box.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Test-ContainerRunToggle([string] $Id, [bool] $On) {
    $box = Wait-ForUi { By-Id $Id } "the $Id check box"
    $wanted = if ($On) { [System.Windows.Automation.ToggleState]::On } else { [System.Windows.Automation.ToggleState]::Off }
    try { $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq $wanted }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

function Set-ContainerRunToggle([string] $Id, [bool] $On) {
    $box = Wait-ContainerRunFormElement $Id "the $Id check box"
    $toggle = $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $wanted = if ($On) { [System.Windows.Automation.ToggleState]::On } else { [System.Windows.Automation.ToggleState]::Off }
    if ($toggle.Current.ToggleState -ne $wanted) { $toggle.Toggle() }
    $null = Wait-ForUi { Test-ContainerRunToggle $Id $On } "$Id to be $wanted"
}

function Get-ContainerRunGroupPattern([string] $Id) {
    $group = Wait-ForUi { By-Id $Id } "the $Id group"
    $group.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
}

function Open-ContainerRunGroup([string] $Id) {
    $pattern = Get-ContainerRunGroupPattern $Id
    if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { $pattern.Expand() }
    $null = Wait-ForUi {
        $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded
    } "the $Id group to open"
}

# A new form shows every group closed, so the person sees name, command and the first port, as before.
function Assert-ContainerRunGroupsClosed {
    foreach ($id in 'ContainerRunGroupCommand', 'ContainerRunGroupMorePorts', 'ContainerRunGroupEnvironment', 'ContainerRunGroupMounts', 'ContainerRunGroupAdvanced', 'ContainerRunGroupPresets') {
        $state = (Get-ContainerRunGroupPattern $id).Current.ExpandCollapseState
        if ($state -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
            throw "A new Run form opened with its $id group $state."
        }
    }
}

function Find-ContainerRunListItem([string] $Name) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))
    # The window first, then the popups that PodWin owns, because a list may open outside the window's own tree.
    Find-SessionFlyoutCondition $condition
}

# Opens a list and chooses one item by its name. A popup that closes before the item is found is opened again.
function Select-ContainerRunListItem([string] $Id, [string] $Name) {
    $list = Wait-ContainerRunFormElement $Id "the $Id list"
    $expand = $list.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $item = $null
    for ($attempt = 1; $attempt -le 3 -and -not $item; $attempt++) {
        if ($expand.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { $expand.Expand() }
        $item = Wait-ForUiOptional { Find-ContainerRunListItem $Name } 3000
    }
    if (-not $item) { throw "The $Id list did not offer '$Name'." }
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    # The list is looked up again, because the form may replace it while the popup closes.
    $null = Wait-ForUi {
        try {
            $current = By-Id $Id
            $current -and $current.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the $Id list to close after choosing '$Name'"
}

# A note that stays on the form says what it should, and is brought into view to be read. A note whose text has just changed is read
# until it says what it should, and is looked up again each time, because the form may replace it while it settles.
function Assert-ContainerRunNote([string] $Id, [string] $Text, [string] $What) {
    $null = Wait-InViewport { By-Id $Id } $What -PreserveFocus
    if (-not (Wait-ForUiOptional { Test-ContainerRunText $Id $Text } 5000)) {
        $note = By-Id $Id
        throw "$What said '$(if ($note) { $note.Current.Name })' instead of '$Text'."
    }
}

# What the form says about its last reveal, which the NativeSmoke build publishes in the ItemStatus of the scrolling part of the
# form: how many reveals were asked for and began, what each look saw and asked for, and why the last one ended. A build that
# publishes nothing, or a form that is gone, gives nothing. It holds numbers and ids and never a text of the form.
function Get-ContainerRunRevealReading {
    try {
        $viewer = By-Id 'ContainerRunScroll'
        if ($viewer) { [string] $viewer.Current.ItemStatus }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# A message that the form brings into view by itself: the harness does not scroll to it. When it does not come, the failure says
# why the reveal of the form ended, so that a hosted run explains itself. Anything but the timeout of the wait goes on as it was,
# and a reading that can't be made never hides the failure.
function Wait-ContainerRunMessage([string] $Id, [string] $Message, [string] $What) {
    try { $null = Wait-ForUi { Test-ContainerRunText $Id $Message } $What }
    catch {
        if ($_.Exception.Message -cne 'Native UI assertion timed out.') { throw }
        $reading = try { Get-ContainerRunRevealReading } catch { '' }
        if (-not $reading) { $reading = 'The form published no reading of its reveal.' }
        [Console]::Error.WriteLine("ContainerRunRevealReading; Message=$What; $reading")
        throw "$What did not come into view. $reading"
    }
}

# One refusal, as a person meets it: the field says what is wrong beside itself, the same words stand next to Review, and
# Review is off. What stands next to Review is the first message of the form, so only one problem may exist at a time.
function Assert-ContainerRunRefusal([string] $MessageId, [string] $BesideField, [string] $NextToReview, [string] $What) {
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and -not $review.Current.IsEnabled) { $review } } "Review disabled for $What"
    Wait-ContainerRunMessage $MessageId $BesideField "the $What message beside its field"
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $NextToReview } "the $What message next to Review"
}

function Assert-ContainerRunFixed([string] $MessageId, [string] $BesideField, [string] $NextToReview, [string] $What) {
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } "Review enabled after $What was fixed"
    $null = Wait-ForUi { -not (Test-ContainerRunText $MessageId $BesideField) } "the $What message beside its field to clear"
    $null = Wait-ForUi { -not (Test-ContainerRunText 'ContainerRunReviewHint' $NextToReview) } "the $What message next to Review to clear"
}

# Whether the keyboard focus is in the element with this id. Only a yes or no leaves this function, so nothing that another
# program shows can be printed.
function Test-ContainerRunFocusedId([string] $Id) {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if (-not $focused -or -not (Test-PodWinOwnedElement $focused)) { return $false }
        if ($focused.Current.AutomationId -ceq $Id) { return $true }
        $false
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

# Whether the keyboard focus is in the element with this id or in a part of it, such as the text box inside a number box, which
# is what UI Automation reports as focused. A few levels are enough, and only a yes or no leaves this function.
function Test-ContainerRunFocusWithin([string] $Id) {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if (-not $focused -or -not (Test-PodWinOwnedElement $focused)) { return $false }
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $element = $focused
        for ($level = 0; $level -lt 4 -and $element; $level++) {
            if ($element.Current.AutomationId -ceq $Id) { return $true }
            $element = $walker.GetParent($element)
        }
        $false
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

# A hidden value is typed in a password box, which UI Automation can't fill in, so it goes in with the keyboard. The focus has
# to be in the box first, or the text would land in another field. The box is looked up again on each try, because the text box of
# the row is replaced by the password box when the value starts hidden, and the focus is asked for again until it is there.
function Send-ContainerRunHiddenValue([string] $Id, [string] $Secret) {
    $null = Wait-ForUi {
        try {
            $element = By-Id $Id
            if ($element -and $element.Current.IsPassword -and $element.Current.IsKeyboardFocusable) {
                $element.SetFocus()
                Test-ContainerRunFocusedId $Id
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the focus in the hidden value box $Id"
    # From here until a scan finds that no text of UI Automation holds the value (Assert-NoSecretInWindow, which the journey
    # runs after each typing), a failure saves no capture of the window.
    Suspend-FailureCapture 'a hidden value is typed in the Run form'
    Send-Text $Secret
}

# Puts a command with a hidden value in the command box. The box shows it until the form takes it over, so a failure saves no
# capture of the window until a scan finds the value nowhere.
function Set-ContainerRunSecretCommand([string] $Before, [string] $Secret, [string] $After) {
    Suspend-FailureCapture 'a command with a hidden value is in the Run form'
    Set-ContainerRunField 'ContainerRunCommandBox' ($Before + $Secret + $After)
}

# A hidden value must not be readable from the window: not in a name, an id, a help text, a status or a text value. A password
# box has no readable value. The failure names the element, and never the secret.
function Assert-NoSecretInWindow([string] $Secret, [string] $Where) {
    $hit = $false
    $hitId = ''
    foreach ($element in @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition))) {
        try {
            $current = $element.Current
            $texts = @($current.Name, $current.AutomationId, $current.HelpText, $current.ItemStatus)
            if (-not $current.IsPassword) {
                $pattern = $null
                if ($element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref] $pattern)) {
                    $texts += $pattern.Current.Value
                }
            }
            foreach ($text in $texts) {
                if ($text -and $text.Contains($Secret)) { $hit = $true; $hitId = $current.AutomationId }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
        if ($hit) { break }
    }
    if ($hit) { throw "A hidden value was readable from the window $Where, in the element '$hitId'." }
}

# Every name that the window shows, with the line breaks made alike, so that a text can be looked for as a whole.
function Get-ContainerRunWindowNames {
    $names = [System.Collections.Generic.List[string]]::new()
    foreach ($element in @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition))) {
        try {
            $name = $element.Current.Name
            if ($name) { $names.Add(($name -replace "`r`n", "`n")) }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $names.ToArray()
}

function Assert-ContainerRunReviewTexts([string[]] $Texts, [string] $What) {
    foreach ($text in $Texts) {
        $wanted = $text -replace "`r`n", "`n"
        $null = Wait-ForUi { @(Get-ContainerRunWindowNames) -ccontains $wanted } "$What to show '$wanted'"
    }
}

# The review shows the environment values in one box, so UI Automation names them as one text, line breaks included. A wait for
# one line of it, such as "API_TOKEN: hidden" alone, never finds an element, however long it waits.
function Get-ContainerRunReviewEnvironmentText {
    ((Get-ResourceValue 'ContainerRunReviewEnvironmentVisible') -f 'MODE', 'smoke') + "`r`n" +
        ((Get-ResourceValue 'ContainerRunReviewEnvironmentHidden') -f 'API_TOKEN')
}

# The review of the form that Assert-ContainerRunFormGroups fills in: every group is in it, and the hidden value is only named.
function Assert-ContainerRunFormReview([string] $Name) {
    $null = Wait-ForUi { By-Id 'ContainerRunReviewDialog' } 'the Run review of a form with every group'
    $port = Get-ResourceValue 'ContainerRunPortExplicit'
    $readWrite = Get-ResourceValue 'ContainerRunAccessReadWrite'
    $explanation = (Get-ResourceValue 'ContainerRunConsentExplanation'),
        (Get-ResourceValue 'ContainerRunReviewWarnFolderWrite'),
        (Get-ResourceValue 'ContainerRunReviewRestartNote'),
        (Get-ResourceValue 'ContainerRunReviewCliRoute')
    Assert-ContainerRunReviewTexts @(
        $Name,
        (Get-ResourceValue 'ContainerRunFieldPorts'),
        (($port -f 8085, 8085) + "`r`n" + ($port -f 8086, 8086)),
        (Get-ResourceValue 'ContainerRunFieldWorkingDirectory'),
        '/app',
        (Get-ResourceValue 'ContainerRunFieldEnvironment'),
        (Get-ContainerRunReviewEnvironmentText),
        (Get-ResourceValue 'ContainerRunFieldMounts'),
        (((Get-ResourceValue 'ContainerRunReviewMountFolder') -f 'C:\SmokeData', '/data', $readWrite) + "`r`n" +
            ((Get-ResourceValue 'ContainerRunReviewMountVolume') -f 'smoke-volume', '/vol', $readWrite)),
        (Get-ResourceValue 'ContainerRunFieldRestart'),
        (Get-ResourceValue 'ContainerRunRestartLabelAlways'),
        ($explanation -join "`r`n`r`n")
    ) 'the Run review'
}

# Every group, one refusal in each, one preset, and the review of all of it. Runs a form that the fixture accepts, so the
# last step is a real Run of the fixture, and the hidden value is looked for wherever UI Automation can read.
function Assert-ContainerRunFormGroups($Form, [int] $Baseline) {
    $secret = 'smoke-secret-9c41f7'
    $name = $Form.Name

    # A volume can be chosen only from a Volumes list that was read, and this run of the app has not read one yet.
    Initialize-ContainerRunForm $Form $name
    Assert-ContainerRunGroupsClosed
    Open-ContainerRunGroup 'ContainerRunGroupMounts'
    Assert-ContainerRunNote 'ContainerRunVolumesNote' (Get-ResourceValue 'ContainerRunVolumesUnavailable') 'the note that a volume needs the Volumes list'
    if ((Wait-ForUi { By-Id 'ContainerRunAddVolume' } 'the Add a volume button').Current.IsEnabled) {
        throw 'Add a volume was enabled before the Volumes list was read.'
    }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunDialog') } 'the form to close before the Volumes list is read'
    Assert-ContainerRunCalls $Baseline 'Closing the form before the Volumes list was read'
    Select-Navigation 'NavigateVolumes' 'Volumes for the Run form'
    Invoke-Button 'VolumesRefreshButton'
    $null = Wait-ForUi {
        $list = By-Id 'VolumeInventory'
        if ($list) { Find-RowByText $list 'smoke-volume' }
    } 'the smoke volume in the Volumes list'
    Select-Navigation 'NavigateImages' 'Images after the Volumes list'
    Initialize-ContainerRunForm $Form $name

    # More ports: not before the first port is published, and not a host port that another program uses.
    Open-ContainerRunGroup 'ContainerRunGroupMorePorts'
    Assert-ContainerRunNote 'ContainerRunMorePortsNote' (Get-ResourceValue 'ContainerRunMorePortsNeedPublish') 'the note that more ports need the first port'
    if ((Wait-ForUi { By-Id 'ContainerRunAddPort' } 'the Add a port button').Current.IsEnabled) {
        throw 'Add a port was enabled before the first port was published.'
    }
    Set-ContainerRunPort 8085
    Invoke-ContainerRunButton 'ContainerRunAddPort'
    # The keyboard goes to a new row's first input, and never to its Remove button. Removing a row passes the keyboard to the
    # row that took its place, else to the row before it, else to Add a port.
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'PortHost' 1) } 'the focus in the host port of the new port row'
    Invoke-ContainerRunButton 'ContainerRunAddPort'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'PortHost' 2) } 'the focus in the host port of the second new port row'
    Invoke-ContainerRunButton (Get-ContainerRunRowId 'PortRemove' 2)
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'PortHost' 1) } 'the focus in the row before the port row that was removed'
    Invoke-ContainerRunButton 'ContainerRunAddPort'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'PortHost' 2) } 'the focus in the host port of the port row that was added after a removal'
    Invoke-ContainerRunButton (Get-ContainerRunRowId 'PortRemove' 1)
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'PortHost' 1) } 'the focus in the port row that took the place of the one that was removed'
    $null = Wait-ForUi { -not (By-Id (Get-ContainerRunRowId 'PortHost' 2)) } 'the second port row to be gone after the first one was removed'
    Invoke-ContainerRunButton (Get-ContainerRunRowId 'PortRemove' 1)
    $null = Wait-ForUi { Test-ContainerRunFocusedId 'ContainerRunAddPort' } 'the focus on Add a port after the last port row was removed'
    Invoke-ContainerRunButton 'ContainerRunAddPort'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'PortHost' 1) } 'the focus in the host port of the port row that was added again'
    Set-ContainerRunNumber (Get-ContainerRunRowId 'PortContainer' 1) 8086
    Set-ContainerRunNumber (Get-ContainerRunRowId 'PortHost' 1) 8090
    $inUse = Get-ResourceValue 'ContainerRunErrorPortHostPortInUse'
    $inUseLine = Get-ContainerRunRowLine 'ContainerRunRowLabelPort' 1 $inUse
    Assert-ContainerRunRefusal (Get-ContainerRunRowId 'PortHostError' 1) $inUse $inUseLine 'the host port that another program uses'
    Set-ContainerRunNumber (Get-ContainerRunRowId 'PortHost' 1) 8086
    Assert-ContainerRunFixed (Get-ContainerRunRowId 'PortHostError' 1) $inUse $inUseLine 'the host port that another program uses'
    # A port that Windows doesn't let PodWin use is refused with its own words and its number, and is not called "in use".
    Set-ContainerRunNumber (Get-ContainerRunRowId 'PortHost' 1) 8091
    $reserved = (Get-ResourceValue 'ContainerRunErrorPortHostPortReserved') -f 8091
    $reservedLine = Get-ContainerRunRowLine 'ContainerRunRowLabelPort' 1 $reserved
    Assert-ContainerRunRefusal (Get-ContainerRunRowId 'PortHostError' 1) $reserved $reservedLine 'the host port that Windows does not let PodWin use'
    Set-ContainerRunNumber (Get-ContainerRunRowId 'PortHost' 1) 8086
    Assert-ContainerRunFixed (Get-ContainerRunRowId 'PortHostError' 1) $reserved $reservedLine 'the host port that Windows does not let PodWin use'

    # Environment values: a name that is not one, then a plain value and a hidden one.
    Open-ContainerRunGroup 'ContainerRunGroupEnvironment'
    Invoke-ContainerRunButton 'ContainerRunAddEnvironment'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'EnvName' 1) } 'the focus in the name of the new environment value'
    Set-ContainerRunField (Get-ContainerRunRowId 'EnvName' 1) '1BAD'
    $badName = Get-ResourceValue 'ContainerRunErrorEnvironmentNameInvalid'
    $badNameLine = Get-ContainerRunRowLine 'ContainerRunRowLabelEnvironment' 1 $badName
    Assert-ContainerRunRefusal (Get-ContainerRunRowId 'EnvNameError' 1) $badName $badNameLine 'the environment name that starts with a digit'
    Set-ContainerRunField (Get-ContainerRunRowId 'EnvName' 1) 'MODE'
    Assert-ContainerRunFixed (Get-ContainerRunRowId 'EnvNameError' 1) $badName $badNameLine 'the environment name that starts with a digit'
    Set-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1) 'smoke'
    # A value with Ctrl+Z (U+001A) is refused with its own words, because WSLc can read that character as the end of the values.
    # A box that does not keep the character can't be typed into, which leaves the checks of the form alone.
    $ctrlZValue = 'smoke' + [char] 0x1A + 'tail'
    Set-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1) $ctrlZValue
    # A box that was just replaced reads as nothing. That is not an answer, so wait for a value.
    $kept = (Wait-ForUi {
        $value = Get-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1)
        if ($null -ne $value) { [pscustomobject]@{ Value = $value } }
    } 'the first environment value to be readable').Value
    if ($kept -ceq $ctrlZValue) {
        $ctrlZ = Get-ResourceValue 'ContainerRunErrorEnvironmentValueControlZ'
        $ctrlZLine = Get-ContainerRunRowLine 'ContainerRunRowLabelEnvironment' 1 $ctrlZ
        Assert-ContainerRunRefusal (Get-ContainerRunRowId 'EnvValueError' 1) $ctrlZ $ctrlZLine 'the environment value with Ctrl+Z'
        Set-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1) 'smoke'
        Assert-ContainerRunFixed (Get-ContainerRunRowId 'EnvValueError' 1) $ctrlZ $ctrlZLine 'the environment value with Ctrl+Z'
    }
    else {
        Write-Host 'NOTE: the environment value box does not keep a Ctrl+Z character, so its refusal was not checked in the window.'
        Set-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1) 'smoke'
    }
    Invoke-ContainerRunButton 'ContainerRunAddEnvironment'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'EnvName' 2) } 'the focus in the name of the second new environment value'
    Set-ContainerRunField (Get-ContainerRunRowId 'EnvName' 2) 'API_TOKEN'
    $null = Wait-ForUi { Test-ContainerRunToggle (Get-ContainerRunRowId 'EnvHidden' 2) $true } 'the value of API_TOKEN to start hidden'
    Send-ContainerRunHiddenValue (Get-ContainerRunRowId 'EnvValue' 2) $secret
    Assert-NoSecretInWindow $secret 'after the hidden value was typed'
    # No text of UI Automation holds the value, and the box shows only bullets, as in the captures that a success saves.
    Resume-FailureCapture

    # Folders and volumes: a folder starts read-only, and a folder that does not exist is refused.
    Open-ContainerRunGroup 'ContainerRunGroupMounts'
    Invoke-ContainerRunButton 'ContainerRunAddFolder'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'MountSource' 1) } 'the focus in the folder of the new folder row'
    Invoke-ContainerRunButton (Get-ContainerRunRowId 'MountBrowse' 1)
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'MountSource' 1)) -ceq 'C:\SmokeData' } 'the folder that the picker chose'
    if (-not (Test-ContainerRunToggle (Get-ContainerRunRowId 'MountReadOnly' 1) $true)) { throw 'A new folder was not read-only.' }
    Set-ContainerRunField (Get-ContainerRunRowId 'MountTarget' 1) '/data'
    Set-ContainerRunField (Get-ContainerRunRowId 'MountSource' 1) 'C:\SmokeMissing'
    $missing = Get-ResourceValue 'ContainerRunErrorMountFolderMissing'
    $missingLine = Get-ContainerRunRowLine 'ContainerRunRowLabelMount' 1 $missing
    Assert-ContainerRunRefusal (Get-ContainerRunRowId 'MountSourceError' 1) $missing $missingLine 'the folder that does not exist'
    Set-ContainerRunField (Get-ContainerRunRowId 'MountSource' 1) 'C:\SmokeData'
    Assert-ContainerRunFixed (Get-ContainerRunRowId 'MountSourceError' 1) $missing $missingLine 'the folder that does not exist'
    # A folder that Windows can't place is refused with its own words, and never shared as it was typed.
    Set-ContainerRunField (Get-ContainerRunRowId 'MountSource' 1) 'C:\SmokeUnplaced'
    $unplaced = Get-ResourceValue 'ContainerRunErrorMountFolderRealPathUnknown'
    $unplacedLine = Get-ContainerRunRowLine 'ContainerRunRowLabelMount' 1 $unplaced
    Assert-ContainerRunRefusal (Get-ContainerRunRowId 'MountSourceError' 1) $unplaced $unplacedLine 'the folder that Windows cannot place'
    # A short name that Windows says is C:\SmokeData is fine, and the review below must show C:\SmokeData, not the short name.
    Set-ContainerRunField (Get-ContainerRunRowId 'MountSource' 1) 'C:\SMOKED~1'
    Assert-ContainerRunFixed (Get-ContainerRunRowId 'MountSourceError' 1) $unplaced $unplacedLine 'the folder that Windows cannot place'
    Set-ContainerRunToggle (Get-ContainerRunRowId 'MountReadOnly' 1) $false
    Invoke-ContainerRunButton 'ContainerRunAddVolume'
    $null = Wait-ForUi { Test-ContainerRunFocusWithin (Get-ContainerRunRowId 'MountSource' 2) } 'the focus in the volume list of the new volume row'
    Select-ContainerRunListItem (Get-ContainerRunRowId 'MountSource' 2) 'smoke-volume'
    Set-ContainerRunField (Get-ContainerRunRowId 'MountTarget' 2) '/vol'

    # Advanced: a relative working directory is refused, and a restart policy says that it can't be changed afterwards.
    Open-ContainerRunGroup 'ContainerRunGroupAdvanced'
    Set-ContainerRunField 'ContainerRunWorkingDirectory' 'app'
    $relative = Get-ResourceValue 'ContainerRunErrorWorkingDirectoryInvalid'
    Assert-ContainerRunRefusal 'ContainerRunWorkingDirectoryError' $relative $relative 'the relative working directory'
    Set-ContainerRunField 'ContainerRunWorkingDirectory' '/app'
    Assert-ContainerRunFixed 'ContainerRunWorkingDirectoryError' $relative $relative 'the relative working directory'
    Assert-ContainerRunNote 'ContainerRunRestartNote' (Get-ResourceValue 'ContainerRunRestartNoteNo') 'the note of No restart'
    Select-ContainerRunListItem 'ContainerRunRestart' (Get-ResourceValue 'ContainerRunRestartLabelAlways')
    Assert-ContainerRunNote 'ContainerRunRestartNote' (Get-ResourceValue 'ContainerRunRestartNote') 'the note of a restart policy'
    if (By-Id 'ContainerRunRestartUnavailable') { throw 'The restart policies were unavailable on a runtime that has them.' }

    # One preset. The result of saving it comes into view, because it appears below its buttons.
    Open-ContainerRunGroup 'ContainerRunGroupPresets'
    Set-ContainerRunField 'ContainerRunPresetName' 'smoke-preset'
    Invoke-ContainerRunButton 'ContainerRunPresetSave'
    $saved = (Get-ResourceValue 'ContainerRunPresetSaved') -f 'smoke-preset'
    Wait-ContainerRunMessage 'ContainerRunPresetMessage' $saved 'the message that the preset was saved'
    Save-DetailsScreenshot 'container-run-form-groups'

    # Applying the preset in this same form must not bring the hidden value back. The preset left it out, so Review goes off
    # and the message names the value until it is typed again.
    Invoke-ContainerRunButton 'ContainerRunPresetApply'
    $needed = Get-ContainerRunRowLine 'ContainerRunRowLabelEnvironment' 2 ((Get-ResourceValue 'ContainerRunErrorEnvironmentValueRequired') -f 'API_TOKEN')
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $needed } 'the message that the hidden value is needed again after Apply in the same form'
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and -not $review.Current.IsEnabled) { $review } } 'Review disabled after Apply in the same form'
    Assert-NoSecretInWindow $secret 'after Apply in the same form'
    Send-ContainerRunHiddenValue (Get-ContainerRunRowId 'EnvValue' 2) $secret
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } 'Review enabled after the hidden value was typed again'
    Assert-NoSecretInWindow $secret 'after the hidden value was typed again'
    Resume-FailureCapture

    # The review lists every group and only names the hidden value. The Run then goes to the fixture.
    Invoke-Button 'ContainerRunReview'
    Assert-ContainerRunFormReview $name
    Assert-NoSecretInWindow $secret 'in the review'
    Save-DetailsScreenshot 'container-run-form-review'
    Invoke-Button 'PrimaryButton'
    Assert-ContainerRunOutcome $Form
    Assert-NoSecretInWindow $secret 'after the Run'
    Write-Host 'PASS: the Run form carried ports, environment values, a folder, a volume, a working directory and a restart policy through its review to the fixture, and no UI Automation text held the hidden value.'
}

# The preset fills in a new form, leaves the hidden value for the person, and runs nothing.
function Assert-ContainerRunFormPreset($Form, [int] $Baseline) {
    $secret = 'smoke-secret-9c41f7'
    $name = $Form.Name
    Initialize-ContainerRunForm $Form $name
    Open-ContainerRunGroup 'ContainerRunGroupPresets'
    Select-ContainerRunListItem 'ContainerRunPresetPick' 'smoke-preset'
    Invoke-ContainerRunButton 'ContainerRunPresetApply'
    $applied = (Get-ResourceValue 'ContainerRunPresetApplied') -f 'smoke-preset'
    Wait-ContainerRunMessage 'ContainerRunPresetMessage' $applied 'the message that the preset was applied'
    # The preset brings back the name of the container that the form before it made, so Review stays off until it gets another one.
    $taken = Get-ResourceValue 'ContainerRunErrorNameInUse'
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $taken } 'the message that the name of the preset is taken'
    $name = "$name-again"
    Set-ContainerRunField 'ContainerRunName' $name
    $null = Wait-ForUi { (Get-ContainerRunField 'ContainerRunWorkingDirectory') -ceq '/app' } 'the working directory of the preset'
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'EnvName' 1)) -ceq 'MODE' } 'the first environment name of the preset'
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1)) -ceq 'smoke' } 'the first environment value of the preset'
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'EnvName' 2)) -ceq 'API_TOKEN' } 'the hidden environment name of the preset'
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'MountSource' 1)) -ceq 'C:\SMOKED~1' } 'the folder of the preset, as it was typed'
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'MountTarget' 2)) -ceq '/vol' } 'the volume path of the preset'
    if ((Get-ContainerRunNumber 'ContainerRunHostPort') -ne 8085 -or (Get-ContainerRunNumber (Get-ContainerRunRowId 'PortHost' 1)) -ne 8086) {
        throw 'The preset did not restore its published ports.'
    }
    if (-not (Test-ContainerRunToggle (Get-ContainerRunRowId 'MountReadOnly' 1) $false)) { throw 'The preset did not restore a read-write folder.' }
    Assert-ContainerRunNote 'ContainerRunRestartNote' (Get-ResourceValue 'ContainerRunRestartNote') 'the restart note of the preset'

    # The preset left the hidden value out, so Review stays off and says which value is needed again.
    $required = Get-ContainerRunRowLine 'ContainerRunRowLabelEnvironment' 2 ((Get-ResourceValue 'ContainerRunErrorEnvironmentValueRequired') -f 'API_TOKEN')
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $required } 'the message that the hidden value is needed again'
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and -not $review.Current.IsEnabled) { $review } } 'Review disabled until the hidden value is entered again'
    Save-DetailsScreenshot 'container-run-form-preset'
    Send-ContainerRunHiddenValue (Get-ContainerRunRowId 'EnvValue' 2) $secret
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } 'Review enabled after the hidden value was entered'
    Assert-NoSecretInWindow $secret 'after the hidden value was entered'
    Resume-FailureCapture
    $null = Wait-ForUi { -not (Test-ContainerRunText 'ContainerRunReviewHint' $required) } 'the message about the hidden value to clear'
    Invoke-Button 'ContainerRunReview'
    Assert-ContainerRunReviewTexts @($name, (Get-ContainerRunReviewEnvironmentText)) 'the review of the applied preset'
    Assert-NoSecretInWindow $secret 'in the review of the applied preset'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'Cancel to close the review of the applied preset without effect'
    Assert-ContainerRunCalls $Baseline 'Cancel on the review of the applied preset'
    Write-Host 'PASS: a preset filled in the form, left the hidden value to be entered again, and ran nothing.'
}

# A pasted docker run command fills in a new form, names what the form can't use, and runs nothing. A text that is not one
# complete command changes nothing.
function Assert-ContainerRunFormCommand($Form, [int] $Baseline) {
    $secret = 'smoke-secret-5d20ab'
    $name = "$($Form.Name)-command"
    Initialize-ContainerRunForm $Form 'before-the-command'
    Open-ContainerRunGroup 'ContainerRunGroupCommand'
    $fill = Wait-ContainerRunFormElement 'ContainerRunCommandFill' 'the Fill in the form button'
    if ($fill.Current.IsEnabled) { throw 'Fill in the form was enabled before a command was there.' }
    # Only text for the box. The app reads it, and nothing runs it.
    $start = 'docker run'
    Set-ContainerRunField 'ContainerRunCommandBox' "$start --surprise 1 nginx"
    Invoke-ContainerRunButton 'ContainerRunCommandFill'
    $refused = (Get-ResourceValue 'ContainerRunCommandUnknownOption') -f '--surprise'
    Wait-ContainerRunMessage 'ContainerRunCommandMessage' $refused 'the message about an option that PodWin does not know'
    if ((Get-ContainerRunField 'ContainerRunName') -cne 'before-the-command') { throw 'A refused command changed the form.' }

    $before = "$start -d --name $name \`r`n  --privileged --rm -p 8087:80 \`r`n  -e MODE=smoke -e API_TOKEN="
    $after = " \`r`n  -v smoke-volume:/vol -w /app \`r`n  $($Form.Image) serve 'two words'"
    Set-ContainerRunSecretCommand $before $secret $after
    Invoke-ContainerRunButton 'ContainerRunCommandFill'
    $said = @(
        (Get-ResourceValue 'ContainerRunCommandFilled')
        ((Get-ResourceValue 'ContainerRunCommandAccessLeftOut') -f '--privileged')
        ((Get-ResourceValue 'ContainerRunCommandLeftOut') -f '--rm')
        (Get-ResourceValue 'ContainerRunCommandPorts')
    ) -join "`n"
    Wait-ContainerRunMessage 'ContainerRunCommandMessage' $said 'what PodWin took from the command and what it left out'
    $null = Wait-ForUi { (Get-ContainerRunField 'ContainerRunCommandBox') -ceq '' } 'the command box to be empty after the command was used'
    Assert-NoSecretInWindow $secret 'after the form was filled in from a command'
    Resume-FailureCapture
    Save-DetailsScreenshot 'container-run-form-command'

    if ((Get-ContainerRunField 'ContainerRunName') -cne $name) { throw 'The command did not fill in the name.' }
    if ((Get-ContainerRunNumber 'ContainerRunHostPort') -ne 8087 -or (Get-ContainerRunNumber 'ContainerRunContainerPort') -ne 80) {
        throw 'The command did not fill in the published port.'
    }
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'EnvValue' 1)) -ceq 'smoke' } 'the plain environment value of the command'
    $null = Wait-ForUi { Test-ContainerRunToggle (Get-ContainerRunRowId 'EnvHidden' 2) $true } 'the value of API_TOKEN from the command to be hidden'
    $null = Wait-ForUi { (Get-ContainerRunField (Get-ContainerRunRowId 'MountTarget' 1)) -ceq '/vol' } 'the volume path of the command'
    $null = Wait-ForUi { (Get-ContainerRunField 'ContainerRunWorkingDirectory') -ceq '/app' } 'the working directory of the command'
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } 'Review enabled after the form was filled in from a command'
    Assert-ContainerRunCalls $Baseline 'filling in the form from a command'
    Invoke-Button 'ContainerRunReview'
    Assert-ContainerRunReviewTexts @($name, (Get-ContainerRunReviewEnvironmentText)) 'the review of the form from a command'
    Assert-NoSecretInWindow $secret 'in the review of the form from a command'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'Cancel to close the review of the form from a command without effect'
    Assert-ContainerRunCalls $Baseline 'Cancel on the review of the form from a command'
    Write-Host 'PASS: a pasted command filled in the form, named what was left out, hid its secret and ran nothing.'
}

# At the app's minimum size, with every group open and the form scrolled to its end, the reason why Review is off and the
# two buttons stay on screen, because they are outside the part of the form that scrolls.
function Assert-ContainerRunFormMinimum($Form, [int] $Baseline) {
    Set-MinimumWindow
    Initialize-ContainerRunForm $Form $Form.Name
    foreach ($id in 'ContainerRunGroupCommand', 'ContainerRunGroupMorePorts', 'ContainerRunGroupEnvironment', 'ContainerRunGroupMounts', 'ContainerRunGroupAdvanced', 'ContainerRunGroupPresets') {
        Open-ContainerRunGroup $id
    }
    Set-ContainerRunPort 8085
    Invoke-ContainerRunButton 'ContainerRunAddPort'
    Invoke-ContainerRunButton 'ContainerRunAddEnvironment'
    Invoke-ContainerRunButton 'ContainerRunAddFolder'
    Set-ContainerRunField 'ContainerRunName' ''
    $needsName = Get-ResourceValue 'ContainerRunErrorNameRequired'
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $needsName } 'the reason that Review is off at the minimum window size'
    $scroll = Wait-ForUi { By-Id 'ContainerRunScroll' } 'the scrolling part of the form'
    $range = $scroll.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if ($range.Current.VerticallyScrollable) {
        $range.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
    }
    $null = Wait-ForUi { Test-ContainerRunText 'ContainerRunReviewHint' $needsName } 'the reason that Review is off after scrolling to the end'
    foreach ($id in 'ContainerRunReviewHint', 'ContainerRunReview', 'CloseButton') {
        $element = Wait-ForUi { By-Id $id } "the $id element at the minimum window size"
        Assert-VisibleBounds $element $window.Current.BoundingRectangle "the $id element at the minimum window size" -UseRoundingTolerance
    }
    Save-DetailsScreenshot 'container-run-form-minimum'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunDialog') } 'the form to close at the minimum window size'
    Assert-ContainerRunCalls $Baseline 'Cancel on the form at the minimum window size'
    Write-Host 'PASS: at the minimum window size the Run form kept the reason that Review is off, Review and Cancel on screen.'
}

function Assert-ContainerRun {
    $prefix = 'example.invalid/podwin/'
    $scenarios = @(
        @{ Name = 'running'; Image = "${prefix}run-running:fixture"; Id = $true; Link = $false
           Texts = 'ContainerRunOutcomeRunningTitle', 'ContainerRunOutcomeRunningMessage' },
        @{ Name = 'loopback link'; Image = "${prefix}run-loopback:fixture"; Id = $true; Link = $true; Port = 8080
           Texts = 'ContainerRunOutcomeRunningTitle' },
        @{ Name = 'wildcard bind'; Image = "${prefix}run-wildcard:fixture"; Id = $true; Link = $false; Port = 8081
           Texts = 'ContainerRunOutcomeRunningTitle' },
        @{ Name = 'quick exit'; Image = "${prefix}run-quick-exit:fixture"; Id = $true; Link = $false; ExitCode = 3
           Texts = 'ContainerRunOutcomeExitedQuicklyTitle' },
        @{ Name = 'shell image'; Image = "${prefix}run-shell:fixture"; Id = $true; Link = $false; ExitCode = 0
           Texts = 'ContainerRunOutcomeExitedQuicklyTitle', 'ContainerRunOutcomeExitedQuicklyZeroReason' },
        # The fixture keeps running only when it gets exactly these arguments.
        @{ Name = 'shell image with arguments'; Image = "${prefix}run-shell:fixture"; Id = $true; Link = $false; Arguments = 'sleep', '300'
           Texts = 'ContainerRunOutcomeRunningTitle', 'ContainerRunOutcomeRunningMessage' },
        @{ Name = 'name conflict'; Image = "${prefix}run-name-conflict:fixture"; Id = $false; Link = $false; Step = 'Create'; Code = '0x800700B7'
           Texts = 'ContainerRunOutcomeCreateFailedTitle', 'ContainerRunOutcomeCreateNameConflictMessage' },
        @{ Name = 'port conflict'; Image = "${prefix}run-port-conflict:fixture"; Id = $true; Link = $false; Step = 'Start'; Code = '0x80072740'
           Texts = 'ContainerRunOutcomeCreatedStartFailedTitle', 'ContainerRunOutcomeCreatedStartFailedMessage' },
        @{ Name = 'session lost'; Image = "${prefix}run-session-lost:fixture"; Id = $true; Link = $false; Step = 'Start'; Code = '0x800706BA'
           Texts = 'ContainerRunOutcomeUnknownTitle', 'ContainerRunOutcomeUnknownMessage' },
        @{ Name = 'list images failure'; Image = "${prefix}run-list-failure:fixture"; Id = $false; Link = $false; Step = 'ListImages'; Code = '0x80131620'
           Texts = 'ContainerRunOutcomeRefusedTitle', 'ContainerRunOutcomeRefusedUnclassifiedMessage' },
        @{ Name = 'image changed'; Image = "${prefix}run-image-changed:fixture"; Id = $false; Link = $false
           Texts = 'ContainerRunOutcomeImageChangedTitle', 'ContainerRunOutcomeImageChangedMessage' },
        @{ Name = 'failed refresh'; Image = "${prefix}run-refresh-failed:fixture"; Id = $true; Link = $false; RefreshFails = $true
           Texts = 'ContainerRunOutcomeRunningTitle', 'ContainerRunOutcomeRunningMessage', 'OutcomeRefreshNeeded' },
        @{ Name = 'create failure'; Image = "${prefix}run-create-failure:fixture"; Id = $false; Link = $false; Step = 'Create'; Code = '0x80004005'
           Texts = 'ContainerRunOutcomeCreateFailedTitle', 'ContainerRunOutcomeCreateFailedMessage', 'ContainerRunOutcomeTraceNone' },
        @{ Name = 'create leftover'; Image = "${prefix}run-create-leftover:fixture"; Id = $false; Link = $false; Step = 'Create'; Code = '0x80004005'; View = $true
           Texts = 'ContainerRunOutcomeMayBeCreatedTitle', 'ContainerRunOutcomeCreateReportedErrorMessage', 'ContainerRunOutcomeTraceNew', 'ContainerRunResultViewInContainers' },
        @{ Name = 'create unread'; Image = "${prefix}run-create-unread:fixture"; Id = $false; Link = $false; Step = 'Create'; Code = '0x80004005'; Unread = $true
           Texts = 'ContainerRunOutcomeCreateFailedTitle', 'ContainerRunOutcomeCreateFailedMessage', 'ContainerRunOutcomeTraceNotRead' }
    )
    Connect-ContainerRunOwnedSession
    Select-Navigation 'NavigateImages' 'Images for the Run journey'
    $baseline = 0
    $confirmed = 0
    foreach ($scenario in $scenarios) {
        $name = 'smoke-' + ($scenario.Name -replace ' ', '-')
        Initialize-ContainerRunForm $scenario $name
        Invoke-Button 'ContainerRunReview'
        Assert-ContainerRunReview $scenario $name
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
        $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'Esc to close the review without effect'
        Assert-ContainerRunCalls $baseline 'Esc on the review'
        Initialize-ContainerRunForm $scenario $name
        Invoke-Button 'ContainerRunReview'
        $null = Wait-ForUi { By-Id 'ContainerRunReviewDialog' } 'the review to open before Cancel'
        Invoke-Button 'CloseButton'
        $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'Cancel to close the review without effect'
        Assert-ContainerRunCalls $baseline 'Cancel on the review'
        Initialize-ContainerRunForm $scenario $name
        if ($scenario.Name -eq 'loopback link') { Assert-ContainerRunArgumentsField }
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
        $null = Wait-ForUi { -not (By-Id 'ContainerRunDialog') } 'Esc to close the form without effect'
        Assert-ContainerRunCalls $baseline 'Esc on the form'
        Initialize-ContainerRunForm $scenario $name
        Invoke-Button 'ContainerRunReview'
        Assert-ContainerRunReview $scenario $name
        Invoke-Button 'PrimaryButton'
        Assert-ContainerRunOutcome $scenario
        $confirmed++
        $baseline = Assert-ContainerRunDispatched $confirmed "Confirm of the $($scenario.Name) scenario"
    }
    Write-Host "PASS: Run review, Cancel and Esc, and $($scenarios.Count) honest outcomes completed against synthetic images."
    # The form's groups come last: they read the Volumes list, resize the window to its minimum, and run one more fixture.
    $form = @{ Name = 'smoke-groups'; Image = "${prefix}run-running:fixture"; Id = $true; Link = $true
               Texts = 'ContainerRunOutcomeRunningTitle', 'ContainerRunOutcomeRunningMessage' }
    Assert-ContainerRunFormGroups $form $baseline
    $confirmed++
    $baseline = Assert-ContainerRunDispatched $confirmed 'Confirm of the form with every group'
    Assert-ContainerRunFormPreset $form $baseline
    Assert-ContainerRunFormCommand $form $baseline
    Assert-ContainerRunFormMinimum $form $baseline
}
