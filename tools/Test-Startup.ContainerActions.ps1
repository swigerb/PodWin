function Get-ContainerLogTimerStatus([string] $Id) {
    try {
        $element = By-Id $Id
        if (-not $element) { return $null }
        $status = [string] $element.Current.ItemStatus
    }
    catch { return $null }
    $match = [regex]::Match(
        $status,
        '^LogTimerTicks=(?<Ticks>[0-9]+);LogTimerRunning=(?<Running>True|False)$',
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $ticks = 0L
    if (-not [long]::TryParse(
            $match.Groups['Ticks'].Value,
            [Globalization.NumberStyles]::None,
            [Globalization.CultureInfo]::InvariantCulture,
            [ref] $ticks)) { return $null }
    [pscustomobject]@{
        Ticks = $ticks
        Running = [string]::Equals($match.Groups['Running'].Value, 'True', [StringComparison]::Ordinal)
    }
}

function Throw-LogTimerFailure(
    [string] $Step,
    [string] $Reason,
    [long] $ExpectedTicks = -1,
    [long] $ActualTicks = -1,
    [string] $ExpectedRunning = 'Unavailable',
    [string] $ActualRunning = 'Unavailable'
) {
    [Console]::Error.WriteLine(
        "LogTimerFailed; Step=$Step; Reason=$Reason; ExpectedTicks=$ExpectedTicks; " +
        "ActualTicks=$ActualTicks; ExpectedRunning=$ExpectedRunning; ActualRunning=$ActualRunning")
    throw "Container log timer assertion failed at $Step."
}

function Wait-ContainerLogTimerStatus([string] $Id, [string] $Step) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        $status = Get-ContainerLogTimerStatus $Id
        if ($status) { return $status }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    Throw-LogTimerFailure $Step 'MissingOrMalformedStatus'
}

function Wait-ContainerLogStoppedStatus([string] $Step) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        $status = $null
        try {
            $status = By-Id 'ContainerLogsState'
            if (-not $status -or (Read-ElementText $status).Trim() -cne 'Log following stopped') { $status = $null }
        }
        catch { $status = $null }
        if ($status) {
            # The state is there. What a person sees decides the rest, and it is asked outside the try so that its failure
            # reaches the log with its own reason.
            Assert-LogFollowAndStateInView 'Log following stopped' $Step
            return $status
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    Throw-LogTimerFailure $Step 'StoppedStateMissing'
}

# After Stop, or when the stream ends, the app moves the focus to Follow by code. WinUI does not scroll a dialog to such a
# focus, so the app scrolls: the focused Follow button comes into view, and the state line with it when both fit. This script
# scrolls nothing until the app has had its turn. The verdict is a function of three facts, so that a test can run it without a
# window. The focused button always counts. A state line that is out of view counts against the app unless both could not fit
# in the viewport, and then the button wins and the script scrolls to the state once.
function Get-LogRevealVerdict([bool] $FollowInView, [bool] $StateInView, [bool] $BothFit) {
    if (-not $FollowInView) { return 'FollowNotInView' }
    if ($StateInView) { return 'Ok' }
    if ($BothFit) { return 'StateNotInViewAlthoughBothFit' }
    return 'ScrollToState'
}

function Get-LogRevealFacts {
    $follow = By-Id 'ContainerLogsFollow'
    $state = By-Id 'ContainerLogsState'
    if (-not $follow -or -not $state) { return $null }
    $followChain = Get-ViewportChain $follow
    $stateChain = Get-ViewportChain $state
    $followBounds = $follow.Current.BoundingRectangle
    $stateBounds = $state.Current.BoundingRectangle
    $bothFit = $false
    if (-not $followBounds.IsEmpty -and -not $stateBounds.IsEmpty) {
        $together = [System.Windows.Rect]::Union($followBounds, $stateBounds)
        $bothFit = $together.Height -le ($followChain.Rect.Height + 1) -and $together.Width -le ($followChain.Rect.Width + 1)
    }
    [pscustomobject]@{
        FollowInView = (-not $follow.Current.IsOffscreen) -and (Test-RectInside $followBounds $followChain.Rect)
        StateInView = (-not $state.Current.IsOffscreen) -and (Test-RectInside $stateBounds $stateChain.Rect)
        BothFit = $bothFit
        Detail = "Follow=$followBounds; State=$stateBounds; Viewport=$($followChain.Rect)"
    }
}

