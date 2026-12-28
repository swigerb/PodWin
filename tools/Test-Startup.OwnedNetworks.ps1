function Wait-OwnedStatusText($Status, [string] $Text, [string] $Description) {
    Wait-ForUi {
        $current = try { $Status.Current.Name } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
        if ($current -ceq $Text) { $Status }
    } $Description
}

# Consent dialogs hide the session flyout, so flyout state is read only after reopening it.
function Read-OwnedStatus([string] $Text, [string] $Description) {
    Open-SessionFlyout
    $status = Wait-ForUi { By-Id 'OwnedSessionStatusText' } "$Description status element"
    Wait-OwnedStatusText $status $Text $Description
}

function Invoke-LateTerminationUnknownPhaseCheck(
    [DateTime] $Deadline, [string] $Description, [scriptblock] $Check) {
    $remaining = $Deadline - [DateTime]::UtcNow
    if ($remaining -le [TimeSpan]::Zero) {
        [Console]::Error.WriteLine(
            "LateTerminationUnknownWindowFailed; Step=$Description; RemainingSeconds=$($remaining.TotalSeconds)")
        throw "The late-termination unknown-phase check exceeded its window during $Description."
    }

    $previousTimeoutSeconds = $TimeoutSeconds
    try {
        $boundedSeconds = [Math]::Ceiling([Math]::Min($TimeoutSeconds, $remaining.TotalSeconds))
        $TimeoutSeconds = [Math]::Max(1, $boundedSeconds)
        $result = & $Check
    }
    finally {
        $TimeoutSeconds = $previousTimeoutSeconds
    }

    $remaining = $Deadline - [DateTime]::UtcNow
    if ($remaining -le [TimeSpan]::Zero) {
        [Console]::Error.WriteLine(
            "LateTerminationUnknownWindowFailed; Step=$Description; RemainingSeconds=$($remaining.TotalSeconds)")
        throw "The late-termination unknown-phase check exceeded its window during $Description."
    }
    if ($null -ne $result) { $result }
}

function Get-SessionFlyoutRect {
    Open-SessionFlyout
    (Find-VisibleSessionFlyoutElement 'SessionFlyout').Current.BoundingRectangle
}

function Test-EndpointActionOrder($RenderedIdBounds, $CopyBounds, $ViewBounds, [bool] $IsRightToLeft) {
    if ($IsRightToLeft) {
        return $RenderedIdBounds.Right -gt $CopyBounds.Right -and
            $CopyBounds.Right -gt $ViewBounds.Right
    }

    return $RenderedIdBounds.Left -lt $CopyBounds.Left -and
        $CopyBounds.Left -lt $ViewBounds.Left
}

function Assert-OwnedNetworkEndpoints($NetworkList, [string] $Theme, [string] $Trace) {
    $resolvableId = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
    $missingId = 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb'
    $rows = @(Get-ListItems $NetworkList | Where-Object {
        Find-DescendantByExactName $_ 'podwin-smoke'
    })
    $row = if ($rows.Count -gt 0) { $rows[0] } else { $null }
    $endpointId = 'NetworkEndpoints_0123456789ab'
    $copyId = 'NetworkCopyId_0123456789ab'
    # A stacked row keeps its endpoints with the other fields, after the button that opens them.
    $stacked = Test-StackedRowsExpected 'NetworksColumnName' $NetworkList
    if ($stacked -and $row) { Set-StackedRowExpanded $row 'NetworkMore_' $true "$Theme owned network" }
    $resolvableCopyId = "NetworkEndpointCopyId_0123456789ab_$($resolvableId.Substring(0, 12))"
    $resolvableViewId = "NetworkEndpointViewContainer_0123456789ab_$($resolvableId.Substring(0, 12))"
    $missingCopyId = "NetworkEndpointCopyId_0123456789ab_$($missingId.Substring(0, 12))"
    $missingViewId = "NetworkEndpointViewContainer_0123456789ab_$($missingId.Substring(0, 12))"
    $endpoint = Wait-ForUiOptional { By-Id $endpointId } ($TimeoutSeconds * 1000)
    $copyButton = Wait-ForUiOptional { By-Id $copyId } ($TimeoutSeconds * 1000)
    if (-not $row -or -not $endpoint -or -not $copyButton) {
        [Console]::Error.WriteLine("NetworkEndpointsReachabilityFailed; Theme=$Theme; Row=$([bool]$row); Endpoint=$([bool]$endpoint); Copy=$([bool]$copyButton)")
        throw 'The owned network row did not expose its endpoints and Copy ID buttons.'
    }
    # The row has only just opened, and its button has no place before the next layout.
    $endpoint = Wait-InViewport { By-Id $endpointId } "$Theme network endpoints button" -PreserveFocus
    Assert-VisibleBounds $endpoint $window.Current.BoundingRectangle "$Theme network endpoints button"
    Assert-VisibleBounds $endpoint $NetworkList.Current.BoundingRectangle "$Theme network endpoints button in results list"
    $endpointsLabel = Wait-InViewport {
        Find-DescendantByIdPrefix $endpoint 'NetworksEndpointsLabel'
    } "$Theme network endpoints label"
    $copyIdLabel = Wait-InViewport {
        Find-DescendantByIdPrefix $copyButton 'NetworksCopyIdLabel'
    } "$Theme network Copy ID label"
    Assert-NativeSmokeTextElementFits $endpointsLabel "$Theme network endpoints label"
    Assert-NativeSmokeTextElementFits $copyIdLabel "$Theme network Copy ID label"
    $endpointsMeasurement = Get-UiDiagnosticValue { $endpointsLabel.Current.ItemStatus }
    $copyIdMeasurement = Get-UiDiagnosticValue { $copyIdLabel.Current.ItemStatus }
    Write-Host "MEASURED: $Theme network endpoints label $endpointsMeasurement"
    Write-Host "MEASURED: $Theme network Copy ID label $copyIdMeasurement"

    $row.SetFocus()
    $rowFocused = Wait-ForUiOptional {
        try { if ($row.Current.HasKeyboardFocus) { $row } } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 5000
    if (-not $rowFocused) {
        [Console]::Error.WriteLine("NetworkEndpointsTabFailed; Theme=$Theme; Step=RowFocus; Expected=podwin-smoke")
        throw 'The network row could not take keyboard focus for the Tab-order check.'
    }
    if ($stacked) {
        foreach ($stop in $copyId, 'NetworkActions_0123456789ab', 'NetworkMore_0123456789ab', $endpointId) {
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId $stop "$Theme stacked network row Tab stop $stop"
        }
    }
    else {
        try { Send-Chord ([uint16[]] @()) ([uint16] 0x09) }
        catch {
            [Console]::Error.WriteLine("NetworkEndpointsTabFailed; Theme=$Theme; Step=RowToEndpoints; Expected=$endpointId")
            throw
        }
        Assert-FocusedId $endpointId "$Theme network endpoints button after Tab from the row"
        try { Send-Chord ([uint16[]] @()) ([uint16] 0x09) }
        catch {
            [Console]::Error.WriteLine("NetworkEndpointsTabFailed; Theme=$Theme; Step=EndpointsToCopy; Expected=$copyId")
            throw
        }
        Assert-FocusedId $copyId "$Theme network Copy ID button after Tab from endpoints"
    }

    Assert-InfoFlyoutKeyboard $endpointId '2 endpoints on network podwin-smoke' @(
        ((Get-ResourceValue 'NetworksEndpointsTitle') -f 'podwin-smoke'),
        (Get-ResourceValue 'NetworksEndpointsHelp'),
        'smoke-endpoint', 'missing-endpoint'
    ) "$Theme network endpoints"
    Assert-Calls 0 $Trace

    $endpoint.SetFocus()
    Assert-FocusedId $endpointId "$Theme network endpoints button before endpoint actions"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $resolvableCopy = Wait-ForUi { By-Id $resolvableCopyId } "$Theme resolvable endpoint Copy ID"
    $resolvableView = Wait-ForUi { By-Id $resolvableViewId } "$Theme resolvable endpoint View in Containers"
    $missingCopy = Wait-ForUi { By-Id $missingCopyId } "$Theme missing endpoint Copy ID"
    $missingView = Wait-ForUi { By-Id $missingViewId } "$Theme missing endpoint View in Containers"

    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $findRenderedId = {
        param([string] $FullId)
        $presenter = Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout'
        if (-not $presenter) { return }
        foreach ($candidate in @($presenter.FindAll(
                [System.Windows.Automation.TreeScope]::Descendants, $textCondition))) {
            $rendered = try { Read-ElementText $candidate } catch { '' }
            if ($rendered -ceq $FullId.Substring(0, 12) -and
                $candidate.Current.Name.Contains($FullId)) { return $candidate }
        }
    }
    $resolvableRenderedId = Wait-ForUi {
        & $findRenderedId $resolvableId
    } "$Theme resolvable endpoint 12-character ID"
    $missingRenderedId = Wait-ForUi {
        & $findRenderedId $missingId
    } "$Theme missing endpoint 12-character ID"
    if ((Read-ElementText $resolvableRenderedId).Length -ne 12 -or
        (Read-ElementText $missingRenderedId).Length -ne 12 -or
        (Read-ElementText $resolvableRenderedId) -eq $resolvableId -or
        (Read-ElementText $missingRenderedId) -eq $missingId) {
        throw "$Theme endpoint rows rendered a full container ID instead of exactly 12 characters."
    }
    if (-not $resolvableRenderedId.Current.Name.Contains($resolvableId) -or
        -not $missingRenderedId.Current.Name.Contains($missingId) -or
        -not $resolvableCopy.Current.Name.Contains($resolvableId)) {
        throw "$Theme endpoint row did not retain its full ID in the accessible name and Copy ID target."
    }
    Write-Host "PASS: $Theme endpoint rows render exactly 12-character monospace IDs with full IDs retained for accessibility; no 64-character row text."

    if (-not $resolvableCopy.Current.IsEnabled -or -not $resolvableView.Current.IsEnabled) {
        throw "NetworkEndpointTabBlocked; Theme=$Theme; CopyEnabled=$($resolvableCopy.Current.IsEnabled); ViewEnabled=$($resolvableView.Current.IsEnabled); CopyId=$resolvableId"
    }
    $resolvableCopy.SetFocus()
    Assert-FocusedId $resolvableCopyId "$Theme endpoint Copy ID focus before Tab"
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId $resolvableViewId "$Theme endpoint View in Containers after Copy ID"
    Send-Chord ([uint16[]] @(0x10)) ([uint16] 0x09)
    Assert-FocusedId $resolvableCopyId "$Theme endpoint Copy ID after Shift+Tab from View in Containers"
    if (-not (Test-EndpointActionOrder `
            $resolvableRenderedId.Current.BoundingRectangle `
            $resolvableCopy.Current.BoundingRectangle `
            $resolvableView.Current.BoundingRectangle `
            $RightToLeft)) {
        $direction = if ($RightToLeft) { 'right to left' } else { 'left to right' }
        throw "$Theme endpoint row did not order name, Copy ID, and View in Containers $direction."
    }
    Write-Host "PASS: $Theme endpoint keyboard order is name, Copy ID, then View in Containers; Shift+Tab reverses from View in Containers to Copy ID."

    if (-not $missingCopy.Current.IsEnabled -or $missingView.Current.IsEnabled) {
        [Console]::Error.WriteLine("NetworkEndpointMissingContainerFailed; Theme=$Theme; CopyEnabled=$($missingCopy.Current.IsEnabled); ViewEnabled=$($missingView.Current.IsEnabled)")
        throw "$Theme missing-container endpoint did not keep Copy ID enabled and View in Containers disabled."
    }
    try { $missingView.SetFocus() } catch { }
    if ($missingView.Current.HasKeyboardFocus) {
        throw "$Theme disabled missing-container endpoint unexpectedly accepted keyboard focus."
    }
    $missingInvoke = $null
    if ($missingView.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $missingInvoke)) {
        try { $missingInvoke.Invoke() } catch { }
    }
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Theme missing-container View in Containers is disabled; focus and invocation attempts made zero runtime calls."

    $missingCopy.SetFocus()
    Assert-FocusedId $missingCopyId "$Theme last endpoint control before Tab leaves the repeater"
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    $focusAfterEndpointRepeater = Wait-ForUiOptional {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and
                $focused.Current.AutomationId -eq 'PodWinInfoFlyout') { $focused }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 5000
    if (-not $focusAfterEndpointRepeater) {
        $focused = try {
            [System.Windows.Automation.AutomationElement]::FocusedElement
        }
        catch { $null }
        $focusedDetails = Format-FocusedElementFailureDetails $focused
        [Console]::Error.WriteLine(
            "NetworkEndpointsTabExitFailed; Theme=$Theme; $focusedDetails; LastControl=$missingCopyId")
        throw "$Theme Tab from the last endpoint control did not leave the endpoint repeater."
    }
    Write-Host "PASS: $Theme Tab from the last endpoint control left the endpoint repeater."

    $revisitedEndpoint = Wait-ForUiOptional { By-Id $endpointId } ($TimeoutSeconds * 1000)
    if (-not $revisitedEndpoint) { throw "$Theme network endpoint button disappeared after the Tab-out check." }
    $revisitedEndpoint.SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $resolvableView = Wait-ForUi { By-Id $resolvableViewId } "$Theme reopened endpoint View in Containers"
    $resolvableView.SetFocus()
    Assert-FocusedId $resolvableViewId "$Theme endpoint View in Containers before keyboard activation"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.Name -ceq 'Containers' -and (By-Id 'ContainersPageReady')) { $title }
    } "$Theme endpoint View in Containers destination"
    $containerFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ContainerFilter.AutomationProperties.Name')
    $filter = Wait-ForUi { Get-FilterEdit 'ContainerFilter' $containerFilterName } `
        "$Theme Containers filter after endpoint navigation"
    $filterValue = $filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($filterValue -cne $resolvableId) {
        throw "$Theme endpoint navigation filtered Containers to '$filterValue' instead of '$resolvableId'."
    }
    $containerList = Wait-ForUi { By-Id 'ContainerInventory' } "$Theme endpoint container inventory"
    $containerRow = Wait-ForUi { Find-RowByText $containerList 'smoke-endpoint' } `
        "$Theme endpoint container row"
    $selection = $containerRow.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if (-not $selection.Current.IsSelected) {
        throw "$Theme endpoint View in Containers did not select the resolved container row."
    }
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Theme endpoint View in Containers filtered to the full ID, selected the row, and made zero runtime calls."

    (Wait-ForUi { By-Id 'NavigateNetworks' } "$Theme Networks navigation after endpoint View in Containers").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $freshEndpoint = Wait-ForUi { By-Id $endpointId } "$Theme fresh endpoint flyout button after navigation"
    $freshEndpoint.SetFocus()
    Assert-FocusedId $endpointId "$Theme fresh network endpoint button"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $resolvableCopy = Wait-ForUi { By-Id $resolvableCopyId } "$Theme fresh endpoint Copy ID"
    $beforeClipboard = Get-UiDiagnosticItemStatus
    $beforeClipboardMatch = [regex]::Match(
        $beforeClipboard, '(?:^|;)EndpointClipboardWrites=(?<Writes>\d+)(?:;|$)')
    $beforeClipboardWrites = if ($beforeClipboardMatch.Success) {
        [int]$beforeClipboardMatch.Groups['Writes'].Value
    } else { throw "$Theme endpoint clipboard write count was missing before Copy ID." }
    $resolvableCopy.SetFocus()
    Assert-FocusedId $resolvableCopyId "$Theme endpoint Copy ID focus"
    # In the owned-session journey the listener that checked the silent reopen is still running, so this announcement is
    # the proof that the same listener hears. Started here alone, it is stopped here in any case.
    Start-LiveRegionListener
    try {
        $copyMark = Get-LiveRegionMark
        Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
        $null = Wait-ForUi {
            $status = Get-UiDiagnosticItemStatus
            $clipboardMatch = [regex]::Match(
                $status, '(?:^|;)EndpointClipboard=(?<Id>[0-9a-f]{64});EndpointClipboardWrites=(?<Writes>\d+)(?:;|$)')
            if ($clipboardMatch.Success -and $clipboardMatch.Groups['Id'].Value -ceq $resolvableId -and
                [int]$clipboardMatch.Groups['Writes'].Value -eq $beforeClipboardWrites + 1) { $resolvableCopy }
        } "$Theme endpoint Copy ID full clipboard projection"
        Assert-Calls 0 $Trace
        Assert-LiveRegionAnnouncedOnce 'NetworksCopyStatus' `
            ((Get-ExpectedUiText (Get-ResourceValue 'NetworksEndpointCopyIdCopied')) -f 'smoke-endpoint') `
            "$Theme network endpoint Copy ID" -Since $copyMark -Final
    }
    finally {
        Stop-LiveRegionListener
    }
    Write-Host "PASS: $Theme endpoint Copy ID projected the full 64-character ID through the fake clipboard seam with zero runtime calls."

}

