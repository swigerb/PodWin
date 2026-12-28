function Assert-PseudoLocaleContainerDetails {
    (Wait-ForUi { By-Id 'NavigateContainers' } 'pseudo Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'pseudo fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    Invoke-Button 'ContainerDetails_' -Prefix
    $trace += ',gate:Inspect,info,inspect'
    Assert-Calls 2 $trace
    $overviewHeadings = [ordered]@{
        ContainerDetailsRuntimeImageCard = 'ContainerDetailsRuntimeImageHeading.Text'
        ContainerDetailsNetworkingMountsCard = 'ContainerDetailsNetworkingMountsHeading.Text'
    }
    foreach ($cardId in $overviewHeadings.Keys) {
        $card = Wait-InViewport { By-Id $cardId } "pseudo $cardId"
        $expected = Get-PseudoText (Get-ResourceValue $overviewHeadings[$cardId])
        $heading = Find-DescendantByExactName $card $expected
        if (-not $heading) {
            throw "$cardId did not render the pseudo-localized heading '$expected'."
        }
        Assert-TextElementFits $heading "pseudo $cardId heading"
        Assert-VisibleBounds $card $window.Current.BoundingRectangle "pseudo $cardId"
    }
    Assert-ContainerOverviewAlignment
    Save-DetailsScreenshot 'pseudo-details-overview'

    Select-DialogTab 'ContainerDetailsInspectTab'
    $inspectCards = [ordered]@{
        ContainerDetailsEnvironmentVariablesCard =
            'ContainerDetailsEnvironmentVariablesHeading.Text'
        ContainerDetailsRawInspectJsonCard =
            'ContainerDetailsRawInspectJsonHeading.Text'
    }
    foreach ($cardId in $inspectCards.Keys) {
        $card = Wait-InViewport { By-Id $cardId } "pseudo $cardId"
        $expected = Get-PseudoText (Get-ResourceValue $inspectCards[$cardId])
        $heading = Find-DescendantByExactName $card $expected
        if (-not $heading) {
            throw "$cardId did not render the pseudo-localized heading '$expected'."
        }
        Assert-TextElementFits $heading "pseudo $cardId heading"
        foreach ($actionId in $(if (
            $cardId -eq 'ContainerDetailsEnvironmentVariablesCard') {
            @('ContainerDetailsReveal', 'ContainerDetailsCopyAll',
                'ContainerDetailsCopyVariable')
        } else { @('ContainerDetailsCopyJson') })) {
            $action = Wait-InViewport { By-Id $actionId } "pseudo $actionId"
            Assert-VisibleBounds $action $window.Current.BoundingRectangle "pseudo $actionId"
        }
        if ($cardId -eq 'ContainerDetailsEnvironmentVariablesCard') {
            $revealLabel = Wait-InViewport {
                By-Id 'ContainerDetailsRevealLabel'
            } 'pseudo Reveal environment values label'
            Assert-TextElementFits $revealLabel 'pseudo Reveal environment values label'
            Assert-NativeSmokeTextElementFits $revealLabel 'pseudo Reveal environment values label'
            Assert-VisibleBounds $revealLabel $card.Current.BoundingRectangle `
                'pseudo Reveal environment values label'
            $labelRect = $revealLabel.Current.BoundingRectangle
            $cardRect = $card.Current.BoundingRectangle
            Write-Host ('MEASURED: Pseudo Container details Reveal label bounds={0}; environment card bounds={1}.' -f
                $labelRect, $cardRect)
            Save-DetailsScreenshot 'pseudo-details-inspect-environment'
        }
        Assert-VisibleBounds $card $window.Current.BoundingRectangle "pseudo $cardId"
    }
    $copyJsonCard = Wait-InViewport { By-Id 'ContainerDetailsRawInspectJsonCard' } 'pseudo raw inspect JSON card'
    $copyJsonLabel = Wait-InViewport {
        By-Id 'ContainerDetailsCopyJsonLabel'
    } 'pseudo Copy JSON label'
    Assert-NativeSmokeTextElementFits $copyJsonLabel 'pseudo Copy JSON label'
    $copyJsonMeasurement = Get-UiDiagnosticValue { $copyJsonLabel.Current.ItemStatus }
    Write-Host "MEASURED: Pseudo Container details Copy JSON label $copyJsonMeasurement"
    Assert-VisibleBounds $copyJsonLabel $copyJsonCard.Current.BoundingRectangle `
        'pseudo Copy JSON label'
    Assert-Calls 2 $trace
    Save-DetailsScreenshot 'pseudo-details-inspect'
    try {
        Select-DialogTab 'ContainerDetailsLogsTab'
        $tabResources = [ordered]@{
            ContainerDetailsOverviewTab =
                'ContainerDetailsOverviewTab.AutomationProperties.Name'
            ContainerDetailsInspectTab =
                'ContainerDetailsInspectTab.AutomationProperties.Name'
            ContainerDetailsLogsTab =
                'ContainerDetailsLogsTab.AutomationProperties.Name'
        }
        foreach ($tabId in $tabResources.Keys) {
            $tab = Wait-InViewport { By-Id $tabId } "pseudo-locale $tabId"
            $expected = Get-ExpectedUiText (Get-ResourceValue $tabResources[$tabId])
            if ($tab.Current.Name -cne $expected) {
                throw "$tabId name '$($tab.Current.Name)' did not equal '$expected'."
            }
        }
        $controlResources = [ordered]@{
            ContainerLogsFollowPrompt =
                'ContainerLogsFollowPrompt.AutomationProperties.Name'
            ContainerLogsSearch = 'ContainerLogsSearch.AutomationProperties.Name'
            ContainerLogsOptions = 'ContainerLogsOptions.AutomationProperties.Name'
            ContainerLogsCopy = 'ContainerLogsCopy.AutomationProperties.Name'
            ContainerLogsSave = 'ContainerLogsSave.AutomationProperties.Name'
        }
        foreach ($controlId in $controlResources.Keys) {
            $control = Wait-InViewport { By-Id $controlId } `
                "pseudo-locale $controlId control"
            $expected = Get-ExpectedUiText (Get-ResourceValue $controlResources[$controlId])
            if ($control.Current.Name -cne $expected) {
                throw "$controlId name '$($control.Current.Name)' did not equal '$expected'."
            }
        }
        $options = Wait-InViewport { By-Id 'ContainerLogsOptions' } `
            'pseudo-locale Logs options'
        $options.GetCurrentPattern(
            [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $dialogRoot = (Get-DialogParts).Root
        foreach ($textResource in @(
            'ContainerDetailsLogsTab.Text',
            'ContainerLogsIdlePromptText.Text',
            'ContainerLogsReadOptionsNextFollowNote.Text',
            'ContainerLogsExportHeading.Text',
            'ContainerLogsSecretsWarning.Text',
            'ContainerLogsCopyLabel.Text',
            'ContainerLogsSaveLabel.Text')) {
            $expectedText = Get-ExpectedUiText (Get-ResourceValue $textResource)
            $textElement = Wait-InViewport {
                Find-DescendantByExactName $dialogRoot $expectedText
            } "pseudo-locale Logs text $textResource"
            Assert-TextElementFits $textElement "pseudo-locale Logs $textResource"
            Assert-VisibleBounds $textElement $window.Current.BoundingRectangle `
                "pseudo-locale Logs $textResource"
        }
        Save-DetailsScreenshot 'container-logs-ploc'
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cPseudoLocaleLogsFailed")
        throw
    }
    Assert-Calls 2 $trace
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'pseudo details close'
    Write-Host 'PASS: pseudo-localized Container details Overview, Inspect, and Logs render aligned, wrapped, and inside the 900x640 dialog with zero extra dispatch.'
}

function Assert-ContainerStart {
    Set-DialogAppearance 'Dark'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake container-start session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'PrimaryButton') } `
        'connection confirmation to finish closing'
    Start-Sleep -Milliseconds 250
    $trace = $connectedTrace
    Assert-Calls 2 $trace

    Invoke-Button 'ContainerDetails_' -Prefix
    Invoke-Button 'ContainerDetailsActions'
    $detailsStart = Wait-ForUi { By-Id 'ContainerDetailsStart' } 'enabled details Start action'
    if (-not $detailsStart.Current.IsEnabled) {
        throw "Container details Start was disabled: $($detailsStart.Current.HelpText)"
    }
    Invoke-Button 'ContainerDetailsHeaderClose'
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } `
        'container-start details to close'
    $trace += ',gate:Inspect,info,inspect,details:closed'
    Assert-Calls 2 $trace

    Invoke-Button 'ContainerActions_' -Prefix
    $start = Wait-ForUi { By-IdPrefix 'ContainerStartAction_' } 'enabled row Start action'
    if (-not $start.Current.IsEnabled) {
        throw "Container row Start was disabled: $($start.Current.HelpText)"
    }
    Invoke-Button 'ContainerStartAction_' -Prefix
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } `
        'specific synthetic container Start confirmation'
    Start-Sleep -Milliseconds 250
    Assert-FocusedId 'CloseButton' 'Cancel is the default container Start action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke-web' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'aaaaaaaaaaaa' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'UI smoke') {
        throw 'The container Start confirmation did not name the exact target and session.'
    }
    Invoke-Button 'PrimaryButton'
    $containerStartId = [string]::new([char] 'a', 64)
    $expectedStartStatus = Get-OutcomeText 'ContainersStartSucceeded'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $observedStartSucceeded = $false
    $lastStateDiagnostic = '<unset>'
    $lastStatusDiagnostic = '<unset>'
    do {
        try {
            $row = By-Id "ContainerItem_$containerStartId"
            $state = if ($row) {
                Find-DescendantByIdPrefix $row "ContainerStateCell_$containerStartId"
            } else {
                By-Id "ContainerStateCell_$containerStartId"
            }
            $status = By-Id 'ContainersOutcome'
            $stateDiagnostic = if ($state) {
                "$($state.Current.AutomationId)=$($state.Current.Name)"
            } else { '<missing>' }
            $statusDiagnostic = if (Test-ElementText $status $expectedStartStatus) { $expectedStartStatus }
                elseif ($status) { '<another result>' } else { '<missing>' }
            if ($stateDiagnostic -cne $lastStateDiagnostic) {
                Write-Host "DIAG: Container Start state changed: $stateDiagnostic"
                $lastStateDiagnostic = $stateDiagnostic
            }
            if ($statusDiagnostic -cne $lastStatusDiagnostic) {
                Write-Host "DIAG: ContainersOutcome changed: $statusDiagnostic"
                $lastStatusDiagnostic = $statusDiagnostic
            }
            if ($state -and $state.Current.Name -ceq 'Running' -and $status -and
                $statusDiagnostic -ceq $expectedStartStatus) {
                $observedStartSucceeded = $true
                break
            }
        }
        catch { }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    if (-not $observedStartSucceeded) {
        $stateNames = @($window.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) |
                Where-Object {
                    ([string] $_.Current.AutomationId).StartsWith(
                        'ContainerStateCell_', [StringComparison]::Ordinal)
                } |
                ForEach-Object { "$($_.Current.AutomationId)=$($_.Current.Name)" })
        Write-Host "DIAG: Container Start timeout. State cells: $($stateNames -join ', '). Result: $lastStatusDiagnostic"
        throw "Timed out waiting for the Start success outcome. State cells: $($stateNames -join ', '). Result: $lastStatusDiagnostic"
    }
    Assert-OperationOutcome 'ContainersOutcome' 'Success' $expectedStartStatus (Get-OutcomeText 'OutcomeRefreshed') 'container Start'
    $trace += ',gate:ContainerCreateStartStopDelete,info,container-start,gate:Inventory,info,containers,images'
    Assert-Calls 4 $trace
    Save-DetailsScreenshot 'container-start-result-dark'
    Write-Host "PASS: row and details offered Start; one exact Start produced an observed Running refresh with no Restart; $trace"
}


# What the place of a health word says about its icon. The inset is how far the word starts after the other values, in DIP. The
# icon is text in the icon font, in a column of its own, and the app leaves a gap of 8 DIP behind it (PodWinPropertyGlyphMargin),
# so the width of the icon that a person sees is the inset less that gap. It grows with the text size, as the word does: at 200%
# text it is 32 DIP wide, and an icon that kept its 16 DIP would stand as a tiny icon beside a large word. A state without an icon
# has no column, so its word lines up with the other values. The result is what is wrong, or nothing.
function Get-HealthIconProblem([double] $InsetDip, [bool] $HasIcon, [double] $TextScale) {
    $gapDip = 8
    if (-not $HasIcon) {
        if ([Math]::Abs($InsetDip) -gt 1) { return 'it has no icon, so its word has to line up with them.' }
        return
    }
    $iconDip = $InsetDip - $gapDip
    # Text below 100% asks no more than 100% does. Math.Max would round a scale like 1.5 to a whole number here.
    $scale = if ($TextScale -gt 1) { $TextScale } else { 1.0 }
    $smallestDip = 12 * $scale
    if ($iconDip -lt $smallestDip) {
        return ('its icon is {0:F1} DIP wide, and at this text size it has to be at least {1:F1} DIP wide to grow with the word.' -f $iconDip, $smallestDip)
    }
}

# One container for each health state. Overview names the state in a word. The failures in a row and the time of the last
# check appear only when the inspect data has a health result. What the health command printed is on no screen.
function Assert-ContainerHealthDetails([string] $Trace) {
    $language = Get-SmokeResourceLanguage
    $notReported = Get-ResourceValue 'ContainerDetailsNotReported' $language
    $redacted = Get-ResourceValue 'SensitiveValueRedacted' $language
    $inspectJsonName = Get-ExpectedUiText (Get-ResourceValue 'ContainerDetailsJson.AutomationProperties.Name' $language)
    # Read while the main window is the only thing on screen: the details dialogs that follow cover it.
    $nativeScale = Get-NativeScale
    $healthContainers = @(
        @{ Name = 'smoke-web-healthy'; Id = ('5' * 64); Word = 'ContainersHealthHealthy'; Failures = '0'; LastCheck = 'time'; HasOutput = $true; Icon = $true },
        @{ Name = 'smoke-web-unhealthy'; Id = ('6' * 64); Word = 'ContainersHealthUnhealthy'; Failures = '3'; LastCheck = 'time'; HasOutput = $true; Icon = $true },
        @{ Name = 'smoke-web-starting'; Id = ('7' * 64); Word = 'ContainersHealthStarting'; Failures = '0'; LastCheck = 'none'; HasOutput = $false; Icon = $true },
        @{ Name = 'smoke-web-unreported'; Id = ('8' * 64); Word = 'ContainerDetailsNotReported'; Failures = $null; LastCheck = $null; HasOutput = $false; Icon = $false },
        @{ Name = 'smoke-web-stopped'; Id = ('9' * 64); Word = 'ContainerDetailsHealthNotRunning'; Failures = '0'; LastCheck = 'time'; HasOutput = $true; Icon = $false; ExitCode = '0' }
    )
    foreach ($healthContainer in $healthContainers) {
        $containerName = [string] $healthContainer.Name
        Set-UiValue 'ContainerFilter' $containerName "the container filter for $containerName"
        Invoke-Button ('ContainerDetails_' + $healthContainer.Id)
        $Trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $Trace
        $expectedWord = Get-ResourceValue $healthContainer.Word $language
        $healthValue = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_Health' } "the health value of $containerName"
        $healthText = Read-ElementText $healthValue
        if ($healthText -cne $expectedWord) {
            throw "The health of $containerName reads '$healthText' instead of '$expectedWord'."
        }
        # The word and its icon stay inside the dialog, in every language and at every text size.
        $healthCard = Get-DialogCardRect (Get-DialogParts)
        Assert-VisibleBounds $healthValue $healthCard.Rect "the health value of $containerName in the details dialog"
        # A word is never broken in the middle: the text has no more lines than it has words. A value that doesn't expose its
        # lines is skipped, because its bounds were checked above.
        $healthPattern = $null
        if ($healthValue.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $healthPattern)) {
            $healthLines = @($healthPattern.DocumentRange.GetBoundingRectangles() | Where-Object { -not $_.IsEmpty } |
                ForEach-Object { [Math]::Round($_.Top) } | Sort-Object -Unique).Count
            $healthWords = @($expectedWord -split '\s+' | Where-Object { $_ }).Count
            if ($healthLines -gt $healthWords) {
                throw "The health of $containerName ('$healthText') takes $healthLines lines for $healthWords word(s), so a word is broken in the middle."
            }
        }
        Save-DetailsScreenshot "details-health-$($healthContainer.Name)"
        # The icon has a column of its own. A state with an icon starts its word after the icon, and a state without one lines up
        # with the other values. Both values are read again in view, because bringing the state into view can move the health.
        $stateValue = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_State' } "the state value of $containerName"
        $healthValue = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_Health' } "the health value of $containerName, beside the state" -PreserveFocus
        $stateRect = $stateValue.Current.BoundingRectangle
        $healthRect = $healthValue.Current.BoundingRectangle
        if ($stateRect.IsEmpty -or $healthRect.IsEmpty) {
            throw "The state and the health of $containerName can't be measured together: the state is $stateRect and the health is $healthRect."
        }
        $insetDip = ($healthRect.Left - $stateRect.Left) / $nativeScale.Rasterization
        $iconProblem = Get-HealthIconProblem $insetDip ([bool] $healthContainer.Icon) $nativeScale.Text
        if ($iconProblem) {
            throw ('The health word of {0} starts {1:F1} DIP after the other values, but {2}' -f $containerName, $insetDip, $iconProblem)
        }
        if ($null -eq $healthContainer.Failures) {
            if ((By-Id 'ContainerDetailsRuntimeImageValue_HealthFailures') -or
                (By-Id 'ContainerDetailsRuntimeImageValue_HealthLastCheck')) {
                throw "The details of $containerName show failures or a last check, but its inspect data has no health result."
            }
        }
        else {
            $failuresValue = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_HealthFailures' } "the failures in a row of $containerName"
            $failuresText = Read-ElementText $failuresValue
            if ($failuresText -cne $healthContainer.Failures) {
                throw "The failures in a row of $containerName read '$failuresText' instead of '$($healthContainer.Failures)'."
            }
            $lastCheckValue = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_HealthLastCheck' } "the last health check of $containerName"
            $lastCheckText = Read-ElementText $lastCheckValue
            if ($healthContainer.LastCheck -ceq 'time') {
                if ($lastCheckText -ceq $notReported -or $lastCheckText -match '^\d{4}-\d{2}-\d{2}T') {
                    throw "The last health check of $containerName reads '$lastCheckText' instead of a local time."
                }
            }
            elseif ($lastCheckText -cne $notReported) {
                throw "The last health check of $containerName reads '$lastCheckText' instead of '$notReported'."
            }
        }
        # Only a container that has exited has an exit code. The row stands right above the user, so the user in view proves that a
        # missing row is not only out of sight.
        $null = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_User' } "the user of $containerName"
        if ($healthContainer.ContainsKey('ExitCode')) {
            $exitCodeValue = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageValue_ExitCode' } "the exit code of $containerName"
            $exitCodeText = Read-ElementText $exitCodeValue
            if ($exitCodeText -cne $healthContainer.ExitCode) {
                throw "The exit code of $containerName reads '$exitCodeText' instead of '$($healthContainer.ExitCode)'."
            }
        }
        elseif (By-Id 'ContainerDetailsRuntimeImageValue_ExitCode') {
            throw "The details of $containerName show an exit code, but the container runs."
        }
        Select-DialogTab 'ContainerDetailsInspectTab'
        $healthJson = Wait-ForUi { By-Name $inspectJsonName } "the inspect JSON of $containerName"
        $healthJsonText = Read-ElementText $healthJson
        if ($healthJsonText.Contains('synthetic-health-output-secret')) {
            throw "The inspect JSON of $containerName shows what its health command printed."
        }
        if ($healthContainer.HasOutput -and -not $healthJsonText.Contains('"Output": "' + $redacted + '"')) {
            throw "The inspect JSON of $containerName does not hide the health command output behind '$redacted'."
        }
        Invoke-Button 'CloseButton' -DialogFooter
        $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } "the details of $containerName to close"
        $Trace += ',details:closed'
        Assert-Calls 2 $Trace
    }
    Set-UiValue 'ContainerFilter' '' 'the cleared container filter'
    Write-Host "PASS: Overview shows Healthy, Unhealthy, Starting, Not reported and Not running with their failures and last check, an exit code only for the stopped container, and no health output; $Trace"
}

# The health states of Details in the language of the run (-Language), where the words are longer than in English: each
# one, with its icon, has to fit the state column. The rest of Details is checked in English by Assert-ContainerDetails.
function Assert-ContainerDetailsInLanguage {
    (Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    Assert-ContainerHealthDetails $trace
    Write-Host "PASS: the health states of Details in $(Get-SmokeResourceLanguage) fit the state column; $(Get-UiDiagnosticItemStatus)"
}

function Get-LogToggleState($Toggle) {
    [string] $Toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
}

# The toggle pattern is what assistive technology uses; it raises no Click, so this proves the Checked and Unchecked path.
function Switch-LogToggle([string] $Id, [string] $Description) {
    $toggle = Wait-InViewport { By-Id $Id } $Description
    $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
}

function Wait-LogOutput([string] $Description, [scriptblock] $Predicate) {
    $outputName = 'Container log output with standard output and standard error labels'
    Wait-ForUi {
        $output = By-Name $outputName
        if ($output -and (& $Predicate (Read-ElementText $output))) { $output }
    } $Description
}

function Wait-LogMatchCount([string] $Expected, [string] $Description) {
    Wait-ForUi {
        $count = By-Name 'Log search match count'
        if ($count -and (Read-ElementText $count) -ceq $Expected) { $count }
    } $Description
}

# The count sits beside the search box. A box that the dialog has to scroll to is in view only after the scroll has settled, so
# the wait is for the count to be on screen, not for one look at it.
function Wait-LogMatchCountOnScreen([string] $Expected, [string] $Description) {
    Wait-ForUi {
        $count = By-Name 'Log search match count'
        if ($count -and (Read-ElementText $count) -ceq $Expected -and -not $count.Current.IsOffscreen) { $count }
    } $Description
}

# The filter changes only the view. The caller proves that it dispatched nothing to the fake runtime.
function Assert-LogStreamFilters([string] $Opening) {
    $stdoutToggle = Wait-InViewport { By-Id 'ContainerLogsStdoutToggle' } "stdout stream toggle ($Opening)"
    $stderrToggle = Wait-InViewport { By-Id 'ContainerLogsStderrToggle' } "stderr stream toggle ($Opening)"
    if ($stdoutToggle.Current.Name -cne 'Show stdout lines' -or $stderrToggle.Current.Name -cne 'Show stderr lines') {
        throw "The stream toggles were named '$($stdoutToggle.Current.Name)' and '$($stderrToggle.Current.Name)'."
    }
    if ((Get-LogToggleState $stdoutToggle) -cne 'On' -or (Get-LogToggleState $stderrToggle) -cne 'On') {
        throw 'Both stream toggles must start on.'
    }
    $copy = Wait-InViewport { By-Id 'ContainerLogsCopy' } "unfiltered Copy action ($Opening)"
    if ($copy.Current.Name -cne 'Copy displayed logs') { throw "Unfiltered Copy was named '$($copy.Current.Name)'." }

    Switch-LogToggle 'ContainerLogsStdoutToggle' "stdout stream toggle to hide stdout ($Opening)"
    $null = Wait-LogOutput "only stderr after hiding stdout ($Opening)" {
        param($text) $text.Contains('[stderr] smoke-web diagnostic: needle') -and -not $text.Contains('[stdout]')
    }
    $null = Wait-LogMatchCount '1 match' "one search match after hiding stdout ($Opening)"
    $null = Wait-ForUi {
        $element = By-Id 'ContainerLogsCopy'
        if ($element -and $element.Current.Name -ceq 'Copy filtered logs') { $element }
    } "the Copy filtered action name ($Opening)"
    $null = Wait-ForUi { By-Name 'Copy filtered' } "the visible Copy filtered label ($Opening)"
    $null = Wait-ForUi {
        $element = By-Id 'ContainerLogsSave'
        if ($element -and $element.Current.Name -ceq 'Save filtered logs to a file') { $element }
    } "the Save filtered action name ($Opening)"
    $null = Wait-ForUi { By-Name 'Save filtered' } "the visible Save filtered label ($Opening)"
    Save-DetailsScreenshot "details-logs-filtered-$Opening"

    # Turning the last stream off is refused, and the toggle goes back to on.
    Switch-LogToggle 'ContainerLogsStderrToggle' "stderr stream toggle, the last one on ($Opening)"
    $null = Wait-ForUi {
        $element = By-Id 'ContainerLogsStderrToggle'
        $element -and (Get-LogToggleState $element) -ceq 'On'
    } "the last stream toggle staying on ($Opening)"
    $null = Wait-LogOutput "the stderr line still shown after the refused toggle ($Opening)" {
        param($text) $text.Contains('[stderr] smoke-web diagnostic: needle') -and -not $text.Contains('[stdout]')
    }

    Switch-LogToggle 'ContainerLogsStdoutToggle' "stdout stream toggle to show stdout again ($Opening)"
    Switch-LogToggle 'ContainerLogsStderrToggle' "stderr stream toggle to hide stderr ($Opening)"
    $null = Wait-LogOutput "only stdout after hiding stderr ($Opening)" {
        param($text) $text.Contains('[stdout] smoke-web ready: needle') -and -not $text.Contains('[stderr]')
    }
    $null = Wait-LogMatchCount '1 match' "one search match after hiding stderr ($Opening)"

    Switch-LogToggle 'ContainerLogsStderrToggle' "stderr stream toggle to show both streams ($Opening)"
    $null = Wait-LogOutput "both streams after turning stderr on ($Opening)" {
        param($text) $text.Contains('[stdout] smoke-web ready: needle') -and $text.Contains('[stderr] smoke-web diagnostic: needle')
    }
    $null = Wait-LogMatchCount '2 matches' "two search matches with both streams ($Opening)"
    $null = Wait-ForUi {
        $element = By-Id 'ContainerLogsCopy'
        if ($element -and $element.Current.Name -ceq 'Copy displayed logs') { $element }
    } "the unfiltered Copy action name again ($Opening)"
    Write-Host "PASS: stdout and stderr toggles filtered the view, kept one stream on, named Copy and Save filtered, and changed nothing else ($Opening)."
}

# The rows of the Runtime and image card come from an ItemsRepeater, which holds only the rows near the part of the Overview that
# shows, and UI Automation does not see the rows that it does not hold. After the published ports the dialog shows a part far from
# the first rows, and the Created row stayed out of the tree for the whole wait (hosted run of 4507de07 at 200% text with High
# Contrast, second opening). A person scrolls up to read it, so this lookup does the same when the row is missing: it asks the
# Overview to go to its top and answers nothing, and the wait that called it looks again until the row is on screen and has
# settled. A row that the card holds is returned as it is, and the Overview is not moved.
function Find-RuntimeImageRow([string] $Id) {
    $row = By-Id $Id
    if ($row) { return $row }
    try {
        $card = By-Id 'ContainerDetailsRuntimeImageCard'
        $viewer = if ($card) { Get-ScrollViewport $card }
        $scroll = $null
        if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
                $scroll.Current.VerticallyScrollable -and $scroll.Current.VerticalScrollPercent -gt 0) {
            Write-Host "NOTE: RuntimeImageRowNotHeld; Id=$Id; OverviewScrolledToTop"
            $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Assert-ContainerDetails {
    (Wait-ForUi { By-Id 'NavigateSettings' } 'Settings navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $picker = Wait-ForUi { By-Id 'SettingsAppearancePicker' } 'appearance picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Id 'SettingsAppearanceLight' } 'Light appearance').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.ItemStatus.Contains(';Theme=Light;')
    } 'Light theme'
    $containersItem = Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item after theme changes'
    $containersItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    foreach ($opening in 'initial', 'reset') {
        Invoke-Button 'ContainerDetails_' -Prefix
        $trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $trace
        $overview = Wait-ForUi { By-Name 'Structured container configuration' } 'synthetic structured overview'
        $overviewParts = Get-DialogParts
        $overviewCard = Get-DialogCardRect $overviewParts
        $overviewCardWidth = $overviewCard.Rect.Width / $overviewCard.Scale
        Write-Host ('MEASURED: Container details Overview dialog width={0:F1} DIP opening={1}.' -f
            $overviewCardWidth, $opening)
        $overviewValues = [ordered]@{
            ContainerDetailsRuntimeImageValue_Name = 'smoke-web'
            ContainerDetailsRuntimeImageValue_Id = 'smoke-contai'
            ContainerDetailsRuntimeImageValue_Image = 'example.invalid/podwin/smoke:fixture'
            ContainerDetailsRuntimeImageValue_State = 'Running'
            ContainerDetailsRuntimeImageValue_Health = (Get-ResourceValue 'ContainerDetailsHealthNoCheck')
            ContainerDetailsRuntimeImageValue_User = 'synthetic-user'
            ContainerDetailsRuntimeImageValue_WorkingDirectory = '/synthetic'
            ContainerDetailsNetworkingMountsValue_Ports = '5432/tcp, 80/tcp'
        }
        foreach ($valueId in $overviewValues.Keys) {
            $value = Wait-InViewport { By-Id $valueId } "$valueId structured overview value"
            if ((Read-ElementText $value) -cne $overviewValues[$valueId]) {
                throw "Incorrect synthetic overview value for $valueId."
            }
            # The runtime reports 0 for a container that still runs. The row would stand right above the user, which is in view.
            if ($valueId -ceq 'ContainerDetailsRuntimeImageValue_User' -and
                (By-Id 'ContainerDetailsRuntimeImageValue_ExitCode')) {
                throw 'The Overview of a running container shows an exit code.'
            }
        }
        $schemePicker = Wait-InViewport { By-Id 'PublishedPortSchemePicker' } 'published port scheme picker'
        try {
            $schemeText = Read-ElementText $schemePicker
        }
        catch {
            $selectionPattern = $null
            if ($schemePicker.TryGetCurrentPattern(
                    [System.Windows.Automation.SelectionPattern]::Pattern, [ref]$selectionPattern)) {
                $schemeText = @($selectionPattern.Current.GetSelection() |
                    ForEach-Object { $_.Current.Name }) -join ''
            }
            else {
                $expandPattern = $schemePicker.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $expandPattern.Expand()
                try {
                    $selectionPattern = $schemePicker.GetCurrentPattern(
                        [System.Windows.Automation.SelectionPattern]::Pattern)
                    $schemeText = @($selectionPattern.Current.GetSelection() |
                        ForEach-Object { $_.Current.Name }) -join ''
                }
                finally {
                    $expandPattern.Collapse()
                }
            }
        }
        if ($schemeText -cne 'HTTP') {
            throw 'Published ports did not default the browser URL scheme to http.'
        }
        $created = Wait-InViewport {
            Find-RuntimeImageRow 'ContainerDetailsRuntimeImageValue_Created'
        } 'localized Created value'
        if ((Read-ElementText $created).Contains('T00:00:00Z')) {
            throw 'Container created time was not localized.'
        }
        $rawCreated = $created.Current.HelpText
        if ([string]::IsNullOrWhiteSpace($rawCreated)) {
            $createdBounds = $created.Current.BoundingRectangle
            Set-PointerPosition `
                ([int]($createdBounds.Left + $createdBounds.Width / 2)) `
                ([int]($createdBounds.Top + $createdBounds.Height / 2))
            $tooltip = Wait-ForUiOptional {
                $candidate = Find-PodWinToolTip '2026-01-01T00:00:00Z'
                if ($candidate) { $candidate }
            } 5000
            if (-not $tooltip) {
                throw 'The Container Created value did not expose the raw ISO-8601 timestamp as its tooltip.'
            }
            $rawCreated = Get-PodWinToolTipText $tooltip
            $reset = Get-WindowPointerResetPoint $process.MainWindowHandle $window.Current.BoundingRectangle
            Set-PointerPosition $reset.X $reset.Y
        }
        Assert-RawIso8601Timestamp $rawCreated '2026-01-01T00:00:00Z'
        Assert-VisibleBounds $created $window.Current.BoundingRectangle 'structured overview'
        Assert-ContainerOverviewAlignment
        Save-DetailsScreenshot "details-overview-$opening"
        $overviewTimerStart = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "OverviewStart-$opening"
        if ($overviewTimerStart.Ticks -ne 0 -or $overviewTimerStart.Running) {
            Throw-LogTimerFailure "OverviewStart-$opening" 'TimerWasNotInitiallyIdle' 0 $overviewTimerStart.Ticks `
                'False' ([string] $overviewTimerStart.Running)
        }
        if ($opening -eq 'initial') { Start-Sleep -Seconds 10 }
        $overviewTimerEnd = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "OverviewEnd-$opening"
        if ($overviewTimerEnd.Ticks -ne $overviewTimerStart.Ticks -or $overviewTimerEnd.Running) {
            Throw-LogTimerFailure "OverviewEnd-$opening" 'TimerTickedOrStayedRunning' `
                $overviewTimerStart.Ticks $overviewTimerEnd.Ticks 'False' ([string] $overviewTimerEnd.Running)
        }
        Write-Host "MEASURED: LogTimer phase=Overview opening=$opening ticks=$($overviewTimerStart.Ticks)->$($overviewTimerEnd.Ticks); running=$($overviewTimerEnd.Running)"
        Invoke-Button 'ContainerDetailsCopyId'
        $expectedOverviewCopy = Get-ExpectedUiText (Get-ResourceValue 'ContainerDetailsCopiedId')
        $null = Wait-ForUi {
            $overviewCopyStatus = By-Id 'ContainerDetailsOverviewActionStatus'
            if ($overviewCopyStatus -and $overviewCopyStatus.Current.Name -ceq $expectedOverviewCopy) { $overviewCopyStatus }
        } 'Overview container ID copy confirmation'
        $trace += ',copy:container-id'
        Assert-Calls 2 $trace
        Invoke-Button 'ContainerDetailsCopyImage'
        $expectedOverviewCopy = Get-ExpectedUiText (Get-ResourceValue 'ContainerDetailsCopiedImage')
        $null = Wait-ForUi {
            $overviewCopyStatus = By-Id 'ContainerDetailsOverviewActionStatus'
            if ($overviewCopyStatus -and $overviewCopyStatus.Current.Name -ceq $expectedOverviewCopy) { $overviewCopyStatus }
        } 'Overview image copy confirmation'
        $trace += ',copy:container-image'
        Assert-Calls 2 $trace
        $publishedPortList = Wait-ForUi { By-Id 'PublishedPortCandidates' } 'published-port candidates list'
        if ($publishedPortList.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
            $publishedPortList.GetCurrentPattern(
                [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        }
        foreach ($viewer in (Get-ViewportChain $publishedPortList).Viewers) {
            $scroll = $null
            if ($viewer.TryGetCurrentPattern(
                    [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
                $scroll.Current.VerticallyScrollable) {
                $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
            }
        }
        $unboundExplanation = 'This container port has no reported host binding.'
        $expectedPublishedPortNames = @("5432, $unboundExplanation", '80, 127.0.0.1:8080')
        $script:publishedPortLayout = ''
        $script:publishedPortStable = 0
        $publishedPortCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem)
        $publishedPortRows = Wait-ForUi {
            try {
                $rows = @(
                    $publishedPortList.FindAll(
                        [System.Windows.Automation.TreeScope]::Children,
                        $publishedPortCondition) |
                        Sort-Object { $_.Current.BoundingRectangle.Top })
                if ($rows.Count -eq $expectedPublishedPortNames.Count) {
                    $layout = ($rows | ForEach-Object {
                        $bounds = $_.Current.BoundingRectangle
                        "$($_.Current.Name)@$($bounds.Top):$($bounds.Bottom)"
                    }) -join '|'
                    if ($layout -eq $script:publishedPortLayout) {
                        $script:publishedPortStable++
                    }
                    else {
                        $script:publishedPortLayout = $layout
                        $script:publishedPortStable = 1
                    }
                    if ($script:publishedPortStable -ge 3) { $rows }
                }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {
                $script:publishedPortStable = 0
                $script:publishedPortLayout = ''
            }
        } 'two published-port rows with stable bounds'
        $actualPublishedPortNames = @($publishedPortRows | ForEach-Object { $_.Current.Name })
        $publishedPortNamesMatch = $actualPublishedPortNames.Count -eq $expectedPublishedPortNames.Count
        for ($index = 0; $publishedPortNamesMatch -and
            $index -lt $expectedPublishedPortNames.Count; $index++) {
            $publishedPortNamesMatch = [string]::Equals(
                $actualPublishedPortNames[$index],
                $expectedPublishedPortNames[$index],
                [StringComparison]::Ordinal)
        }
        $publishedPortRowTexts = @($publishedPortRows | ForEach-Object {
            ((Get-RowTexts $_ | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join ' | ')
        })
        if (-not $publishedPortNamesMatch) {
            [Console]::Error.WriteLine("PublishedPortNamesFailed; Actual=$($actualPublishedPortNames -join ' / '); Expected=$($expectedPublishedPortNames -join ' / '); Visible=$($publishedPortRowTexts -join '; ')")
            throw "Published-port row UIA names were '$($actualPublishedPortNames -join ' / ')', expected " +
                "'$($expectedPublishedPortNames -join ' / ')'. Visible row text: " +
                "'$($publishedPortRowTexts -join '; ')'."
        }
        for ($rowIndex = 0; $rowIndex -lt $publishedPortRows.Count; $rowIndex++) {
            $row = $publishedPortRows[$rowIndex]
            $visibleTexts = @(Get-RowTexts $row |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            if ($rowIndex -eq 0) { $expectedTexts = @('5432', $unboundExplanation) }
            else { $expectedTexts = @('80', '127.0.0.1:8080') }
            $textsMatch = $visibleTexts.Count -eq $expectedTexts.Count
            for ($textIndex = 0; $textsMatch -and $textIndex -lt $expectedTexts.Count; $textIndex++) {
                $textsMatch = [string]::Equals(
                    $visibleTexts[$textIndex], $expectedTexts[$textIndex], [StringComparison]::Ordinal)
            }
            $joinedText = $visibleTexts -join ', '
            $joinedMatchesName = [string]::Equals($joinedText, $row.Current.Name, [StringComparison]::Ordinal)
            if (-not $textsMatch -or $visibleTexts -contains ':' -or -not $joinedMatchesName) {
                [Console]::Error.WriteLine("PublishedPortTextsFailed; Row=$rowIndex; Actual=$($visibleTexts -join ' | '); Expected=$($expectedTexts -join ' | '); Name=$($row.Current.Name); Joined=$joinedText")
                throw 'Published-port visible Text elements did not exactly match the UIA row contract.'
            }
        }
        Write-Host "PASS: published-port rows expose the unbound explanation once and a host binding, with matching UIA names '$($actualPublishedPortNames -join ' / ')'."
        $null = Wait-InViewport {
            Visible-Name 'This container port has no reported host binding.'
        } 'the unbound published-port explanation'
        $dialogParts = Get-DialogParts
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $unboundExplanations = @($dialogParts.Root.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object { $_.Current.Name -ceq 'This container port has no reported host binding.' })
        if ($unboundExplanations.Count -ne 1) {
            [Console]::Error.WriteLine(
                "PublishedPortExplanationFailed; Count=$($unboundExplanations.Count)")
            throw "The unbound published-port explanation appeared $($unboundExplanations.Count) times."
        }
        Select-DialogTab 'ContainerDetailsLogsTab'
        Assert-DetailTabStrip 'Container details' 'ContainerDetailsTabs' @('Overview', 'Inspect', 'Logs' | ForEach-Object { "ContainerDetails${_}Tab" })
        $headerName = Wait-ForUi { By-Id 'ContainerDetailsHeaderName' } 'the pinned container header name'
        if (-not (Read-ElementText $headerName).Trim()) { throw 'Pinned container header name is empty.' }
        $dialogParts = Get-DialogParts
        if (-not $dialogParts) { throw 'Container details dialog is not open for the viewport check.' }
        $dialogBounds = $dialogParts.Root.Current.BoundingRectangle
        $windowBounds = $window.Current.BoundingRectangle
        if ($dialogBounds.Height -gt $windowBounds.Height + $dialogTolerance) {
            throw "Container details dialog height $($dialogBounds.Height) exceeds the window height $($windowBounds.Height)."
        }
        $follow = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'idle Follow prompt'
        if (By-Id 'ContainerLogsFollow') { throw 'Idle logs must not expose the redundant top-bar Follow action.' }
        $followPrompt = $follow
        if ($followPrompt.Current.Name -ne 'Start following logs for this container') {
            throw 'The idle Follow prompt accessible name changed.'
        }
        Assert-Calls 2 $trace
        $search = Wait-InViewport { By-Id 'ContainerLogsSearch' } 'Container logs search box'
        if ($search.Current.IsEnabled) { throw 'Container logs search must be disabled with zero lines.' }
        $copy = Wait-InViewport { By-Id 'ContainerLogsCopy' } 'disabled container logs Copy action'
        if ($copy.Current.IsEnabled) { throw 'Container logs Copy must be disabled with zero lines.' }
        $save = Wait-InViewport { By-Id 'ContainerLogsSave' } 'disabled container logs Save action'
        if ($save.Current.IsEnabled) { throw 'Container logs Save must be disabled with zero lines.' }

        # Options start collapsed; Expand reveals Tail, and Alt+O must reopen it without activating the shell's Compose nav (also O).
        $optionsElement = Wait-InViewport { By-Id 'ContainerLogsOptions' } 'the container log options'
        $optionsPattern = $optionsElement.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($optionsPattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
            throw 'Container log options must start collapsed.'
        }
        $optionsPattern.Expand()
        $tail = Wait-InViewport {
            $element = By-Id 'ContainerLogsTail'
            if ($element -and $element.Current.BoundingRectangle.Width -gt 0) { $element }
        } 'Container logs tail'
        if ($tail.Current.Name -ne 'Tail') { throw 'Tail accessible name changed.' }
        $timestamps = Wait-InViewport { By-Id 'ContainerLogsTimestamps' } 'Container logs timestamps'
        if ($timestamps.Current.Name -ne 'Timestamps') { throw 'Timestamps accessible name changed.' }
        $since = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs since'
        if ($since.Current.Name -ne 'Since (UTC)') { throw 'Since accessible name changed.' }
        if ($since.Current.HelpText -ne 'On the next Follow, show logs from this UTC date and time (for example, 2026-11-23T14:30:00Z).') {
            throw 'Since HelpText changed.'
        }
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options'
        Initialize-KeyboardInput
        $follow.SetFocus()
        Assert-FocusedId 'ContainerLogsFollowPrompt' 'idle Follow prompt focus before Alt+O'
        Send-Chord @([uint16] 0x12) ([uint16] 0x4F)
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'Alt+O to expand container log options'
        $null = Wait-ForUi { $null -ne (By-Id 'ContainerLogsTail') -and $null -ne (By-Id 'ContainerDetailsTabs') } 'container logs still open after Alt+O'
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options after the Alt+O check'
        $optionsPattern.Expand()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'container log options before the invalid Since check'
        $since = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs since box'
        $since.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('not-a-date')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options before invalid Follow'
        $follow = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'idle Follow prompt before invalid Since'
        $follow.SetFocus()
        Assert-FocusedId 'ContainerLogsFollowPrompt' 'idle Follow prompt focus before invalid Since'
        $follow.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'invalid Since expands container log options'
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsSince'
            $element -and $element.Current.HasKeyboardFocus
        } 'invalid Since must move focus to the Since box'
        $null = Wait-ForUi {
            $status = By-Id 'ContainerLogsOptionsStatus'
            if (-not $status -or $status.Current.IsOffscreen) { return $null }
            try {
                $text = $status.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)
            } catch {
                return $null
            }
            if (([string] $text).Trim() -eq 'Enter a valid UTC date and time, or leave Since empty.') { $status }
        } 'invalid-Since status text'
        $since = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs since box after invalid Follow'
        $since.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('2026-01-01T00:00:00Z')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options after the invalid Since check'
        Write-Host 'PASS: invalid Since expanded Options, focused Since, showed the invalid-Since status, and dispatched nothing.'
        Assert-Calls 2 $trace
        Initialize-KeyboardInput
        $follow.SetFocus()
        Assert-FocusedId 'ContainerLogsFollowPrompt' 'idle Follow prompt focus before starting'
        Send-Chord ([uint16[]] @()) ([uint16] 0x20)
        $trace += ',gate:Logs,info,logs:follow'
        Assert-Calls 2 $trace
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsFollow'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled top-bar Follow after starting logs'
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsStop'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled Stop after starting logs'
        Assert-FocusedId 'ContainerLogsStop' 'Stop focus after starting logs from the idle prompt'
        $logOutputName = 'Container log output with standard output and standard error labels'
        $null = Wait-ForUi {
            $output = By-Name $logOutputName
            if ($output) {
                $text = Read-ElementText $output
                if ($text.Contains('[stdout] smoke-web ready: needle') -and
                    $text.Contains('[stderr] smoke-web diagnostic: needle')) {
                    $output
                }
            }
        } 'synthetic stdout and stderr log output'
        $readingTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "Reading-$opening"
        if ($readingTimer.Ticks -le $overviewTimerEnd.Ticks -or -not $readingTimer.Running) {
            Throw-LogTimerFailure "Reading-$opening" 'TimerDidNotTickWhileReading' `
                ($overviewTimerEnd.Ticks + 1) $readingTimer.Ticks 'True' ([string] $readingTimer.Running)
        }
        Write-Host "MEASURED: LogTimer phase=Reading opening=$opening ticks=$($readingTimer.Ticks); running=$($readingTimer.Running)"
        $copy = Wait-ForUi {
            $element = By-Id 'ContainerLogsCopy'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled container logs Copy action after Follow'
        Invoke-Button 'ContainerLogsCopy'
        $null = Wait-ForUi {
            $status = By-Id 'ContainerLogsActionStatus'
            if (-not $status -or $status.Current.IsOffscreen) { return $null }
            if ((Read-ElementText $status).Trim() -eq 'Acknowledge the secrets warning before copying or saving logs.') {
                $status
            }
        } 'secrets acknowledgment export warning'
        $acknowledgment = Wait-InViewport { By-Id 'ContainerLogsSecretsAcknowledgment' } 'logs export acknowledgment'
        $acknowledgment.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null = Wait-ForUi {
            $status = By-Id 'ContainerLogsActionStatus'
            -not ($status -and -not $status.Current.IsOffscreen)
        } 'cleared secrets acknowledgment export warning'
        Assert-Calls 2 $trace
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsSearch'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'Container logs search after Follow'
        # A person scrolls to the box before they type in it. The acknowledgment above left the dialog scrolled to the end of
        # the Logs section, and typing in a box that is out of view makes the dialog scroll to it while the count appears.
        $search = Wait-InViewport { By-Id 'ContainerLogsSearch' } 'Container logs search box before typing'
        $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('needle')
        $null = Wait-LogMatchCountOnScreen '2 matches' 'two highlighted log search matches on screen'
        Assert-Calls 2 $trace
        Assert-LogStreamFilters $opening
        Assert-Calls 2 $trace
        Save-DetailsScreenshot "details-logs-follow-$opening"
        $stop = By-Id 'ContainerLogsStop'
        if (-not $stop) { throw 'Stop must remain available before keyboard activation.' }
        $stop.SetFocus()
        Assert-FocusedId 'ContainerLogsStop' 'Stop focus before stopping logs'
        Send-Chord ([uint16[]] @()) ([uint16] 0x20)
        Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after stopping logs by keyboard'
        $null = Wait-ContainerLogStoppedStatus "Stopped-$opening"
        $stoppedTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "Stopped-$opening"
        if ($stoppedTimer.Ticks -lt $readingTimer.Ticks -or $stoppedTimer.Running) {
            Throw-LogTimerFailure "Stopped-$opening" 'TimerDidNotStop' $readingTimer.Ticks `
                $stoppedTimer.Ticks 'False' ([string] $stoppedTimer.Running)
        }
        if ($opening -eq 'initial') { Start-Sleep -Seconds 3 }
        $stoppedStableTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "StoppedStable-$opening"
        if ($stoppedStableTimer.Ticks -ne $stoppedTimer.Ticks -or $stoppedStableTimer.Running) {
            Throw-LogTimerFailure "StoppedStable-$opening" 'TimerTickedAfterStop' $stoppedTimer.Ticks `
                $stoppedStableTimer.Ticks 'False' ([string] $stoppedStableTimer.Running)
        }
        Assert-Calls 2 $trace
        Write-Host "MEASURED: LogTimer phase=Stopped opening=$opening ticks=$($stoppedTimer.Ticks)->$($stoppedStableTimer.Ticks); running=$($stoppedStableTimer.Running)"
        $optionsPattern.Expand()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'expanded container log options for natural stream end'
        $naturalEndSince = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs Since for natural stream end'
        $naturalEndSince.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('2030-01-02T03:04:05Z')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options for natural stream end'
        Invoke-Button 'ContainerLogsFollow'
        $trace += ',gate:Logs,info,logs:follow'
        Assert-Calls 2 $trace
        $naturalEndStop = Wait-ForUi {
            $element = By-Id 'ContainerLogsStop'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled Stop before natural stream end'
        $naturalEndStop.SetFocus()
        Assert-FocusedId 'ContainerLogsStop' 'Stop focus before natural stream end'
        $null = Wait-ForUi {
            $status = By-Id 'ContainerLogsState'
            if ($status -and (Read-ElementText $status).Trim() -ceq 'Log stream ended') { $status }
        } 'completed status after natural stream end'
        Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after natural stream end'
        Assert-LogFollowAndStateInView 'Log stream ended' "NaturalEnd-$opening"
        $naturalEndTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "NaturalEnd-$opening"
        if ($naturalEndTimer.Ticks -le $stoppedStableTimer.Ticks -or $naturalEndTimer.Running) {
            Throw-LogTimerFailure "NaturalEnd-$opening" 'NaturalEndTimerDidNotStop' `
                ($stoppedStableTimer.Ticks + 1) $naturalEndTimer.Ticks 'False' ([string] $naturalEndTimer.Running)
        }
        Assert-Calls 2 $trace
        Write-Host "PASS: focused Stop reached Completed and handed focus to Follow when the stream ended naturally ($opening)."
        # A container with a terminal sends everything to stdout. Stderr alone then shows nothing, and the view says why.
        $optionsPattern.Expand()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'expanded container log options for the terminal-style stream'
        $terminalSince = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs Since for the terminal-style stream'
        $terminalSince.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('2031-01-02T03:04:05Z')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options for the terminal-style stream'
        Invoke-Button 'ContainerLogsFollow'
        $trace += ',gate:Logs,info,logs:follow'
        Assert-Calls 2 $trace
        $null = Wait-LogOutput "the stdout-only line of the terminal-style stream ($opening)" {
            param($text) $text.Contains('[stdout] smoke-web ready: needle') -and -not $text.Contains('[stderr]')
        }
        Switch-LogToggle 'ContainerLogsStdoutToggle' "stdout stream toggle to show stderr alone ($opening)"
        $terminalNote = Wait-ForUi {
            $element = By-Id 'ContainerLogsFilterNote'
            if ($element -and -not $element.Current.IsOffscreen) { $element }
        } "the empty stderr view note ($opening)"
        $terminalNoteText = (Read-ElementText $terminalNote).Trim()
        if ($terminalNoteText -cne 'No stderr lines so far. A container that runs with a terminal (TTY) sends everything to stdout. Show stdout to see those lines.') {
            throw "The empty stderr view note read '$terminalNoteText'."
        }
        Save-DetailsScreenshot "details-logs-terminal-hint-$opening"
        Switch-LogToggle 'ContainerLogsStdoutToggle' "stdout stream toggle to show both streams again ($opening)"
        $null = Wait-ForUi { -not (By-Id 'ContainerLogsFilterNote') } "the empty stderr view note to go away ($opening)"
        $null = Wait-ForUi {
            $status = By-Id 'ContainerLogsState'
            if ($status -and (Read-ElementText $status).Trim() -ceq 'Log stream ended') { $status }
        } "completed status after the terminal-style stream ($opening)"
        Assert-Calls 2 $trace
        Write-Host "PASS: stderr alone said that a container with a terminal sends everything to stdout, and the note went away with stdout back on ($opening)."
        foreach ($beforeInspectId in 'ContainerInspectorCommand', 'ContainerInspectorMounts') {
            $beforeInspect = By-Id $beforeInspectId
            if ($beforeInspect -and -not $beforeInspect.Current.IsOffscreen) {
                throw "$beforeInspectId showed before Inspect; selection alone must not expose inspect data."
            }
        }
        Select-DialogTab 'ContainerDetailsInspectTab'
        $inspectSection = Wait-ForUi {
            By-Id 'ContainerDetailsInspectSection'
        } 'container inspect section viewport'
        $inspectScroll = $inspectSection.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
        if ($inspectScroll.Current.VerticallyScrollable) {
            $inspectScroll.SetScrollPercent(
                [System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        }
        $environmentCard = Wait-ForUi {
            By-Id 'ContainerDetailsEnvironmentVariablesCard'
        } 'environment variables card'
        $inspectParts = Get-DialogParts
        $inspectCard = Get-DialogCardRect $inspectParts
        $inspectCardWidth = $inspectCard.Rect.Width / $inspectCard.Scale
        $inspectContainerWidth = $inspectSection.Current.BoundingRectangle.Width / $inspectCard.Scale
        $environmentCardWidth = $environmentCard.Current.BoundingRectangle.Width / $inspectCard.Scale
        $inspectWidthDelta = [Math]::Abs($inspectCardWidth - $overviewCardWidth)
        if ($inspectWidthDelta -gt 1) {
            throw "Container details Inspect width $inspectCardWidth DIP differs from Overview width $overviewCardWidth DIP by $inspectWidthDelta DIP."
        }
        if ($environmentCardWidth -gt $inspectContainerWidth) {
            throw "Container details environment card width $environmentCardWidth DIP exceeds its $inspectContainerWidth DIP Inspect container."
        }
        Write-Host ('MEASURED: Container details Inspect dialog width={0:F1} DIP; environment card width={1:F1} DIP; opening={2}.' -f
            $inspectCardWidth,
            $environmentCardWidth,
            $opening)
        $revealLabel = Wait-ForUi { By-Id 'ContainerDetailsRevealLabel' } 'Reveal environment values label'
        Assert-TextElementFits $revealLabel 'Container details Reveal environment values label'
        Assert-NativeSmokeTextElementFits $revealLabel 'Container details Reveal environment values label'
        Assert-VisibleBounds $revealLabel $environmentCard.Current.BoundingRectangle `
            'Container details Reveal environment values label'
        $revealLabelRect = $revealLabel.Current.BoundingRectangle
        $environmentCardRect = $environmentCard.Current.BoundingRectangle
        Write-Host ('MEASURED: Container details Reveal label bounds L={0:F1},T={1:F1},R={2:F1},B={3:F1} DIP; environment card bounds L={4:F1},T={5:F1},R={6:F1},B={7:F1} DIP; opening={8}.' -f
            ($revealLabelRect.Left / $inspectCard.Scale),
            ($revealLabelRect.Top / $inspectCard.Scale),
            ($revealLabelRect.Right / $inspectCard.Scale),
            ($revealLabelRect.Bottom / $inspectCard.Scale),
            ($environmentCardRect.Left / $inspectCard.Scale),
            ($environmentCardRect.Top / $inspectCard.Scale),
            ($environmentCardRect.Right / $inspectCard.Scale),
            ($environmentCardRect.Bottom / $inspectCard.Scale),
            $opening)
        $environmentList = Wait-ForUi { By-Id 'ContainerDetailsEnvironment' } 'environment variables list'
        $visibleEnvironmentRows = @(Get-ListItems $environmentList)
        if ($visibleEnvironmentRows.Count -lt 5) {
            throw "Expected at least five on-screen environment variables; found $($visibleEnvironmentRows.Count)."
        }
        foreach ($environmentRow in $visibleEnvironmentRows) {
            if (-not (Test-ElementWithin $environmentRow $environmentCard) -or
                $environmentRow.Current.IsOffscreen) {
                throw 'A visible environment variable row is outside the environment card viewport.'
            }
        }
        $rawInspectJsonCard = Wait-InViewport {
            By-Id 'ContainerDetailsRawInspectJsonCard'
        } 'raw inspect JSON card'
        foreach ($actionId in 'ContainerDetailsReveal', 'ContainerDetailsCopyVariable', 'ContainerDetailsCopyAll') {
            $action = Wait-ForUi { By-Id $actionId } "$actionId in environment variables card"
            if (-not (Test-ElementWithin $action $environmentCard)) {
                throw "$actionId is outside the environment variables card."
            }
        }
        $copyJson = Wait-ForUi { By-Id 'ContainerDetailsCopyJson' } 'Copy JSON in raw inspect card'
        if (-not (Test-ElementWithin $copyJson $rawInspectJsonCard)) {
            throw 'Copy JSON is outside the raw inspect JSON card.'
        }
        $json = Wait-ForUi { By-Name 'Container inspect JSON with environment values redacted by default' } 'inspect JSON'
        if (-not (Test-ElementWithin $json $rawInspectJsonCard)) {
            throw 'The inspect JSON text box is outside the raw inspect JSON card.'
        }
        $jsonScroll = $null
        if ($json.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $jsonScroll) -and
            $jsonScroll.Current.HorizontallyScrollable) {
            throw 'Inspect JSON unexpectedly permits horizontal scrolling instead of wrapping.'
        }
        $hidden = Read-ElementText $json
        $jsonLineCount = @([regex]::Split($hidden, "\r\n|\r|\n")).Count
        if ($jsonLineCount -le 1) {
            throw "Inspect JSON is not indented across multiple lines; found $jsonLineCount."
        }
        if ($hidden.Contains('synthetic-inspect-secret') -or
            $hidden.Contains('\u003C') -or $hidden.Contains('\u003E') -or
            (($hidden | ConvertFrom-Json).Config.Env -join ',') -ne
                'SMOKE_TOKEN=<redacted>,SMOKE_MODE=<redacted>,SMOKE_ALPHA=<redacted>,SMOKE_BETA=<redacted>,SMOKE_GAMMA=<redacted>,SMOKE_DELTA=<redacted>') {
            throw 'Native inspect did not redact synthetic environment values.'
        }
        Write-Host "MEASURED: inspect JSON rendered $jsonLineCount logical lines inside the bounded raw JSON card."
        Save-DetailsScreenshot "details-inspect-$opening-hidden"
        foreach ($mode in $(if ($opening -eq 'initial') { @('hidden', 'revealed') } else { @('hidden') })) {
            if ($mode -eq 'revealed') {
                $environmentSelection = $environmentList.GetCurrentPattern(
                    [System.Windows.Automation.SelectionPattern]::Pattern)
                $selectedEnvironmentRows = @($environmentSelection.Current.GetSelection())
                if ($selectedEnvironmentRows.Count -ne 1) {
                    throw "Expected one selected environment row before deselection; found $($selectedEnvironmentRows.Count)."
                }
                $selectedEnvironmentRows[0].GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).RemoveFromSelection()
                $null = Wait-ForUi {
                    if (@($environmentSelection.Current.GetSelection()).Count -eq 0) {
                        $environmentList
                    }
                } 'environment row deselected'
                $copyVariable = By-Id 'ContainerDetailsCopyVariable'
                if ($copyVariable.Current.IsEnabled) {
                    throw 'Copy variable remained enabled after the environment selection was cleared.'
                }
                Invoke-Button 'ContainerDetailsReveal'
                $null = Wait-ForUi { (Read-ElementText $json).Contains('SMOKE_TOKEN=synthetic-inspect-secret') } 'explicit reveal'
                $null = Wait-ForUi {
                    $status = By-Id 'ContainerDetailsInspectStatus'
                    if ($status -and $status.Current.Name -ceq
                        (Get-ExpectedUiText (Get-ResourceValue 'ContainerDetailsRevealed'))) {
                        $status
                    }
                } 'sane reveal status'
                if (-not (By-Id 'ContainerDetailsTabs')) {
                    throw 'Container details closed or crashed after revealing with no environment selection.'
                }
                $firstEnvironmentRow = @(Get-ListItems $environmentList)[0]
                $firstEnvironmentRow.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                $null = Wait-ForUi {
                    if (@($environmentSelection.Current.GetSelection()).Count -eq 1) {
                        $environmentList
                    }
                } 'environment row reselected after reveal'
                $revealedButton = Wait-ForUi {
                    $button = By-Id 'ContainerDetailsReveal'
                    if ($button -and -not $button.Current.IsEnabled -and
                        $button.Current.Name -ceq 'Values revealed for this container') {
                        $button
                    }
                } 'disabled values-revealed button'
                if (-not (Wait-ForUi { Visible-Name 'Values revealed' })) {
                    throw 'The reveal button did not present the Values revealed label.'
                }
                Save-DetailsScreenshot 'details-inspect-revealed'
            }
            foreach ($action in @(
                @{ Id = 'ContainerDetailsCopyJson'; Kind = 'json' },
                @{ Id = 'ContainerDetailsCopyVariable'; Kind = 'variable' },
                @{ Id = 'ContainerDetailsCopyAll'; Kind = 'all' }
            )) {
                Invoke-Button $action.Id
                $trace += ",copy:$($action.Kind):$mode"
                Assert-Calls 2 $trace
            }
        }
        if ($opening -eq 'initial') {
            Invoke-Button 'CloseButton' -DialogFooter
            $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'initial details close'
            $trace += ',details:closed'
            Assert-Calls 2 $trace
            Write-Host "PASS: initial details overview, three tabs, redaction and fake clipboard projections."
        }
    }
    $rawInspectJsonCard = Wait-InViewport {
        By-Id 'ContainerDetailsRawInspectJsonCard'
    } 'raw inspect JSON card after resets'
    $copyJsonLabel = Wait-InViewport {
        By-Id 'ContainerDetailsCopyJsonLabel'
    } 'Container details Copy JSON label'
    Assert-NativeSmokeTextElementFits $copyJsonLabel 'Container details Copy JSON label'
    $copyJsonMeasurement = Get-UiDiagnosticValue { $copyJsonLabel.Current.ItemStatus }
    Write-Host "MEASURED: Container details Copy JSON label $copyJsonMeasurement"
    Assert-VisibleBounds $copyJsonLabel $rawInspectJsonCard.Current.BoundingRectangle `
        'Container details Copy JSON label'
    Invoke-Button 'CloseButton' -DialogFooter
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'reset details close'
    $trace += ',details:closed'
    Assert-Calls 2 $trace
    Write-Host "PASS: reset details overview, three tabs, redaction and fake clipboard projections."
    Assert-ContainerHealthDetails $trace
    Write-Host "PASS: Light details reveal and close/reopen reset; Windows clipboard untouched; $(Get-UiDiagnosticItemStatus)"
}