function Assert-LogFollowAndStateInView([string] $StateText, [string] $Step) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $verdict = 'FactsMissing'
    $detail = 'the Follow button or the state line was not found'
    $settled = 0
    do {
        try {
            $facts = Get-LogRevealFacts
            if ($facts) {
                $verdict = Get-LogRevealVerdict $facts.FollowInView $facts.StateInView $facts.BothFit
                $detail = $facts.Detail
                if ($verdict -ceq 'Ok') { return }
                # Both can't fit: nothing more will happen. Three looks in a row, so that the app has had its turn.
                if ($verdict -ceq 'ScrollToState') { $settled++ } else { $settled = 0 }
                if ($settled -ge 3) { break }
            }
        }
        catch { $detail = "the last look failed: $($_.Exception.Message)" }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($verdict -cne 'ScrollToState') {
        [Console]::Error.WriteLine("LogRevealFailed; Step=$Step; Verdict=$verdict; $detail")
        Throw-LogTimerFailure $Step $verdict
    }
    Write-Host "NOTE: '$StateText' does not fit in view next to the focused Follow button at this size. The focused button stays in view, and the script scrolls to the state once. $detail"
    $null = Wait-InViewport -PreserveFocus { By-Id 'ContainerLogsState' } "the log state line '$StateText', scrolled to once"
}

function Resolve-ContainerActionRow($Action, [scriptblock] $GetParent = $null) {
    if (-not $Action) { throw 'The container action button was not found.' }
    $actionId = [string] $Action.Current.AutomationId
    $actionPrefix = 'ContainerActions_'
    if (-not $actionId.StartsWith($actionPrefix, [StringComparison]::Ordinal)) {
        throw "The action button did not use the container action prefix: $actionId"
    }
    $expectedRowId = 'ContainerRow_' + $actionId.Substring($actionPrefix.Length)
    $walker = if (-not $GetParent) {
        [System.Windows.Automation.TreeWalker]::ControlViewWalker
    }
    $candidate = $Action
    for ($depth = 0; $depth -lt 32 -and $candidate; $depth++) {
        $candidateId = [string] $candidate.Current.AutomationId
        $candidateClass = [string] $candidate.Current.ClassName
        if ($candidateId -ceq $expectedRowId -and $candidateClass -ceq 'ListViewItem') {
            return $candidate
        }
        $candidate = if ($GetParent) {
            & $GetParent $candidate
        }
        else {
            $walker.GetParent($candidate)
        }
    }
    throw "The container action $actionId did not resolve its own ListViewItem $expectedRowId."
}

# Each health word shows as an icon and a localized word, and the row's name carries it once. A row whose status text
# has no health word shows nothing. The filter leaves one row, so that its cells exist on the screen.
function Assert-ContainerHealthRows {
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $healthRows = @(
        @{ Name = 'smoke-web-healthy'; Id = ('5' * 64); WordKey = 'ContainersHealthHealthy' },
        @{ Name = 'smoke-web-unhealthy'; Id = ('6' * 64); WordKey = 'ContainersHealthUnhealthy' },
        @{ Name = 'smoke-web-starting'; Id = ('7' * 64); WordKey = 'ContainersHealthStarting' },
        @{ Name = 'smoke-web-unreported'; Id = ('8' * 64); WordKey = $null },
        @{ Name = 'smoke-web-stopped'; Id = ('9' * 64); WordKey = $null }
    )
    foreach ($healthRow in $healthRows) {
        $rowName = [string] $healthRow.Name
        Set-UiValue 'ContainerFilter' $rowName "the container filter for $rowName"
        $stateCellId = 'ContainerStateCell_' + $healthRow.Id
        $null = Wait-InViewport { By-Id $stateCellId } "the state cell of $rowName" -PreserveFocus
        $healthCellId = 'ContainerHealthCell_' + $healthRow.Id
        if ($null -eq $healthRow.WordKey) {
            if (By-Id $healthCellId) {
                throw "The row $rowName shows a health word, but its status text has none."
            }
            continue
        }
        $word = Get-ExpectedUiText (Get-ResourceValue $healthRow.WordKey)
        $expectedName = (Get-ExpectedUiText (Get-ResourceValue 'ContainersHealthName')) -f $word
        $healthCell = Wait-InViewport { By-Id $healthCellId } "the health word of $rowName" -PreserveFocus
        if ($healthCell.Current.Name -cne $expectedName) {
            throw "The health of $rowName is named '$($healthCell.Current.Name)' instead of '$expectedName'."
        }
        $shownWords = @($healthCell.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object { $_.Current.Name -ceq $word })
        if ($shownWords.Count -ne 1) {
            throw "The health of $rowName shows its word $($shownWords.Count) times instead of once."
        }
        Assert-VisibleBounds $healthCell $window.Current.BoundingRectangle "the health word of $rowName"
    }
    Set-UiValue 'ContainerFilter' '' 'the cleared container filter'
}