function Assert-NetworkColumnAlignment($NetworkList) {
    if (Test-StackedRowsExpected 'NetworksColumnName' $NetworkList) {
        $row = Wait-ForUi { Find-RowByText $NetworkList 'podwin-smoke' } 'the stacked owned network row'
        Assert-StackedRow 'NetworksColumnName' $NetworkList $row
        return
    }
    $cells = @(
        @{ Header = 'NetworksColumnName'; GetCell = { By-Name 'podwin-smoke' }; Label = 'Name' },
        @{ Header = 'NetworksColumnDriverScope'; GetCell = { By-Name 'bridge / local' }; Label = 'Driver / Scope' },
        @{ Header = 'NetworksColumnId'; GetCell = { By-Name '0123456789ab' }; Label = 'ID' },
        @{ Header = 'NetworksColumnEndpoints'; GetCell = { By-Id 'NetworkEndpoints_0123456789ab' }; Label = 'Endpoints' },
        @{ Header = 'NetworksColumnActions'; GetCell = { By-Id 'NetworkCopyId_0123456789ab' }; Label = 'Actions' }
    )
    $alignmentTolerance = 2 * (Get-NativeScale).Rasterization
    foreach ($column in $cells) {
        $header = Wait-ForUi { By-Id $column.Header } "$($column.Label) network column header"
        $cell = Wait-ForUi $column.GetCell "$($column.Label) network row cell"
        Assert-VisibleBounds $header $window.Current.BoundingRectangle "$($column.Label) network column header"
        Assert-VisibleBounds $cell $NetworkList.Current.BoundingRectangle "$($column.Label) network row cell"
        if ($header.Current.BoundingRectangle.Bottom -gt $NetworkList.Current.BoundingRectangle.Top + 2) {
            throw "$($column.Label) network header overlaps the scrolling results list."
        }
        $delta = if ($RightToLeft) {
            [Math]::Abs($header.Current.BoundingRectangle.Right - $cell.Current.BoundingRectangle.Right)
        } else {
            [Math]::Abs($header.Current.BoundingRectangle.Left - $cell.Current.BoundingRectangle.Left)
        }
        if ($delta -gt $alignmentTolerance) {
            $deltaDip = $delta / (Get-NativeScale).Rasterization
            [Console]::Error.WriteLine("NetworkColumnAlignmentFailed; Column=$($column.Label); Delta=$deltaDip; Header=$($header.Current.BoundingRectangle); Cell=$($cell.Current.BoundingRectangle); List=$($NetworkList.Current.BoundingRectangle)")
            throw "$($column.Label) network header and row are misaligned by $deltaDip DIP."
        }
    }
    Write-Host 'PASS: Networks column headers are pinned outside the list and align with every row cell within 2 DIP.'
}

function Assert-ImagesUsageInfo([string] $Theme, [int] $Calls, [string] $Trace) {
    Initialize-KeyboardInput
    Assert-InfoFlyoutKeyboard 'ImagesUsageInfo' 'About image usage counts' @(
        (Get-ResourceValue 'ImagesUsageNote')
    ) "$Theme image usage counts"
    Assert-Calls $Calls $Trace
    Write-Host "PASS: $Theme About image usage counts opened by Enter and preserved the runtime trace."
}

function Get-SelectionItemFromAncestor(
    [System.Windows.Automation.AutomationElement] $Element,
    [string] $Description) {
    $selectionItem = $null
    while ($Element -and -not $Element.TryGetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selectionItem)) {
        $Element = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)
    }
    if (-not $selectionItem) { throw "$Description does not expose a selectable ancestor." }
    return $selectionItem
}

function Prepare-CloseWithDialogOwnedSession {
    $script:phase = 'close-with-owned-dialog fixture setup'
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'close with owned dialog create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'close with owned dialog create consent'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'close with owned dialog created and connected session' `
        'Connected · PodWin session'

    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    Open-SessionFlyout
    Invoke-Button 'DiscoverButton'
    Open-SessionFlyout
    $picker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'close with owned dialog session picker after Discover'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'close with owned dialog external UI smoke session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'close with owned dialog external connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · UI smoke'
}

function Prepare-CloseWithDialogConsentOwner {
    $script:phase = 'close-with-consent owner fixture setup'
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'close with consent owner create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'close with consent owner create consent'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'close with consent owner created and connected session' `
        'Connected · PodWin session'
    Assert-SessionStatusName 'Connected · PodWin session'
}

