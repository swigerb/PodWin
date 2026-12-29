# The -Cleanup scenario opens Clean up… on the Environment page against one fake session with something unused of every kind. The fake
# removes what it is told to and touches nothing. It lets the container "nightly-report" run after the first removal and refuses the
# image without a name, so one run shows a removed item, a skipped one and a failure in the middle.

function Get-CleanupText([string] $Key) { Get-ExpectedUiText (Get-ResourceValue $Key) }

function Wait-CleanupStatus([string] $Expected, [string] $Description) {
    $null = Wait-ForUi {
        $status = By-Id 'CleanupStatus'
        if ($status -and $status.Current.Name -ceq $Expected) { $status }
    } $Description
}

# A text can't take the focus, so it is only scrolled into view. The scroll glides, and a text that is measured while it moves has
# the bounds of one moment and the lines of another, so this waits until it stands still.
function Show-CleanupText($Element) {
    $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    $script:cleanupTextBounds = $null
    $null = Wait-ForUi {
        $before = $script:cleanupTextBounds
        $script:cleanupTextBounds = $Element.Current.BoundingRectangle
        $null -ne $before -and -not $before.IsEmpty -and $before -eq $script:cleanupTextBounds
    } 'the text to stand still after it was scrolled into view'
}

function Select-CleanupItem([string] $Id) {
    $item = Wait-ForUi { By-Id $Id } "the item $Id"
    Show-Element $item
    $toggle = $item.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off) { throw "$Id was selected before anyone chose it." }
    $toggle.Toggle()
}

function Open-CleanupDialog([string] $Description) {
    $button = Wait-ForUi {
        $element = By-Id 'EnvironmentCleanUp'
        if ($element -and $element.Current.IsEnabled) { $element }
    } "Clean up… on the Environment page ($Description)"
    Show-Element $button
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-CleanupStatus ((Get-CleanupText 'CleanupSelected') -f 0) "nothing selected at first ($Description)"
    Assert-ConsentFocusedId 'CloseButton' "keyboard focus on Cancel ($Description)"
}

function Get-CleanupRemovals {
    @((Get-SmokeCallTrace).Entries | Where-Object { $_ -cmatch 'remove:|-rm:|prune' })
}

function Assert-CleanupJourney {
    Connect-SwitchExternalSession 'Clean up'
    Select-Navigation 'NavigateEnvironment' 'Environment navigation for Clean up'

    $script:phase = 'Clean up: the lists'
    Open-CleanupDialog 'canceled'
    foreach ($kind in 'Container', 'Image', 'Volume') {
        $null = Wait-ForUi { By-Id "CleanupTitle_$kind" } "the list of kind $kind"
        if (By-Id "CleanupError_$kind") { throw "The list of kind $kind shows an error." }
    }
    $warning = Wait-ForUi { By-Id 'CleanupVolumesWarning' } 'the warning about the data in volumes'
    Show-CleanupText $warning
    Assert-TextElementFits $warning 'the warning about volumes'
    if (By-Id 'CleanupSelectAll_Volume') { throw 'Volumes must be selected one by one.' }
    $twice = Wait-ForUi { By-Id 'CleanupItem_Image_2' } 'the image with two names'
    if ($twice.Current.IsEnabled -or -not $twice.Current.Name.Contains((Get-CleanupText 'CleanupSeveralNames'))) {
        throw 'The image with two names can be selected, or does not say why not.'
    }
    Save-DetailsScreenshot 'cleanup-choose'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'CleanupScroll') } 'Clean up to close after Cancel'
    Assert-FocusedId 'EnvironmentCleanUp' 'the focus back on Clean up…'
    if (@(Get-CleanupRemovals).Count -ne 0) { throw 'Cancel removed something.' }

    $script:phase = 'Clean up: the review'
    Open-CleanupDialog 'chosen'
    foreach ($item in 'CleanupItem_Container_0', 'CleanupItem_Container_1', 'CleanupItem_Image_0', 'CleanupItem_Image_1', 'CleanupItem_Volume_0') {
        Select-CleanupItem $item
    }
    Wait-CleanupStatus ((Get-CleanupText 'CleanupSelected') -f 5) 'the number of selected items'
    Invoke-Button 'CleanupReview'
    $null = Wait-ForUi { By-Id 'CleanupReviewText' } 'the review'
    Assert-ConsentFocusedId 'CloseButton' 'keyboard focus on Cancel in the review'
    $lines = @(
        "import-job ($('b' * 12)), $(Get-CleanupText 'CleanupSizeUnknown')"
        "nightly-report ($('c' * 12)), $(Get-CleanupText 'CleanupSizeUnknown')"
        "$((Get-CleanupText 'CleanupNoName') -f ('4' * 12)), $((Get-CleanupText 'CleanupSize') -f '187 MB')"
        "busybox:latest ($('2' * 12)), $((Get-CleanupText 'CleanupSize') -f '4 MB')"
        "old-uploads, $(Get-CleanupText 'CleanupSizeUnknown')"
    )
    foreach ($line in $lines) {
        $element = Wait-ForUi { By-Name $line } "the review naming '$line'"
        Show-CleanupText $element
        Assert-TextElementFits $element "the reviewed item '$line'"
    }
    $null = Wait-ForUi { By-Id 'CleanupReviewVolumesWarning' } 'the warning about volumes in the review'
    # The button stays off for the double-click time after the review opened.
    $remove = Wait-ForUi {
        $element = By-Id 'CleanupRemove'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'the button that removes'
    if ($remove.Current.Name -cne ((Get-CleanupText 'CleanupRemove') -f 5)) { throw "The button says '$($remove.Current.Name)'." }
    Save-DetailsScreenshot 'cleanup-review'
    if (@(Get-CleanupRemovals).Count -ne 0) { throw 'The review removed something.' }

    $script:phase = 'Clean up: the results'
    Invoke-Button 'CleanupRemove'
    Wait-CleanupStatus ((Get-CleanupText 'CleanupSummary') -f 3, 2, 0) 'the numbers of the cleanup'
    Assert-ConsentFocusedId 'CloseButton' 'keyboard focus on Close after the cleanup'
    $expected = @('CleanupOutcomeRemoved', 'CleanupOutcomeInUse', 'CleanupOutcomeFailed', 'CleanupOutcomeRemoved', 'CleanupOutcomeRemoved')
    for ($index = 0; $index -lt $expected.Count; $index++) {
        $id = "CleanupResultState_$index"
        $state = Wait-ForUi { By-Id $id } "the result $id"
        Show-CleanupText $state
        if ($state.Current.Name -cne (Get-CleanupText $expected[$index])) { throw "$id says '$($state.Current.Name)'." }
        Assert-TextElementFits $state "the result $id"
    }
    Save-DetailsScreenshot 'cleanup-results'
    $removals = @(Get-CleanupRemovals)
    $wanted = @('container-rm:bbbbbbbbbbbb', 'image-remove:sha256:444444444444', 'image-remove:sha256:222222222222', 'volume-remove:old-uploads')
    if (($removals -join ' ') -cne ($wanted -join ' ')) { throw "Clean up sent '$($removals -join ' ')'." }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'CleanupScroll') } 'Clean up to close'
    Assert-FocusedId 'EnvironmentCleanUp' 'the focus back on Clean up… after the cleanup'
    Write-Host 'PASS: Clean up selected nothing by itself, reviewed five exact items, removed three, skipped one in use and went on after a failure.'
}