# The actions button of a row that the list kept, scrolled to. The health containers make the list longer than the window at
# large text, and the page leaves the list where the last change put it, so the rows that stay can all be out of view. By-IdPrefix
# sees only a row that is in view, and a row that is out of view is still in the list. A person scrolls to a row, and so does
# the harness.
function Get-KeptContainerActions {
    $list = Wait-ForUi { By-Id 'ContainerInventory' } 'the container list after the refresh'
    Wait-InViewport { Find-DescendantByIdPrefix $list 'ContainerActions_' -IncludeOffscreen } `
        'the actions button of a container that the refresh kept, scrolled to' -PreserveFocus
}

function Assert-ContainerActions {
    Set-DialogAppearance 'Dark'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake container-actions session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    Assert-SessionStatusName ((Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f 'UI smoke')
    $null = Wait-ForUi { -not (By-Id 'PrimaryButton') } `
        'connection confirmation to finish closing'
    Start-Sleep -Milliseconds 250

    Assert-ContainerHealthRows
    Assert-Calls 2 $trace
    Write-Host "PASS: three rows show Healthy, Unhealthy and Starting as an icon and a word, and two rows show nothing; $trace"

    foreach ($action in 'Stop', 'Delete') {
        $containerActions = Wait-ForUi { By-IdPrefix 'ContainerActions_' } `
            'the synthetic container row actions button'
        $null = Resolve-ContainerActionRow $containerActions
        Invoke-Button 'ContainerActions_' -Prefix
        $actionId = "Container${action}Action_"
        $actionButton = Wait-ForUi { By-IdPrefix $actionId } "enabled container $action action"
        if (-not $actionButton.Current.IsEnabled) {
            throw "Container $action action was disabled: $($actionButton.Current.HelpText)"
        }
        # The flyout item lives in a popup that the pseudo-locale layout can extend past the owner window.
        Invoke-Button $actionId -Prefix -Popup
        $confirmationField = Wait-ForUi { By-Id 'ConsentFieldValue0' } `
            "specific synthetic container $action confirmation"
        Start-Sleep -Milliseconds 250
        Assert-FocusedId 'CloseButton' "Cancel is the default container $action action"
        if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke-web' -or
            (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'aaaaaaaaaaaa' -or
            (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'UI smoke') {
            throw "The container $action confirmation did not name the exact target and session."
        }
        if ($action -eq 'Delete') {
            $expectedRunning = Get-ExpectedUiText (
                Get-ResourceValue 'ContainersDeleteStateRunning')
            if ((Read-ElementText (By-Id 'ConsentFieldValue3')) -cne $expectedRunning) {
                throw 'The container Delete confirmation did not report the running state.'
            }
            foreach ($optionId in 'ContainerDeleteForce', 'ContainerDeleteVolumes') {
                $option = Wait-ForUi { By-Id $optionId } "$optionId option"
                if ($option.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).
                        Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off) {
                    throw "$optionId was not off by default."
                }
            }
            Save-HoverTooltipScreenshot 'container-delete-confirm-dark' `
                $confirmationField.Current.BoundingRectangle
        }
        Assert-ConsentReadable "Container $action consent" 'smoke-web'
        Invoke-Button 'CloseButton'
        $null = Wait-ForUi { -not (By-Id 'ConsentFieldValue0') } `
            "container $action confirmation to close after Cancel"
        Assert-Calls 2 $trace
    }
    Write-Host "PASS: Stop and Delete dialogs canceled with zero container mutations; $trace"

    $script:phase = 'container Delete with a failed refresh'
    Invoke-Button 'ContainerActions_' -Prefix
    Invoke-Button 'ContainerDeleteAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'the confirmed container Delete dialog'
    Invoke-Button 'PrimaryButton'
    $failedRefreshTrace = "$trace,gate:ContainerCreateStartStopDelete,info,container-rm,gate:Inventory,info,containers-fail"
    $deletedTrace = "$failedRefreshTrace,gate:Inventory,info,containers,images"
    Assert-FooterReportsFailedRefresh 'container Delete'
    if (By-Id 'ContainersStaleSnapshotWarning') {
        throw 'The stale list notice repeats what the container Delete result already says.'
    }
    Assert-FailedRefreshRecovery 'ContainersOutcome' 'ContainersDeleteSucceeded' '' 'container Delete' `
        'container-delete-refresh-failed-dark' $failedRefreshTrace $deletedTrace 3 5 `
        -Framing (New-OutcomeFramingWithoutButtons)
    # Only the deleted container leaves. The health containers stay, as the other containers of a real list do.
    if (By-Id ('ContainerActions_' + ('a' * 64))) { throw 'The deleted container is still listed after the refresh.' }
    $null = Get-KeptContainerActions
}