function Open-CloseWithDialog([string] $DialogKind, [switch] $Fast, [switch] $OwnedSession) {
    Initialize-KeyboardInput
    switch ($DialogKind) {
        'UserGuideDialog' {
            Open-AboutUserGuide
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'UserGuideSections' } 'UserGuideDialog for close-with-dialog'
            }
        }
        'ContainerDetailsDialog' {
            if (-not $OwnedSession) {
                $containersItem = Wait-ForUi { By-Id 'NavigateContainers' } 'Containers before close-with-dialog'
                $containersItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
                (Wait-ForUi { By-Name 'UI smoke' } 'close-with-dialog fake session').
                    GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                Invoke-Button 'ConnectButton'
                Invoke-Button 'PrimaryButton'
            }
            (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers for close-with-dialog').
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $null = Wait-ForUi { By-IdPrefix 'ContainerDetails_' } 'container details opener'
            Invoke-Button 'ContainerDetails_' -Prefix
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'ContainerDetailsTabs' } 'ContainerDetailsDialog for close-with-dialog'
            }
        }
        'ImageDetailsDialog' {
            if (-not $OwnedSession) {
                $containersItem = Wait-ForUi { By-Id 'NavigateContainers' } 'Containers before image close-with-dialog'
                $containersItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
                (Wait-ForUi { By-Name 'UI smoke' } 'close-with-dialog fake session for image').
                    GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                Invoke-Button 'ConnectButton'
                Invoke-Button 'PrimaryButton'
            }
            Select-Navigation 'NavigateImages' 'Images before close-with-dialog'
            $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'image inventory before close-with-dialog'
            $smokeImage = Wait-ForUi {
                $row = Find-RowByText $imageList 'smoke'
                if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
            } 'smoke image before close-with-dialog'
            (Get-SelectionItemFromAncestor $smokeImage 'The smoke image row').Select()
            Invoke-Button 'ImagesRowActions_' -Prefix
            Invoke-Button 'ImageDetailsAction_' -Prefix -Popup
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'ImageDetailsDialog for close-with-dialog'
            }
        }
        'CommandPaletteDialog' {
            $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'close-with-dialog focus anchor'
            $anchor.SetFocus()
            Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'CommandPaletteDialog for close-with-dialog'
            }
        }
        'ConsentDialog' {
            if (-not $OwnedSession) {
                throw 'ConsentDialog requires -CloseDialogOwnedSession.'
            }
            Open-SessionFlyout
            Invoke-Button 'TerminateOwnedSessionButton'
            $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'ConsentDialog for close-with-dialog'
            $null = Wait-ConsentPrimaryWithoutSessionFlyout 'ConsentDialog for close-with-dialog'
        }
        default { throw "Unknown close-with-dialog kind '$DialogKind'." }
    }
}

# Create network. A person opens the form from the toolbar, so the harness does too. A form, a refusal and Cancel dispatch
# nothing, and every command that is dispatched is dispatched once. The traces are the ones that the same services leave
# on the same fake; NativeSmokeNetworkCreateTests pins every one of them.
function Test-NetworkCreateText([string] $Id, [string] $Message) {
    try {
        $element = By-Id $Id
        [bool] ($element -and $element.Current.Name -ceq $Message -and -not $element.Current.IsOffscreen)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

function Test-NetworkCreateReview([bool] $Enabled) {
    try {
        $review = By-Id 'NetworkCreateReview'
        [bool] ($review -and $review.Current.IsEnabled -eq $Enabled)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

function Get-NetworkCreateText([string] $Key, [object[]] $Values = @()) {
    $text = Get-ExpectedUiText (Get-ResourceValue $Key)
    if ($Values.Count -gt 0) { $text -f $Values } else { $text }
}

function Open-NetworkCreateForm {
    Invoke-Button 'NetworksCreateButton'
    $null = Wait-ForUi { By-Id 'NetworkCreateDialog' } 'the Create network form'
    $needsName = Get-NetworkCreateText 'NetworkCreateErrorNameRequired'
    $null = Wait-ForUi { Test-NetworkCreateText 'NetworkCreateReviewHint' $needsName } 'the reason that Review is disabled in a new Create network form'
    $null = Wait-ForUi { Test-NetworkCreateReview $false } 'Review disabled in a new Create network form'
}

function Close-NetworkCreateForm {
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id 'NetworkCreateDialog') } 'Esc to close the Create network form without effect'
}

# The advanced group is closed until it is opened, and its fields are not on screen before.
function Expand-NetworkCreateAdvanced {
    $group = Wait-ForUi { By-Id 'NetworkCreateAdvanced' } 'the advanced settings of the Create network form'
    $pattern = $group.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $pattern.Expand()
    }
    $null = Wait-ForUi { By-Id 'NetworkCreateSubnet' } 'the subnet box of the Create network form'
}

# The field has the focus when it gets its value, like when a person types, so that a message that appears beside it is
# brought into view.
function Set-NetworkCreateField([string] $Id, [string] $Value) {
    $box = Wait-ForUi { By-Id $Id } "the $Id box"
    $box.SetFocus()
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value)
}

function Set-NetworkCreateToggle([string] $Id, [bool] $On) {
    $box = Wait-ForUi { By-Id $Id } "the $Id check box"
    $pattern = $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $isOn = $pattern.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
    if ($isOn -ne $On) { $pattern.Toggle() }
}

# How often a form shows a text. Every element is looked at, in view or not, because a second copy that is scrolled away is
# still a second copy.
function Get-FormTextCount([string] $DialogId, [string] $Text) {
    $dialog = Wait-ForUi { By-Id $DialogId } "the $DialogId form"
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text),
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Text))
    $dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition).Count
}

# How high the visible part of an element in a form is, or 0 while none of it shows.
function Get-FormVisibleHeight([string] $ScrollId, [string] $Id) {
    $viewer = By-Id $ScrollId
    $element = By-Id $Id
    if ($viewer -and $element -and
        (Test-VisibleBounds $element $viewer.Current.BoundingRectangle -UseRoundingTolerance)) {
        $element.Current.BoundingRectangle.Height
    } else { 0.0 }
}

# How high an element in a form is as a whole. UI Automation reports only the visible part, so the form is scrolled in small
# steps, up for an element that may be cut off at the top and down for one that may be cut off at the bottom, until that
# edge of the element is clear of the edge of the form or the form is at its end.
function Measure-FormWholeHeight([string] $ScrollId, [string] $Id, [ValidateSet('Up', 'Down')] [string] $Way) {
    $step = 16 * (Get-NativeScale).Rasterization
    $highest = 0.0
    foreach ($attempt in 1..150) {
        $viewer = Wait-ForUi { By-Id $ScrollId } "the scrolling part $ScrollId"
        $view = $viewer.Current.BoundingRectangle
        $height = Get-FormVisibleHeight $ScrollId $Id
        $highest = [Math]::Max($highest, $height)
        if ($height -gt 0) {
            $element = Wait-ForUi { By-Id $Id } "$Id while the form is measured"
            $bounds = $element.Current.BoundingRectangle
            if ($Way -eq 'Up' -and $bounds.Top -gt $view.Top + 1) { return $highest }
            if ($Way -eq 'Down' -and $bounds.Bottom -lt $view.Bottom - 1) { return $highest }
        }
        $scroll = $null
        if (-not $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -or
            -not $scroll.Current.VerticallyScrollable) { return $highest }
        $percent = $scroll.Current.VerticalScrollPercent
        if (($Way -eq 'Up' -and $percent -le 0.01) -or ($Way -eq 'Down' -and $percent -ge 99.99)) { return $highest }
        $range = $view.Height * (100 / $scroll.Current.VerticalViewSize - 1)
        $change = 100 * $step / $range
        $next = if ($Way -eq 'Up') { $percent - $change } else { $percent + $change }
        $scroll.SetScrollPercent(
            [System.Windows.Automation.ScrollPattern]::NoScroll, [Math]::Min(100, [Math]::Max(0, $next)))
        Start-Sleep -Milliseconds 120
    }
    throw "The whole height of $Id could not be measured."
}

# A field that is refused, in any of the three forms. The reason is shown once, beside the field, and the help of the field
# gives way to it. The line next to Review names the field, and its link goes there from anywhere in the form: the focus is
# put on Cancel first and the form is scrolled away from the field, the link is chosen, and then the field has the focus and
# lies wholly in view with its reason. Only where the two are taller than the form, as measured, is the whole reason enough.
# $FormPrefix is NetworkCreate, VolumeCreate or NetworkAttach.
function Assert-FormFieldRefused(
    [string] $FormPrefix, [string] $Field, [string] $Message, [string] $LabelKey, [string] $Label) {
    $fieldId = "$FormPrefix$Field"
    $errorId = "${fieldId}Error"
    $hintId = "${FormPrefix}ReviewHint"
    $linkId = "${FormPrefix}ReviewLink"
    $scrollId = "${FormPrefix}Scroll"
    $hint = Get-NetworkCreateText 'FormReviewHintField' @((Get-NetworkCreateText $LabelKey))
    $linkName = Get-NetworkCreateText 'FormReviewLinkName' @((Get-NetworkCreateText $LabelKey))
    $null = Wait-ForUi { Test-NetworkCreateText $hintId $hint } "the line next to Review that names the field of the $Label"
    $null = Wait-ForUi {
        $element = By-Id $errorId
        if ($element -and $element.Current.Name -ceq $Message) { $element }
    } "the $Label message in $errorId"
    $count = Get-FormTextCount "${FormPrefix}Dialog" $Message
    if ($count -ne 1) { throw "The $Label message was shown $count times in the form, not once." }
    if (By-Id "${fieldId}Help") { throw "The help of $fieldId was still shown beside its message for the $Label." }

    # The last move of the message that has just appeared is over before the form is scrolled away from it.
    Start-Sleep -Milliseconds 600
    $cancel = Wait-ForUi { By-Id 'CloseButton' } "Cancel in the form of the $Label"
    $cancel.SetFocus()
    Assert-FocusedId 'CloseButton' "the focus on Cancel before the link of the $Label"
    $viewer = Wait-ForUi { By-Id $scrollId } "the scrolling part of the form of the $Label"
    $scroll = $null
    if ($viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) {
        $away = if ($scroll.Current.VerticalScrollPercent -gt 50) { 0 } else { 100 }
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $away)
    }
    $link = Wait-ForUi {
        $element = By-Id $linkId
        if ($element -and $element.Current.Name -ceq $linkName) { $element }
    } "the link to the field of the $Label"
    Assert-VisibleBounds $link $window.Current.BoundingRectangle "the link to the field of the $Label"
    $link.SetFocus()
    Assert-FocusedId $linkId "the link of the $Label takes the focus"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-FocusWithin $fieldId "the field of the $Label after its link"
    $null = Wait-ForUi { (Get-FormVisibleHeight $scrollId $errorId) -gt 0 } "the reason of the $Label in view after the link"
    # It has to stay there: a scroll that comes late must not carry the reason out of view again.
    Start-Sleep -Milliseconds 1000
    $viewer = Wait-ForUi { By-Id $scrollId } "the scrolling part of the form of the $Label after the link"
    $viewHeight = $viewer.Current.BoundingRectangle.Height
    $reveal = Get-UiDiagnosticValue { $viewer.Current.ItemStatus }
    $reasonShown = Get-FormVisibleHeight $scrollId $errorId
    $fieldShown = Get-FormVisibleHeight $scrollId $fieldId
    $scroll = $null
    $canScroll = $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable
    $place = if ($canScroll) { $scroll.Current.VerticalScrollPercent }
    $reasonWhole = Measure-FormWholeHeight $scrollId $errorId 'Down'
    $fieldWhole = Measure-FormWholeHeight $scrollId $fieldId 'Up'
    if ($canScroll) { $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $place) }
    $heights = "field $fieldShown of $fieldWhole, reason $reasonShown of $reasonWhole, form $viewHeight pixels. $reveal"
    if ($reasonShown -le 0 -or $reasonShown -lt $reasonWhole - 2) {
        throw "The whole reason of the $Label was not in view after the link: $heights"
    }
    # The field and its reason are 4 DIP apart.
    $together = $fieldWhole + $reasonWhole + 4 * (Get-NativeScale).Rasterization
    if ($fieldWhole -le 0 -or ($fieldShown -lt $fieldWhole - 2 -and $together -lt $viewHeight - 2)) {
        throw "The field of the $Label was not wholly in view with its reason after the link: $heights"
    }
}

