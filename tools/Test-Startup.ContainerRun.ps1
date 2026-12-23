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
            (Get-ResourceValue 'ContainerRunCommandImageDefault'),
            (Get-ResourceValue 'ContainerRunNetworkBridged'),
            $port,
            (Get-ResourceValue 'ContainerRunConsentExplanation'))) {
        $null = Wait-ForUi { Visible-Name $text } "review text '$text'"
    }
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

function Assert-ContainerRunOutcome($Scenario) {
    $text = Wait-ForUi { Get-ContainerRunDialogText } "the $($Scenario.Name) outcome dialog"
    Set-OutcomeSeen
    foreach ($key in $Scenario.Texts) {
        if (-not $text.Contains((Get-ResourceValue $key))) { throw "The $($Scenario.Name) outcome lacked $key." }
    }
    $idPattern = [regex]::Escape(((Get-ResourceValue 'ContainerRunOutcomeContainerId') -split '\{0\}')[0]) + '[0-9a-f]{64}'
    if ([bool] ($text -match $idPattern) -ne [bool] $Scenario.Id) {
        throw "The $($Scenario.Name) outcome container ID presence was wrong."
    }
    if ($Scenario.Id) { Assert-OutcomeIdDrawn 'ContainerRunOutcome' '[0-9a-f]{64}' "$($Scenario.Name) run" }
    $hasLink = $text.Contains((Get-ResourceValue 'ContainerRunResultOpenInBrowser'))
    if ($hasLink -ne [bool] $Scenario.Link) { throw "The $($Scenario.Name) outcome link presence was $hasLink." }
    foreach ($forbidden in 'Delete', 'Retry', 'Run again') {
        if ($text.Contains($forbidden)) { throw "The $($Scenario.Name) outcome offered $forbidden." }
    }
    if ($Scenario.ContainsKey('RefreshFails')) { Assert-ContainerRunRefreshRecovery $Scenario }
    elseif (By-Id 'ContainerRunOutcomeRefresh') { throw "The $($Scenario.Name) outcome asked for a refresh that already worked." }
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
    Assert-RunningOwnedSessionFlyout 'Run journey owned session' 'Connected · PodWin session'
    Close-SessionFlyout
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
        @{ Name = 'quick exit'; Image = "${prefix}run-quick-exit:fixture"; Id = $true; Link = $false
           Texts = 'ContainerRunOutcomeExitedQuicklyTitle' },
        @{ Name = 'name conflict'; Image = "${prefix}run-name-conflict:fixture"; Id = $false; Link = $false
           Texts = 'ContainerRunOutcomeCreateFailedTitle', 'ContainerRunOutcomeCreateNameConflictMessage' },
        @{ Name = 'port conflict'; Image = "${prefix}run-port-conflict:fixture"; Id = $true; Link = $false
           Texts = 'ContainerRunOutcomeCreatedStartFailedTitle', 'ContainerRunOutcomeCreatedStartFailedMessage' },
        @{ Name = 'session lost'; Image = "${prefix}run-session-lost:fixture"; Id = $true; Link = $false
           Texts = 'ContainerRunOutcomeUnknownTitle', 'ContainerRunOutcomeUnknownMessage' },
        @{ Name = 'list images failure'; Image = "${prefix}run-list-failure:fixture"; Id = $false; Link = $false
           Texts = 'ContainerRunOutcomeRefusedTitle', 'ContainerRunOutcomeRefusedUnclassifiedMessage' },
        @{ Name = 'image changed'; Image = "${prefix}run-image-changed:fixture"; Id = $false; Link = $false
           Texts = 'ContainerRunOutcomeImageChangedTitle', 'ContainerRunOutcomeImageChangedMessage' },
        @{ Name = 'failed refresh'; Image = "${prefix}run-refresh-failed:fixture"; Id = $true; Link = $false; RefreshFails = $true
           Texts = 'ContainerRunOutcomeRunningTitle', 'ContainerRunOutcomeRunningMessage', 'OutcomeRefreshNeeded' }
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
}
