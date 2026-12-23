function Connect-ImagePickerOwnedSession {
    $ownedBase = Get-ResourceValue 'SessionStatusOwnedName'
    $connectedBase = (Get-ResourceValue 'SessionStatusConnected') -f $ownedBase
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image picker create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'create and connect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image picker created and connected session' $connectedBase
    Close-SessionFlyout
}

# Pull image opens on Safe starters. The list is the first thing the dialog shows, so waiting for it proves the dialog is open.
function Open-ImagePickerDialog {
    Invoke-Button 'ImagesPullOpenButton'
    $null = Wait-ForUi { By-Id 'ImagePickerList' } 'the Safe starters list in the Pull image dialog'
}

function Close-ImagePickerDialog {
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ImagePullDialog') -and -not (By-Id 'ImagePickerScroll') } 'the Pull image dialog closed'
}

function Select-ImagePickerSource([string] $ResourceKey) {
    $name = Get-ResourceValue $ResourceKey
    $combo = Wait-ForUi { $element = By-Id 'ImagePullSource'; if ($element -and $element.Current.IsEnabled) { $element } } 'the From choice'
    $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $name } "the $name choice in From").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $element = By-Id 'ImagePullSource'
        if ($element -and $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq $name) { $element }
    } "From showing $name"
}

function Get-ImagePickerRows {
    $list = By-Id 'ImagePickerList'
    if (-not $list) { return @() }
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::ListItem),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'ListViewItem'))))
}

function Wait-ImagePickerRows([string[]] $Ids, [string] $Description) {
    $expected = @($Ids | ForEach-Object { "ImagePickerRow_$_" } | Sort-Object)
    $null = Wait-ForUi {
        $actual = @(Get-ImagePickerRows | ForEach-Object { $_.Current.AutomationId } | Sort-Object)
        if ($actual.Count -eq $expected.Count -and -not (Compare-Object $actual $expected -CaseSensitive)) { $true }
    } $Description
}

function Set-ImagePickerFilter([string] $Text) {
    $box = Wait-ForUi { By-Id 'ImagePickerFilter' } 'the filter box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

function Set-ImagePickerReference([string] $Reference) {
    $box = Wait-ForUi { By-Id 'ImagePullReference' } 'the reference box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Reference)
}

function Select-ImagePickerPill([string] $Id) {
    $pill = Wait-ForUi { By-Id "ImagePickerPill_$Id" } "the $Id pill"
    $pill.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $element = By-Id "ImagePickerPill_$Id"
        if ($element -and $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $element }
    } "the $Id pill selected"
}

# Enter on a focused row chooses it: the same path that a person without a mouse takes.
function Choose-ImagePickerRow([string] $Id) {
    $row = Wait-ForUi { By-Id "ImagePickerRow_$Id" } "the $Id row"
    Show-Element $row
    Assert-FocusedId "ImagePickerRow_$Id" "the $Id row before Enter"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
}

function Wait-ImagePickerText([string] $Id, [string] $Expected, [string] $Description) {
    $null = Wait-ForUi {
        $element = By-Id $Id
        if ($element -and $element.Current.Name -ceq $Expected) { $element }
    } $Description
}

function Wait-ImagePickerChosen([string] $Reference) {
    $line = (Get-ResourceValue 'ImagePickerChosenLine') -f $Reference
    Wait-ImagePickerText 'ImagePickerChosen' $line "the line above the buttons naming $Reference"
}

function Wait-ImagePickerReason([string] $Reason) {
    Wait-ImagePickerText 'ImagePickerReason' $Reason "the line above the buttons saying '$Reason'"
}

function Assert-ImagePickerReviewState([bool] $Enabled, [string] $Description) {
    $null = Wait-ForUi {
        $review = By-Id 'ImagePullStart'
        if ($review -and $review.Current.IsEnabled -eq $Enabled) { $review }
    } "Review pull $(if ($Enabled) { 'on' } else { 'off' }) $Description"
}