# One value, one message: the reason beside the field, its name next to Review, and Review stays off.
function Assert-NetworkCreateMessage(
    [string] $FieldId, [string] $Value, [string] $Message, [string] $LabelKey, [string] $Label) {
    Set-NetworkCreateField $FieldId $Value
    Assert-FormFieldRefused 'NetworkCreate' $FieldId.Substring('NetworkCreate'.Length) $Message $LabelKey $Label
    $null = Wait-ForUi { Test-NetworkCreateReview $false } "Review disabled for the $Label"
}

function Assert-NetworkCreateRefusals([string] $Trace) {
    $nameError = 'NetworkCreateNameError'
    Open-NetworkCreateForm
    Assert-NetworkCreateMessage 'NetworkCreateName' 'podwin-smoke' (Get-NetworkCreateText 'NetworkCreateErrorNameExists' @('podwin-smoke')) 'FormLabelNetworkName' 'taken name'
    Assert-NetworkCreateMessage 'NetworkCreateName' 'bridge' (Get-NetworkCreateText 'NetworkCreateErrorNameReserved' @('bridge')) 'FormLabelNetworkName' 'name that WSLc keeps'
    Assert-NetworkCreateMessage 'NetworkCreateName' '-bad' (Get-NetworkCreateText 'NetworkCreateErrorNameInvalid') 'FormLabelNetworkName' 'name that starts with a hyphen'
    Save-DetailsScreenshot 'network-create-refused'
    Set-NetworkCreateField 'NetworkCreateName' 'zz-net'
    $null = Wait-ForUi { Test-NetworkCreateReview $true } 'Review enabled for a valid name'
    $null = Wait-ForUi { -not (By-Id $nameError) -and -not (By-Id 'NetworkCreateReviewHint') } 'the messages to clear for a valid name'

    Expand-NetworkCreateAdvanced
    Assert-NetworkCreateMessage 'NetworkCreateSubnet' '10.20.0.5/24' (Get-NetworkCreateText 'NetworkCreateErrorSubnetHostBits') 'FormLabelSubnet' 'subnet with host bits'
    Save-DetailsScreenshot 'network-create-invalid-subnet'
    Assert-NetworkCreateMessage 'NetworkCreateSubnet' 'nope' (Get-NetworkCreateText 'NetworkCreateErrorSubnetInvalid') 'FormLabelSubnet' 'subnet that is no address'
    Set-NetworkCreateField 'NetworkCreateSubnet' '10.20.0.0/24'
    Assert-NetworkCreateMessage 'NetworkCreateGateway' '10.30.0.1' (Get-NetworkCreateText 'NetworkCreateErrorGatewayOutside' @('10.20.0.0/24')) 'FormLabelGateway' 'gateway outside the subnet'
    Set-NetworkCreateField 'NetworkCreateGateway' ''
    Assert-NetworkCreateMessage 'NetworkCreateSubnet' 'fd00:1::/64' (Get-NetworkCreateText 'NetworkCreateErrorIpv6Required') 'FormLabelSubnet' 'IPv6 subnet without IPv6'
    Set-NetworkCreateField 'NetworkCreateSubnet' ''
    Assert-NetworkCreateMessage 'NetworkCreateOptions' 'broken' (Get-NetworkCreateText 'NetworkCreateErrorOptionInvalid' @(1)) 'FormLabelDriverOptions' 'driver option without an equals sign'
    Set-NetworkCreateField 'NetworkCreateOptions' ''
    $null = Wait-ForUi { Test-NetworkCreateReview $true } 'Review enabled again once every field is valid'
    $null = Wait-ForUi { -not (By-Id 'NetworkCreateReviewHint') } 'the messages to clear once every field is valid'
    Close-NetworkCreateForm
    Assert-Calls 0 $Trace
    Write-Host 'PASS: the Create network form refused a taken name, a name that WSLc keeps, a bad name, a subnet with host bits, a gateway outside the subnet, an IPv6 subnet without IPv6 and a bad driver option once beside the field, led to each field from the link next to Review, and dispatched nothing.'
}

