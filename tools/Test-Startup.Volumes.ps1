function Assert-H2cVolumeDetailsLayout([string] $Theme) {
    try {
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            if ($title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;")) { $title }
        } "$Theme theme for Volume details"
        $ids = @(
            'VolumeDetailsHeaderName',
            'VolumeDetailsHeaderBadge',
            'VolumeDetailsOptions',
            'VolumeDetailsOptionsValue_0',
            'VolumeDetailsLabels',
            'VolumeDetailsLabelsValue_0',
            'VolumeDetailsInspectStatus',
            'VolumeDetailsInspectStatusValue_0'
        )
        foreach ($id in $ids) {
            $element = Wait-InViewport { By-Id $id } "$Theme Volume details $id"
            Assert-VisibleBounds $element $window.Current.BoundingRectangle "$Theme Volume details $id"
        }
        Save-DetailsScreenshot "volume-details-$($Theme.ToLowerInvariant())"
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cVolumeDetails$($Theme)LayoutFailed; Theme=$Theme; Error=$($_.Exception.Message)")
        throw
    }
    Write-Host "PASS: $Theme Volume details header and all structured/redacted cards fit the dialog."
}

# The Options, Labels and Status data cards list their rows in an ItemsRepeater, which realizes a row only near the visible
# part of the dialog's scroll viewer, and UI Automation has no element for a row that is not realized. At 900 x 640 and at
# large text a card below the visible part has no row until a person scrolls to it. So the harness reads down the dialog
# as a person does: to the heading of the card first, which is always there, and then to its row.
function Get-VolumeDetailsCards {
    @(
        [pscustomobject]@{ Heading = 'VolumeDetailsOptions'; Value = 'VolumeDetailsOptionsValue_0'
            Secret = 'synthetic-volume-option-secret'; What = 'volume options' }
        [pscustomobject]@{ Heading = 'VolumeDetailsLabels'; Value = 'VolumeDetailsLabelsValue_0'
            Secret = 'synthetic-volume-label-secret'; What = 'volume labels' }
        [pscustomobject]@{ Heading = 'VolumeDetailsInspectStatus'; Value = 'VolumeDetailsInspectStatusValue_0'
            Secret = 'synthetic-volume-status-secret'; What = 'volume status data' }
    )
}

# What scrolls the details of a volume, or nothing when they fit the dialog.
function Get-VolumeDetailsScroll {
    $status = Wait-ForUi { By-Id 'VolumeDetailsStatus' } 'the volume details status line'
    $viewer = @((Get-ViewportChain $status { By-Id 'VolumeDetailsStatus' } 'the volume details status line').Viewers) |
        Select-Object -First 1
    $scroll = $null
    if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) { $scroll }
}

# Reads down the details from the top, a page at a time, until some of the element is on screen, and then puts all of it
# in view. UI Automation has no rectangle for an element that is off screen, so there is no direction to scroll to
# until a part of it shows.
function Show-VolumeDetailsElement([string] $Id, [string] $Description) {
    $scroll = Get-VolumeDetailsScroll
    if ($scroll) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        while ([DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 100
            $element = By-Id $Id
            if ($element -and -not $element.Current.IsOffscreen) { break }
            if ($scroll.Current.VerticalScrollPercent -ge 99) { break }
            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::LargeIncrement)
        }
    }
    Wait-InViewport { By-Id $Id } $Description -PreserveFocus
}

function Show-VolumeDetailsValue([string] $HeadingId, [string] $ValueId, [string] $Description) {
    $null = Show-VolumeDetailsElement $HeadingId "the $Description card"
    Wait-InViewport { By-Id $ValueId } $Description -PreserveFocus
}

# The overview is the first card, and its rows are there only while it is in view.
function Show-VolumeDetailsOverview {
    Show-VolumeDetailsElement 'VolumeDetailsOverviewValue_Mountpoint' 'the structured volume mountpoint'
}

# The buttons, the notice and the count line of the page sit in an area that the page caps at 60% of its height, so that the
# list keeps its room, and the area scrolls where it holds more than that. At 200% text in the pseudo-locale in the smallest
# window the notice takes three lines and the count line is below the area, off screen, until a person scrolls it. The area
# is the nearest scroll viewer above the filter, found as the viewport of the details is found, or nothing when the controls fit.
function Get-VolumesControlsScroll {
    $search = By-Id 'VolumesSearch'
    if (-not $search) { return }
    $viewer = @((Get-ViewportChain $search { By-Id 'VolumesSearch' } 'the filter of the Volumes page').Viewers) |
        Select-Object -First 1
    $scroll = $null
    if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) { $scroll }
}

# The area goes back to its top, where the next steps look for the filter and the buttons.
function Reset-VolumesControlsScroll {
    $scroll = Get-VolumesControlsScroll
    if (-not $scroll) { return }
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi { if ($scroll.Current.VerticalScrollPercent -lt 0.5) { $true } } 'the controls of the Volumes page back at their top'
}

# Reads down the controls from their top, a page at a time, to their end, and then puts the element in view. It is for the last
# element of the area, which is whole at the end: UI Automation reports only the part of an element that shows, so the first
# page that shows some of a line is no place to measure its height, and nothing is reported for an element that is off screen.
function Show-VolumesControl([string] $Id, [string] $Description) {
    $scroll = Get-VolumesControlsScroll
    if ($scroll) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        while ([DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 100
            if ($scroll.Current.VerticalScrollPercent -ge 99) { break }
            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::LargeIncrement)
        }
    }
    Wait-InViewport { By-Id $Id } $Description -PreserveFocus
}

# The count line of a Volumes page that was read: the state and the count in one line that a person can bring into view, one
# line high, and at the leading edge of the filter. The filter is measured at the top of the controls and the count line at
# their end, where it is whole, because one of the two is out of view when the area has scrolled to the other.
function Assert-VolumesSnapshotCaption([string] $CaptionPrefix) {
    $captionText = Read-ElementText (Wait-ForUi { By-Id 'VolumesInventoryCount' } 'merged volume snapshot count')
    if (-not $captionText.StartsWith($CaptionPrefix, [StringComparison]::Ordinal)) {
        throw 'The volume snapshot caption did not merge state and count.'
    }
    Reset-VolumesControlsScroll
    $captionSearch = Wait-ForUi { By-Id 'VolumesSearch' } 'Volumes content alignment anchor'
    $anchor = $captionSearch.Current.BoundingRectangle
    $captionCount = Show-VolumesControl 'VolumesInventoryCount' 'the volume snapshot caption in Ready'
    $captionBounds = $captionCount.Current.BoundingRectangle
    if ($captionCount.Current.IsOffscreen -or $captionBounds.IsEmpty) {
        throw 'The volume snapshot caption was not visible in Ready.'
    }
    $captionStatus = By-Id 'VolumesInventoryStatus'
    if ($captionStatus -and -not $captionStatus.Current.IsOffscreen) {
        throw 'Volumes Ready exposed both the snapshot caption and inventory status.'
    }
    $captionScale = Get-NativeScale
    $captionHeightDip = $captionBounds.Height / $captionScale.Rasterization
    $singleLineMaxDip = 24 * $captionScale.Text
    if ($captionHeightDip -gt $singleLineMaxDip) {
        throw "The volume snapshot caption wrapped across multiple lines; height=$captionHeightDip DIP, limit=$singleLineMaxDip DIP."
    }
    $alignmentTolerance = 2 * $captionScale.Rasterization
    $captionEdgeDelta = if ($RightToLeft) {
        [Math]::Abs($captionBounds.Right - $anchor.Right)
    } else {
        [Math]::Abs($captionBounds.Left - $anchor.Left)
    }
    if ($captionEdgeDelta -gt $alignmentTolerance) {
        $captionEdgeDeltaDip = $captionEdgeDelta / $captionScale.Rasterization
        throw "The volume snapshot caption leading edge is misaligned by $captionEdgeDeltaDip DIP."
    }
    $captionWindow = $window.Current.BoundingRectangle
    Write-Host ('MEASURED: volume caption window={0:F0}x{1:F0}; edgeDelta={2:F1}px; height={3:F1}DIP; single-line max={4:F1}DIP.' -f
        $captionWindow.Width, $captionWindow.Height, $captionEdgeDelta, $captionHeightDip, $singleLineMaxDip)
    Reset-VolumesControlsScroll
}