function Find-ImagePickerTextContaining([string] $Fragment) {
    $texts = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text))
    foreach ($element in @($texts)) {
        try {
            if ($element.Current.Name.Contains($Fragment)) { return $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

function Assert-ImagePickerNoDispatch([string] $Trace, [string] $Description) {
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Description dispatched nothing; $Trace"
}

# The pull confirmation is the only place a pull is authorized. Reviewing shows the exact reference, and Cancel is the default.
function Assert-ImagePickerReviewOpensConsent([string] $Reference, [string] $Notice, [string] $Trace, [string] $Description) {
    $consentTitle = Get-ResourceValue 'ImagePullConfirmationTitle'
    $message = (Get-ResourceValue 'ImagePullConfirmationMessage') -f $Reference, 'PodWin'
    $null = Restore-PodWinForegroundForUiCheck "open image pull consent: $Description"
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $consentTitle } "pull consent title ($Description)"
    if ($Notice) {
        $element = Wait-ForUi { Find-ImagePickerTextContaining $Notice } "the architecture notice repeated in the review ($Description)"
        if (-not $element.Current.Name.Contains($Reference)) { throw "The review ($Description) did not name $Reference beside its notice." }
    }
    else {
        $null = Wait-ForUi { By-Name $message } "pull consent names the exact reference ($Description)"
        if (Find-ImagePickerTextContaining ((Get-ResourceValue 'ImagePickerArchitectureNotice') -f 'x64', 'ARM64')) {
            throw "The review ($Description) repeated a notice that the chosen image does not have."
        }
    }
    Assert-ConsentFocusedId 'CloseButton' "initial keyboard focus on Cancel ($Description)"
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $consentTitle) } "pull consent closed ($Description)"
    Assert-ImagePickerNoDispatch $Trace "Cancel on the review ($Description)"
}

function Assert-ImagePickerLayout([string] $Label) {
    $parts = Wait-ForUi { Get-DialogParts } "the $Label dialog card"
    $card = $parts.Host.Current.BoundingRectangle
    $review = Wait-ForUi { By-Id 'ImagePickerReview' } "the $Label line above the buttons"
    $start = Wait-ForUi { By-Id 'ImagePullStart' } "the $Label Review pull button"
    $close = Wait-ForUi { By-Id 'CloseButton' } "the $Label Cancel button"
    $windowRect = $window.Current.BoundingRectangle
    Assert-VisibleBounds $review $card "the $Label line above the buttons in the dialog card" -UseRoundingTolerance
    Assert-VisibleBounds $start $windowRect "the $Label Review pull button"
    Assert-VisibleBounds $close $windowRect "the $Label Cancel button"
    $reviewBounds = $review.Current.BoundingRectangle
    $startBounds = $start.Current.BoundingRectangle
    $closeBounds = $close.Current.BoundingRectangle
    foreach ($buttonBounds in $startBounds, $closeBounds) {
        if ($reviewBounds.IntersectsWith($buttonBounds)) {
            throw "The $Label line above the buttons overlaps a dialog button."
        }
    }
    $scroll = By-Id 'ImagePickerScroll'
    if ($scroll -and $scroll.Current.BoundingRectangle.IntersectsWith($reviewBounds)) {
        throw "The $Label scrolling area overlaps the line above the buttons."
    }
    Write-Host "MEASURED: $Label card=$card; line=$reviewBounds; review=$startBounds; cancel=$closeBounds."
    Write-Host "PASS: the $Label line above the buttons and both buttons are fully visible and do not overlap."
}

# At least one whole row: its first and last line are on screen inside the scrolling area after it is scrolled into view.
function Assert-ImagePickerOneWholeRow([string] $Label) {
    $scroll = Wait-ForUi { By-Id 'ImagePickerScroll' } "the $Label scrolling area"
    $viewport = $scroll.Current.BoundingRectangle
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $null = Wait-ForUi {
        foreach ($row in @(Get-ImagePickerRows)) {
            Scroll-ElementIntoView $row "a $Label row"
            $lines = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
            if ($lines.Count -lt 2) { continue }
            if ((Test-VisibleBounds $lines[0] $viewport) -and (Test-VisibleBounds $lines[$lines.Count - 1] $viewport)) { return $row }
        }
    } "a whole $Label row inside the scrolling area"
    Write-Host "PASS: the $Label list shows at least one whole row inside $viewport."
}