# At the smallest window the reason that Review is off stays in view, with Review and Cancel beside it, however tall the
# text is. The form with its advanced settings open is the longest one.
function Assert-NetworkCreateFormFitsTheWindow {
    Open-NetworkCreateForm
    Set-NetworkCreateField 'NetworkCreateName' 'zz-net'
    Expand-NetworkCreateAdvanced
    Set-NetworkCreateField 'NetworkCreateOptions' 'broken'
    Assert-FormFieldRefused 'NetworkCreate' 'Options' (Get-NetworkCreateText 'NetworkCreateErrorOptionInvalid' @(1)) `
        'FormLabelDriverOptions' 'driver option without an equals sign at 900 x 640'
    $bounds = $window.Current.BoundingRectangle
    foreach ($id in 'NetworkCreateReviewHint', 'NetworkCreateReviewLink', 'NetworkCreateReview', 'CloseButton') {
        $element = Wait-ForUi { By-Id $id } "$id in the Create network form"
        Assert-VisibleBounds $element $bounds "the Create network form's $id"
    }
    Save-DetailsScreenshot 'network-create-form-minimum'
    Set-NetworkCreateField 'NetworkCreateOptions' ''
    Assert-NetworkCreateMessage 'NetworkCreateSubnet' '10.20.0.5/24' (Get-NetworkCreateText 'NetworkCreateErrorSubnetHostBits') 'FormLabelSubnet' 'subnet with host bits at 900 x 640'
    Save-DetailsScreenshot 'network-create-invalid-subnet-minimum'
    Close-NetworkCreateForm
    Write-Host 'PASS: at 900 x 640 the Create network form shows why Review is off, with Review and Cancel, wholly inside the window.'
}

function Open-NetworkCreateReview(
    [string] $Name, [string] $Subnet = '', [string] $Gateway = '', [bool] $Internal = $false, [string] $Options = '') {
    Open-NetworkCreateForm
    Set-NetworkCreateField 'NetworkCreateName' $Name
    if ($Subnet -or $Gateway -or $Internal -or $Options) {
        Expand-NetworkCreateAdvanced
        if ($Subnet) { Set-NetworkCreateField 'NetworkCreateSubnet' $Subnet }
        if ($Gateway) { Set-NetworkCreateField 'NetworkCreateGateway' $Gateway }
        if ($Internal) { Set-NetworkCreateToggle 'NetworkCreateInternal' $true }
        if ($Options) { Set-NetworkCreateField 'NetworkCreateOptions' $Options }
    }
    $null = Wait-ForUi { Test-NetworkCreateReview $true } "Review enabled for $Name"
    Invoke-Button 'NetworkCreateReview'
    $title = Get-NetworkCreateText 'NetworksCreateConsentTitle' @($Name)
    $null = Wait-ForUi { Visible-Name $title } "the Create network review for $Name"
    Assert-FocusedId 'CloseButton' "Cancel is the default action in the review of $Name"
}

function Assert-NetworkCreateReviewValues([string[]] $Expected, [string] $Label) {
    for ($index = 0; $index -lt $Expected.Count; $index++) {
        $want = $Expected[$index]
        $null = Wait-ForUi {
            $value = By-Id "ConsentFieldValue$index"
            $value -and ((Read-ElementText $value) -ceq $want)
        } "the $Label review value $index '$want'"
    }
    if (By-Id "ConsentFieldValue$($Expected.Count)") {
        throw "The $Label review showed more values than the command sends."
    }
}

# Cancel in the review changes nothing and leaves no result.
function Assert-NetworkCreateCanceled(
    [hashtable] $Fields, [string[]] $Expected, [string] $Explanation, [string] $Trace, [string] $Label) {
    Open-NetworkCreateReview @Fields
    Assert-NetworkCreateReviewValues $Expected $Label
    $null = Wait-ForUi { Visible-Name $Explanation } "the $Label review explanation"
    Save-DetailsScreenshot "network-create-review-$Label"
    Invoke-Button 'CloseButton'
    $title = Get-NetworkCreateText 'NetworksCreateConsentTitle' @($Fields.Name)
    $null = Wait-ForUi { -not (Visible-Name $title) } "Cancel to close the $Label review"
    if (By-Id 'NetworksOutcome') { throw "Cancel in the $Label review left a result." }
    Assert-Calls 0 $Trace
    Write-Host "PASS: the $Label review named every value that is sent, Cancel was the default, and Cancel dispatched nothing."
}

function Confirm-NetworkCreate([hashtable] $Fields) {
    Open-NetworkCreateReview @Fields
    Invoke-Button 'PrimaryButton'
    $title = Get-NetworkCreateText 'NetworksCreateConsentTitle' @($Fields.Name)
    $null = Wait-ForUi { -not (Visible-Name $title) } "the review of $($Fields.Name) to close"
}

function Assert-NetworkCreateOutcome(
    [string] $Severity, [string] $Title, [string] $Message, [string] $Label, [switch] $OffersRefresh) {
    Assert-OperationOutcome 'NetworksOutcome' $Severity $Title $Message $Label -OffersRefresh:$OffersRefresh
}

# A network read always asks first, from the result as well as from the toolbar.
function Invoke-NetworkOutcomeRefresh {
    Invoke-Button 'NetworksOutcomeRefresh'
    $null = Wait-ForUi { Visible-Name (Get-OutcomeText 'NetworksConfirmTitle') } 'the network read consent from the result'
    Invoke-Button 'PrimaryButton'
}

# The new row is in the list and in view, and it can be deleted: nothing uses a network that was just made.
function Assert-NewNetworkRowShown([string] $Name) {
    $row = Wait-ForUi {
        try {
            $list = By-Id 'NetworkInventory'
            if ($list) { Find-RowByText $list $Name }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the new network row $Name in view"
    $list = Wait-ForUi { By-Id 'NetworkInventory' } 'the network list after the create'
    Assert-VisibleBounds $row $list.Current.BoundingRectangle "the new network row $Name in the list"
    $actions = Find-DescendantByIdPrefix $row 'NetworkActions_'
    $deleteId = $actions.Current.AutomationId.Replace('NetworkActions_', 'NetworkDelete_')
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $delete = Wait-ForUi { By-Id $deleteId } "the Delete action of the new network $Name"
    if (-not $delete.Current.IsEnabled) { throw "Delete was off for the new network $Name, which nothing uses." }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id $deleteId) } "the row menu of $Name to close"
}

function Assert-NetworkCreateJourney([string] $TraceAfterDelete) {
    $script:phase = 'Create network'
    $networkRead1 = 'owned:networks,owned:network-inspect,owned:containers,owned:container-inspect'
    $networkRead2 = 'owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect'
    $networkRead3 = 'owned:networks,owned:network-inspect,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect'
    $networkRead4 = 'owned:networks,owned:network-inspect,owned:network-inspect,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect'
    $yes = Get-NetworkCreateText 'NetworksCreateYes'
    $no = Get-NetworkCreateText 'NetworksCreateNo'
    $chosen = Get-NetworkCreateText 'NetworksCreateChosenByWslc'
    $plain = @{ Name = 'zz-plain' }
    $full = @{
        Name = 'zz-net'; Subnet = '10.20.0.0/24'; Gateway = '10.20.0.1'; Internal = $true
        Options = 'com.docker.network.driver.mtu=1400'
    }
    $plainValues = @('PodWin', 'zz-plain', 'bridge', $chosen, $chosen, $no, $no, (Get-NetworkCreateText 'NetworksCreateNone'))
    $fullValues = @('PodWin', 'zz-net', 'bridge', '10.20.0.0/24', '10.20.0.1', $yes, $no, 'com.docker.network.driver.mtu=1400')

    Assert-NetworkCreateRefusals $TraceAfterDelete
    Invoke-AtMinimumWindowSize { Assert-NetworkCreateFormFitsTheWindow } 'Create network form'
    Assert-NetworkCreateCanceled $plain $plainValues (Get-NetworkCreateText 'NetworksCreateExplanationOpen') `
        $TraceAfterDelete 'open'
    Assert-NetworkCreateCanceled $full $fullValues (Get-NetworkCreateText 'NetworksCreateExplanationInternal') `
        $TraceAfterDelete 'internal'

    $script:phase = 'Create network: every option'
    Confirm-NetworkCreate $full
    $createdNetTrace = "$TraceAfterDelete,gate:NetworkRemove,info,$networkRead1,owned:network-create:zz-net,gate:NetworkInspect,info,$networkRead2"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksCreateSucceeded' @('zz-net')) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'network Create'
    Assert-Calls 0 $createdNetTrace
    Assert-NewNetworkRowShown 'zz-net'
    Save-DetailsScreenshot 'network-created'

    $script:phase = 'Create network: a name that was taken meanwhile'
    Confirm-NetworkCreate @{ Name = 'zz-race' }
    $createdRaceTrace = "$createdNetTrace,gate:NetworkRemove,info,$networkRead2,owned:network-create:zz-race,gate:NetworkInspect,info,$networkRead2"
    Assert-NetworkCreateOutcome 'Error' (Get-NetworkCreateText 'NetworksCreateFailed') `
        (Get-NetworkCreateText 'NetworksCreateExistsDetail' @('zz-race')) 'Create of a name that was taken meanwhile'
    Assert-Calls 0 $createdRaceTrace

    $script:phase = 'Create network: an unknown result'
    Confirm-NetworkCreate @{ Name = 'zz-unknown' }
    $createdUnknownTrace = "$createdRaceTrace,gate:NetworkRemove,info,$networkRead2,owned:network-create:zz-unknown,gate:NetworkInspect,info,$networkRead2"
    $unknownMessage = (Get-NetworkCreateText 'NetworksCreateUnknownMissing' @('zz-unknown')) + ' ' +
        (Get-NetworkCreateText 'OutcomeRefreshed')
    Assert-NetworkCreateOutcome 'Warning' (Get-NetworkCreateText 'OutcomeUnknownTitle') $unknownMessage `
        'Create with an unknown result'
    Assert-Calls 0 $createdUnknownTrace

    $script:phase = 'Create network: a list that lags behind'
    Confirm-NetworkCreate @{ Name = 'zz-lag' }
    $createdLagTrace = "$createdUnknownTrace,gate:NetworkRemove,info,$networkRead2,owned:network-create:zz-lag,gate:NetworkInspect,info,$networkRead2"
    Assert-NetworkCreateOutcome 'Warning' (Get-NetworkCreateText 'NetworksCreateNotListedTitle' @('zz-lag')) `
        (Get-NetworkCreateText 'OutcomeRefreshNeeded') 'Create with a list that lags behind' -OffersRefresh
    Assert-Calls 0 $createdLagTrace
    Invoke-NetworkOutcomeRefresh
    $createdLagReadTrace = "$createdLagTrace,gate:NetworkInspect,info,$networkRead3"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksCreateSucceeded' @('zz-lag')) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Create after the list caught up'
    Assert-Calls 0 $createdLagReadTrace
    Assert-NewNetworkRowShown 'zz-lag'

    $script:phase = 'Create network: a failed refresh'
    Confirm-NetworkCreate @{ Name = 'zz-refresh-fails' }
    $createdFailedRefreshTrace = "$createdLagReadTrace,gate:NetworkRemove,info,$networkRead3,owned:network-create:zz-refresh-fails,gate:NetworkInspect,info,owned:networks-fail"
    $failedTitle = Get-NetworkCreateText 'OutcomeRefreshFailedTitle' @((Get-NetworkCreateText 'NetworksCreateSucceeded' @('zz-refresh-fails')))
    $failedMessage = Get-NetworkCreateText 'OutcomeRefreshNeeded'
    Assert-NetworkCreateOutcome 'Warning' $failedTitle $failedMessage 'Create with a failed refresh' -OffersRefresh
    Assert-Calls 0 $createdFailedRefreshTrace
    # The list closes with the focused row, and the search box above would scroll the result away.
    Assert-FocusedId 'NetworksOutcomeRefresh' 'keyboard focus on Refresh inventory after the network list closed'
    Save-DetailsScreenshot 'network-create-refresh-failed'
    Assert-OperationOutcomeAtMinimumSize 'NetworksOutcome' 'Warning' $failedTitle $failedMessage 'Create with a failed refresh'
    Invoke-NetworkOutcomeRefresh
    $createdRecoveredTrace = "$createdFailedRefreshTrace,gate:NetworkInspect,info,$networkRead4"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksCreateSucceeded' @('zz-refresh-fails')) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Create after Refresh inventory'
    Assert-Calls 0 $createdRecoveredTrace
    Assert-NewNetworkRowShown 'zz-refresh-fails'
    $script:networkCreateFinalTrace = $createdRecoveredTrace
    Write-Host 'PASS: Create network made a network with every option, refused a taken name, called an unknown result unknown, said when the list lagged or failed, and dispatched each command once.'
}

# Connect and Disconnect. Both start from a network: from its actions menu, and Disconnect also from its endpoint list. A
# dialog lists the containers of the session, a review follows, and only a confirmed review dispatches a command, once.
# NativeSmokeNetworkAttachTests pins every trace below on the same fake and the same services.
# Where Networks leaves its list at the smallest window, in three cases that are checked by themselves: the first open, a
# refresh with the focus in a row, and a dialog that closes. Each one prints its offset, viewport, scrollable height and row,
# so that a list that kept its scroll position is told apart from a layout that cuts a row off. UI Automation can report only
# the visible part of a row, so a row is whole when its height is also the height of a row that is known to be whole.
function Get-NetworksPlace($Row) {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'the scroll position of the Networks list'
    $status = [string] $title.Current.ItemStatus
    $list = Wait-ForUi { By-Id 'NetworkInventory' } 'the network list'
    [pscustomobject]@{
        Offset = Get-InventoryOffset $status 'NetworkInventory'
        Viewport = (Get-InventoryViewport $status 'NetworkInventory').Height
        Scrollable = Get-InventoryScrollableHeight $status 'NetworkInventory'
        List = $list.Current.BoundingRectangle
        Row = $Row.Current.BoundingRectangle
    }
}

function Assert-NetworksRowWhole([string] $Case, [string] $Name, [double] $WholeHeight = 0) {
    $null = Wait-ForStableOffset 'NetworkInventory'
    $row = Wait-ForUi {
        $list = By-Id 'NetworkInventory'
        if ($list) { Find-RowByTextAnywhere $list $Name }
    } "the row of $Name ($Case)"
    $place = Get-NetworksPlace $row
    Write-Host "MEASURED: Networks at 900 x 640, ${Case}: offset=$($place.Offset); viewport=$($place.Viewport); scrollable=$($place.Scrollable); row $Name=$($place.Row); list=$($place.List)"
    Assert-VisibleBounds $row $place.List "the row of $Name in Networks ($Case)" -UseRoundingTolerance
    if ($WholeHeight -gt 0 -and $place.Row.Height -lt $WholeHeight - 2) {
        throw "Networks cut off the row of $Name ($Case): $($place.Row.Height) of $WholeHeight pixels showed."
    }
    # UI Automation reports only the visible part of a row. Without a known height, a row that ends at the edge of a list that can
    # still scroll down may be cut off there.
    if ($WholeHeight -le 0 -and $place.Offset -lt $place.Scrollable - 1 -and $place.Row.Bottom -ge $place.List.Bottom - 1) {
        throw "The row of $Name in Networks ($Case) ended at the edge of the list, so it may be cut off."
    }
    $place
}

# The title bar can shorten the session state. Its whole text is the name of the button, and its tooltip.
function Assert-SessionStateSaidWhole([string] $Expected) {
    $button = Wait-ForUi { By-Id 'SessionStatusButton' } 'the session button at 900 x 640'
    if (-not $button.Current.Name.Contains((Get-ExpectedUiText $Expected))) {
        throw "The session button was named '$($button.Current.Name)' at 900 x 640, without '$Expected'."
    }
    if (-not $button.Current.IsKeyboardFocusable) { throw 'The session button did not take the keyboard focus.' }
}

