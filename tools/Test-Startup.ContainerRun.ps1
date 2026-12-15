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
    $more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $run = Wait-ForUi { By-IdPrefix 'ImageRunAction_' } 'the Run image menu item'
    $run.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'ContainerRunDialog' } 'the Run image form'
}

function Set-ContainerRunPort([int] $Port) {
    $publish = Wait-ForUi { By-Id 'ContainerRunPublish' } 'the publish port switch'
    $publish.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    foreach ($id in 'ContainerRunHostPort', 'ContainerRunContainerPort') {
        $box = Wait-ForUi { By-Id $id } "$id"
        $box.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($Port)
    }
}

function Assert-ContainerRunReview([string] $Reference, [string] $Name) {
    $null = Wait-ForUi { By-Id 'ContainerRunReviewDialog' } 'the Run exact-target review'
    foreach ($text in @($Reference, $Name,
            (Get-ResourceValue 'ContainerRunCommandImageDefault'),
            (Get-ResourceValue 'ContainerRunNetworkBridged'),
            (Get-ResourceValue 'ContainerRunPortNone'),
            (Get-ResourceValue 'ContainerRunConsentExplanation'))) {
        $null = Wait-ForUi { Visible-Name $text } "review text '$text'"
    }
}

function Get-ContainerRunDialogText {
    $dialog = By-Id 'ContainerRunResultDialog'
    if (-not $dialog) { return $null }
    $names = foreach ($element in $dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)) { $element.Current.Name }
    return ($names -join "`n")
}

function Assert-ContainerRunOutcome($Scenario) {
    $text = Wait-ForUi { Get-ContainerRunDialogText } "the $($Scenario.Name) outcome dialog"
    foreach ($key in $Scenario.Keys) {
        if (-not $text.Contains((Get-ResourceValue $key))) { throw "The $($Scenario.Name) outcome lacked $key." }
    }
    $idPattern = [regex]::Escape(((Get-ResourceValue 'ContainerRunOutcomeContainerId') -split '\{0\}')[0]) + '[0-9a-f]{64}'
    if ([bool] ($text -match $idPattern) -ne [bool] $Scenario.Id) {
        throw "The $($Scenario.Name) outcome container ID presence was wrong."
    }
    $hasLink = $text.Contains((Get-ResourceValue 'ContainerRunResultOpenInBrowser'))
    if ($hasLink -ne [bool] $Scenario.Link) { throw "The $($Scenario.Name) outcome link presence was $hasLink." }
    foreach ($forbidden in 'Delete', 'Retry', 'Run again') {
        if ($text.Contains($forbidden)) { throw "The $($Scenario.Name) outcome offered $forbidden." }
    }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunResultDialog') } "the $($Scenario.Name) outcome dialog to close"
}
function Assert-ContainerRun {
    $prefix = 'example.invalid/podwin/'
    $scenarios = @(
        @{ Name = 'running'; Image = "${prefix}run-running:fixture"; Id = $true; Link = $false
           Keys = 'ContainerRunOutcomeRunningTitle', 'ContainerRunOutcomeRunningMessage' },
        @{ Name = 'loopback link'; Image = "${prefix}run-loopback:fixture"; Id = $true; Link = $true; Port = 8080
           Keys = 'ContainerRunOutcomeRunningTitle' },
        @{ Name = 'wildcard bind'; Image = "${prefix}run-wildcard:fixture"; Id = $true; Link = $false; Port = 8081
           Keys = 'ContainerRunOutcomeRunningTitle' },
        @{ Name = 'quick exit'; Image = "${prefix}run-quick-exit:fixture"; Id = $true; Link = $false
           Keys = 'ContainerRunOutcomeExitedQuicklyTitle' },
        @{ Name = 'name conflict'; Image = "${prefix}run-name-conflict:fixture"; Id = $false; Link = $false
           Keys = 'ContainerRunOutcomeCreateFailedTitle', 'ContainerRunOutcomeCreateNameConflictMessage' },
        @{ Name = 'port conflict'; Image = "${prefix}run-port-conflict:fixture"; Id = $true; Link = $false
           Keys = 'ContainerRunOutcomeCreatedStartFailedTitle', 'ContainerRunOutcomeCreatedStartFailedMessage' },
        @{ Name = 'session lost'; Image = "${prefix}run-session-lost:fixture"; Id = $false; Link = $false
           Keys = 'ContainerRunOutcomeUnknownTitle', 'ContainerRunOutcomeUnknownMessage' },
        @{ Name = 'list images failure'; Image = "${prefix}run-list-failure:fixture"; Id = $false; Link = $false
           Keys = 'ContainerRunOutcomeRefusedTitle', 'ContainerRunOutcomeRefusedUnclassifiedMessage' },
        @{ Name = 'image changed'; Image = "${prefix}run-image-changed:fixture"; Id = $false; Link = $false
           Keys = 'ContainerRunOutcomeImageChangedTitle', 'ContainerRunOutcomeImageChangedMessage' }
    )
    Select-Navigation 'NavigateImages' 'Images for the Run journey'
    $name = 'smoke-run'
    foreach ($scenario in $scenarios) {
        Open-ContainerRunDialog $scenario.Image
        $nameBox = Wait-ForUi { By-Id 'ContainerRunName' } 'the container name box'
        $nameBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($name)
        if ($scenario.Port) { Set-ContainerRunPort $scenario.Port }
        Invoke-Button 'ContainerRunReview'
        Assert-ContainerRunReview $scenario.Image $name
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
        $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'Esc to close the review without effect'
        Open-ContainerRunDialog $scenario.Image
        Invoke-Button 'ContainerRunReview'
        Invoke-Button 'CloseButton'
        $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'Cancel to close the review without effect'
        Open-ContainerRunDialog $scenario.Image
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
        $null = Wait-ForUi { -not (By-Id 'ContainerRunDialog') } 'Esc to close the form without effect'
        Open-ContainerRunDialog $scenario.Image
        if ($scenario.Port) { Set-ContainerRunPort $scenario.Port }
        Invoke-Button 'ContainerRunReview'
        Invoke-Button 'PrimaryButton'
        Assert-ContainerRunOutcome $scenario
    }
    Write-Host "PASS: Run review, Cancel and Esc, and $($scenarios.Count) honest outcomes completed against synthetic images."
}