function Assert-ImagePickerJourney {
    if ($Language) { throw '-ImagePicker compares the English text of the dialog; run it without -Language.' }
    Initialize-KeyboardInput
    $catalog = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\src\PodWin.App\Assets\Catalog\safe-starters.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $items = @($catalog.items)
    $nginx = @($items | Where-Object { $_.id -ceq 'nginx-alpine' })[0]
    $mssql = @($items | Where-Object { $_.id -ceq 'mssql-server-2022' })[0]
    $prometheus = @($items | Where-Object { $_.id -ceq 'prometheus' })[0]
    $postgres = @($items | Where-Object { $_.id -ceq 'postgres-17' })[0]
    if (-not ($nginx -and $mssql -and $prometheus -and $postgres)) { throw 'The shipped catalog lacks a starter that the image picker journey uses.' }
    $databases = @($items | Where-Object { $_.categoryId -ceq 'databases-caches' } | ForEach-Object { $_.id })
    $allIds = @($items | ForEach-Object { $_.id })
    $observeTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $pullTrace = "$observeTrace,owned:image-pull"
    $archNotice = (Get-ResourceValue 'ImagePickerArchitectureNotice') -f
        (Get-ResourceValue 'ImagePickerArchNameX64'), (Get-ResourceValue 'ImagePickerArchNameArm64')
    $pulled = 'example.invalid/podwin/pulled:fixture'

    $script:phase = 'create and connect the owned session'
    Connect-ImagePickerOwnedSession
    Assert-ImagePickerNoDispatch $observeTrace 'creating and connecting the session'
    Select-Navigation 'NavigateImages' 'Images navigation for the image picker'

    $script:phase = 'open the dialog on Safe starters with a damaged lists file'
    Open-ImagePickerDialog
    Assert-FocusedId 'ImagePickerFilter' 'the filter box takes the first focus on Safe starters'
    $combo = Wait-ForUi { By-Id 'ImagePullSource' } 'the From choice'
    if ($combo.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne (Get-ResourceValue 'ImagePickerSourceStarters')) {
        throw 'The dialog did not open on Safe starters.'
    }
    if (By-Id 'ImagePullReference') { throw 'The reference box showed while Safe starters was chosen.' }
    Assert-ImagePickerReviewState $false 'before anything is chosen'
    Wait-ImagePickerReason (Get-ResourceValue 'ImagePickerReasonChoose')
    Wait-ImagePickerRows $allIds 'every starter of the catalog in the list'
    foreach ($pill in 'all', 'category_microsoft-dotnet', 'category_web-proxies', 'category_databases-caches', 'category_languages-tools', 'category_sandboxes-os') {
        $null = Wait-ForUi { By-Id "ImagePickerPill_$pill" } "the $pill pill"
    }
    if ((By-Id 'ImagePickerPill_pinned') -or (By-Id 'ImagePickerPill_recent')) { throw 'Pinned or Recent showed without an entry.' }
    $null = Wait-ForUi { By-Id 'ImagePickerListsNotice' } 'the notice about the damaged lists file'
    $null = Wait-ForUi { By-Id 'ImagePickerStartNewList' } 'Start a new list in the notice'
    $damagedPin = Wait-ForUi { By-Id "ImagePickerPin_$($nginx.id)" } 'the nginx pin button'
    if ($damagedPin.Current.IsEnabled) { throw 'A pin button was on while the lists file could not be written.' }
    $nginxName = @(
        $nginx.displayName,
        (Get-ResourceValue 'ImagePickerBadgeDockerOfficial'),
        ((Get-ResourceValue 'ImagePickerArchitectures') -f (Get-ResourceValue 'ImagePickerArchBoth')),
        $nginx.pullReference) -join ', '
    $null = Wait-ForUi {
        $row = By-Id "ImagePickerRow_$($nginx.id)"
        if ($row -and $row.Current.Name -ceq $nginxName) { $row }
    } 'the nginx row reading name, publisher, architectures and reference in that order'
    Assert-ImagePickerNoDispatch $observeTrace 'opening the dialog'
    Save-DetailsScreenshot 'image-picker-starters'

    $script:phase = 'filter and pills'
    Set-ImagePickerFilter 'postgres'
    Wait-ImagePickerRows @($postgres.id) 'only the postgres row for the filter'
    Set-ImagePickerFilter 'no such image'
    $null = Wait-ForUi { By-Id 'ImagePickerEmpty' } 'the message that no image matches'
    Set-ImagePickerFilter ''
    Wait-ImagePickerRows $allIds 'every starter again after the filter is cleared'
    Select-ImagePickerPill 'category_databases-caches'
    Wait-ImagePickerRows $databases 'the databases and caches rows for their pill'
    (By-Id 'ImagePickerPill_category_databases-caches').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x27)
    $null = Wait-ForUi {
        $next = By-Id 'ImagePickerPill_category_languages-tools'
        if ($next -and $next.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $next }
    } 'the Right arrow choosing the next pill'
    Select-ImagePickerPill 'all'
    Wait-ImagePickerRows $allIds 'every starter again for the All pill'
    Assert-ImagePickerNoDispatch $observeTrace 'the filter and the pills'

    $script:phase = 'choose with the keyboard and review'
    Set-ImagePickerFilter 'nginx'
    Wait-ImagePickerRows @($nginx.id) 'only the nginx row for the filter'
    (By-Id 'ImagePickerFilter').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x28)
    Assert-FocusedId 'ImagePickerRow_' 'the Down arrow moving from the filter to the row' -Prefix
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Wait-ImagePickerChosen $nginx.pullReference
    if (-not (By-Id 'ImagePullDialog')) { throw 'Enter on a row closed the dialog.' }
    Assert-ImagePickerReviewState $true 'after a row is chosen'
    Assert-ImagePickerNoDispatch $observeTrace 'Enter on a row'
    Assert-ImagePickerReviewOpensConsent $nginx.pullReference $null $observeTrace 'a starter'

    $script:phase = 'an image without a build for this PC'
    Open-ImagePickerDialog
    Wait-ImagePickerChosen $nginx.pullReference
    Set-ImagePickerFilter 'mssql'
    Wait-ImagePickerRows @($mssql.id) 'only the SQL Server row for the filter'
    Choose-ImagePickerRow $mssql.id
    Wait-ImagePickerChosen $mssql.pullReference
    $null = Wait-ForUi { By-Name $archNotice } 'the architecture notice in the line above the buttons'
    Assert-ImagePickerReviewState $true 'for an image that has no build for this PC'
    Assert-ImagePickerReviewOpensConsent $mssql.pullReference $archNotice $observeTrace 'an x64-only image on ARM64'

    $script:phase = 'type a reference'
    Open-ImagePickerDialog
    Select-ImagePickerSource 'ImagePickerSourceDirect'
    $null = Wait-ForUi { By-Id 'ImagePullReference' } 'the reference box under Type a reference'
    $null = Wait-ForUi { By-Id 'ImagePullSignpost' } 'the signpost under Type a reference'
    if (By-Id 'ImagePickerFilter') { throw 'The filter box showed under Type a reference.' }
    Set-ImagePickerReference ''
    Wait-ImagePickerReason (Get-ResourceValue 'ImagePickerReasonEnter')
    Assert-ImagePickerReviewState $false 'for an empty reference'
    Set-ImagePickerReference 'https://bad reference'
    Wait-ImagePickerReason (Get-ResourceValue 'ImagePullDialogInvalidReference')
    Assert-ImagePickerReviewState $false 'for a reference that fails validation'
    Set-ImagePickerReference $prometheus.pullReference
    Wait-ImagePickerReason ((Get-ResourceValue 'ImagePickerBlockedReason') -f 'quay.io')
    Assert-ImagePickerReviewState $false 'for a registry that policy blocks'
    Set-ImagePickerReference $mssql.pullReference
    Wait-ImagePickerChosen $mssql.pullReference
    $null = Wait-ForUi { By-Name $archNotice } 'the notice for a typed reference that a starter lists'
    Assert-ImagePickerLayout 'Type a reference'
    Save-DetailsScreenshot 'image-picker-direct'
    Select-ImagePickerSource 'ImagePickerSourceStarters'
    $null = Wait-ForUi { By-Id 'ImagePickerList' } 'the Safe starters list after the switch'
    Wait-ImagePickerChosen $mssql.pullReference

    $script:phase = 'a blocked registry in the list'
    Set-ImagePickerFilter 'prometheus'
    Wait-ImagePickerRows @($prometheus.id) 'only the prometheus row for the filter'
    $blockedName = (Get-ResourceValue 'ImagePickerBlocked')
    $null = Wait-ForUi {
        $row = By-Id "ImagePickerRow_$($prometheus.id)"
        if ($row -and $row.Current.Name.EndsWith($blockedName, [StringComparison]::Ordinal)) { $row }
    } 'the prometheus row saying Blocked by your organization'
    Choose-ImagePickerRow $prometheus.id
    Wait-ImagePickerChosen $mssql.pullReference
    Assert-ImagePickerNoDispatch $observeTrace 'Enter on a blocked row'
    Set-ImagePickerFilter ''

    $script:phase = 'start a new list, pin and unpin'
    Invoke-Button 'ImagePickerStartNewList'
    $null = Wait-ForUi { -not (By-Id 'ImagePickerListsNotice') } 'the lists notice gone after Start a new list'
    $pinName = (Get-ResourceValue 'ImagePickerPinName') -f $nginx.displayName
    $unpinName = (Get-ResourceValue 'ImagePickerUnpinName') -f $nginx.displayName
    $pin = Wait-ForUi {
        $element = By-Id "ImagePickerPin_$($nginx.id)"
        if ($element -and $element.Current.IsEnabled -and $element.Current.Name -ceq $pinName) { $element }
    } 'the nginx pin button on once the list is new'
    $pin.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'ImagePickerPill_pinned' } 'the Pinned pill after a pin'
    Select-ImagePickerPill 'pinned'
    Wait-ImagePickerRows @($nginx.id) 'only the pinned row for the Pinned pill'
    Save-DetailsScreenshot 'image-picker-pinned'
    $pin = Wait-ForUi {
        $element = By-Id "ImagePickerPin_$($nginx.id)"
        if ($element -and $element.Current.Name -ceq $unpinName) { $element }
    } 'the nginx pin button offering Unpin on the Pinned pill'
    $pin.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'ImagePickerPill_pinned') } 'the Pinned pill gone after the last unpin'
    Wait-ImagePickerRows $allIds 'every starter again once Pinned is gone'
    Assert-ImagePickerNoDispatch $observeTrace 'pinning'
    Close-ImagePickerDialog
    Assert-ImagePickerNoDispatch $observeTrace 'Cancel on the dialog'

    $script:phase = 'a pull is remembered as recent'
    Open-ImagePickerDialog
    Select-ImagePickerSource 'ImagePickerSourceDirect'
    Set-ImagePickerReference $pulled
    Wait-ImagePickerChosen $pulled
    Invoke-Button 'ImagePullStart'
    $consentTitle = Get-ResourceValue 'ImagePullConfirmationTitle'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'pull consent title (the pull that is remembered)'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Name (Get-OutcomeText 'ImagePullOutcomeSucceededTitle') } 'the pull completion status'
    Assert-ImagePickerNoDispatch $pullTrace 'the one confirmed pull'
    Open-ImagePickerDialog
    $null = Wait-ForUi { By-Id 'ImagePickerPill_recent' } 'the Recent pill after a finished pull'
    Select-ImagePickerPill 'recent'
    Wait-ForUi { @(Get-ImagePickerRows).Count -eq 1 } 'only the pulled image under Recent' | Out-Null
    $null = Wait-ForUi { Find-DescendantByExactName (@(Get-ImagePickerRows)[0]) $pulled } 'the pulled image named in its Recent row'
    $pulledOn = ((Get-ResourceValue 'ImagePickerPulledOn') -split '\{0\}')[0]
    $null = Wait-ForUi { Find-ImagePickerTextContaining $pulledOn } 'the date of the pull in its Recent row'
    Select-ImagePickerPill 'all'
    Wait-ImagePickerRows $allIds 'every starter again for the All pill'

    $script:phase = 'layout in each theme'
    foreach ($theme in 'Light', 'Dark') {
        Close-ImagePickerDialog
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateImages' "Images navigation ($($theme.ToLowerInvariant()))"
        Open-ImagePickerDialog
        Choose-ImagePickerRow $nginx.id
        Wait-ImagePickerChosen $nginx.pullReference
        Assert-ImagePickerLayout "Safe starters ($theme)"
        Assert-ImagePickerOneWholeRow "Safe starters ($theme)"
        Save-DetailsScreenshot "image-picker-$($theme.ToLowerInvariant())"
    }
    Close-ImagePickerDialog
    Assert-ImagePickerNoDispatch $pullTrace 'the whole image picker journey'
    Write-Host 'PASS: Safe starters, Type a reference, filter, pills, pin, recent, policy and architecture notices filled in the reference only; the review stayed the only way to pull.'
}