# Case 1. The read that fills the list for the first time runs at the smallest window, so nothing has scrolled it.
function Assert-NetworksFirstOpenPlace {
    $place = Assert-NetworksRowWhole 'first open' 'podwin-empty'
    if ($place.Offset -ne 0) { throw "Networks opened its first list scrolled to $($place.Offset)." }
    Assert-SessionStateSaidWhole 'Session running (detached)'
    Save-DetailsScreenshot 'networks-minimum-first-open'
    Write-Host 'PASS: Networks at 900 x 640, first open: the list started at its first row, and that row was whole.'
}

# Cases 2 and 3, on the last row of a list that is longer than what shows. The row is scrolled partly out of view first, and
# the button that opens its menu keeps the focus of the dialog.
function Assert-NetworksKeepTheFocusedRowWhole([string] $Name) {
    $row = Get-NetworkRow $Name
    $row.SetFocus()
    $whole = (Assert-NetworksRowWhole 'focus in the row' $Name).Row.Height

    $list = Wait-ForUi { By-Id 'NetworkInventory' } 'the network list'
    $scroll = $null
    if ($list.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) {
        $place = Get-NetworksPlace $row
        $third = $whole / (Get-NativeScale).Rasterization / 3
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll,
            [Math]::Max(0, 100 * ($place.Offset - $third) / $place.Scrollable))
        $null = Wait-ForStableOffset 'NetworkInventory'
        $cut = Get-NetworksPlace $row
        Write-Host "MEASURED: Networks at 900 x 640, scrolled before the dialog: offset=$($cut.Offset); row $Name=$($cut.Row)"
    }
    $actions = Wait-ForUi { Find-DescendantByIdPrefix $row 'NetworkActions_' -IncludeOffscreen } "the actions button of $Name"
    $suffix = $actions.Current.AutomationId.Replace('NetworkActions_', '')
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id "NetworkConnect_$suffix" } "the actions menu of $Name"
    Invoke-Button "NetworkConnect_$suffix" -Popup
    $null = Wait-ForUi { By-Id 'NetworkAttachDialog' } "the Connect dialog of $Name"
    Assert-FocusWithin 'NetworkAttachDialog' "the focus in the Connect dialog of $Name"
    $null = Wait-ForUi { Test-NetworkCreateText 'NetworkAttachReviewHint' (Get-NetworkCreateText 'NetworkAttachHintChoose') } "the opened Connect dialog of $Name"
    Start-Sleep -Milliseconds 500
    Close-NetworkAttachPicker 'Connect'
    Assert-FocusWithin 'NetworkInventory' 'the focus back in the row after the dialog closed'
    $null = Assert-NetworksRowWhole 'a dialog closed' $Name $whole
    Save-DetailsScreenshot 'networks-minimum-dialog-closed'
    Write-Host 'PASS: Networks at 900 x 640, a dialog closed: the row that got the focus back was whole.'

    $row = Get-NetworkRow $Name
    $row.SetFocus()
    $before = Assert-NetworksRowWhole 'before a refresh' $Name $whole
    $null = Wait-ForUi { Test-FocusOnRow $Name } "the focus in the row of $Name before the refresh"
    # WinUI moves the focus to the button that UI Automation or an access key presses. The row had it just before.
    $refresh = Wait-ForUi {
        $button = By-Id 'NetworksRead'
        if ($button -and $button.Current.IsEnabled) { $button }
    } 'the enabled Refresh button at 900 x 640'
    $refresh.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { Visible-Name (Get-OutcomeText 'NetworksConfirmTitle') } 'the network read consent at 900 x 640'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (Visible-Name (Get-OutcomeText 'NetworksConfirmTitle')) } 'the network read consent to close at 900 x 640'
    try { $null = Wait-ForUi { Test-FocusOnRow $Name } "the focus back in the row of $Name after the refresh" }
    catch {
        $button = By-Id 'NetworksRead'
        throw "The focus did not come back to the row of $Name after the refresh. $(Get-UiDiagnosticValue { $button.Current.ItemStatus })"
    }
    # The list is put back for up to 1.5 seconds after the read (InventoryRefreshRestore.SettleMilliseconds).
    Start-Sleep -Milliseconds 1800
    if (-not (Test-FocusOnRow $Name)) { throw "The focus left the row of $Name while the list settled after the refresh." }
    $button = By-Id 'NetworksRead'
    $focusTrace = Get-UiDiagnosticValue { $button.Current.ItemStatus }
    Write-Host "MEASURED: Networks at 900 x 640, focus after a refresh: $focusTrace"
    $after = Assert-NetworksRowWhole 'a refresh' $Name $whole
    Write-Host "MEASURED: Networks at 900 x 640, a refresh: offset before=$($before.Offset); after=$($after.Offset)"
    Save-DetailsScreenshot 'networks-minimum-refreshed'
    Write-Host 'PASS: Networks at 900 x 640, a refresh: the row that has the focus was whole.'
}

# The full ID that the fake gives each container of the journey.
function Get-AttachContainerId([string] $Name) {
    $ids = @{
        'smoke-endpoint' = ('a' * 64); 'smoke-web' = ('d' * 64); 'smoke-stopped' = ('7' * 64); 'smoke-host' = ('e' * 64)
        'smoke-fails' = ('1' * 64); 'smoke-unknown' = ('2' * 64); 'smoke-lag' = ('3' * 64); 'smoke-refresh-fails' = ('4' * 64)
    }
    if (-not $ids.ContainsKey($Name)) { throw "The fake has no container named $Name." }
    $ids[$Name]
}

# The fake names a created network by the SHA-256 of its name, so the review's network ID is known.
function Get-SmokeNetworkId([string] $Name) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { (($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Name)) | ForEach-Object { $_.ToString('x2') }) -join '') }
    finally { $sha.Dispose() }
}

# The accessible name of a row says the name of its network first, then its kind. A row that is not realized has no cells, and
# that name is all that says whose row it is.
function Get-NetworkRowNamePrefix([string] $Name) {
    $format = Get-ExpectedUiText (Get-ResourceValue 'NetworksRowAccessibleName')
    $format.Substring(0, $format.IndexOf('{1}', [StringComparison]::Ordinal)) -f $Name
}

# A row of the list by its network, whether it is in view or not. Only the rows in view are children that are not offscreen, and
# a row that was scrolled out is still in the list. A row that is not realized has no cells, so its name says whose it is.
function Find-NetworkRowAnywhere($List, [string] $Name) {
    $row = Find-RowByTextAnywhere $List $Name
    if ($row) { return $row }
    $prefix = Get-NetworkRowNamePrefix $Name
    foreach ($item in Get-RealizedListItems $List) {
        if ($item.Current.Name.StartsWith($prefix, [StringComparison]::Ordinal)) { return $item }
    }
}