# The actions button of a volume row, with the row in view. A list that shows hardly more than one row, as at 200% text in the
# smallest window, holds the other rows with none of them in view, and a row that was never drawn has no buttons yet. A person
# scrolls to the row, and so does the harness, and then to the button, until it is whole.
function Show-VolumeRowActions([string] $RowText) {
    $row = Wait-ForUi {
        try {
            $found = Find-RowByTextAnywhere (By-Id 'VolumeInventory') $RowText
            if ($found) {
                $found.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
                if (Find-DescendantByIdPrefix $found 'VolumesRowActions_' -IncludeOffscreen) { $found }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the volume row $RowText, scrolled to"
    Wait-InViewport { Find-DescendantByIdPrefix $row 'VolumesRowActions_' -IncludeOffscreen } `
        "the actions of the volume row $RowText" -PreserveFocus
}

function Assert-VolumesJourney {
    Initialize-KeyboardInput
    Initialize-PointerInput
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation for volume setup').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $volumeAppearance = Get-Variable dialogAppearance -Scope Script -ErrorAction SilentlyContinue
    $volumeOriginalAppearance = if ($volumeAppearance -and $volumeAppearance.Value) {
        $volumeAppearance.Value
    } else {
        'Light'
    }
    Open-SessionFlyout
    (Wait-ForUi { $picker = By-Id 'SessionPicker'; if ($picker -and $picker.Current.IsEnabled) { $picker } } 'volume session picker').
        GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'volume fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $volumeConnectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'
    $null = Wait-ForUi { Visible-Name $volumeConnectTitle } 'volume connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace

    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $refresh = By-Id 'VolumesRefreshButton'
        $title -and $title.Current.Name -eq (
            Get-ExpectedUiText (Get-ResourceValue 'ShellNavVolumes.Content')) -and $refresh -and
            $refresh.Current.IsEnabled -and -not $refresh.Current.IsOffscreen
    } 'connected Volumes page with explicit Refresh enabled'
    if (By-Id 'VolumeInventory') { throw 'Navigating to Volumes dispatched an inventory read.' }
    $volumeNotRead = Get-ExpectedUiText (Get-ResourceValue 'VolumesEmptyTitleNotRead')
    $null = Wait-ForUi { By-Name $volumeNotRead } 'honest not-read volume state'
    $readAction = Wait-ForUi { By-Id 'VolumesReadInventory' } 'explicit volume inventory read action'
    $readActionName = Get-ExpectedUiText (Get-ResourceValue 'VolumesReadInventoryAction')
    if ($readAction.Current.Name -cne $readActionName) {
        throw "The volume empty-state action was '$($readAction.Current.Name)'."
    }
    foreach ($filterId in @('VolumesSearch', 'VolumesSort')) {
        $filter = Wait-ForUi { By-Id $filterId } "disabled pre-read $filterId"
        if ($filter.Current.IsEnabled) { throw "$filterId was enabled before the first volume read." }
    }
    Assert-Calls 2 $connectedTrace

    $script:phase = 'volume inventory refresh'
    Invoke-Button 'VolumesReadInventory'
    $volumeTrace = "$connectedTrace,gate:Inspect,info,volumes,containers,inspect"
    $inventory = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            if (-not $currentList) { return }
            $currentRows = @(Get-ListItems $currentList)
            if ($currentRows.Count -ge 2) {
                [pscustomobject]@{ List = $currentList; Rows = $currentRows }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } 'fake volume inventory with realized rows'
    $list = $inventory.List
    $rows = @($inventory.Rows)
    $rowIds = @($rows | ForEach-Object { $_.Current.AutomationId })
    $null = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused)) {
                $focusedId = $focused.Current.AutomationId
                if ($focusedId -eq 'VolumeInventory' -or $focusedId -like 'VolumesRow_*' -or
                    $rowIds -contains $focusedId) { return $focused }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } 'volume inventory or one of its rows to retain focus after the explicit read'
    $volumeFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'VolumesSearch.AutomationProperties.Name')
    $volumeFilter = Wait-ForUi { Get-FilterEdit 'VolumesSearch' $volumeFilterName } `
        'the Volumes filter edit for Clear filters'
    if ($PseudoLocale) {
        $volumeFilterHost = By-Id 'VolumesSearch'
        $volumePlaceholder = Get-ExpectedUiText (
            Get-ResourceValue 'VolumesSearch.PlaceholderText')
        $placeholder = Wait-ForUi {
            Find-DescendantByExactName $volumeFilterHost $volumePlaceholder
        } 'the localized pseudo-locale Volumes filter placeholder'
        if (-not $placeholder -or $placeholder.Current.Name -cne $volumePlaceholder) {
            throw "The pseudo-locale Volume filter placeholder was '$($placeholder.Current.Name)', expected '$volumePlaceholder'."
        }
        Assert-VisibleBounds $placeholder $window.Current.BoundingRectangle `
            'pseudo-locale Filter volumes placeholder'
        Save-DetailsScreenshot 'volumes-pseudo-locale-filter'
        Write-Host 'PASS: pseudo-locale Volumes Filter placeholder is localized and visible.'
    }
    $volumeFilter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue(
        'no-volume-matches-this')
    $null = Wait-ForUi { By-Id 'VolumesClearFilters' } 'the Volumes Clear filters action'
    Invoke-Button 'VolumesClearFilters'
    $list = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            if ($currentList -and @(Get-ListItems $currentList).Count -ge 2) { $currentList }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } 'volume rows after Clear filters'
    Assert-FocusWithin 'VolumesSearch' 'focus returned to the Volumes filter after Clear filters'
    Assert-Calls 3 $volumeTrace
    $expectedRowName = (Get-ExpectedUiText (Get-ResourceValue 'VolumesRowAccessibleName')) -f `
        'smoke-volume', 'local', 'local', '/synthetic/volumes/smoke-volume', '8 GB'
    $smokeVolume = Find-RowByText $list 'smoke-volume'
    if (-not $smokeVolume -or $smokeVolume.Current.Name -ne $expectedRowName) {
        throw "The volume row accessible name was '$($smokeVolume.Current.Name)', expected '$expectedRowName'."
    }
    $script:phase = 'pointer double-click volume row'
    $volumeInspectBefore = Get-VolumeInspectCount
    try {
        $smokeVolume.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        $smokeVolume = Wait-ForUi { Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume' } 'the smoke volume row scrolled into view'
    } catch {}
    $smokeVolumeBounds = $smokeVolume.Current.BoundingRectangle
    $volumeRowPoint = Get-RowBodyPointerPoint $smokeVolumeBounds
    Invoke-PointerDoubleClick $volumeRowPoint.X $volumeRowPoint.Y
    $null = Wait-ForUi { By-Id 'VolumeDetailsStatus' } 'volume details opened by pointer double-click'
    if ((Get-VolumeInspectCount) -ne $volumeInspectBefore + 1) {
        throw 'Pointer double-clicking a volume row did not add exactly one volume-inspect trace.'
    }
    Save-DetailsScreenshot 'volume-row-double-click'
    $close = Wait-ForUi { By-Id 'CloseButton' } 'volume details Close button'
    $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'VolumeDetailsStatus') } 'volume details closed after row double-click'
    $smokeVolume = Wait-ForUi { Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume' } 'the smoke volume row after closing details'
    Assert-FocusedId $smokeVolume.Current.AutomationId 'keyboard focus returned to the double-clicked volume row'
    Write-Host 'PASS: double-clicking a volume row added exactly one volume-inspect and closing details returned focus to the row.'
    $doubleClickTrace = "$volumeTrace,gate:Inspect,info,volume-inspect,volume-details:closed"
    Assert-Calls 3 $doubleClickTrace
    $volumeCountText = (Get-ExpectedUiText (Get-ResourceValue 'VolumesCount')) -f 40, 40
    $volumeCaption = (Get-ExpectedUiText (Get-ResourceValue 'VolumesSnapshotCaption')) -f `
        $volumeCountText
    $timedCaption = Get-ExpectedUiText (Get-ResourceValue 'VolumesSnapshotCaptionTimed')
    Assert-VolumesSnapshotCaption ($timedCaption.Substring(0, $timedCaption.IndexOf('{1}')) -f $volumeCaption)
    $sort = Wait-ForUi { By-Id 'VolumesSort' } 'enabled volume size sorting'
    $sort.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $sizeSortLargest = Get-ExpectedUiText (Get-ResourceValue 'VolumesSortSizeLargest.Content')
    $sizeSortSmallest = Get-ExpectedUiText (Get-ResourceValue 'VolumesSortSizeSmallest.Content')
    foreach ($sizeSortName in @($sizeSortLargest, $sizeSortSmallest)) {
        $null = Wait-ForUi { By-Name $sizeSortName } "the $sizeSortName sort option"
    }
    (Wait-ForUi { By-Name $sizeSortLargest } 'largest-volume sort option').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $sort = By-Id 'VolumesSort'
        if ($sort) {
            $selection = $sort.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
            $selected = @($selection.Current.GetSelection())
            if ($selected.Count -eq 1 -and $selected[0].Current.Name -ceq $sizeSortLargest) { $sort }
        }
    } 'largest-volume sort selected'
    $largestFirst = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            $orderedRows = if ($currentList) { @(Get-ListItems $currentList) } else { @() }
            $expected = if ($currentList) { Find-RowByText $currentList 'smoke-volume' }
            if ($expected -and $orderedRows.Count -gt 0 -and
                $orderedRows[0].Current.AutomationId -eq $expected.Current.AutomationId) {
                return $orderedRows[0]
            }
        }
        catch {
        }
        $null
    } 'largest volume first'
    if (-not $largestFirst) { throw 'The largest-size sort did not put smoke-volume first.' }
    $unknownLargest = try {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-002'
    }
    catch {
    }
    if ($unknownLargest -and $unknownLargest.Current.AutomationId -eq
        $largestFirst.Current.AutomationId) {
        throw 'The largest-size sort put the unknown-size volume first.'
    }
    $sort.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $sizeSortSmallest } 'smallest-volume sort option').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $sort = By-Id 'VolumesSort'
        if ($sort) {
            $selection = $sort.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
            $selected = @($selection.Current.GetSelection())
            if ($selected.Count -eq 1 -and $selected[0].Current.Name -ceq $sizeSortSmallest) { $sort }
        }
    } 'smallest-volume sort selected'
    $smallestFirst = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            $orderedRows = if ($currentList) { @(Get-ListItems $currentList) } else { @() }
            $expected = if ($currentList) { Find-RowByText $currentList 'smoke-volume-001' }
            if ($expected -and $orderedRows.Count -gt 0 -and
                $orderedRows[0].Current.AutomationId -eq $expected.Current.AutomationId) {
                return $orderedRows[0]
            }
        }
        catch {
        }
        $null
    } 'smallest volume first'
    if (-not $smallestFirst) { throw 'The smallest-size sort did not put smoke-volume-001 first.' }
    $unknownSmallest = try {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-002'
    }
    catch {
    }
    if ($unknownSmallest -and $unknownSmallest.Current.AutomationId -eq
        $smallestFirst.Current.AutomationId) {
        throw 'The smallest-size sort put the unknown-size volume first.'
    }
    if ($unknownSmallest -and -not $unknownSmallest.Current.IsOffscreen) {
        $unknownId = $unknownSmallest.Current.AutomationId
        $null = Wait-ForUi {
            try {
                $currentList = By-Id 'VolumeInventory'
                $orderedRows = if ($currentList) { @(Get-ListItems $currentList) } else { @() }
                if ($orderedRows.Count -gt 0 -and
                    $orderedRows[-1].Current.AutomationId -eq $unknownId) { $true }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception) -and
                    $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
            }
        } 'the visible unknown-size volume to stay last in smallest-size order'
    }
    Assert-Calls 3 $doubleClickTrace
    $sort.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $nameSort = Get-ExpectedUiText (Get-ResourceValue 'VolumesSortNameAscending.Content')
    (Wait-ForUi { By-Name $nameSort } 'name sort option after volume size checks').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $sort = By-Id 'VolumesSort'
        if ($sort) {
            $selection = $sort.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
            $selected = @($selection.Current.GetSelection())
            if ($selected.Count -eq 1 -and $selected[0].Current.Name -ceq $nameSort) { $sort }
        }
    } 'name sort restored after volume size checks'
    $smokeVolume = Wait-ForUi {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume'
    } 'the smoke volume row after restoring name sort'
    $smokeVolume.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $smokeDetails = Wait-ForUi {
        $details = Find-DescendantByIdPrefix $smokeVolume 'VolumesRowDetails_'
        if ($details -and $details.Current.IsEnabled) { $details }
    } 'enabled volume row details'
    Assert-PinnedInventory 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory'
    if (By-Name 'synthetic-list-secret') { throw 'Volume list labels leaked through the inventory UI.' }
    Assert-Calls 3 $doubleClickTrace
    Save-DetailsScreenshot 'volumes-inventory'
    Assert-InventoryRowSurvivesResize 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory' 'VolumesRowActions_'
    Assert-Calls 3 $doubleClickTrace

    try {
        Set-DialogAppearance 'Dark'
        (Wait-ForUi { By-Id 'NavigateVolumes' } 'Dark Volumes navigation').`
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $darkList = Wait-ForUi { By-Id 'VolumeInventory' } 'Dark Volumes inventory list'
        $darkScroll = $darkList.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
        $darkScroll.SetScrollPercent(
            [System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        $darkRow = Wait-ForUi {
            Find-RowByText $darkList 'smoke-volume'
        } 'Dark Volumes smoke-volume row'
        $darkRow.GetCurrentPattern(
            [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Assert-VisibleBounds $darkList $window.Current.BoundingRectangle 'Dark Volumes inventory'
        Assert-VisibleBounds $darkRow $darkList.Current.BoundingRectangle 'Dark Volumes selected row'
        Assert-RowAccessibleName $darkList 'smoke-volume' $expectedRowName 'VolumeListItem' `
            'Dark Volumes row'
        Assert-PinnedInventory 'Volumes Dark' 'VolumeInventoryHeader' 'VolumeInventory'
        Save-DetailsScreenshot 'volumes-inventory-dark'
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cVolumesDarkLayoutFailed; Theme=Dark; Error=$($_.Exception.Message)")
        throw
    }
    Set-DialogAppearance $volumeOriginalAppearance
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring appearance').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

    Assert-Calls 3 $doubleClickTrace
    $volumeList = Wait-ForUi { By-Id 'VolumeInventory' } 'volume list before scroll reset'
    $volumeScroll = $volumeList.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $volumeScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-001'
    } 'the in-use volume row before the deletion guard'

    $script:phase = 'in-use volume deletion guard'
    $usedActions = Show-VolumeRowActions 'smoke-volume-001'
    $usedActions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $usedDeleteId = $usedActions.Current.AutomationId.Replace(
        'VolumesRowActions_', 'VolumesRowDelete_')
    $usedDelete = Wait-ForUi { By-Id $usedDeleteId } 'disabled in-use volume Delete action'
    $usedReason = Wait-ForUi { By-Id "$usedDeleteId`_Reason" } 'visible in-use volume Delete reason'
    if ($usedDelete.Current.IsEnabled) { throw 'Delete was enabled for a volume used by a container.' }
    $usedReasonText = (Get-ExpectedUiText (
        Get-ResourceValue 'VolumesDeleteUnavailableInUse')) -f 1
    if ($usedReason.Current.Name -cne $usedReasonText) {
        throw "The in-use Delete reason was '$($usedReason.Current.Name)'."
    }
    Assert-Calls 3 $doubleClickTrace

    $script:phase = 'dark volume delete confirmation'
    Set-DialogAppearance 'Dark'
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation for Delete confirmation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $list = Wait-ForUi { By-Id 'VolumeInventory' } 'volume inventory before Delete confirmation'
    $deleteScroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $deleteScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $smokeVolume = Wait-ForUi {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume'
    } 'smoke volume row before Delete confirmation'
    $smokeVolume.GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $null = Wait-ForUi { By-Id 'VolumeDetailsDelete' } 'unused volume details Delete action'
    Invoke-Button 'VolumeDetailsDelete'
    $deleteTitle = (Get-ExpectedUiText (Get-ResourceValue 'VolumesDeleteTitle')) -f 'smoke-volume'
    $null = Wait-ForUi { Visible-Name $deleteTitle } 'specific volume Delete confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default volume Delete action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke-volume' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'local' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'UI smoke' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne '0') {
        throw 'The volume Delete confirmation did not name the exact target and its usage.'
    }
    Save-DetailsScreenshot 'volume-delete-confirm-dark'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $deleteTitle) } `
        'volume Delete confirmation to close after Cancel'
    $deleteTrace = "$doubleClickTrace,gate:Inspect,info,volume-inspect,volume-details:closed"
    Assert-Calls 3 $deleteTrace

    $script:phase = 'volume details and default redaction'
    $readVolumeValueById = {
        param([string] $AutomationId)
        $deadline = [DateTime]::UtcNow.AddSeconds(2)
        while ([DateTime]::UtcNow -lt $deadline) {
            try {
                $candidate = By-Id $AutomationId
                if ($candidate) { return Read-ElementText $candidate }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
            Start-Sleep -Milliseconds 50
        }
        throw "Could not read volume details value '$AutomationId' before its retry deadline."
    }
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $inspectTrace = "$deleteTrace,gate:Inspect,info,volume-inspect"
    $detailHeader = Wait-ForUi { By-Id 'VolumeDetailsHeaderName' } 'volume details dialog'
    $badge = Wait-ForUi { By-Id 'VolumeDetailsHeaderBadge' } 'labeled volume driver and scope badge'
    $expectedBadge = (Get-ResourceValue 'VolumeDetailsHeaderBadge') -f 'local', 'local'
    if (-not $PseudoLocale -and (Read-ElementText $badge) -cne $expectedBadge) {
        throw "The volume badge was '$((Read-ElementText $badge))'."
    }
    if ($PseudoLocale) {
        $pseudoBadge = (Get-PseudoText (Get-ResourceValue 'VolumeDetailsHeaderBadge')) -f `
            'local', 'local'
        $observedBadge = (Read-ElementText $badge) -replace '\s+', ' '
        $expectedBadgeText = $pseudoBadge -replace '\s+', ' '
        if ($observedBadge -cne $expectedBadgeText) {
            [Console]::Error.WriteLine(
                "PseudoVolumeBadgeFailed; Expected=$expectedBadgeText; Observed=$observedBadge")
            throw "The pseudo-locale volume badge was '$observedBadge'; expected '$expectedBadgeText'."
        }
        Assert-VisibleBounds $detailHeader $window.Current.BoundingRectangle 'pseudo-locale volume details header'
        Assert-VisibleBounds $badge $window.Current.BoundingRectangle 'pseudo-locale volume details badge'
        $close = Wait-ForUi { By-Id 'CloseButton' } 'pseudo-locale volume details Close button'
        Assert-VisibleBounds $close $window.Current.BoundingRectangle 'pseudo-locale volume details Close button'
        Save-DetailsScreenshot 'volumes-pseudo-locale-details'
        Write-Host 'PASS: pseudo-locale Volume details header/badge fit and Close is visible.'
    }
    $redactedValue = Get-ExpectedUiText (Get-ResourceValue 'SensitiveValueRedacted')
    $null = Show-VolumeDetailsOverview
    if ((& $readVolumeValueById 'VolumeDetailsOverviewValue_Mountpoint') -cne
        '/synthetic/volumes/smoke-volume') {
        throw 'Volume details did not expose the structured mountpoint value.'
    }
    Invoke-Button 'VolumeDetailsOverviewCopy_Mountpoint'
    $inspectTrace += ',copy:volume-mountpoint'
    if (By-Name 'synthetic-list-secret') { throw 'The volume list label secret leaked in the details dialog.' }
    Assert-Calls 3 $inspectTrace
    foreach ($card in Get-VolumeDetailsCards) {
        $null = Show-VolumeDetailsValue $card.Heading $card.Value "redacted $($card.What)"
        $text = & $readVolumeValueById $card.Value
        if (-not $text.Contains($redactedValue)) { throw "Volume details did not redact '$($card.Value)'." }
        if ($text.Contains('synthetic-volume-')) { throw "Volume details leaked '$($card.Value)'." }
    }
    Assert-H2cVolumeDetailsLayout 'Dark'
    Save-DetailsScreenshot 'volume-details-redacted'

    Invoke-Button 'VolumeDetailsReveal'
    # Reveal is disabled by the press, and the page puts focus on the Options heading. That is checked first, before
    # anything scrolls or reads: the looks below page through the dialog for seconds, and a check that waited behind them
    # found focus on Delete (-Volumes at 100% text).
    Assert-FocusedId 'VolumeDetailsOptions' 'volume details options after Reveal'
    foreach ($card in Get-VolumeDetailsCards) {
        $null = Show-VolumeDetailsValue $card.Heading $card.Value "revealed $($card.What)"
        $null = Wait-ForUi {
            (& $readVolumeValueById $card.Value).Contains($card.Secret)
        } "explicitly revealed $($card.What)"
    }
    # The looks scroll the dialog. Where the focus is after them is measured only, so that a run says whether they moved it.
    $focusAfterLooks = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    Write-Host ('MEASURED: after the looks at the revealed values the focus is on [{0}].' -f
        (Format-FocusedElementFailureDetails $focusAfterLooks))
    $null = Wait-ForUi {
        $button = By-Id 'VolumeDetailsReveal'
        if ($button -and -not $button.Current.IsEnabled -and
            $button.Current.Name -ceq (Get-ExpectedUiText (
                Get-ResourceValue 'VolumeDetailsValuesRevealedAccessibleName'))) { $button }
    } 'disabled values-revealed action'
    if (By-Id 'VolumeDetailsSensitiveNotice') { throw 'Volume details kept the hidden-values notice after Reveal.' }
    $revealedStatus = Wait-ForUi { By-Id 'VolumeDetailsStatus' } 'revealed volume status'
    if ((& $readVolumeValueById 'VolumeDetailsStatus') -cne (
        Get-ExpectedUiText (Get-ResourceValue 'VolumeDetailsRevealed'))) {
        throw 'Volume details status did not reflect the revealed state.'
    }
    Assert-Calls 3 $inspectTrace
    Save-DetailsScreenshot 'volume-details-revealed'
    Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'
    $inspectTrace += ',volume-details:closed'
    Assert-Calls 3 $inspectTrace
    Set-DialogAppearance $volumeOriginalAppearance
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring detail appearance').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

    $script:phase = 'reopened volume details remain redacted'
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $reopenedInspectTrace = "$inspectTrace,gate:Inspect,info,volume-inspect"
    $null = Wait-ForUi { By-Id 'VolumeDetailsHeaderName' } 'reopened volume details'
    foreach ($card in Get-VolumeDetailsCards) {
        $null = Show-VolumeDetailsValue $card.Heading $card.Value "redacted reopened $($card.What)"
        $text = & $readVolumeValueById $card.Value
        if (-not $text.Contains($redactedValue)) { throw "Reopened volume details did not redact '$($card.Value)'." }
        if ($text.Contains('synthetic-volume-')) { throw "Reopened volume details leaked '$($card.Value)'." }
    }
    $null = Wait-ForUi {
        $button = By-Id 'VolumeDetailsReveal'
        if ($button -and $button.Current.IsEnabled -and
            $button.Current.Name -ceq (Get-ExpectedUiText (
                Get-ResourceValue 'VolumeDetailsRevealAccessibleName'))) { $button }
    } 'reopened volume reveal action'
    if (-not (By-Id 'VolumeDetailsSensitiveNotice')) {
        throw 'Reopened volume details did not restore the hidden-values notice.'
    }
    Assert-Calls 3 $reopenedInspectTrace
    Assert-H2cVolumeDetailsLayout $volumeOriginalAppearance
    Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'
    $reopenedInspectTrace += ',volume-details:closed'
    Assert-Calls 3 $reopenedInspectTrace

    $script:phase = 'row volume details'
    $list = Wait-ForUi { By-Id 'VolumeInventory' } 'volume list after reopening details'
    $volumeScroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $volumeScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi { Find-RowByText $list 'smoke-volume' } 'smoke volume row at the top'
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $rowInspectTrace = "$reopenedInspectTrace,gate:Inspect,info,volume-inspect"
    $null = Wait-ForUi { By-Id 'VolumeDetailsHeaderName' } 'row-opened volume details'
    Assert-Calls 3 $rowInspectTrace
    Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'
    $rowInspectTrace += ',volume-details:closed'
    Assert-Calls 3 $rowInspectTrace

    $script:phase = 'disconnect clears the volume inventory'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    $null = Wait-ForUi {
        $empty = By-Name (Get-ExpectedUiText (
            Get-ResourceValue 'VolumesEmptyTitleNotConnected'))
        $connect = By-Id 'VolumesConnectSession'
        if ($empty -and $connect -and
            -not (By-Id 'VolumesSearch') -and -not (By-Id 'VolumesSort') -and
            -not (By-Id 'VolumesRefreshButton') -and
            -not (By-Id 'VolumeInventory')) { $true }
    } 'disconnected Volumes page with no rows or enabled details'
    Assert-Calls 3 $rowInspectTrace

    $script:phase = 'reconnect requires a new volume inventory read'
    Open-SessionFlyout
    (Wait-ForUi { $picker = By-Id 'SessionPicker'; if ($picker -and $picker.Current.IsEnabled) { $picker } } 'volume reconnect session picker').
        GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'volume reconnect fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name $volumeConnectTitle } 'volume reconnection consent'
    Invoke-Button 'PrimaryButton'
    $reconnectedTrace = "$rowInspectTrace,gate:Inventory,info,containers,images"
    $null = Wait-ForUi {
        $notRead = By-Name $volumeNotRead
        $read = By-Id 'VolumesReadInventory'
        if ($notRead -and $read -and -not (By-Id 'VolumesDetails') -and
            -not (By-Id 'VolumeInventory')) { $true }
    } 'reconnected Volumes page with no stale rows or enabled details'
    foreach ($filterId in @('VolumesSearch', 'VolumesSort')) {
        $filter = Wait-ForUi { By-Id $filterId } "disabled reconnected $filterId"
        if ($filter.Current.IsEnabled) { throw "$filterId was enabled again before the new volume read." }
    }
    Assert-Calls 5 $reconnectedTrace
    Write-Host "PASS: Volumes stayed dispatch-free on navigation, reopened details redacted, disconnected and cleared, and reconnected not-read without stale rows; $reconnectedTrace"

    $script:phase = 'volume Delete with a failed refresh'
    $volumeRead = 'volumes,containers,inspect'
    # One listener serves the rest of the journey. The first read proves that it hears, then it records what the failed
    # refresh does and what the refresh from the result does, and the check that ends the journey needs it too. It is
    # always stopped.
    Start-LiveRegionListener
    try {
        Invoke-Button 'VolumesReadInventory'
        $rereadTrace = "$reconnectedTrace,gate:Inspect,info,$volumeRead"
        Assert-Calls 6 $rereadTrace
        # No result banner reports this read, so the count line says the new snapshot, once. A person waits for that.
        Assert-VolumesSnapshotAnnouncedOnce 'the Volumes snapshot after the explicit read'
        $readMark = Get-LiveRegionMark
        $list = Wait-ForUi { By-Id 'VolumeInventory' } 'volume inventory before the confirmed Delete'
        $target = Wait-ForUi { Find-RowByText $list 'smoke-volume' } 'the volume row before the confirmed Delete'
        $actions = Find-DescendantByIdPrefix $target 'VolumesRowActions_'
        $deleteId = $actions.Current.AutomationId.Replace('VolumesRowActions_', 'VolumesRowDelete_')
        $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Invoke-Button $deleteId -Popup
        $null = Wait-ForUi { Visible-Name $deleteTitle } 'the confirmed volume Delete dialog'
        Invoke-Button 'PrimaryButton'
        $failedRefreshTrace = "$rereadTrace,gate:VolumeRemove,info,$volumeRead,volume-remove,gate:Inspect,info,volumes-fail"
        $deletedTrace = "$failedRefreshTrace,gate:Inspect,info,$volumeRead"
        # The result says that the Delete worked and the list was not read again. The stale line and the count line say the
        # same, so they stay silent, and the check waits out their pause before the button below can cancel it.
        Assert-FailedRefreshRecovery 'VolumesOutcome' 'VolumesDeleteSucceeded' '' 'volume Delete' `
            'volume-delete-refresh-failed' $failedRefreshTrace $deletedTrace 7 8 -AtMinimumSize `
            -Framing (New-OutcomeFramingWithoutButtons) -BeforeRefresh {
                Assert-VolumesResultSpeaksAlone 'the Volumes lines while the result reports the failed refresh' -Since $readMark
            }
        Assert-VolumesResultSpeaksAlone 'the Volumes lines after the result refreshed the list' -Since $readMark
        if (Find-RowByText (Wait-ForUi { By-Id 'VolumeInventory' } 'volume inventory after the Delete') 'smoke-volume') {
            throw 'The deleted volume is still listed after the refresh.'
        }
        Assert-VolumeCreateIsOffOutsideTheOwnedSession $deletedTrace 8
        Connect-VolumesOwnedSession
        $created = Get-VolumesCreateBaseline
        Assert-VolumeCreateJourney $created.Trace $created.Reads
        # The result of the last Create is open and reports its read. A filter is no read, so the count line says what it
        # changed. The journey ends with this check, so that PodWin is closed while that line waits to be read: the check
        # clears the filter, which changes the count once more (see Set-StatusLineChanged).
        Assert-FilterCountAnnouncedOnce 'VolumesSearch' 'no-such-volume' 'VolumesInventoryCount' `
            'the Volumes count that a filter changed while the result is open'
    }
    finally {
        Stop-LiveRegionListener
    }
}

# PodWin creates a volume only in the session that it created. UI smoke is not that session, so the button is off, and
# the page says why in text that the keyboard and a screen reader reach, not only in a tooltip. Nothing is dispatched.
function Assert-VolumeCreateIsOffOutsideTheOwnedSession([string] $Trace, [int] $Reads) {
    $script:phase = 'Create volume is off in a session that PodWin did not create'
    $reason = Get-VolumeCreateText 'VolumesCreateUnavailableOwner'
    # A result is open above the note. With long texts at 200%, a person scrolls the controls to the note.
    $null = Show-VolumesControl 'VolumesCreateNotice' 'the reason that Create volume is off, in view'
    $null = Wait-ForUi { Test-VolumeCreateText 'VolumesCreateNotice' $reason } 'the reason that Create volume is off, as text on the page'
    Reset-VolumesControlsScroll
    $create = Wait-ForUi { By-Id 'VolumesCreateButton' } 'the Create volume button in UI smoke'
    if ($create.Current.IsEnabled) { throw 'Create volume was on in a session that PodWin did not create.' }
    if ($create.Current.HelpText -cne $reason) {
        throw "The help text of the off Create volume button was '$($create.Current.HelpText)'."
    }
    Save-DetailsScreenshot 'volume-create-owner-required'
    Assert-Calls $Reads $Trace
    Write-Host 'PASS: Create volume was off in UI smoke, which PodWin did not create, and the page said why; nothing was dispatched.'
}

# The session that PodWin creates is the only one in which Create volume works, so the harness makes it the way a person
# does: it disconnects from UI smoke, then creates and connects that session, and opens the Volumes page again.
function Connect-VolumesOwnedSession {
    $script:phase = 'Create volume: the session that PodWin creates'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    $null = Wait-ForUi {
        $empty = By-Name (Get-ExpectedUiText (Get-ResourceValue 'VolumesEmptyTitleNotConnected'))
        if ($empty -and (By-Id 'VolumesConnectSession')) { $true }
    } 'the disconnected Volumes page before PodWin creates its session'
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Volumes journey create'
    $createTitle = (Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchCreateConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'Volumes journey create consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'Volumes journey owned session' (
        (Get-ResourceValue 'SessionStatusConnected') -f (Get-ResourceValue 'SessionStatusOwnedName'))
    Close-SessionFlyout
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation in the PodWin session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi { By-Id 'VolumesReadInventory' } 'the not-read Volumes page of the PodWin session'
    Invoke-Button 'VolumesReadInventory'
}

# Creating and connecting the session adds calls that this script doesn't spell out, so the Create journey counts from
# what the page reports once the list of that session was read. NativeSmokeVolumeCreateTests pins every call after it.
function Get-VolumesCreateBaseline {
    $null = Wait-ForUi {
        $create = By-Id 'VolumesCreateButton'
        if ($create -and $create.Current.IsEnabled -and (By-Id 'VolumeInventory')) { $true }
    } 'Create volume to turn on once the list of the PodWin session was read'
    Start-Sleep -Milliseconds 1000
    $title = Wait-ForUi { By-Id 'PageTitle' } 'the calls of the fake runtime'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=(?<Reads>\d+);Trace=(?<Trace>.*);Theme=',
        [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { throw "Native smoke did not report its calls: $($title.Current.ItemStatus)" }
    $baseline = [pscustomobject]@{
        Reads = [int] $match.Groups['Reads'].Value
        Trace = $match.Groups['Trace'].Value
    }
    foreach ($token in 'storage:create', 'owner:create', 'owner:start') {
        if ($baseline.Trace.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            throw "The PodWin session was not created before the Create journey: $($baseline.Trace)"
        }
    }
    if (-not $baseline.Trace.EndsWith(',gate:Inspect,info,volumes,containers,inspect', [StringComparison]::Ordinal)) {
        throw "The last call before the Create journey was not the volume read of the PodWin session: $($baseline.Trace)"
    }
    Assert-Calls $baseline.Reads $baseline.Trace
    $baseline
}

# Create volume. A person opens the form from the toolbar, so the harness does too. A form, a refusal and Cancel dispatch
# nothing, and every command that is dispatched is dispatched once. The traces are the ones that the same services leave
# on the same fake; NativeSmokeVolumeCreateTests pins every one of them.
function Test-VolumeCreateText([string] $Id, [string] $Message) {
    try {
        $element = By-Id $Id
        [bool] ($element -and $element.Current.Name -ceq $Message -and -not $element.Current.IsOffscreen)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

function Test-VolumeCreateReview([bool] $Enabled) {
    try {
        $review = By-Id 'VolumeCreateReview'
        [bool] ($review -and $review.Current.IsEnabled -eq $Enabled)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $false
    }
}

function Get-VolumeCreateText([string] $Key, [object[]] $Values = @()) {
    $text = Get-ExpectedUiText (Get-ResourceValue $Key)
    if ($Values.Count -gt 0) { $text -f $Values } else { $text }
}

function Open-VolumeCreateForm {
    Invoke-Button 'VolumesCreateButton'
    $null = Wait-ForUi { By-Id 'VolumeCreateDialog' } 'the Create volume form'
    $needsName = Get-VolumeCreateText 'VolumeCreateErrorNameRequired'
    $null = Wait-ForUi { Test-VolumeCreateText 'VolumeCreateReviewHint' $needsName } 'the reason that Review is disabled in a new Create volume form'
    $null = Wait-ForUi { Test-VolumeCreateReview $false } 'Review disabled in a new Create volume form'
}

function Close-VolumeCreateForm {
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id 'VolumeCreateDialog') } 'Esc to close the Create volume form without effect'
}

function Set-VolumeCreateName([string] $Name) {
    $box = Wait-ForUi { By-Id 'VolumeCreateName' } 'the volume name box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Name)
}

function Select-VolumeCreateVhd([int] $Gigabytes) {
    $vhd = Wait-ForUi { By-Id 'VolumeCreateTypeVhd' } 'the VHD volume type'
    $vhd.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $size = Wait-ForUi { By-Id 'VolumeCreateSize' } 'the maximum size box'
    $size.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue([double] $Gigabytes)
}

# One name, one message: the reason beside the field, its name next to Review, and Review stays off.
function Assert-VolumeCreateNameMessage([string] $Name, [string] $Message, [string] $Label) {
    Set-VolumeCreateName $Name
    Assert-FormFieldRefused 'VolumeCreate' 'Name' $Message 'FormLabelVolumeName' $Label
    $null = Wait-ForUi { Test-VolumeCreateReview $false } "Review disabled for the $Label"
}

function Assert-VolumeCreateRefusals([string] $Trace, [int] $Reads) {
    $taken = 'smoke-volume-001'
    Open-VolumeCreateForm
    Assert-VolumeCreateNameMessage $taken (Get-VolumeCreateText 'VolumeCreateErrorNameExists' @($taken)) 'taken name'
    Assert-VolumeCreateNameMessage $taken.ToUpperInvariant() (Get-VolumeCreateText 'VolumeCreateErrorNameExistsCase') 'name in other capitalization'
    Assert-VolumeCreateNameMessage '-bad' (Get-VolumeCreateText 'VolumeCreateErrorNameInvalid') 'name that starts with a hyphen'
    Save-DetailsScreenshot 'volume-create-refused'
    Set-VolumeCreateName 'zz-guest'
    $null = Wait-ForUi { Test-VolumeCreateReview $true } 'Review enabled for a valid name'
    $null = Wait-ForUi { -not (By-Id 'VolumeCreateNameError') -and -not (By-Id 'VolumeCreateReviewHint') } 'the messages to clear for a valid name'
    Close-VolumeCreateForm
    Assert-Calls $Reads $Trace
    Write-Host 'PASS: the Create volume form refused a taken name, a name in other capitalization and a bad name once beside the field, led to the field from the link next to Review, and dispatched nothing.'
}

# At the smallest window the reason that Review is off stays in view, with Review and Cancel beside it, however tall the
# text is. The VHD type is the longest form.
function Assert-VolumeCreateFormFitsTheWindow {
    Open-VolumeCreateForm
    Select-VolumeCreateVhd 10
    Set-VolumeCreateName '-bad'
    Assert-FormFieldRefused 'VolumeCreate' 'Name' (Get-VolumeCreateText 'VolumeCreateErrorNameInvalid') `
        'FormLabelVolumeName' 'volume name at 900 x 640'
    $bounds = $window.Current.BoundingRectangle
    foreach ($id in 'VolumeCreateReviewHint', 'VolumeCreateReviewLink', 'VolumeCreateReview', 'CloseButton') {
        $element = Wait-ForUi { By-Id $id } "$id in the Create volume form"
        Assert-VisibleBounds $element $bounds "the Create volume form's $id"
    }
    Save-DetailsScreenshot 'volume-create-form-minimum'
    # The size is cleared like a person does it: the text goes, and the box takes the empty value when the focus leaves it.
    Set-VolumeCreateName 'zz-vhd'
    $size = Wait-ForUi { By-Id 'VolumeCreateSize' } 'the maximum size box at 900 x 640'
    $sizeText = Wait-ForUi {
        $size.FindFirst([System.Windows.Automation.TreeScope]::Subtree,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))
    } 'the text of the maximum size box'
    $sizeText.SetFocus()
    $sizeText.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('')
    (Wait-ForUi { By-Id 'VolumeCreateName' } 'the name box after the size was cleared').SetFocus()
    Assert-FormFieldRefused 'VolumeCreate' 'Size' (Get-VolumeCreateText 'VolumeCreateErrorSize') `
        'FormLabelVolumeSize' 'empty maximum size at 900 x 640'
    Close-VolumeCreateForm
    Write-Host 'PASS: at 900 x 640 the Create volume form shows why Review is off, with Review and Cancel, wholly inside the window.'
}

# The smallest window leaves a dialog the least room. $Check runs there, and the window returns to its size, because the
# journey goes on from it. A maximized window is not resized.
function Invoke-AtMinimumWindowSize([scriptblock] $Check, [string] $Label) {
    if ($Maximize) {
        Write-Host "SKIP: the $Label is not checked at 900 x 640, because the window is maximized."
        return
    }
    $original = $window.Current.BoundingRectangle
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized.' }
    $transform.Resize(1, 1)
    try {
        $script:smallestBounds = [System.Windows.Rect]::Empty
        $smallest = Wait-ForUi {
            $now = $window.Current.BoundingRectangle
            $same = $now -eq $script:smallestBounds
            $script:smallestBounds = $now
            if ($same -and $now.Width -le $original.Width + 2 -and $now.Height -le $original.Height + 2) { $now }
        } "the window to settle at 900 x 640 for the $Label"
        if ([Math]::Abs(($smallest.Width / $smallest.Height) / (900 / 640) - 1) -gt 0.03) {
            throw "The $Label check needs a 900 x 640 window, but the window is $smallest."
        }
        & $Check
    }
    finally {
        $transform.Resize($original.Width, $original.Height)
    }
    $null = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $original.Width) -le 2 -and [Math]::Abs($bounds.Height - $original.Height) -le 2) { $bounds }
    } "the window to return from 900 x 640 after the $Label"
}

function Open-VolumeCreateReview([string] $Name, [int] $Gigabytes = 0) {
    Open-VolumeCreateForm
    Set-VolumeCreateName $Name
    if ($Gigabytes -gt 0) { Select-VolumeCreateVhd $Gigabytes }
    $null = Wait-ForUi { Test-VolumeCreateReview $true } "Review enabled for $Name"
    Invoke-Button 'VolumeCreateReview'
    $title = Get-VolumeCreateText 'VolumesCreateConsentTitle' @($Name)
    $null = Wait-ForUi { Visible-Name $title } "the Create volume review for $Name"
    Assert-FocusedId 'CloseButton' "Cancel is the default action in the review of $Name"
}

function Assert-VolumeCreateReviewValues([string[]] $Expected, [string] $Label) {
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
function Assert-VolumeCreateCanceled(
    [string] $Name, [int] $Gigabytes, [string[]] $Expected, [string] $Explanation, [string] $Trace, [int] $Reads,
    [string] $Label) {
    Open-VolumeCreateReview $Name $Gigabytes
    Assert-VolumeCreateReviewValues $Expected $Label
    $null = Wait-ForUi { Visible-Name $Explanation } "the $Label review explanation"
    Save-DetailsScreenshot "volume-create-review-$Label"
    Invoke-Button 'CloseButton'
    $title = Get-VolumeCreateText 'VolumesCreateConsentTitle' @($Name)
    $null = Wait-ForUi { -not (Visible-Name $title) } "Cancel to close the $Label review"
    if (By-Id 'VolumesOutcome') { throw "Cancel in the $Label review left a result." }
    Assert-Calls $Reads $Trace
    Write-Host "PASS: the $Label review named every value that is sent, Cancel was the default, and Cancel dispatched nothing."
}

function Confirm-VolumeCreate([string] $Name, [int] $Gigabytes = 0) {
    Open-VolumeCreateReview $Name $Gigabytes
    Invoke-Button 'PrimaryButton'
    $title = Get-VolumeCreateText 'VolumesCreateConsentTitle' @($Name)
    $null = Wait-ForUi { -not (Visible-Name $title) } "the review of $Name to close"
}

function Assert-VolumeCreateOutcome(
    [string] $Severity, [string] $Title, [string] $Message, [string] $Label, [switch] $OffersRefresh) {
    Assert-OperationOutcome 'VolumesOutcome' $Severity $Title $Message $Label -OffersRefresh:$OffersRefresh `
        -Framing (New-OutcomeFramingWithoutButtons)
}

# A row shows its driver in a cell of its own, until the list is too narrow for the columns and the rows stack. A stacked row
# keeps its driver with the other fields, behind the button that opens them, so there it is read where it is also said: in
# the accessible name of the row, which gives name, driver, scope, mountpoint and size at every size.
function Assert-NewVolumeRowDriver($Row, [string] $Name, [string] $Driver) {
    $list = Wait-ForUi { By-Id 'VolumeInventory' } 'the volume list after the create'
    if (-not (Test-StackedRowsExpected 'VolumeInventoryHeader' $list)) {
        if ((Get-RowTexts $Row) -cnotcontains $Driver) { throw "The new row $Name did not show the driver $Driver." }
        return
    }
    $format = Get-ExpectedUiText (Get-ResourceValue 'VolumesRowAccessibleName')
    $expected = $format.Substring(0, $format.IndexOf('{2}', [StringComparison]::Ordinal)) -f $Name, $Driver
    $actual = $Row.Current.Name
    if (-not $actual.StartsWith($expected, [StringComparison]::Ordinal)) {
        throw "The new stacked row $Name did not say the driver $Driver in its name: '$actual' does not start with '$expected'."
    }
}

# The new row is selected and in view, and it can be deleted: WSLc lists the volume that it made with its own driver and
# scope, and nothing uses it.
function Assert-NewVolumeRowSelected([string] $Name, [string] $Driver) {
    $row = Wait-ForUi {
        try {
            $candidate = Find-RowByText (By-Id 'VolumeInventory') $Name
            if ($candidate -and
                $candidate.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) {
                $candidate
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the new volume row $Name, selected and in view"
    Assert-NewVolumeRowDriver $row $Name $Driver
    $actions = Find-DescendantByIdPrefix $row 'VolumesRowActions_'
    $deleteId = $actions.Current.AutomationId.Replace('VolumesRowActions_', 'VolumesRowDelete_')
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $delete = Wait-ForUi { By-Id $deleteId } "the Delete action of the new volume $Name"
    if (-not $delete.Current.IsEnabled) { throw "Delete was off for the new volume $Name, which nothing uses." }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id $deleteId) } "the row menu of $Name to close"
}

function Assert-VolumeCreateJourney([string] $BaselineTrace, [int] $BaselineReads) {
    $script:phase = 'Create volume'
    $volumeRead = 'volumes,containers,inspect'
    $guestValues = @('PodWin', 'zz-guest', (Get-VolumeCreateText 'VolumesCreateTypeGuest'))
    $vhdValues = @('PodWin', 'zz-vhd', (Get-VolumeCreateText 'VolumesCreateTypeVhd'),
        (Get-VolumeCreateText 'VolumesCreateSizeFormat' @(10, 10737418240)), '8 GB')
    $vhdExplanation = (Get-VolumeCreateText 'VolumesCreateExplanationVhd') + ' ' +
        (Get-VolumeCreateText 'VolumesCreateExplanationVhdLarge')

    Assert-VolumeCreateRefusals $BaselineTrace $BaselineReads
    Invoke-AtMinimumWindowSize { Assert-VolumeCreateFormFitsTheWindow } 'Create volume form'
    Assert-VolumeCreateCanceled 'zz-guest' 0 $guestValues (Get-VolumeCreateText 'VolumesCreateExplanationGuest') `
        $BaselineTrace $BaselineReads 'guest'
    Assert-VolumeCreateCanceled 'zz-vhd' 10 $vhdValues $vhdExplanation $BaselineTrace $BaselineReads 'vhd'

    $script:phase = 'Create volume: guest'
    Confirm-VolumeCreate 'zz-guest'
    $createdGuestTrace = "$BaselineTrace,gate:VolumeRemove,info,$volumeRead,volume-create:zz-guest,gate:Inspect,info,$volumeRead"
    Assert-VolumeCreateOutcome 'Success' (Get-VolumeCreateText 'VolumesCreateSucceeded' @('zz-guest')) `
        (Get-VolumeCreateText 'OutcomeRefreshed') 'guest volume Create'
    Assert-Calls ($BaselineReads + 2) $createdGuestTrace
    Assert-NewVolumeRowSelected 'zz-guest' 'guest'
    Save-DetailsScreenshot 'volume-created'

    $script:phase = 'Create volume: VHD'
    Confirm-VolumeCreate 'zz-vhd' 4
    $createdVhdTrace = "$createdGuestTrace,gate:VolumeRemove,info,$volumeRead,volume-create:zz-vhd,gate:Inspect,info,$volumeRead"
    Assert-VolumeCreateOutcome 'Success' (Get-VolumeCreateText 'VolumesCreateSucceeded' @('zz-vhd')) `
        (Get-VolumeCreateText 'OutcomeRefreshed') 'VHD volume Create'
    Assert-Calls ($BaselineReads + 4) $createdVhdTrace
    Assert-NewVolumeRowSelected 'zz-vhd' 'vhd'

    $script:phase = 'Create volume: a name that was taken meanwhile'
    Confirm-VolumeCreate 'zz-race'
    $createdRaceTrace = "$createdVhdTrace,gate:VolumeRemove,info,$volumeRead,volume-create:zz-race,gate:Inspect,info,$volumeRead"
    Assert-VolumeCreateOutcome 'Error' (Get-VolumeCreateText 'VolumesCreateFailed') `
        (Get-VolumeCreateText 'VolumesCreateExistsDetail' @('zz-race')) 'Create of a name that was taken meanwhile'
    Assert-Calls ($BaselineReads + 6) $createdRaceTrace

    $script:phase = 'Create volume: an unknown result'
    Confirm-VolumeCreate 'zz-unknown'
    $createdUnknownTrace = "$createdRaceTrace,gate:VolumeRemove,info,$volumeRead,volume-create:zz-unknown,gate:Inspect,info,$volumeRead"
    $unknownMessage = (Get-VolumeCreateText 'VolumesCreateUnknownMissing' @('zz-unknown')) + ' ' +
        (Get-VolumeCreateText 'OutcomeRefreshed')
    Assert-VolumeCreateOutcome 'Warning' (Get-VolumeCreateText 'OutcomeUnknownTitle') $unknownMessage `
        'Create with an unknown result'
    Assert-Calls ($BaselineReads + 8) $createdUnknownTrace

    $script:phase = 'Create volume: a list that lags behind'
    Confirm-VolumeCreate 'zz-lag'
    $createdLagTrace = "$createdUnknownTrace,gate:VolumeRemove,info,$volumeRead,volume-create:zz-lag,gate:Inspect,info,$volumeRead"
    Assert-VolumeCreateOutcome 'Warning' (Get-VolumeCreateText 'VolumesCreateNotListedTitle' @('zz-lag')) `
        (Get-VolumeCreateText 'OutcomeRefreshNeeded') 'Create with a list that lags behind' -OffersRefresh
    Assert-Calls ($BaselineReads + 10) $createdLagTrace
    Invoke-Button 'VolumesOutcomeRefresh'
    $createdLagReadTrace = "$createdLagTrace,gate:Inspect,info,$volumeRead"
    Assert-VolumeCreateOutcome 'Success' (Get-VolumeCreateText 'VolumesCreateSucceeded' @('zz-lag')) `
        (Get-VolumeCreateText 'OutcomeRefreshed') 'Create after the list caught up'
    Assert-Calls ($BaselineReads + 11) $createdLagReadTrace
    # The read that settled the result is the first time that the list shows the row, and the page brings it into view as it
    # does when the list was read at once.
    Assert-NewVolumeRowSelected 'zz-lag' 'guest'

    $script:phase = 'Create volume: a failed refresh'
    Confirm-VolumeCreate 'zz-refresh-fails'
    $createdFailedRefreshTrace = "$createdLagReadTrace,gate:VolumeRemove,info,$volumeRead,volume-create:zz-refresh-fails,gate:Inspect,info,volumes-fail"
    $failedTitle = Get-VolumeCreateText 'OutcomeRefreshFailedTitle' @((Get-VolumeCreateText 'VolumesCreateSucceeded' @('zz-refresh-fails')))
    $failedMessage = Get-VolumeCreateText 'OutcomeRefreshNeeded'
    Assert-VolumeCreateOutcome 'Warning' $failedTitle $failedMessage 'Create with a failed refresh' -OffersRefresh
    Assert-Calls ($BaselineReads + 12) $createdFailedRefreshTrace
    Save-DetailsScreenshot 'volume-create-refresh-failed'
    Assert-OperationOutcomeAtMinimumSize 'VolumesOutcome' 'Warning' $failedTitle $failedMessage 'Create with a failed refresh' `
        -Framing (New-OutcomeFramingWithoutButtons)
    Invoke-Button 'VolumesOutcomeRefresh'
    $createdRecoveredTrace = "$createdFailedRefreshTrace,gate:Inspect,info,$volumeRead"
    Assert-VolumeCreateOutcome 'Success' (Get-VolumeCreateText 'VolumesCreateSucceeded' @('zz-refresh-fails')) `
        (Get-VolumeCreateText 'OutcomeRefreshed') 'Create after Refresh inventory'
    Assert-Calls ($BaselineReads + 13) $createdRecoveredTrace
    Assert-NewVolumeRowSelected 'zz-refresh-fails' 'guest'
    Write-Host 'PASS: Create volume made a guest and a VHD volume in the PodWin session, refused a taken name, called an unknown result unknown, said when the list lagged or failed, and dispatched each command once.'
}
