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