# The row of a network in the list, found by its name and scrolled to. The page leaves the list where its last change put it, at
# the new row after a create, so at larger text a row that the next step needs can be above or below what shows. A person
# scrolls to it, and so does the harness. A row that was scrolled out is in the list, and one that was never drawn has no
# buttons yet, so the row is scrolled to until it has them.
function Get-NetworkRow([string] $Name) {
    Wait-ForUi {
        try {
            $list = By-Id 'NetworkInventory'
            $row = if ($list) { Find-NetworkRowAnywhere $list $Name }
            if ($row) {
                $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
                if (Find-DescendantByIdPrefix $row 'NetworkActions_' -IncludeOffscreen) { $row }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the network row $Name, scrolled to"
}

# A button of a row, in view. A row that is open can push its last button below what shows, and a row that is taller than its
# list never shows all of its buttons at once, so the list is scrolled until the button is whole.
function Get-NetworkRowButton($Row, [string] $Prefix, [string] $Description) {
    Wait-InViewport { Find-DescendantByIdPrefix $Row $Prefix -IncludeOffscreen } $Description -PreserveFocus
}

# The actions menu of a row, opened. The result is the part of the automation IDs that the controls of the row share.
function Open-NetworkRowMenu([string] $Name) {
    $row = Get-NetworkRow $Name
    $actions = Get-NetworkRowButton $row 'NetworkActions_' "the actions button of the row of $Name"
    $suffix = $actions.Current.AutomationId.Replace('NetworkActions_', '')
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id "NetworkDelete_$suffix" } "the actions menu of $Name"
    $suffix
}

function Test-NetworkAttachReview([bool] $Enabled) {
    try {
        $review = By-Id 'NetworkAttachReview'
        [bool] ($review -and $review.Current.IsEnabled -eq $Enabled)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

function Open-NetworkAttachPicker([string] $Network, [string] $Action) {
    $suffix = Open-NetworkRowMenu $Network
    Invoke-Button "Network${Action}_$suffix" -Popup
    # The title is the same for every network. The network is the first line of the scrolling body, so a long name never
    # pushes the buttons or the reason that Review is off out of view. The line may be scrolled away once the list has
    # the focus, so it is found by its ID and read, and never asked to be on screen.
    $title = Get-NetworkCreateText "Networks${Action}DialogTitle"
    $line = Get-NetworkCreateText 'NetworkAttachNetworkLine' @($Network)
    $null = Wait-ForUi { By-Id 'NetworkAttachDialog' } "the $Action dialog of $Network"
    $null = Wait-ForUi { Visible-Name $title } "the title of the $Action dialog"
    $null = Wait-ForUi {
        try {
            $element = By-Id 'NetworkAttachNetwork'
            if ($element -and $element.Current.Name -ceq $line) { $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the network $Network in the $Action dialog"
}

function Close-NetworkAttachPicker([string] $Label) {
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id 'NetworkAttachDialog') } "Esc to close the $Label dialog without effect"
}

function Select-NetworkAttachContainer([string] $Name) {
    $shortId = (Get-AttachContainerId $Name).Substring(0, 12)
    $item = Wait-ForUi { By-Id "NetworkAttachCandidate_$shortId" } "the container $Name in the list"
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

# The dialog with one container chosen, then Review, so that the review of that change is on screen.
function Open-NetworkAttachReview([string] $Network, [string] $Action, [string] $Container, [string] $Alias = '') {
    Open-NetworkAttachPicker $Network $Action
    Select-NetworkAttachContainer $Container
    if ($Alias) { Set-NetworkCreateField 'NetworkAttachAlias' $Alias }
    $null = Wait-ForUi { Test-NetworkAttachReview $true } "Review enabled for $Container"
    Invoke-Button 'NetworkAttachReview'
    $title = Get-NetworkCreateText "Networks${Action}ConsentTitle" @($Container, $Network)
    $null = Wait-ForUi { Visible-Name $title } "the $Action review of $Container"
    Assert-FocusedId 'CloseButton' "Cancel is the default action in the $Action review of $Container"
}

# Every sentence of the explanation is there, and none that must not be.
function Assert-NetworkAttachExplanation([string[]] $Present, [string[]] $Absent, [string] $Label) {
    $null = Wait-ForUi {
        $element = By-Id 'ConsentExplanation'
        if ($element) {
            $text = Read-ElementText $element
            $missing = @($Present | Where-Object { -not $text.Contains($_) })
            $unwanted = @($Absent | Where-Object { $text.Contains($_) })
            if ($missing.Count -eq 0 -and $unwanted.Count -eq 0) { $element }
        }
    } "the $Label explanation"
}

# The one line above the fields: only the review of a container's last network has it. The button that disconnects is described
# with the same words, and Cancel never is.
function Assert-NetworkAttachConsequence([string] $Consequence, [string] $Label) {
    if (-not $Consequence) {
        if (By-Id 'ConsentConsequence') { throw "The $Label review showed a line above its fields that it doesn't have." }
        return
    }
    $null = Wait-ForUi {
        $line = By-Id 'ConsentConsequence'
        if ($line -and $line.Current.Name -ceq $Consequence) { $line }
    } "the line above the fields of the $Label review"
    $null = Wait-ForUi {
        $button = By-Id 'PrimaryButton'
        if ($button -and [string] $button.Current.HelpText -ceq $Consequence) { $button }
    } "the primary button of the $Label review, described with the line above the fields"
    $cancel = Wait-ForUi { By-Id 'CloseButton' } "Cancel in the $Label review"
    if ([string] $cancel.Current.HelpText) { throw "The $Label review described Cancel as '$($cancel.Current.HelpText)'." }
}

# At the smallest window the whole warning about the last network is in view as the review opens. Nothing scrolls before the
# check: the offset is read first, and the warning has to lie above the first long ID and inside the part that shows.
function Assert-NetworkLastNetworkWarningInView([string] $Warning) {
    Open-NetworkAttachReview 'podwin-smoke' 'Disconnect' 'smoke-endpoint'
    Assert-NetworkAttachConsequence $Warning 'last-network at 900 x 640'
    $viewer = Wait-ForUi { By-Id 'ConsentContentScroll' } 'the scrolling text of the last-network review'
    $scroll = $null
    if ($viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable -and $scroll.Current.VerticalScrollPercent -gt 0) {
        throw "The last-network review opened scrolled to $($scroll.Current.VerticalScrollPercent) percent."
    }
    $line = Wait-ForUi { By-Id 'ConsentConsequence' } 'the last-network warning'
    $view = $viewer.Current.BoundingRectangle
    $lineBounds = Get-UiDiagnosticValue { $line.Current.BoundingRectangle }
    Write-Host "MEASURED: last-network warning $lineBounds in $view"
    Assert-VisibleBounds $line $view 'the whole last-network warning before any scrolling' -UseRoundingTolerance
    Assert-VisibleBounds $line $window.Current.BoundingRectangle 'the last-network warning in the window'
    $id = By-Id 'ConsentFieldValue2'
    if ($id -and -not $id.Current.BoundingRectangle.IsEmpty -and
        $id.Current.BoundingRectangle.Top -lt $line.Current.BoundingRectangle.Bottom) {
        throw 'The network ID started above the end of the last-network warning.'
    }
    Assert-FocusedId 'CloseButton' 'Cancel keeps the focus in the last-network review at 900 x 640'
    Save-DetailsScreenshot 'network-attach-review-last-network-minimum'
    Invoke-Button 'CloseButton'
    $title = Get-NetworkCreateText 'NetworksDisconnectConsentTitle' @('smoke-endpoint', 'podwin-smoke')
    $null = Wait-ForUi { -not (Visible-Name $title) } 'Cancel to close the last-network review at 900 x 640'
    Write-Host 'PASS: at 900 x 640 the whole last-network warning was in view before any scrolling, above the full IDs.'
}

# Cancel in the review changes nothing and leaves no result.
function Assert-NetworkAttachCanceled(
    [string] $Network, [string] $Action, [string] $Container, [string] $Alias, [string[]] $Expected,
    [string[]] $Present, [string[]] $Absent, [string] $Trace, [string] $Label, [string] $Consequence = '') {
    Open-NetworkAttachReview $Network $Action $Container $Alias
    Assert-NetworkAttachConsequence $Consequence $Label
    Assert-NetworkCreateReviewValues $Expected $Label
    Assert-NetworkAttachExplanation $Present $Absent $Label
    Save-DetailsScreenshot "network-attach-review-$Label"
    Invoke-Button 'CloseButton'
    $title = Get-NetworkCreateText "Networks${Action}ConsentTitle" @($Container, $Network)
    $null = Wait-ForUi { -not (Visible-Name $title) } "Cancel to close the $Label review"
    if (By-Id 'NetworksOutcome') { throw "Cancel in the $Label review left a result." }
    Assert-Calls 0 $Trace
    Write-Host "PASS: the $Label review named every value that is sent, Cancel was the default, and Cancel dispatched nothing."
}

function Confirm-NetworkAttach([string] $Network, [string] $Action, [string] $Container, [string] $Alias = '') {
    Open-NetworkAttachReview $Network $Action $Container $Alias
    Invoke-Button 'PrimaryButton'
    $title = Get-NetworkCreateText "Networks${Action}ConsentTitle" @($Container, $Network)
    $null = Wait-ForUi { -not (Visible-Name $title) } "the review of $Container to close"
}

# The dialog says why a container can't be chosen, and an alias that is no DNS label is said beside its field.
function Assert-NetworkAttachRefusals([string] $Trace) {
    Open-NetworkAttachPicker 'zz-net' 'Connect'
    $hint = 'NetworkAttachReviewHint'
    $null = Wait-ForUi { Test-NetworkCreateText $hint (Get-NetworkCreateText 'NetworkAttachHintChoose') } 'the reason that Review is off before a container is chosen'
    $null = Wait-ForUi { Test-NetworkAttachReview $false } 'Review disabled before a container is chosen'
    Save-DetailsScreenshot 'network-attach-picker'

    Select-NetworkAttachContainer 'smoke-host'
    $refused = Get-NetworkCreateText 'NetworksConnectRefusedHost'
    $null = Wait-ForUi { Test-NetworkCreateText $hint $refused } 'the reason that smoke-host can not be chosen'
    $null = Wait-ForUi { Test-NetworkAttachReview $false } 'Review disabled for a container in the host network'
    $hostItem = Wait-ForUi { By-Id ('NetworkAttachCandidate_' + (Get-AttachContainerId 'smoke-host').Substring(0, 12)) } 'the smoke-host row'
    $hostName = Get-NetworkCreateText 'NetworksAttachCandidateNameRefused' @('smoke-host', (Get-AttachContainerId 'smoke-host').Substring(0, 12), 'running', $refused)
    if ($hostItem.Current.Name -cne $hostName) { throw "The smoke-host row was named '$($hostItem.Current.Name)', not '$hostName'." }
    Save-DetailsScreenshot 'network-attach-refused'

    Select-NetworkAttachContainer 'smoke-web'
    $null = Wait-ForUi { Test-NetworkAttachReview $true } 'Review enabled for a container that can be chosen'
    foreach ($bad in '-bad', 'bad-', 'a b') {
        Set-NetworkCreateField 'NetworkAttachAlias' $bad
        Assert-FormFieldRefused 'NetworkAttach' 'Alias' (Get-NetworkCreateText 'NetworkAttachErrorAliasInvalid') `
            'FormLabelNetworkAlias' "alias '$bad'"
        $null = Wait-ForUi { Test-NetworkAttachReview $false } "Review disabled for the alias '$bad'"
    }
    Save-DetailsScreenshot 'network-attach-invalid-alias'
    Set-NetworkCreateField 'NetworkAttachAlias' 'web-1'
    $null = Wait-ForUi { Test-NetworkAttachReview $true } 'Review enabled again for a valid alias'
    $null = Wait-ForUi { -not (By-Id $hint) -and -not (By-Id 'NetworkAttachAliasError') } 'the messages to clear for a valid alias'
    Close-NetworkAttachPicker 'Connect'
    Assert-Calls 0 $Trace
    Write-Host 'PASS: the Connect dialog said why a container in the host network can not be chosen and refused an alias that is no DNS label beside its field, and dispatched nothing.'
}

# At the smallest window the reason that Review is off stays in view, with Review and Cancel beside it.
function Assert-NetworkAttachDialogFitsTheWindow {
    Open-NetworkAttachPicker 'zz-net' 'Connect'
    Select-NetworkAttachContainer 'smoke-host'
    $null = Wait-ForUi { Test-NetworkCreateText 'NetworkAttachReviewHint' (Get-NetworkCreateText 'NetworksConnectRefusedHost') } 'the reason that Review is off in the Connect dialog'
    $bounds = $window.Current.BoundingRectangle
    foreach ($id in 'NetworkAttachReviewHint', 'NetworkAttachReview', 'CloseButton') {
        $element = Wait-ForUi { By-Id $id } "$id in the Connect dialog"
        Assert-VisibleBounds $element $bounds "the Connect dialog's $id"
    }
    Save-DetailsScreenshot 'network-attach-picker-minimum'
    Select-NetworkAttachContainer 'smoke-web'
    Set-NetworkCreateField 'NetworkAttachAlias' '-bad'
    Assert-FormFieldRefused 'NetworkAttach' 'Alias' (Get-NetworkCreateText 'NetworkAttachErrorAliasInvalid') `
        'FormLabelNetworkAlias' 'alias at 900 x 640'
    Save-DetailsScreenshot 'network-attach-invalid-alias-minimum'
    Close-NetworkAttachPicker 'Connect'
    Write-Host 'PASS: at 900 x 640 the Connect dialog shows why Review is off, with Review and Cancel, wholly inside the window.'
}

# The endpoint list of a network: its flyout. Disconnect starts there with the container already chosen.
function Open-NetworkEndpointList([string] $Network) {
    $row = Get-NetworkRow $Network
    $list = Wait-ForUi { By-Id 'NetworkInventory' } 'the network list'
    # A stacked row keeps its endpoints with the other fields, after the button that opens them.
    if (Test-StackedRowsExpected 'NetworksColumnName' $list) {
        Set-StackedRowExpanded $row 'NetworkMore_' $true "network $Network"
    }
    $button = Get-NetworkRowButton $row 'NetworkEndpoints_' "the endpoint list button of $Network"
    $button.SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout' } "the endpoint list of $Network"
    $button.Current.AutomationId.Replace('NetworkEndpoints_', '')
}

function Assert-NetworkAttachJourney([string] $TraceAfterCreate) {
    $script:phase = 'Connect and Disconnect'
    $read = 'owned:networks,owned:network-inspect,owned:network-inspect,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect'
    $net = 'zz-net'
    $netId = Get-SmokeNetworkId $net
    $webId = Get-AttachContainerId 'smoke-web'
    $stateRunning = 'running'
    $session = 'PodWin'
    $none = Get-NetworkCreateText 'NetworksAttachNone'
    $port = Get-NetworkCreateText 'NetworksAttachPortFormat' @('127.0.0.1:8081', '80/tcp')
    $connectExplanation = Get-NetworkCreateText 'NetworksConnectExplanation'
    # What the network opens up: zz-net is internal only, podwin-smoke is not.
    $internalSentence = Get-NetworkCreateText 'NetworksCreateExplanationInternal'
    $openSentence = Get-NetworkCreateText 'NetworksCreateExplanationOpen'
    $disconnectExplanation = Get-NetworkCreateText 'NetworksDisconnectExplanation'
    $lastNetwork = Get-NetworkCreateText 'NetworksDisconnectLastNetwork'
    $portsSentence = Get-NetworkCreateText 'NetworksDisconnectPorts' @($port)

    Assert-NetworkAttachRefusals $TraceAfterCreate
    Invoke-AtMinimumWindowSize { Assert-NetworkAttachDialogFitsTheWindow } 'Connect dialog'

    $script:phase = 'Connect and Disconnect: reviews'
    Assert-NetworkAttachCanceled $net 'Connect' 'smoke-web' 'web-1' @($session, $net, $netId, 'smoke-web', $webId, $stateRunning, 'web-1') `
        @($connectExplanation, $internalSentence) @($openSentence) $TraceAfterCreate 'connect'
    # smoke-web is on the bridge as well, so leaving zz-net is not its last network, but its published port may stop answering.
    $script:phase = 'Connect and Disconnect: connect'
    Confirm-NetworkAttach $net 'Connect' 'smoke-web' 'web-1'
    $connectedTrace = "$TraceAfterCreate,gate:NetworkRemove,info,$read,owned:network-connect:${net}:smoke-web,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksConnectSucceeded' @('smoke-web', $net)) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Connect'
    Assert-Calls 0 $connectedTrace
    Save-DetailsScreenshot 'network-connected'
    $suffix = Open-NetworkEndpointList $net
    $endpointControl = Wait-ForUi { By-Id "NetworkEndpointDisconnect_${suffix}_$($webId.Substring(0, 12))" } 'Disconnect in the endpoint list of the network that smoke-web joined'
    if (-not $endpointControl.Current.IsEnabled) { throw 'Disconnect was off for smoke-web in the endpoint list of zz-net.' }
    Save-DetailsScreenshot 'network-endpoint-disconnect'

    $script:phase = 'Connect and Disconnect: disconnect review'
    $endpointControl.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $title = Get-NetworkCreateText 'NetworksDisconnectConsentTitle' @('smoke-web', $net)
    $null = Wait-ForUi { Visible-Name $title } 'the Disconnect review that starts from the endpoint list'
    Assert-FocusedId 'CloseButton' 'Cancel is the default action in the Disconnect review from the endpoint list'
    Assert-NetworkCreateReviewValues @($session, $net, $netId, 'smoke-web', $webId, $stateRunning, $port) 'disconnect'
    Assert-NetworkAttachExplanation @($disconnectExplanation, $portsSentence) @($lastNetwork) 'disconnect'
    Assert-NetworkAttachConsequence '' 'disconnect'
    Save-DetailsScreenshot 'network-attach-review-disconnect'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $title) } 'Cancel to close the Disconnect review'
    if (By-Id 'NetworksOutcome') { throw 'Cancel in the Disconnect review left a result.' }
    Assert-Calls 0 $connectedTrace

    $script:phase = 'Connect and Disconnect: last network'
    Assert-NetworkAttachCanceled 'podwin-smoke' 'Disconnect' 'smoke-endpoint' '' `
        @($session, 'podwin-smoke', '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef', 'smoke-endpoint', (Get-AttachContainerId 'smoke-endpoint'), $stateRunning, $none) `
        @($disconnectExplanation) @($portsSentence, $lastNetwork) $connectedTrace 'last-network' $lastNetwork
    Invoke-AtMinimumWindowSize { Assert-NetworkLastNetworkWarningInView $lastNetwork } 'last-network review'
    Assert-Calls 0 $connectedTrace

    $script:phase = 'Connect and Disconnect: disconnect'
    $suffix = Open-NetworkEndpointList $net
    Invoke-Button "NetworkEndpointDisconnect_${suffix}_$($webId.Substring(0, 12))"
    $null = Wait-ForUi { Visible-Name $title } 'the Disconnect review before the confirmation'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (Visible-Name $title) } 'the Disconnect review to close'
    $disconnectedTrace = "$connectedTrace,gate:NetworkRemove,info,$read,owned:network-disconnect:${net}:smoke-web,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksDisconnectSucceeded' @('smoke-web', $net)) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Disconnect'
    Assert-Calls 0 $disconnectedTrace

    $script:phase = 'Connect and Disconnect: WSLc refuses'
    Confirm-NetworkAttach $net 'Connect' 'smoke-fails'
    $failedTrace = "$disconnectedTrace,gate:NetworkRemove,info,$read,owned:network-connect:${net}:smoke-fails,gate:NetworkInspect,info,$read"
    $failedMessage = (Get-NetworkCreateText 'OutcomeFailedMessage' @('smoke-fails')) + ' ' + (Get-NetworkCreateText 'OutcomeRefreshed')
    Assert-NetworkCreateOutcome 'Error' (Get-NetworkCreateText 'NetworksConnectFailed') $failedMessage 'Connect that WSLc refused'
    Assert-Calls 0 $failedTrace

    $script:phase = 'Connect and Disconnect: an unknown result'
    Confirm-NetworkAttach $net 'Connect' 'smoke-unknown'
    $unknownTrace = "$failedTrace,gate:NetworkRemove,info,$read,owned:network-connect:${net}:smoke-unknown,gate:NetworkInspect,info,$read"
    $unknownMessage = (Get-NetworkCreateText 'NetworksConnectUnknownNotDone' @('smoke-unknown', $net)) + ' ' + (Get-NetworkCreateText 'OutcomeRefreshed')
    Assert-NetworkCreateOutcome 'Warning' (Get-NetworkCreateText 'OutcomeUnknownTitle') $unknownMessage 'Connect with an unknown result'
    Assert-Calls 0 $unknownTrace

    $script:phase = 'Connect and Disconnect: a list that lags behind'
    Confirm-NetworkAttach $net 'Connect' 'smoke-lag'
    $lagTrace = "$unknownTrace,gate:NetworkRemove,info,$read,owned:network-connect:${net}:smoke-lag,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Warning' (Get-NetworkCreateText 'NetworksConnectNotListedTitle' @('smoke-lag', $net)) `
        (Get-NetworkCreateText 'OutcomeRefreshNeeded') 'Connect with a list that lags behind' -OffersRefresh
    Assert-Calls 0 $lagTrace
    Invoke-NetworkOutcomeRefresh
    $lagReadTrace = "$lagTrace,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksConnectSucceeded' @('smoke-lag', $net)) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Connect after the list caught up'
    Assert-Calls 0 $lagReadTrace

    $script:phase = 'Connect and Disconnect: a failed refresh'
    Confirm-NetworkAttach $net 'Connect' 'smoke-refresh-fails'
    $failedRefreshTrace = "$lagReadTrace,gate:NetworkRemove,info,$read,owned:network-connect:${net}:smoke-refresh-fails,gate:NetworkInspect,info,owned:networks-fail"
    $failedTitle = Get-NetworkCreateText 'OutcomeRefreshFailedTitle' @((Get-NetworkCreateText 'NetworksConnectSucceeded' @('smoke-refresh-fails', $net)))
    $failedRefreshMessage = Get-NetworkCreateText 'OutcomeRefreshNeeded'
    Assert-NetworkCreateOutcome 'Warning' $failedTitle $failedRefreshMessage 'Connect with a failed refresh' -OffersRefresh
    Assert-Calls 0 $failedRefreshTrace
    Assert-FocusedId 'NetworksOutcomeRefresh' 'keyboard focus on Refresh inventory after the network list closed'
    Save-DetailsScreenshot 'network-attach-refresh-failed'
    Assert-OperationOutcomeAtMinimumSize 'NetworksOutcome' 'Warning' $failedTitle $failedRefreshMessage 'Connect with a failed refresh'
    Invoke-NetworkOutcomeRefresh
    $recoveredTrace = "$failedRefreshTrace,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksConnectSucceeded' @('smoke-refresh-fails', $net)) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Connect after Refresh inventory'
    Assert-Calls 0 $recoveredTrace

    # smoke-endpoint was made on podwin-smoke. Docker keeps the mode of a container when it is disconnected, so the list
    # has to show the container off the network afterwards, and Connect has to offer it again.
    $script:phase = 'Connect and Disconnect: the network that the container was made on'
    Confirm-NetworkAttach 'podwin-smoke' 'Disconnect' 'smoke-endpoint'
    $leftTrace = "$recoveredTrace,gate:NetworkRemove,info,$read,owned:network-disconnect:podwin-smoke:smoke-endpoint,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksDisconnectSucceeded' @('smoke-endpoint', 'podwin-smoke')) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Disconnect from the network that the container was made on'
    Assert-Calls 0 $leftTrace
    # podwin-smoke is not internal only, so its review says that the container can reach your network and the internet.
    Assert-NetworkAttachCanceled 'podwin-smoke' 'Connect' 'smoke-endpoint' '' `
        @($session, 'podwin-smoke', '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef', 'smoke-endpoint', (Get-AttachContainerId 'smoke-endpoint'), $stateRunning, $none) `
        @($connectExplanation, $openSentence) @($internalSentence) $leftTrace 'connect-open'
    Confirm-NetworkAttach 'podwin-smoke' 'Connect' 'smoke-endpoint'
    $backTrace = "$leftTrace,gate:NetworkRemove,info,$read,owned:network-connect:podwin-smoke:smoke-endpoint,gate:NetworkInspect,info,$read"
    Assert-NetworkCreateOutcome 'Success' (Get-NetworkCreateText 'NetworksConnectSucceeded' @('smoke-endpoint', 'podwin-smoke')) `
        (Get-NetworkCreateText 'OutcomeRefreshed') 'Connect to the network that the container was made on'
    Assert-Calls 0 $backTrace

    $script:phase = 'Networks at the smallest window'
    Invoke-AtMinimumWindowSize { Assert-NetworksKeepTheFocusedRowWhole 'zz-refresh-fails' } 'place of the network list'
    $placeTrace = "$backTrace,gate:NetworkInspect,info,$read"
    Assert-Calls 0 $placeTrace
    $script:networkAttachFinalTrace = $placeTrace
    Write-Host 'PASS: Connect and Disconnect listed the containers, refused a container in the host network, reviewed every change with Cancel as the default, and dispatched each command once, including a refusal, an unknown result, a list that lagged, a failed refresh, and a container that left the network that it was made on and joined it again.'
}
