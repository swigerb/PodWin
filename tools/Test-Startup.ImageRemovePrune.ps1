function Assert-ImageRemoveJourney {
    Open-SessionFlyout
    $picker = Wait-ForUi { By-Id 'SessionPicker' } 'external image session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $sessionItem = Wait-ForUi {
        $items = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'UI smoke'))
        $items | Where-Object {
            $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and
            (Test-PodWinOwnedElement $_)
        } | Select-Object -First 1
    } 'UI smoke picker item for image Remove'
    $sessionItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'image remove connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    Set-DialogAppearance 'Dark'
    Select-Navigation 'NavigateImages' 'Images navigation for Remove consent'
    $actions = Wait-ForUi {
        $element = By-IdPrefix 'ImagesRowActions_'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled synthetic image row actions'
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Invoke-Button 'ImageRemoveAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'specific image Remove confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default image Remove action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke:latest (fedcba987654)' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'UI smoke' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'fedcba987654: In use by 1 container' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'No') {
        throw 'The image Remove confirmation did not name the exact target, session, usage, and --force state.'
    }
    $force = Wait-ForUi { By-Id 'ImageRemoveForce' } 'explicit image force option'
    $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $forceValue = Wait-ForUi {
        $element = By-Id 'ConsentFieldValue3'
        if ($element -and (Read-ElementText $element) -ceq 'Yes (--force)') { $element }
    } 'image Remove force consent field after opt-in'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'image Remove force primary button'
    if ($forceValue.Current.Name -cne 'Yes (--force)' -or
        $primary.Current.Name -cne 'Remove with force') {
        throw 'The opted-in image Remove confirmation did not update its accessible force state and action.'
    }
    $togglePattern = $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($togglePattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) {
        throw 'The image Remove force checkbox did not reach the On toggle state.'
    }
    # The WinUI AnimatedIcon check animation needs to finish before this glyph is captured.
    Start-Sleep -Milliseconds 1200
    Save-DetailsScreenshot 'image-remove-confirm-dark'
    $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $forceValue = Wait-ForUi {
        $element = By-Id 'ConsentFieldValue3'
        if ($element -and (Read-ElementText $element) -ceq 'No') { $element }
    } 'image Remove force consent field after opt-out'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'image Remove non-force primary button'
    if ($forceValue.Current.Name -cne 'No' -or
        $primary.Current.Name -cne 'Remove image') {
        throw 'The opted-out image Remove confirmation did not restore its accessible force state and action.'
    }
    Assert-ConsentReadable 'Image Remove consent' 'smoke:latest (fedcba987654)'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentFieldValue0') } `
        'image Remove confirmation to close after Cancel'
    Assert-Calls 2 $connectedTrace

    $actions = Wait-ForUi {
        $element = By-IdPrefix 'ImagesRowActions_'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'image row actions after Cancel'
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Invoke-Button 'ImageRemoveAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'reopened image Remove confirmation'
    $force = Wait-ForUi { By-Id 'ImageRemoveForce' } 'reopened explicit image force option'
    $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Invoke-Button 'PrimaryButton'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImagesRemoveSucceededOne') (
        ((Get-OutcomeText 'ImagesMutationItemSucceeded') -f 'fedcba987654 smoke:latest') + ' ' +
        (Get-OutcomeText 'OutcomeRefreshed')) 'image Remove'
    $removedTrace = "$connectedTrace,gate:ImageRemove,info,containers,images,image-remove:sha256:fedcba987654,gate:Inventory,info,containers,images"
    Assert-Calls 6 $removedTrace
    Write-Host "PASS: image Remove canceled without mutation, then recorded exactly one consented fake mutation; $removedTrace"
}

function Assert-ImagePruneJourney {
    Open-SessionFlyout
    $picker = Wait-ForUi { By-Id 'SessionPicker' } 'external prune session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $sessionItem = Wait-ForUi {
        $items = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'UI smoke'))
        foreach ($item in $items) {
            if ($item.Current.ControlType.Id -eq
                [System.Windows.Automation.ControlType]::ListItem.Id) { return $item }
        }
    } 'fake image prune session'
    $sessionItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    Set-DialogAppearance 'Dark'
    Select-Navigation 'NavigateImages' 'Images navigation for prune consent'
    $prune = Wait-ForUi {
        $button = By-Id 'ImagesPruneButton'
        if ($button -and $button.Current.IsEnabled) { $button }
    } 'enabled unused-image prune action'
    $prune.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'exact image prune confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default image prune action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne '<none>:<none> (fedcba987654)' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'UI smoke' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'fedcba987654: Not in use (0 containers)' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'No') {
        throw 'The image prune confirmation did not show the exact preview, session, usage, and no-force state.'
    }
    Save-DetailsScreenshot 'image-prune-confirm-dark'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentFieldValue0') } 'image prune confirmation to close after Cancel'
    Assert-Calls 2 $connectedTrace

    Invoke-Button 'ImagesPruneButton'
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'reopened image prune confirmation'
    Invoke-Button 'PrimaryButton'
    $failedRefreshTrace = "$connectedTrace,gate:ImageRemove,info,containers,images,image-prune:sha256:fedcba987654,gate:Inventory,info,containers-fail"
    $prunedTrace = "$failedRefreshTrace,gate:Inventory,info,containers,images"
    Assert-FooterReportsFailedRefresh 'unused-image removal'
    Assert-FailedRefreshRecovery 'ImagesOutcome' 'ImagesRemoveSucceededOne' (
        (Get-OutcomeText 'ImagesMutationItemSucceeded') -f 'fedcba987654 <none>:<none>') `
        'unused-image removal' 'image-prune-refresh-failed' $failedRefreshTrace $prunedTrace 5 7

    Invoke-Button 'ImagesPruneButton'
    Assert-OperationOutcome 'ImagesOutcome' 'Informational' (Get-OutcomeText 'ImagesPruneNothingTitle') `
        (Get-OutcomeText 'ImagesPruneNothingToRemove') 'empty unused-image preview'
    if (By-Id 'ConsentFieldValue0') { throw 'An empty prune preview opened a confirmation dialog.' }
    Assert-Calls 7 $prunedTrace
    Write-Host "PASS: image prune showed the exact preview; Cancel made zero mutations; consent recorded exactly one; $prunedTrace"
    Write-Host 'PASS: empty image prune preview showed Nothing to remove without another mutation.'
    # The scenario ends with that result shown again, so that the close comes while its reveal runs.
    Show-ResultAgainBeforeTheClose 'ImagesOutcome' { Invoke-Button 'ImagesPruneButton' } 'empty unused-image preview'
}
