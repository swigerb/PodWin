function Get-ListItems($List) {
    if ($null -eq $List) { return @() }
    $deadline = [DateTime]::UtcNow.AddSeconds(2)
    while ($true) {
        $condition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::ListItem),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::IsOffscreenProperty, $false))
        try {
            return @($List.FindAll([System.Windows.Automation.TreeScope]::Children, $condition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            if ([DateTime]::UtcNow -ge $deadline) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
}

function Get-RealizedListItems($List) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @($List.FindAll([System.Windows.Automation.TreeScope]::Children, $condition))
}

function Assert-ImageRealizedRowMinimum(
    $List,
    [int] $Minimum,
    [string] $Description) {
    $proof = Wait-ForUi {
        $viewport = $List.Current.BoundingRectangle
        $visibleRows = @(Get-RealizedListItems $List | Where-Object {
            Test-VisibleBounds $_ $viewport
        })
        $visibleAction = $null
        foreach ($row in $visibleRows) {
            $action = Find-DescendantByIdPrefix $row 'ImagesRowActions_'
            if ($action -and (Test-VisibleBounds $action $viewport)) {
                $visibleAction = $action
                break
            }
        }
        if ($visibleRows.Count -ge $Minimum -and $visibleAction) {
            [pscustomobject]@{
                Rows = $visibleRows
                Action = $visibleAction
                Viewport = $viewport
            }
        }
    } "$Description to show at least $Minimum image rows and a row action in the list viewport"
    $scaleLabel = if ($scale -and $scale.TextText) { $scale.TextText } else { 'unreported' }
    $windowBounds = $window.Current.BoundingRectangle
    $summary = 'PASS: {0} has {1} wholly visible image rows and an on-screen row action ' +
        '(minimum {2}); TextScale={3}; Window={4:F0}x{5:F0}; Viewport={6:F0}x{7:F0}.'
    Write-Host ($summary -f $Description, $proof.Rows.Count, $Minimum, $scaleLabel,
        $windowBounds.Width, $windowBounds.Height, $proof.Viewport.Width, $proof.Viewport.Height)
}

function Get-RowTexts($Row) {
    $text = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text) | ForEach-Object { $_.Current.Name })
}

function Find-RowByText($List, [string] $RowText) {
    foreach ($item in Get-ListItems $List) {
        if ((Get-RowTexts $item) -contains $RowText) { return $item }
    }
}

# A row by its text whether it is in view or not. Find-RowByText sees only the rows that UI Automation does not call offscreen,
# and a row that a short list holds below what it shows (or above) is in the list all the same, with its cells.
function Find-RowByTextAnywhere($List, [string] $RowText) {
    foreach ($item in Get-RealizedListItems $List) {
        if ((Get-RowTexts $item) -contains $RowText) { return $item }
    }
}

function Test-FocusOnRow([string] $RowText) {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if (-not $focused -or -not (Test-PodWinOwnedElement $focused)) { return $false }
        if ($focused.Current.Name -eq $RowText) { return $true }
        (Get-RowTexts $focused) -contains $RowText
    } catch { $false }
}

function Wait-ForStableOffset([string] $ListId) {
    $state = @{ Last = $null }
    $stableState = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $offset = if ($title) { Get-InventoryOffset $title.Current.ItemStatus $ListId }
        $stable = $null -ne $offset -and $null -ne $state.Last -and $offset -eq $state.Last
        $state.Last = $offset
        if ($stable) { [pscustomobject]@{ Offset = $offset } }
    } "a stable $ListId scroll offset"
    $stableState.Offset
}

function Set-RefreshAnchorClippedAtBottom(
        [string] $ListId, [string] $RowAutomationId, [string] $RowText, [double] $ClippedFraction) {
    $null = Wait-ForStableOffset $ListId
    $state = Wait-ForUi {
        $currentList = By-Id $ListId
        $currentRow = if ($currentList) { Find-RowByText $currentList $RowText } else { $null }
        if (-not $currentRow -and $currentList -and $RowAutomationId) { $currentRow = By-Id $RowAutomationId }
        $title = By-Id 'PageTitle'
        $viewport = if ($title) { Get-InventoryViewport $title.Current.ItemStatus $ListId }
        $scrollable = if ($title) { Get-InventoryScrollableHeight $title.Current.ItemStatus $ListId }
        $extent = if ($title) { Get-InventoryExtentHeight $title.Current.ItemStatus $ListId }
        if ($currentList -and $currentRow -and $viewport -and $null -ne $scrollable -and $scrollable -gt 0 -and
            $null -ne $extent -and $extent -gt 0) {
            [pscustomobject]@{
                List = $currentList; ViewportHeight = $viewport.Height; Scrollable = $scrollable; Extent = $extent
            }
        }
    } "$ListId clipped refresh anchor geometry"
    $visibleFraction = 1.0 - $ClippedFraction
    $indexMatch = [regex]::Match($RowText, '\d{4}$', [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $indexMatch.Success) { throw "$ListId clipped anchor '$RowText' has no synthetic row index." }
    $rowIndex = [int]$indexMatch.Value
    $rowHeightDip = $state.Extent / 1000
    $desiredOffset = [Math]::Max([double]0, [Math]::Min(
        [double]$state.Scrollable,
        [double](($rowIndex * $rowHeightDip) - $state.ViewportHeight + ($visibleFraction * $rowHeightDip))))
    Write-Host "MEASURED: $ListId clipped target row=$RowText, viewport=$($state.ViewportHeight) DIP, targetOffset=$desiredOffset."
    $scroll = $state.List.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $scroll.SetScrollPercent(
        [System.Windows.Automation.ScrollPattern]::NoScroll,
        100.0 * $desiredOffset / $state.Scrollable)
    $settled = Wait-ForStableOffset $ListId
    $clipped = Wait-ForUi {
        $currentList = By-Id $ListId
        $currentRow = if ($currentList) { Find-RowByText $currentList $RowText } else { $null }
        if (-not $currentRow -and $currentList -and $RowAutomationId) { $currentRow = By-Id $RowAutomationId }
        if (-not $currentList -or -not $currentRow) { return }
        $currentBounds = $currentRow.Current.BoundingRectangle
        $fullRowHeight = $rowHeightDip * (Get-NativeScale).Rasterization
        $fraction = [Math]::Max([double]0, [Math]::Min(
            [double]1,
            [double](($currentList.Current.BoundingRectangle.Bottom - $currentBounds.Top) / $fullRowHeight)))
        if ([Math]::Abs($fraction - $visibleFraction) -le 0.15) {
            [pscustomobject]@{ VisibleFraction = $fraction }
        }
    } "$ListId row clipped at the bottom by $([int]($ClippedFraction * 100)) percent"
    Write-Host "MEASURED: $ListId clipped anchor visible=$([Math]::Round($clipped.VisibleFraction * 100, 1)) percent; offset=$settled."
    $settled
}

function Test-ContainerCaptionText([string] $Actual, [string] $CountText, [switch] $LastKnown) {
    $expected = 'Snapshot · ' + $CountText
    if ($LastKnown) { $expected += ' (last known)' }
    $Actual.StartsWith($expected + ' · ', [StringComparison]::Ordinal) -or
        [string]::Equals($Actual, $expected, [StringComparison]::Ordinal)
}

function Wait-ContainerCaption([string] $CountText, [string] $Description, [switch] $LastKnown) {
    Wait-ForUi {
        $caption = By-Id 'ContainersInventoryCount'
        if ($caption -and -not $caption.Current.IsOffscreen -and
            (Test-ContainerCaptionText $caption.Current.Name $CountText -LastKnown:$LastKnown)) {
            $caption
        }
    } $Description
}

function Assert-FilterStep($List, $Filter, $Count, [string] $Query, [string] $CountText, [string] $FirstRow) {
    $listBounds = $List.Current.BoundingRectangle
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $Filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Query)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $countMs = $null
    while ($true) {
        Assert-Running
        if ($null -eq $countMs -and (Test-ContainerCaptionText $Count.Current.Name $CountText)) {
            $countMs = $watch.ElapsedMilliseconds
        }
        if ($null -ne $countMs) {
            $row = Find-RowByText $List $FirstRow
            if ($row -and (Test-VisibleBounds $row $listBounds)) { break }
        }
        if ([DateTime]::UtcNow -ge $deadline) {
            [Console]::Error.WriteLine("Filter '$Query': count text '$($Count.Current.Name)' (wanted '$CountText'), first row '$FirstRow' not visible.")
            throw 'Native UI assertion timed out.'
        }
        Start-Sleep -Milliseconds 5
    }
    $rowMs = $watch.ElapsedMilliseconds
    Write-Host "MEASURED: filter '$Query' count=$countMs ms; first-row=$rowMs ms (UIA-observed upper bound; 1000 synthetic rows)"
    if ($rowMs -gt 1000) { throw "Filtering '$Query' took $rowMs ms to show its first row (limit 1000 ms)." }
}

# Read-only diagnostic sample of the refresh-retention geometry. It never waits, retries or throws, so it cannot change the verdict.
function Get-RefreshRetentionGeometry(
        [string] $Point, [string] $ListId, [string] $RowText, [string] $RowAutomationId) {
    try {
        $title = By-Id 'PageTitle'
        $status = if ($title) { [string]$title.Current.ItemStatus } else { '' }
        $list = By-Id $ListId
        $row = if ($list -and $RowAutomationId) { By-Id $RowAutomationId }
        if (-not $row -and $list) { $row = Find-RowByText $list $RowText }
        $rect = {
            param($Element)
            if (-not $Element) { return 'none' }
            $bounds = $Element.Current.BoundingRectangle
            '{0:0.##},{1:0.##} {2:0.##}x{3:0.##}' -f $bounds.Left, $bounds.Top, $bounds.Width, $bounds.Height
        }
        $number = { param($Value) if ($null -eq $Value) { 'n/a' } else { ([double]$Value).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) } }
        $viewport = Get-InventoryViewport $status $ListId
        $scrolls = $status.IndexOf(';Scrolls=', [StringComparison]::Ordinal)
        $scrollText = if ($scrolls -ge 0) { $status.Substring($scrolls + 9) } else { '' }
        if ($scrollText.Length -gt 260) { $scrollText = $scrollText.Substring(0, 260) }
        $focused = try { Format-FocusedElementFailureDetails ([System.Windows.Automation.AutomationElement]::FocusedElement) } catch { 'unavailable' }
        'RefreshGeometry[{0}]: Offset={1}; Extent={2}; ViewportDip={3}; Row={4}; List={5}; Focused={6}; Scrolls={7}' -f
            $Point, (& $number (Get-InventoryOffset $status $ListId)), (& $number (Get-InventoryExtentHeight $status $ListId)),
            $(if ($viewport) { & $number $viewport.Height } else { 'n/a' }),
            (& $rect $row), (& $rect $list), $focused, $scrollText
    }
    catch {
        "RefreshGeometry[$Point]: unavailable ($($_.Exception.GetType().Name))"
    }
}

# Measured extent and anchor row UIA edges, used to tell a ScrollViewer compensating for content that grew above the anchor from real drift.
function Get-RefreshAnchorSample([string] $ListId, [string] $RowText, [string] $RowAutomationId) {
    try {
        $title = By-Id 'PageTitle'
        $extent = if ($title) { Get-InventoryExtentHeight $title.Current.ItemStatus $ListId }
        $list = By-Id $ListId
        $row = if ($list -and $RowAutomationId) { By-Id $RowAutomationId }
        if (-not $row -and $list) { $row = Find-RowByText $list $RowText }
        if ($null -eq $extent -or -not $row) { return $null }
        $bounds = $row.Current.BoundingRectangle
        [pscustomobject]@{
            Extent = [double]$extent; Left = [double]$bounds.Left; Top = [double]$bounds.Top
            Right = [double]($bounds.Left + $bounds.Width); Bottom = [double]($bounds.Top + $bounds.Height)
        }
    }
    catch { $null }
}

# The height in DIP of the viewport of a list, as the page reports it, or nothing when the page does not say.
function Get-InventoryViewportHeight([string] $ListId) {
    try {
        $title = By-Id 'PageTitle'
        $viewport = if ($title) { Get-InventoryViewport ([string]$title.Current.ItemStatus) $ListId }
        if ($viewport) { $viewport.Height }
    }
    catch { $null }
}

# One reading of what a refresh can move besides the list: the frame of the page, every scroller that the shell reports (its
# viewport height at its offset), the list, the row that holds the place (top and bottom within the list), the footer and the
# refresh button. The bounds are the pixels that UI Automation reports. The elements are the ones that the caller holds, so a
# reading is a few calls. It is read-only: it never waits, retries or throws, and a part that is not there reads "gone".
function Get-RefreshLayoutReading($Title, $List, $Row, $Footer, $Refresh) {
    try {
        $number = { param($Value) ([double]$Value).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) }
        $status = try { [string]$Title.Current.ItemStatus } catch { '' }
        $frame = [regex]::Match($status, '(?:^|;)Frame=(?<Size>[0-9.]+x[0-9.]+)')
        $scrollers = @([regex]::Matches($status,
                '(?<Id>[A-Za-z0-9_/]+):Viewport=[0-9.]+x(?<Height>[0-9.]+),Extent=[^,]+,Offset=[0-9.]+x(?<Offset>[0-9.]+)') |
            ForEach-Object { '{0}:{1}@{2}' -f $_.Groups['Id'].Value, $_.Groups['Height'].Value, $_.Groups['Offset'].Value })
        $listBounds = try { $List.Current.BoundingRectangle } catch { $null }
        $rowBounds = try { $Row.Current.BoundingRectangle } catch { $null }
        $footerBounds = try { $Footer.Current.BoundingRectangle } catch { $null }
        $refreshState = try { if ($Refresh.Current.IsEnabled) { 'on' } else { 'off' } } catch { 'gone' }
        $rowWithinList = if ($listBounds -and $rowBounds) {
            (& $number ($rowBounds.Top - $listBounds.Top)) + '..' + (& $number ($rowBounds.Top + $rowBounds.Height - $listBounds.Top))
        }
        else { 'gone' }
        'Frame={0}; Scrollers={1}; List={2}; Row={3}; Footer={4}; Refresh={5}' -f
            $(if ($frame.Success) { $frame.Groups['Size'].Value } else { 'n/a' }), ($scrollers -join ','),
            $(if ($listBounds) { & $number $listBounds.Height } else { 'gone' }), $rowWithinList,
            $(if ($footerBounds) { & $number $footerBounds.Height } else { 'gone' }), $refreshState
    }
    catch { 'unavailable' }
}

# What a refresh moved while it ran: a reading every few milliseconds, kept only when it differs from the one before, so that a
# change that lasts a moment shows and a long wait does not fill the failure. The final offset can be where a change left it
# long after the change is gone, and nothing else says what changed. It is read-only and decides nothing: it stops at the time or
# at the number of lines that it is given, and it never throws. The clock answers in milliseconds and is for tests.
function Get-RefreshLayoutTimeline([scriptblock] $Read, [int] $Milliseconds, [int] $StepMilliseconds = 15, [int] $MaximumLines = 24,
        [scriptblock] $Clock = $null) {
    $lines = [System.Collections.Generic.List[string]]::new()
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $elapsed = { if ($Clock) { [int](& $Clock) } else { [int]$watch.ElapsedMilliseconds } }
    $last = $null
    do {
        $reading = try { [string](& $Read) } catch { 'unavailable' }
        if ($reading -ne $last -and $lines.Count -lt $MaximumLines) {
            $lines.Add(('+{0}ms {1}' -f (& $elapsed), $reading))
        }
        $last = $reading
        Start-Sleep -Milliseconds $StepMilliseconds
    } while ((& $elapsed) -lt $Milliseconds)
    $lines.ToArray()
}

function Assert-RefreshRetention([string] $Label, [string] $ListId, [string] $RowPattern, [scriptblock] $FindRefresh,
        [int] $Calls, [string] $Trace, [string] $SelectionAutomationId, [string] $ReadyText,
        [switch] $FocusRefreshButton, [int] $TimelineMilliseconds = 1500) {
    $list = Wait-ForUi { By-Id $ListId } "$ListId inventory list before refresh retention"
    $scroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 50)
    $null = Wait-ForStableOffset $ListId
    $viewport = $list.Current.BoundingRectangle
    $centerY = $viewport.Top + $viewport.Height / 2
    $row = Get-ListItems $list | Where-Object { Test-VisibleBounds $_ $viewport } |
        Sort-Object { $b = $_.Current.BoundingRectangle; [Math]::Abs($b.Top + $b.Height / 2 - $centerY) } |
        Select-Object -First 1
    if (-not $row) { throw "$Label list has no fully visible row after scrolling." }
    $rowText = Get-RowTexts $row | Where-Object { $_ -match $RowPattern } | Select-Object -First 1
    if (-not $rowText) { throw "$Label middle row has no text matching $RowPattern." }
    if ($rowText -match '^smoke-(web-)?0000$') { throw "$Label list did not scroll; the middle row is the first row." }
    $rowAutomationId = [string]$row.Current.AutomationId
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $clippedRefreshAnchor = $MinimumSize -and $ListId -eq 'ContainerInventory'
    if (-not $clippedRefreshAnchor -and
            $row.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $row.SetFocus()
    # Find-RowByText skips the rows that are off screen. One wait for the row, its selection, its focus and its place on
    # screen timed out with the same text whether the row was not selected or only lay below the visible part, so the
    # first two waits come on their own and name what was missing. The last one needs all three at the same moment: a
    # bring-back that drops the selection or the focus after the second wait must not pass. When it times out, it prints
    # which of the three was missing at its last look.
    $null = Wait-ForUi { By-Id $rowAutomationId } "$Label row $rowText in the UI Automation tree"
    $null = Wait-ForUi {
        $current = By-Id $rowAutomationId
        $current -and $current.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected -and
            (Test-FocusOnRow $rowText)
    } "$Label row $rowText selected and focused"
    $lastLook = @{ InView = $false; Selected = $false; Focused = $false }
    try {
        $null = Wait-ForUi {
            $byId = By-Id $rowAutomationId
            $lastLook.InView = [bool] (Find-RowByText $list $rowText)
            $lastLook.Selected = [bool] $byId -and [bool] $byId.GetCurrentPattern(
                [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
            $lastLook.Focused = [bool] (Test-FocusOnRow $rowText)
            $lastLook.InView -and $lastLook.Selected -and $lastLook.Focused
        } "$Label row $rowText in view, selected and focused at the same moment"
    }
    catch {
        [Console]::Error.WriteLine("RefreshRetentionRowFailed; Label=$Label; Row=$rowText; InView=$($lastLook.InView); Selected=$($lastLook.Selected); Focused=$($lastLook.Focused)")
        throw
    }
    if ($SelectionAutomationId) {
        $null = Wait-ForUi { By-Id $SelectionAutomationId } "$Label selection marker '$SelectionAutomationId'"
        if ($ListId -eq 'ContainerInventory' -and (By-Id 'ContainerSelectionCount')) {
            throw 'ContainerSelectionCount must stay absent for a single selection.'
        }
    }
    $expected = if ($clippedRefreshAnchor) {
        Set-RefreshAnchorClippedAtBottom $ListId $rowAutomationId $rowText 0.50
    }
    else {
        Wait-ForStableOffset $ListId
    }
    $geometry = [System.Collections.Generic.List[string]]::new()
    $anchorBefore = $null
    if ($clippedRefreshAnchor) {
        $geometry.Add((Get-RefreshRetentionGeometry 'a-anchor-captured' $ListId $rowText $rowAutomationId))
    }

    $refresh = Wait-ForUi { $element = & $FindRefresh; if ($element -and $element.Current.IsEnabled) { $element } } "$Label refresh button"
    if ($refresh.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $refresh.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $null = Wait-ForUi { Test-VisibleBounds (& $FindRefresh) $window.Current.BoundingRectangle } "$Label refresh button visible"
    if ($FocusRefreshButton) {
        $refresh.SetFocus()
        $null = Wait-ForUi {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $focused -and $focused.Current.AutomationId -eq 'RefreshButton'
        } `
            "$Label refresh button focused before invoke"
    }
    # The default path invokes without SetFocus; the explicit variant covers the mouse path.
    # Baseline is taken after the refresh button was scrolled into view and focused, so only the refresh can move the anchor.
    $anchorBefore = if ($clippedRefreshAnchor) { Get-RefreshAnchorSample $ListId $rowText $rowAutomationId }
    # Every list is read right before the refresh and again when it has finished and settled, and what changed while it ran is
    # recorded, so that a failure says what moved. None of this decides anything.
    $listHeightBefore = Get-InventoryViewportHeight $ListId
    $geometry.Add((Get-RefreshRetentionGeometry 'a2-before-invoke' $ListId $rowText $rowAutomationId))
    $layoutTitle = By-Id 'PageTitle'
    $layoutFooter = By-Id 'SnapshotText'
    $refresh.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $timeline = @(Get-RefreshLayoutTimeline {
        Get-RefreshLayoutReading $layoutTitle $list $row $layoutFooter $refresh
    } $TimelineMilliseconds)
    Assert-Calls $Calls $Trace
    $null = Wait-ForUi { $element = & $FindRefresh; $element -and $element.Current.IsEnabled } "$Label refresh to finish"
    if ($ReadyText) {
        if ($ListId -eq 'ContainerInventory') {
            $null = Wait-ContainerCaption $ReadyText "$Label count '$ReadyText'"
        }
        else {
            $null = Wait-ForUi { Visible-Name $ReadyText } "$Label count '$ReadyText'"
        }
    }
    $geometry.Add((Get-RefreshRetentionGeometry 'b-refresh-finished' $ListId $rowText $rowAutomationId))

    try {
        $actual = Wait-ForStableOffset $ListId
        $retainedState = Wait-ForUi {
            try {
                $currentList = By-Id $ListId
                $retainedRow = if ($currentList -and $rowAutomationId) { By-Id $rowAutomationId }
                if (-not $retainedRow -and $currentList) { $retainedRow = Find-RowByText $currentList $rowText }
                if (-not $retainedRow) { return }
                $retainedSelection = [bool]$retainedRow -and $retainedRow.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
                [pscustomobject]@{
                    Row = $retainedRow; Selected = $retainedSelection
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "$Label retained row after refresh"
    }
    catch {
        $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "RefreshRetentionSettleFailed; Label=$diagnosticLabel; Phase=$diagnosticPhase")
        throw
    }
    $current = $retainedState.Row
    $selected = $retainedState.Selected
    $geometry.Add((Get-RefreshRetentionGeometry 'c-offset-settled' $ListId $rowText $rowAutomationId))
    $focusOk = Test-FocusOnRow $rowText
    $selectionVisible = -not $SelectionAutomationId -or [bool](By-Id $SelectionAutomationId)
    $geometry.Add((Get-RefreshRetentionGeometry 'd-assertion' $ListId $rowText $rowAutomationId))
    # Account for WinUI's single-precision offset storage while enforcing the user's visible retention tolerance.
    $offsetDelta = if ($null -ne $actual -and $null -ne $expected) {
        [Math]::Abs($actual - $expected)
    }
    $sameOffset = $null -ne $offsetDelta -and $offsetDelta -le 1.0
    # When content above the anchor changes height the ScrollViewer moves the offset by the same amount to keep the
    # anchor still. That is retention as the user sees it: accept it only with a measured, equal extent delta and an
    # anchor row whose UIA bounds did not move. Variants without a measured anchor keep the exact offset check.
    $anchorHeld = $false
    $anchorNote = ''
    if ($clippedRefreshAnchor -and -not $sameOffset -and $null -ne $offsetDelta -and $anchorBefore) {
        $anchorAfter = Get-RefreshAnchorSample $ListId $rowText $rowAutomationId
        if ($anchorAfter) {
            $extentDelta = $anchorAfter.Extent - $anchorBefore.Extent
            $signedOffsetDelta = $actual - $expected
            $anchorHeld = $extentDelta -ne 0 -and [Math]::Abs($signedOffsetDelta - $extentDelta) -le 1.0 -and
                [Math]::Abs($anchorAfter.Left - $anchorBefore.Left) -le 1.0 -and
                [Math]::Abs($anchorAfter.Top - $anchorBefore.Top) -le 1.0 -and
                [Math]::Abs($anchorAfter.Right - $anchorBefore.Right) -le 1.0 -and
                [Math]::Abs($anchorAfter.Bottom - $anchorBefore.Bottom) -le 1.0
            $anchorNote = " (offset delta $signedOffsetDelta equals extent delta $extentDelta; anchor row bounds unchanged)"
        }
    }
    if ((-not $sameOffset -and -not $anchorHeld) -or -not $focusOk -or -not $selected -or -not $selectionVisible) {
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        $focusedDetails = Format-FocusedElementFailureDetails $focused -IncludeControlType
        [Console]::Error.WriteLine("$Label retention failed; Expected offset=$expected; Actual offset=$actual; Row=$rowText; Selected=$selected; SelectionMarkerVisible=$selectionVisible")
        [Console]::Error.WriteLine("RefreshRetentionFailed; Label=$Label; Focused=$focusedDetails; FocusOnRow=$focusOk")
        # The height of the list before and after says whether a list that got lower moved the offset: an offset that moved
        # while the list kept its height was not moved to keep the row whole in a lower list.
        $listHeightAfter = Get-InventoryViewportHeight $ListId
        $offsetMoved = if ($null -ne $actual -and $null -ne $expected) { $actual - $expected }
        $dip = { param($Value) if ($null -eq $Value) { 'n/a' } else { ([double]$Value).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) } }
        [Console]::Error.WriteLine("RefreshRetentionMoved; Label=$Label; ListBefore=$(& $dip $listHeightBefore); ListAfter=$(& $dip $listHeightAfter); OffsetMoved=$(& $dip $offsetMoved)")
        foreach ($layout in $timeline) { [Console]::Error.WriteLine("RefreshRetentionTimeline; Label=$Label; $layout") }
        # Verdict is already decided; these samples only show whether the offset is still moving.
        for ($extra = 1; $extra -le 5; $extra++) {
            Start-Sleep -Milliseconds 400
            $geometry.Add((Get-RefreshRetentionGeometry "e$extra-after-failure" $ListId $rowText $rowAutomationId))
        }
        $traceText = ' Geometry trace: ' + ($geometry -join ' | ')
        [Console]::Error.WriteLine("RefreshRetentionGeometry; Label=$Label;$traceText")
        throw "$Label unchanged refresh lost scroll offset, focus, or selection.$traceText"
    }
    if ($clippedRefreshAnchor) {
        Write-Host "MEASURED: $Label refresh geometry trace: $($geometry -join ' | ')"
    }
    if ($anchorHeld) {
        Write-Host "MEASURED: $Label refresh kept the anchored row in place$anchorNote."
    }
    Write-Host "PASS: $Label unchanged refresh kept offset=$actual, focus and selection on $rowText."
}

function Assert-FooterSnapshotText([string] $Scenario) {
    $expectedPattern = if ($Scenario -eq 'LargeInventory') {
        '^1,000 containers · 1,000 images · Read (?<Time>.+)$'
    }
    elseif ($Scenario -eq 'Default') {
        '^1 container · 1 image · Read (?<Time>.+)$'
    }
    elseif ($Scenario -eq 'Owned') {
        # The container list of the owned session launch: smoke-endpoint and the seven containers of the Connect journey.
        '^8 containers · 0 images · Read (?<Time>.+)$'
    }
    else {
        throw "Unknown footer snapshot scenario '$Scenario'."
    }
    $expected = if ($Scenario -eq 'LargeInventory') {
        '1,000 containers · 1,000 images · Read …'
    }
    elseif ($Scenario -eq 'Default') {
        '1 container · 1 image · Read …'
    }
    else {
        '8 containers · 0 images · Read …'
    }

    # The footer shows the count of the first inventory read, and the session status says Connected before that read has
    # arrived. Until then the line is empty and UI Automation gives it no name, and a line that is there can still be the count
    # of an earlier read. So the line is read again, for as long as the other waits of this script last, until it has the count
    # of the scenario. A line that stays wrong fails with the text that was read last.
    $seen = [pscustomobject]@{ Actual = '<missing>'; Reads = 0 }
    $waitStarted = [DateTime]::UtcNow
    $timeValid = [bool] (Wait-ForUiOptional {
        $seen.Reads++
        $element = By-Id 'SnapshotText'
        $seen.Actual = Get-UiDiagnosticValue {
            if ($element) { [string]$element.Current.Name }
        } '<missing>'
        $match = [regex]::Match(
            $seen.Actual,
            $expectedPattern,
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
        $capturedTime = [System.DateTimeOffset]::MinValue
        $match.Success -and [System.DateTimeOffset]::TryParse(
            $match.Groups['Time'].Value,
            [System.Globalization.CultureInfo]::CurrentCulture,
            [System.Globalization.DateTimeStyles]::AllowWhiteSpaces,
            [ref]$capturedTime)
    } ($TimeoutSeconds * 1000))
    $actual = $seen.Actual

    if (-not $timeValid) {
        $scenarioSafe = Get-UiDiagnosticValue { $Scenario } '<missing>'
        $expectedSafe = Get-UiDiagnosticValue { $expected } '<missing>'
        $actualSafe = Get-UiDiagnosticValue { $actual } '<missing>'
        [Console]::Error.WriteLine("FooterSnapshotFailed; Scenario=$scenarioSafe; Expected=$expectedSafe; Actual=$actualSafe")
        $waitedMilliseconds = [int] ([DateTime]::UtcNow - $waitStarted).TotalMilliseconds
        [Console]::Error.WriteLine("FooterSnapshotWaited; Scenario=$scenarioSafe; Reads=$($seen.Reads); WaitedMilliseconds=$waitedMilliseconds")
        throw "FooterSnapshotFailed; Scenario=$scenarioSafe"
    }

    Write-Host "PASS: footer snapshot; Scenario=$Scenario; Text=$actual"
}

function Get-InventoryHeaderEdgeDeltas($HeaderBounds, $CellBounds) {
    $leadingDelta = if ($RightToLeft) {
        [Math]::Abs($HeaderBounds.Right - $CellBounds.Right)
    } else {
        [Math]::Abs($HeaderBounds.Left - $CellBounds.Left)
    }
    $trailingDelta = if ($RightToLeft) {
        [Math]::Abs($HeaderBounds.Left - $CellBounds.Left)
    } else {
        [Math]::Abs($HeaderBounds.Right - $CellBounds.Right)
    }
    [pscustomobject]@{
        Leading = $leadingDelta
        Trailing = $trailingDelta
    }
}

function Assert-ImageHeaderSingleLine($LineHeights, $HeaderScale) {
    $singleLineMaxDip = 24 * $HeaderScale.Text
    $wrapped = @($LineHeights.GetEnumerator() |
        Where-Object { $_.Value -gt $singleLineMaxDip } |
        ForEach-Object { '{0}={1:F1}DIP' -f $_.Key, $_.Value })
    $heights = @($LineHeights.GetEnumerator() |
        Sort-Object Key | ForEach-Object { '{0}={1:F1}DIP' -f $_.Key, $_.Value })
    Write-Host "MEASURED: Images headers single-line limit=$singleLineMaxDip DIP; heights=$($heights -join ', ')."
    if ($wrapped.Count -gt 0) {
        throw "Images headers exceeded one caption line: $($wrapped -join ', '); limit=$singleLineMaxDip DIP."
    }
    Write-Host 'PASS: every ImagesColumn header rendered on one line within the caption-line height limit.'
}

# Image, network and volume rows stack when the list is too narrow for its columns at the current text size.
# The widths match InventoryRowLayout, so a header that is hidden by mistake still fails.
function Test-StackedRowsExpected([string] $HeaderId, $List) {
    $columnsWidth = @{
        ImageInventoryHeader = 900
        NetworksColumnName = 760
        VolumeInventoryHeader = 760
    }[$HeaderId]
    if (-not $columnsWidth) { return $false }
    $scale = Get-NativeScale
    $List.Current.BoundingRectangle.Width / $scale.Rasterization -lt $columnsWidth * [Math]::Max(1, $scale.Text)
}

function Get-StackedRowMap([string] $HeaderId) {
    switch ($HeaderId) {
        'ImageInventoryHeader' {
            @{ Name = 'ImageRepositoryCell_'; Identifier = 'ImageIdCell_'; Actions = 'ImagesRowActions_'
               More = 'ImagesRowMore_'
               Labels = @('ImagesColumnCreated.Text', 'ImagesColumnSize.Text', 'ImagesColumnUsage.Text') }
        }
        'NetworksColumnName' {
            @{ Name = $null; Identifier = $null; Copy = 'NetworkCopyId_'; Actions = 'NetworkActions_'
               More = 'NetworkMore_'
               Labels = @('NetworksColumnDriverScope.Text', 'NetworksColumnEndpoints.Text') }
        }
        'VolumeInventoryHeader' {
            @{ Name = 'VolumesNameCell_'; Identifier = 'VolumesMountpointCell_'; Actions = 'VolumesRowActionsCell_'
               More = 'VolumesRowMore_'
               Labels = @('VolumesColumnDriver.Text', 'VolumesColumnScope.Text', 'VolumesColumnSize.Text') }
        }
        default { throw "No stacked row map exists for $HeaderId." }
    }
}

function Set-StackedRowExpanded($Row, [string] $MorePrefix, [bool] $Expanded, [string] $Label) {
    $state = if ($Expanded) { [System.Windows.Automation.ExpandCollapseState]::Expanded }
        else { [System.Windows.Automation.ExpandCollapseState]::Collapsed }
    # In a small window a row that is open can be taller than its list, and its button can be scrolled out of view.
    $more = Wait-ForUi { Find-DescendantByIdPrefix $Row $MorePrefix -IncludeOffscreen } "$Label button for the row's other fields"
    $pattern = $more.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -ne $state) {
        if ($Expanded) { $pattern.Expand() } else { $pattern.Collapse() }
    }
    $null = Wait-ForUi {
        $current = Find-DescendantByIdPrefix $Row $MorePrefix -IncludeOffscreen
        if ($current -and $current.GetCurrentPattern(
                [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Current.ExpandCollapseState -eq $state) { $current }
    } "$Label row to report $state"
}

# Closes an open stacked row the way a person does, with its own button, and waits until it is drawn closed again. In a
# small window an open row can be taller than its list, and the last field that was scrolled to leaves the button for the
# other fields out of view, so the button is brought back into view first. The row reports closed before it is laid out and
# drawn closed, so its labels have to be gone from the tree. A row that the page has replaced has no labels either, because
# the finder answers nothing for a row that is not available, so the row itself is asked first, and a row that is not
# available is not drawn closed. The question is a call: Windows PowerShell gives nothing for a property that fails, so
# $Row.Current.AutomationId of a row that is not available is $null and no error. UI Automation reports only the visible
# part of an element, so no height is compared.
function Close-StackedRow($Row, [string] $MorePrefix, [string[]] $Labels, [string] $Label) {
    $null = Wait-InViewport { Find-DescendantByIdPrefix $Row $MorePrefix -IncludeOffscreen } `
        "$Label button for the row's other fields" -PreserveFocus
    Set-StackedRowExpanded $Row $MorePrefix $false $Label
    $null = Wait-ForUi {
        try {
            $null = $Row.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::AutomationIdProperty)
            @($Labels | Where-Object { Find-DescendantByExactName $Row $_ }).Count -eq 0
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            $false
        }
    } "$Label stacked row to be drawn closed again"
}

function Assert-StackedRow([string] $HeaderId, $List, $Row) {
    if (By-Id $HeaderId) { throw "$HeaderId is still exposed while its rows are stacked." }
    $map = Get-StackedRowMap $HeaderId
    $viewport = $List.Current.BoundingRectangle
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    Set-StackedRowExpanded $Row $map.More $false $HeaderId
    $texts = @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
    $cells = [ordered]@{
        Name = if ($map.Name) { Find-DescendantByIdPrefix $Row $map.Name } else { $texts[0] }
        Identifier = if ($map.Identifier) { Find-DescendantByIdPrefix $Row $map.Identifier } else { $texts[1] }
    }
    if ($map.ContainsKey('Copy')) { $cells.Copy = Find-DescendantByIdPrefix $Row $map.Copy }
    $cells.Actions = Find-DescendantByIdPrefix $Row $map.Actions
    $cells.More = Find-DescendantByIdPrefix $Row $map.More
    foreach ($cell in $cells.GetEnumerator()) {
        if (-not $cell.Value) { throw "$HeaderId stacked row did not expose its $($cell.Key)." }
        Assert-VisibleBounds $cell.Value $viewport "$HeaderId stacked row $($cell.Key)"
    }

    # Reading order: name, identifier, then the row's buttons.
    $order = @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
    $previous = -1
    foreach ($cell in $cells.GetEnumerator()) {
        $position = [Array]::FindIndex([object[]]$order, [Predicate[object]] {
            param($candidate) [System.Windows.Automation.Automation]::Compare($candidate, $cell.Value)
        })
        if ($position -le $previous) { throw "$HeaderId stacked row reads its $($cell.Key) out of order." }
        $previous = $position
    }

    # A name may wrap onto a few lines. A squeezed cell would be many lines tall.
    $scale = Get-NativeScale
    $lineHeight = 20 * [Math]::Max(1, $scale.Text) * $scale.Rasterization
    foreach ($key in 'Name', 'Identifier') {
        $bounds = $cells[$key].Current.BoundingRectangle
        if ($bounds.Height -gt 3 * $lineHeight + 4) {
            throw "$HeaderId stacked row squeezed its $key into $($bounds.Width)x$($bounds.Height)."
        }
    }
    $nameBounds = $cells.Name.Current.BoundingRectangle
    $actionBounds = $cells.Actions.Current.BoundingRectangle
    if ($nameBounds.IntersectsWith($actionBounds) -or
        $cells.Identifier.Current.BoundingRectangle.Top -lt $nameBounds.Bottom - 1) {
        throw "$HeaderId stacked row overlaps: Name=$nameBounds; Identifier=$($cells.Identifier.Current.BoundingRectangle); Actions=$actionBounds."
    }
    $labels = @($map.Labels | ForEach-Object { Get-ExpectedUiText (Get-ResourceValue $_) })
    $collapsedTexts = @(Get-RowTexts $Row)
    foreach ($label in $labels) {
        if ($collapsedTexts -ccontains $label) { throw "$HeaderId stacked row showed '$label' before it was opened." }
    }
    $rowHeight = {
        try { $Row.Current.BoundingRectangle.Height }
        catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
    }
    $null = Wait-ForStableHeight $rowHeight "$HeaderId stacked row closed"

    Set-StackedRowExpanded $Row $map.More $true $HeaderId
    foreach ($label in $labels) {
        # An open row can be taller than the list in a small window, so each field is scrolled to on its own.
        $null = Wait-InViewport { Find-DescendantByExactName $Row $label } `
            "$HeaderId stacked row label '$label'" -PreserveFocus
    }
    Close-StackedRow $Row $map.More $labels $HeaderId
    $null = Wait-ForStableHeight $rowHeight "$HeaderId stacked row to hold still after it closed"
    Write-Host "PASS: $HeaderId rows are stacked: name, identifier and actions are fully visible in reading order, and the other $($labels.Count) fields open and close with their labels. MEASURED: List=$viewport; Name=$nameBounds; Actions=$actionBounds"
}

function Assert-InventoryHeaderColumnsAligned($HeaderId, $List, $Row) {
    if (Test-StackedRowsExpected $HeaderId $List) {
        Assert-StackedRow $HeaderId $List $Row
        return
    }
    if ($HeaderId -ceq 'ImageInventoryHeader') {
        $script:imageHeaderLineHeights = @{}
        $imageHeaderLineHeights = @{}
        $headerScale = Get-NativeScale
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $texts = @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
        if ($texts.Count -lt 5) {
            $rowId = if ($Row) { [string]$Row.Current.AutomationId } else { '<missing>' }
            $rowName = if ($Row) { [string]$Row.Current.Name } else { '<missing>' }
            [Console]::Error.WriteLine("InventoryHeaderRowCellsFailed; Header=$HeaderId; RowId=$rowId; RowName=$rowName; TextCount=$($texts.Count)")
            throw "Images inventory row did not expose the five expected text cells; Header=$HeaderId; TextCount=$($texts.Count)."
        }
    }
    switch ($HeaderId) {
        'ContainerInventoryHeader' {
            $cells = @(
                @{ Header = 'ContainersColumnContainer';
                   Prefix = 'ContainerNameCell_'; Label = 'Container' },
                @{ Header = 'ContainersColumnState';
                   Prefix = 'ContainerStateCell_'; Label = 'State' },
                @{ Header = 'ContainersColumnPorts';
                   Prefix = 'ContainerPortsCell_'; Label = 'Ports' },
                @{ Header = 'ContainersColumnActions';
                   Prefix = 'ContainerActionsCell_'; Label = 'Actions' }
            )
        }
        'ImageInventoryHeader' {
            $cells = @(
                @{ Header = 'ImagesColumnRepository';
                   Prefix = 'ImageRepositoryCell_'; Label = 'Repository' },
                @{ Header = 'ImagesColumnTag';
                   Prefix = 'ImageTagCell_'; Label = 'Tag' },
                @{ Header = 'ImagesColumnId';
                   Prefix = 'ImageIdCell_'; Label = 'ID' },
                @{ Header = 'ImagesColumnCreated';
                   Prefix = 'ImageCreatedCell_'; Label = 'Created' },
                @{ Header = 'ImagesColumnSize';
                   Prefix = 'ImageSizeCell_'; Label = 'Size' },
                @{ Header = 'ImagesColumnUsage';
                   Prefix = 'ImageUsageCell_'; Label = 'Usage' },
                @{ Header = 'ImagesColumnActions';
                   Prefix = 'ImagesRowActions_'; Label = 'Actions' }
            )
        }
        'VolumeInventoryHeader' {
            $cells = @(
                @{ Header = 'VolumesColumnName';
                   Prefix = 'VolumesNameCell_'; Label = 'Name' },
                @{ Header = 'VolumesColumnDriver';
                   Prefix = 'VolumesDriverCell_'; Label = 'Driver' },
                @{ Header = 'VolumesColumnScope';
                   Prefix = 'VolumesScopeCell_'; Label = 'Scope' },
                @{ Header = 'VolumesColumnMountpoint';
                   Prefix = 'VolumesMountpointCell_'; Label = 'Mountpoint' },
                @{ Header = 'VolumesColumnSize';
                   Prefix = 'VolumesSizeCell_'; Label = 'Size' },
                @{ Header = 'VolumesColumnActions';
                   Prefix = 'VolumesRowActionsCell_';
                   DetailsCell = Find-DescendantByIdPrefix $Row 'VolumesRowDetails_';
                   MoreCell = Find-DescendantByIdPrefix $Row 'VolumesRowActions_'; Label = 'Actions' }
            )
        }
        default { throw "No inventory column map exists for $HeaderId." }
    }

    foreach ($column in $cells) {
        if ($column.Prefix) {
            $column.Cell = Wait-ForUi {
                Find-DescendantByIdPrefix $Row $column.Prefix
            } "$($column.Label) inventory row cell"
        }
        $header = Wait-ForUi { By-Id $column.Header } "$($column.Label) inventory column header"
        if (-not $column.Cell) {
            $diagnosticHeader = ([string] $HeaderId) -replace '[\r\n;]', ' '
            $diagnosticLabel = ([string] $column.Label) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine(
                "InventoryHeaderCellMissing; Header=$diagnosticHeader; Label=$diagnosticLabel")
            throw "$($column.Label) inventory row cell was not realized."
        }
        Assert-VisibleBounds $header $window.Current.BoundingRectangle "$($column.Label) inventory column header"
        Assert-VisibleBounds $column.Cell $List.Current.BoundingRectangle "$($column.Label) inventory row cell"
        $headerBounds = $header.Current.BoundingRectangle
        $cellBounds = $column.Cell.Current.BoundingRectangle
        $edgeDeltas = Get-InventoryHeaderEdgeDeltas $headerBounds $cellBounds
        $leadingDelta = $edgeDeltas.Leading
        $trailingDelta = $edgeDeltas.Trailing
        if ($leadingDelta -gt 2 -or $trailingDelta -gt 2) {
            $diagnosticHeader = ([string] $HeaderId) -replace '[\r\n;]', ' '
            $diagnosticLabel = ([string] $column.Label) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine(
                "InventoryHeaderAlignmentFailed; Header=$diagnosticHeader; Label=$diagnosticLabel; LeadingDelta=$leadingDelta; TrailingDelta=$trailingDelta; HeaderBounds=$headerBounds; CellBounds=$cellBounds; Direction=$(if ($RightToLeft) { 'RightToLeft' } else { 'LeftToRight' })")
            throw "$($column.Label) header and row differ by leading=$leadingDelta and trailing=$trailingDelta DIP."
        }

        if ($HeaderId -ceq 'ImageInventoryHeader') {
            $script:imageHeaderLineHeights[$column.Header] = $headerBounds.Height
            $imageHeaderLineHeights[$column.Header] =
                $headerBounds.Height / $headerScale.Rasterization
        }

        if ($column.ContainsKey('DetailsCell')) {
            if (-not $column.DetailsCell -or -not $column.MoreCell) {
                throw "$($column.Label) inventory row actions were not realized."
            }
            $detailsBounds = $column.DetailsCell.Current.BoundingRectangle
            $moreBounds = $column.MoreCell.Current.BoundingRectangle
            if ($RightToLeft -and $detailsBounds.Left -lt $moreBounds.Right - 2) {
                [Console]::Error.WriteLine(
                    "InventoryActionsOrderFailed; Header=$HeaderId; Direction=RightToLeft; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds")
                throw 'Details must sit to the right of More in a right-to-left inventory row.'
            }
            if (-not $RightToLeft -and $detailsBounds.Right -gt $moreBounds.Left + 2) {
                [Console]::Error.WriteLine(
                    "InventoryActionsOrderFailed; Header=$HeaderId; Direction=LeftToRight; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds")
                throw 'Details must sit to the left of More in a left-to-right inventory row.'
            }
            Write-Host "MEASURED: Inventory actions; Header=$HeaderId; HeaderBounds=$headerBounds; CellBounds=$cellBounds; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds"
        }
    }

    if ($HeaderId -ceq 'ImageInventoryHeader') {
        $oneLineHeight = ($script:imageHeaderLineHeights.Values | Measure-Object -Minimum).Minimum
        $wrapped = @($script:imageHeaderLineHeights.GetEnumerator() |
            Where-Object { $_.Value -gt $oneLineHeight + 1 } |
            ForEach-Object { "$($_.Key)=$($_.Value)" })
        if ($wrapped.Count -gt 0) {
            throw "Images headers did not stay on one caption line: $($wrapped -join ', '); baseline=$oneLineHeight."
        }
        Assert-ImageHeaderSingleLine $imageHeaderLineHeights $headerScale
        $script:imageHeaderLineHeights = $null
    }
}

function Assert-H2cSelectedContainerHeaderAlignment([string] $Context) {
    try {
        $list = Wait-ForUi { By-Id 'ContainerInventory' } "$Context selected container inventory"
        $row = Wait-ForUi { Find-RowByText $list 'smoke-web' } "$Context selected container row"
        Assert-VisibleBounds $row $list.Current.BoundingRectangle "$Context selected container row"
        $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            $candidate = Find-RowByText $list 'smoke-web'
            if ($candidate -and $candidate.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) {
                $candidate
            }
        } "$Context container row selection"
        $row = Wait-ForUi {
            Find-RowByText $list 'smoke-web'
        } "$Context selected container row after selection"
        Assert-InventoryHeaderColumnsAligned 'ContainerInventoryHeader' $list $row
    }
    catch {
        $marker = if ($Context -eq 'Maximize') {
            'H2cMaximizeContainerHeaderFailed'
        } else {
            'H2cMinimumSizeContainerHeaderFailed'
        }
        [Console]::Error.WriteLine("$marker; Context=$Context; Error=$($_.Exception.Message)")
        throw
    }
    Write-Host "PASS: $Context selected container row headers align within 2 DIP."
}

# A list that shows hardly more than one row, as at 200% text in the smallest window, can cut every row at its midpoint. UI
# Automation reports only the part of a row that shows, so the row nearest the middle can pass for whole while a cell of it
# is out of view. A person scrolls the row into view before they read it, and so does this. The result is the row, found
# again after the scroll.
function Show-InventoryRowWhole($Row, [string] $Label) {
    $rowId = [string] $Row.Current.AutomationId
    Wait-InViewport { if ($rowId) { By-Id $rowId } else { $Row } } "$Label row nearest the midpoint of the list" -PreserveFocus
}

function Assert-PinnedInventory([string] $Label, [string] $HeaderId, [string] $ListId) {
    $list = Wait-ForUi { By-Id $ListId } "$Label inventory list"
    $stacked = Test-StackedRowsExpected $HeaderId $list
    if (-not $stacked) {
        $header = Wait-ForUi { By-Id $HeaderId } "$Label pinned inventory header"
        Assert-VisibleBounds $header $window.Current.BoundingRectangle "$Label pinned inventory header"
        $before = $header.Current.BoundingRectangle
    }
    $scroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if (-not $scroll.Current.VerticallyScrollable) {
        throw "$Label inventory did not overflow its sole inventory scrollport."
    }
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 50)
    $null = Wait-ForStableOffset $ListId
    $midpoint = Wait-ForUi {
        try {
            $currentList = By-Id $ListId
            if (-not $currentList) { return }
            $currentViewport = $currentList.Current.BoundingRectangle
            $centerY = $currentViewport.Top + $currentViewport.Height / 2
            $currentRow = Get-ListItems $currentList |
                Where-Object { Test-VisibleBounds $_ $currentViewport } |
                Sort-Object {
                    $bounds = $_.Current.BoundingRectangle
                    [Math]::Abs($bounds.Top + $bounds.Height / 2 - $centerY)
                } | Select-Object -First 1
            if ($currentRow) {
                [pscustomobject]@{
                    List = $currentList
                    Viewport = $currentViewport
                    Row = $currentRow
                }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } "$Label fully visible row after scrolling to its midpoint"
    $list = $midpoint.List
    $viewport = $midpoint.Viewport
    $row = Show-InventoryRowWhole $midpoint.Row $Label
    if ($stacked) {
        Assert-StackedRow $HeaderId $list $row
        Write-Host "PASS: $Label stacked rows hold their layout at the midpoint of the virtualized list."
        return
    }
    $after = (Wait-ForUi { By-Id $HeaderId } "$Label header after scrolling").Current.BoundingRectangle
    if ([Math]::Abs($before.Top - $after.Top) -gt 2 -or $after.Bottom -gt $viewport.Top + 2) {
        throw "$Label header moved into or away from its pinned position while rows scrolled."
    }
    Assert-InventoryHeaderColumnsAligned $HeaderId $list $row
    Write-Host "PASS: $Label column header stayed pinned and aligned at the midpoint of the virtualized list."
}

# Resizing the window with a row selected keeps the row selected, keeps the keyboard focus on the row's actions button and
# keeps the row in view, also where the list changes between columns and stacked rows. Stacked rows are taller, so the row
# that a layout change pushes out of view is one near the bottom of the list: the step takes the last whole row.

function Get-FocusedAutomationId {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and (Test-PodWinOwnedElement $focused)) { return [string] $focused.Current.AutomationId }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
    ''
}

# What one look at the row shows: whether it is among the rows on screen and selected, whether it is wholly inside its
# list, where the keyboard focus is and which layout the list has.
function Get-InventoryRowReading([string] $HeaderId, [string] $ListId, [string] $RowId) {
    try {
        $list = By-Id $ListId
        $row = if ($list) { By-Id $RowId } else { $null }
        $listBounds = if ($list) { $list.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
        $rowBounds = [System.Windows.Rect]::Empty
        $selected = $false
        $whole = $false
        if ($row) {
            $rowBounds = $row.Current.BoundingRectangle
            $selected = [bool] $row.GetCurrentPattern(
                [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
            $whole = [bool] (Test-VisibleBounds $row $listBounds -UseRoundingTolerance)
        }
        [pscustomobject]@{
            ListFound = [bool] $list; RowFound = [bool] $row; Selected = $selected; Whole = $whole
            FocusedId = Get-FocusedAutomationId; Stacked = -not (By-Id $HeaderId)
            RowBounds = $rowBounds; ListBounds = $listBounds
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# What is wrong with a reading, in words. Nothing is wrong when the row is selected and wholly in view and the focus is on
# its actions button.
function Get-InventoryRowProblems($Reading, [string] $ActionsId) {
    if (-not $Reading) { return 'the row could not be read' }
    $problems = [System.Collections.Generic.List[string]]::new()
    if (-not $Reading.ListFound) { $problems.Add('the list is not there') }
    elseif (-not $Reading.RowFound) { $problems.Add('the row is not among the rows on screen') }
    else {
        if (-not $Reading.Selected) { $problems.Add('the row is no longer selected') }
        if (-not $Reading.Whole) { $problems.Add('the row is not wholly in view') }
    }
    if ($Reading.FocusedId -cne $ActionsId) {
        $problems.Add("the keyboard focus is on '$($Reading.FocusedId)', not on the row's actions button")
    }
    $problems.ToArray()
}

# The page brings the row back after a layout change as late work, so the check waits for it. It returns the reading.
function Assert-InventoryRowKept(
    [string] $Label, [string] $HeaderId, [string] $ListId, [string] $RowId, [string] $ActionsId) {
    $look = @{ Reading = $null; Problems = @() }
    $kept = Wait-ForUiOptional {
        $look.Reading = Get-InventoryRowReading $HeaderId $ListId $RowId
        $look.Problems = @(Get-InventoryRowProblems $look.Reading $ActionsId)
        if ($look.Problems.Count -eq 0) { $look.Reading }
    } 8000
    if ($kept) {
        $layout = if ($kept.Stacked) { 'stacked rows' } else { 'columns' }
        Write-Host "PASS: $Label, the row is still selected, the keyboard focus is on its actions button and the row is wholly in view ($layout)."
        return $kept
    }
    $reading = $look.Reading
    $detail = if ($reading) {
        $layoutNow = if ($reading.Stacked) { 'Stacked' } else { 'Columns' }
        "Layout=$layoutNow; RowFound=$($reading.RowFound); Selected=$($reading.Selected); Whole=$($reading.Whole); " +
            "FocusedId=$($reading.FocusedId); Row=$($reading.RowBounds); List=$($reading.ListBounds)"
    } else { 'Reading=none' }
    [Console]::Error.WriteLine("InventoryRowNotKept; Label=$Label; Problems=$($look.Problems -join ' | '); $detail")
    throw "$Label did not keep the selected row, the keyboard focus on its actions button and the row in view: $($look.Problems -join '; ')."
}

# The layout follows the width of the list on the next layout pass, and the header goes with it. Returns whether the rows
# are stacked once the layout that is on screen is the one that the width calls for.
function Wait-InventoryLayoutSettled([string] $HeaderId, [string] $ListId, [string] $Description) {
    $settled = @{ Stacked = $false }
    $null = Wait-ForUi {
        $list = By-Id $ListId
        if (-not $list) { return }
        $stacked = -not (By-Id $HeaderId)
        if ($stacked -eq (Test-StackedRowsExpected $HeaderId $list)) {
            $settled.Stacked = $stacked
            $true
        }
    } $Description
    $settled.Stacked
}

# The window widths to try for the other layout, in DIP, at most two. The navigation pane opens at 900 DIP and then takes
# 220 DIP and more from the list, so the list is narrowest just above that width: at 100% text a window between about 913
# and 1,037 DIP wide stacks the rows, and a wider one has columns again. Stacked rows need the widest list that the work
# area gives to have columns.
function Get-InventoryResizeWidths([bool] $Stacked, [double] $WorkWidthDip) {
    if ($Stacked) { return [Math]::Floor($WorkWidthDip) }
    960, 1000
}

# The window as it is, in another width, inside the work area.
function New-InventoryResizeTarget($Original, $Work, [double] $WidthDip, [double] $RasterizationScale) {
    $workWidth = [double] ($Work.Right - $Work.Left)
    [pscustomobject]@{
        Left = $Work.Left
        Top = $Work.Top
        Width = [int] [Math]::Min([Math]::Ceiling($WidthDip * $RasterizationScale), $workWidth)
        Height = [int] $Original.Height
        WorkLeft = $Work.Left
        WorkTop = $Work.Top
        WorkRight = $Work.Right
        WorkBottom = $Work.Bottom
    }
}

# UI Automation reports only the part of a row that shows. A list that ends a few pixels into a row shows that row with the
# height of the part and, below the list, an actions button that is off screen or a sliver, and the row still passes for a
# whole one. The list is at its top, so the rows that show are the whole ones and, at the bottom, one that is cut off. A row
# is whole when it is as high as the highest row on screen. The last whole row is the last such row whose actions button is
# wholly in view, and nothing is waited for on the row that is cut off.
function Get-LastWholeInventoryRow($List, [string] $ActionsPrefix) {
    $viewport = $List.Current.BoundingRectangle
    $rows = @(Get-ListItems $List | Where-Object { Test-VisibleBounds $_ $viewport } |
        Sort-Object { $_.Current.BoundingRectangle.Top })
    if ($rows.Count -eq 0) { return }
    $wholeHeight = ($rows | ForEach-Object { $_.Current.BoundingRectangle.Height } | Measure-Object -Maximum).Maximum
    for ($index = $rows.Count - 1; $index -ge 0; $index--) {
        $row = $rows[$index]
        if ($row.Current.BoundingRectangle.Height -lt ($wholeHeight - 1)) { continue }
        $button = Find-DescendantByIdPrefix $row $ActionsPrefix
        if ($button -and (Test-VisibleBounds $button $viewport)) {
            return [pscustomobject]@{
                Row = $row; RowId = [string] $row.Current.AutomationId; ActionsId = [string] $button.Current.AutomationId
            }
        }
        # A whole row without its actions button in view is a fault, not a reason to take the row above it.
        return
    }
}

# Columns line up with their header only when the header followed the rows through the change of layout: a header that kept
# the widths of an earlier layout, or one that was never synchronized, shows here. The row is the one that the step follows.
function Assert-InventoryColumnsLineUp([string] $Label, [string] $HeaderId, [string] $ListId, [string] $RowId) {
    $list = Wait-ForUi { By-Id $ListId } "$Label inventory list to check its header"
    $row = Wait-ForUi { By-Id $RowId } "$Label row to check its header"
    Assert-InventoryHeaderColumnsAligned $HeaderId $list $row
    Write-Host "PASS: $Label, the column header lines up with the columns of the row."
}

function Assert-InventoryRowSurvivesResize(
    [string] $Label, [string] $HeaderId, [string] $ListId, [string] $ActionsPrefix) {
    $script:phase = "$Label row kept through a window resize"
    if ($Maximize) {
        Write-Host "SKIPPED (maximized): $Label row kept through a window resize; a maximized window cannot be resized."
        return
    }
    $scale = Get-NativeScale
    $list = Wait-ForUi { By-Id $ListId } "$Label inventory list before the window resize"
    $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(
        [System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForStableOffset $ListId
    $chosen = Wait-ForUi {
        $currentList = By-Id $ListId
        if ($currentList) { Get-LastWholeInventoryRow $currentList $ActionsPrefix }
    } "$Label last whole row with its actions button"
    $chosen.Row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-InViewport {
        $current = By-Id $chosen.RowId
        if ($current) { Find-DescendantByIdPrefix $current $ActionsPrefix }
    } "$Label actions button of the selected row"
    $began = Assert-InventoryRowKept "$Label before the window resize" $HeaderId $ListId $chosen.RowId $chosen.ActionsId

    $startStacked = [bool] $began.Stacked
    $startName = if ($startStacked) { 'stacked rows' } else { 'columns' }
    $original = $window.Current.BoundingRectangle
    $work = Get-WindowMonitorWorkRectangle $process.MainWindowHandle
    $workWidthDip = ($work.Right - $work.Left) / $scale.Rasterization
    $target = $null
    $reached = $null
    foreach ($widthDip in @(Get-InventoryResizeWidths $startStacked $workWidthDip)) {
        $target = New-InventoryResizeTarget $original $work $widthDip $scale.Rasterization
        Resize-DialogGeometryWindow 'Target' $original $target
        $stacked = Wait-InventoryLayoutSettled $HeaderId $ListId "$Label list to take its layout in a window $widthDip DIP wide"
        $now = Assert-InventoryRowKept "$Label after the window was resized to $widthDip DIP wide" `
            $HeaderId $ListId $chosen.RowId $chosen.ActionsId
        if (-not $stacked) {
            Assert-InventoryColumnsLineUp "$Label after the window was resized to $widthDip DIP wide" $HeaderId $ListId $chosen.RowId
        }
        if ($stacked -ne $startStacked) {
            $reached = [pscustomobject]@{ WidthDip = $widthDip; Stacked = $stacked; ListDip = $now.ListBounds.Width / $scale.Rasterization }
            break
        }
    }
    Resize-DialogGeometryWindow 'Minimum' $original $target
    $backStacked = Wait-InventoryLayoutSettled $HeaderId $ListId "$Label list to take its layout again in the window that it began in"
    $null = Assert-InventoryRowKept "$Label after the window came back" $HeaderId $ListId $chosen.RowId $chosen.ActionsId
    if ($backStacked -ne $startStacked) {
        [Console]::Error.WriteLine("InventoryResizeLayoutNotRestored; Label=$Label; Start=$startName; Stacked=$backStacked")
        throw "$Label did not show $startName again when the window came back."
    }
    if (-not $backStacked) {
        Assert-InventoryColumnsLineUp "$Label after the window came back" $HeaderId $ListId $chosen.RowId
    }

    $startDip = $began.ListBounds.Width / $scale.Rasterization
    if ($reached) {
        $reachedName = if ($reached.Stacked) { 'stacked rows' } else { 'columns' }
        Write-Host ("PASS: $Label row kept through a window resize: $startName (list {0:F0} DIP), then $reachedName in a window {1:F0} DIP wide (list {2:F0} DIP), then $startName again. After each change the same row was selected, the keyboard focus was on its actions button and the row was in view." -f
            $startDip, $reached.WidthDip, $reached.ListDip)
    }
    elseif ($scale.Text -lt 1.5) {
        [Console]::Error.WriteLine("InventoryResizeNoLayoutChange; Label=$Label; TextScale=$($scale.Text); Start=$startName; StartListDip=$startDip; Work=$workWidthDip")
        throw "$Label did not change between columns and stacked rows in any window that was tried at $($scale.Text) text, so the resize was not checked across the change."
    }
    else {
        Write-Host ("NOTE: $Label row resize: no window up to the work area changes the layout at {0:F2} text (the list never gets as wide as the columns need), so the rows stayed $startName and the resize was checked within them." -f $scale.Text)
    }
}

# The rows that a list shows whole: scrolled into view, and inside the list with room above and below. UI Automation reports
# only the visible part of an element, so a row that an edge of the list cuts off touches that edge.
function Get-WholeListRows($List) {
    $viewport = $List.Current.BoundingRectangle
    @(Get-ListItems $List | Where-Object {
        $bounds = $_.Current.BoundingRectangle
        (Test-VisibleBounds $_ $viewport) -and
            $bounds.Top -gt $viewport.Top + 4 -and
            $bounds.Bottom -lt $viewport.Bottom - 4
    })
}

# The whole rows of a list once they hold still, so that a list that is still scrolling or laying out its rows is not read
# halfway. Nothing when no row stays whole for 1.5 seconds.
function Read-StableWholeRows([string] $ListId) {
    $state = @{ Previous = '' }
    $stable = Wait-ForUiOptional {
        try {
            $current = By-Id $ListId
            if (-not $current) { return }
            $rows = @(Get-WholeListRows $current)
            $signature = (@($rows | ForEach-Object {
                $bounds = $_.Current.BoundingRectangle
                '{0}:{1}:{2}' -f $_.Current.AutomationId, $bounds.Top, $bounds.Height
            }) -join '|')
            $same = $rows.Count -gt 0 -and $signature -ceq $state.Previous
            $state.Previous = $signature
            if ($same) { [pscustomobject]@{ Rows = $rows } }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 1500
    if ($stable) { $stable.Rows }
}

# What a person does with a list that shows only about one row at a time, as at 200% text in the smallest window: look at the
# rows that are whole, scroll down the list, and look again, until Count different rows have been seen whole. A list that
# shows enough rows at once is not scrolled. The result holds the height of each row and the rows that were whole at the
# last look.
function Measure-DifferentRowHeights([string] $ListId, [int] $Count) {
    $heights = [ordered]@{}
    $looks = 0
    foreach ($percent in @($null) + @(10, 20, 30, 40, 60, 70, 80, 90)) {
        if ($null -ne $percent) {
            $list = Wait-ForUi { By-Id $ListId } "$ListId inventory list to scroll"
            $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(
                [System.Windows.Automation.ScrollPattern]::NoScroll, $percent)
            $null = Wait-ForStableOffset $ListId
        }
        $looks++
        $rows = @(Read-StableWholeRows $ListId)
        foreach ($row in $rows) {
            $heights[[string] $row.Current.AutomationId] = [double] $row.Current.BoundingRectangle.Height
        }
        if ($heights.Count -ge $Count) {
            return [pscustomobject]@{ Heights = @($heights.Values); Rows = $rows; Looks = $looks }
        }
    }
    [Console]::Error.WriteLine(
        "RowHeightsNotMeasured; List=$ListId; Needed=$Count; Measured=$($heights.Count); Looks=$looks; Heights=$(@($heights.Values) -join ',')")
    throw "$ListId showed $($heights.Count) different row(s) whole in $looks look(s) while it was scrolled; $Count are needed to compare their heights."
}

function Assert-CompactUnknownImageUsage($List) {
    $listId = [string] $List.Current.AutomationId
    # Two different rows are enough to compare. A list that shows one row at a time is scrolled from look to look.
    $measured = Measure-DifferentRowHeights $listId 2
    $heights = @($measured.Heights)
    if ((($heights | Measure-Object -Maximum).Maximum - ($heights | Measure-Object -Minimum).Minimum) -gt 1) {
        [Console]::Error.WriteLine(
            "ImageUsageRowHeightsFailed; Count=$($heights.Count); Heights=$($heights -join ',')")
        throw "Unknown image usage produced mixed row heights: $($heights -join ', ')."
    }
    $row = $measured.Rows[0]
    $rowId = [string] $row.Current.AutomationId
    # The name is measured while the row is closed and whole.
    $repositoryText = Get-RowTexts $row | Where-Object { $_ -match '^smoke-\d{4}$' } | Select-Object -First 1
    $repository = if ($repositoryText) { Find-DescendantByExactName $row $repositoryText }
    if (-not $repository) { throw "The image row $rowId has no name to compare the usage badge with." }
    $repositoryHeight = $repository.Current.BoundingRectangle.Height
    # A stacked row shows usage with its other fields. An open row can be taller than its list in a small window, so the
    # badge is scrolled to.
    $stacked = Test-StackedRowsExpected 'ImageInventoryHeader' $List
    $map = Get-StackedRowMap 'ImageInventoryHeader'
    if ($stacked) { Set-StackedRowExpanded $row $map.More $true 'Images' }
    $usage = Wait-InViewport {
        $current = By-Id $rowId
        if ($current) { Find-DescendantByIdPrefix $current 'ImageUsage_' -IncludeOffscreen }
    } 'one compact unknown image usage badge' -PreserveFocus
    if ($usage.Current.Name -cne 'Usage unknown') {
        throw "Unknown image usage displayed '$($usage.Current.Name)' instead of 'Usage unknown'."
    }
    $help = 'Image identity could not be resolved unambiguously.'
    if ($usage.Current.HelpText -cne $help) {
        throw "Unknown image usage help was '$($usage.Current.HelpText)', expected '$help'."
    }
    if ($usage.Current.BoundingRectangle.Height -gt $repositoryHeight + 8) {
        throw 'Unknown image usage wrapped beyond one compact text line.'
    }
    if ($stacked) {
        $labels = @($map.Labels | ForEach-Object { Get-ExpectedUiText (Get-ResourceValue $_) })
        Close-StackedRow $row $map.More $labels 'Images'
    }
    Write-Host ('PASS: unknown image usage is one-line Usage unknown with localized help and uniform row height ({0} different rows, {1} look(s)).' -f
        $heights.Count, $measured.Looks)
}

function Assert-InventoryHeaderHidden([string] $Destination) {
    $headers = @{
        Containers = 'ContainerInventoryHeader'
        Images = 'ImageInventoryHeader'
        Volumes = 'VolumeInventoryHeader'
    }
    if (-not $headers.ContainsKey($Destination)) { return }
    if (By-Id $headers[$Destination]) {
        throw "$Destination inventory header is visible without a populated inventory."
    }
}

function Assert-LargeInventory {
    $item = Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item'
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Open-SessionFlyout
    $pickerNow = By-Id 'SessionPicker'
    if (-not ($pickerNow -and $pickerNow.Current.IsEnabled)) { Invoke-Button 'DiscoverButton' }
    $picker = Wait-ForUi { $element = By-Id 'SessionPicker'; if ($element -and $element.Current.IsEnabled) { $element } } 'session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $session = Wait-ForUi { By-Name 'UI smoke' } 'fake session'
    $session.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    $null = Wait-ContainerCaption '1,000 of 1,000 containers' 'thousand-container count'
    $script:phase = 'footer snapshot assertion'
    Assert-FooterSnapshotText 'LargeInventory'
    $list = Assert-InventoryViewport 'ContainerInventory'

    if ($MinimumSize) {
        foreach ($toolbarTheme in 'Light', 'Dark') {
            Set-DialogAppearance $toolbarTheme
            (Wait-ForUi { By-Id 'NavigateContainers' } "$toolbarTheme Containers navigation").
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $null = Wait-ForUi {
                $title = By-Id 'PageTitle'
                $title -and $title.Current.Name -eq 'Containers' -and
                    $title.Current.ItemStatus.Contains(";Theme=$toolbarTheme;")
            } "$toolbarTheme connected Containers toolbar"
            $toolbarResult = Assert-ContainerToolbarAlignment $toolbarTheme
            if ($toolbarResult.Failed) {
                throw "The $toolbarTheme LargeInventory Containers toolbar failed: " +
                    "right=$($toolbarResult.RightDeltaDip) DIP " +
                    "left=$($toolbarResult.LeftDeltaDip) DIP " +
                    "height=$($toolbarResult.HeightDeltaDip) DIP."
            }
            if ($EvidenceDirectory) {
                Save-DetailsScreenshot "containers-toolbar-$($toolbarTheme.ToLowerInvariant())"
            }
        }
        Set-DialogAppearance 'Light'
        Select-Navigation 'NavigateContainers' 'Containers navigation after toolbar alignment'
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Containers' -and
                $title.Current.ItemStatus.Contains(';Theme=Light;')
        } 'Light Containers page after toolbar alignment'
        $list = Assert-InventoryViewport 'ContainerInventory'
    }

    $script:phase = 'large inventory filter timing'
    $containerFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ContainerFilter.AutomationProperties.Name')
    $filter = Wait-ForUi { Get-FilterEdit 'ContainerFilter' $containerFilterName } `
        'the container filter edit'
    $count = Wait-ForUi { By-Id 'ContainersInventoryCount' } 'the container inventory caption'
    Assert-FilterStep $list $filter $count 'smoke-web-05' '100 of 1,000 containers' 'smoke-web-0500'
    Assert-FilterStep $list $filter $count 'smoke-web-0999' '1 of 1,000 containers' 'smoke-web-0999'
    $filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('no-container-matches-this')
    $null = Wait-ForUi { By-Id 'ContainersClearFilters' } 'the Containers Clear filters action'
    Invoke-Button 'ContainersClearFilters'
    $null = Wait-ContainerCaption '1,000 of 1,000 containers' 'container caption after Clear filters'
    $null = Wait-ForUi { Find-RowByText $list 'smoke-web-0000' } 'container rows after Clear filters'
    Assert-FocusWithin 'ContainerFilter' 'focus returned to the container filter after Clear filters'
    Assert-Calls 2 $connectedTrace
    $visibleRows = @(Get-RealizedListItems $list)
    if ($visibleRows.Count -lt 2) { throw 'Large inventory did not realize two rows for multi-selection.' }
    $visibleRows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $visibleRows[1].GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
    $selectionCount = Wait-ForUi { By-Id 'ContainerSelectionCount' } 'two-row container selection count'
    if ($selectionCount.Current.Name -cne '2 selected') {
        throw "Multi-selection count was '$($selectionCount.Current.Name)' instead of '2 selected'."
    }
    Save-DetailsScreenshot 'containers-multi-selection'
    Invoke-Button 'ContainerClearSelection'
    $null = Wait-ForUi { -not (By-Id 'ContainerSelectionCount') } 'multi-selection cleared'
    $script:largeInventoryRowAuditFailure = $null
    try {
        $realizedRows = Wait-ForUi {
            try {
                $rows = @(Get-RealizedListItems $list)
                $rowHeightThreshold = Get-InventoryRowHeightThreshold $rows
                if ($rows.Count -lt 2) {
                    $reason = "Expected at least two realized container rows; found $($rows.Count)."
                    if (-not $script:largeInventoryRowAuditFailure -or
                        $script:largeInventoryRowAuditFailure.Reason -ne $reason) {
                        $script:largeInventoryRowAuditFailure = [pscustomobject]@{
                            Row = $null; Visible = $null; RowHeightThreshold = $rowHeightThreshold; Reason = $reason
                        }
                        Write-RowAuditFailure $null $null $list $reason $rowHeightThreshold
                    }
                    return
                }
                $fullyVisibleRows = @($rows | Where-Object {
                    (Test-VisibleBounds $_ $list.Current.BoundingRectangle) -and
                        $_.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
                })
                if ($fullyVisibleRows.Count -eq 0) {
                    $reason = 'No fully visible rows meet the viewport and full-height requirements.'
                    if (-not $script:largeInventoryRowAuditFailure -or
                        $script:largeInventoryRowAuditFailure.Reason -ne $reason -or
                        $script:largeInventoryRowAuditFailure.RowHeightThreshold -ne $rowHeightThreshold) {
                        $script:largeInventoryRowAuditFailure = [pscustomobject]@{
                            Row = $null; Visible = $false; RowHeightThreshold = $rowHeightThreshold; Reason = $reason
                        }
                        Write-RowAuditFailure $null $false $list $reason $rowHeightThreshold
                    }
                    return
                }
                $unexpected = @($rows | Where-Object {
                    $row = $_
                    $itemId = [string]$row.Current.AutomationId
                    $rowFullyVisible = Test-VisibleBounds $row $list.Current.BoundingRectangle
                    if ($rowFullyVisible) {
                        $rowFullyVisible = $row.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
                    }
                    $details = if ($rowFullyVisible) {
                        Find-DescendantByIdPrefix $row 'ContainerDetails_'
                    }
                    else {
                        Find-DescendantByIdPrefix $row 'ContainerDetails_' -IncludeOffscreen
                    }
                    $reason = $null
                    if (-not $itemId.StartsWith('ContainerRow_', [System.StringComparison]::Ordinal)) {
                        $reason = 'Row AutomationId is missing the ContainerRow_ prefix.'
                    }
                    elseif (-not $details) {
                        $reason = if ($rowFullyVisible) {
                            'Visible row does not expose an on-screen ContainerDetails_ action.'
                        }
                        else {
                            'Partly visible or offscreen row does not structurally expose a ContainerDetails_ action.'
                        }
                    }
                    if ($reason -and (-not $script:largeInventoryRowAuditFailure -or
                        ($rowFullyVisible -and -not $script:largeInventoryRowAuditFailure.Visible))) {
                        $script:largeInventoryRowAuditFailure = [pscustomobject]@{
                            Row = $row; Visible = $rowFullyVisible; RowHeightThreshold = $rowHeightThreshold; Reason = $reason
                        }
                        Write-RowAuditFailure $row $rowFullyVisible $list $reason $rowHeightThreshold
                    }
                    $reason
                })
                if ($unexpected) { return }
                $rows
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) {
                    Write-RowAuditFailure $null $null $list 'Row audit evaluation failed unexpectedly.' $null
                    throw
                }
            }
        } 'every realized ContainerInventory ListItem to expose a container Details action'
    }
    catch {
        $failure = $script:largeInventoryRowAuditFailure
        if ($failure) {
            Write-RowAuditFailure $failure.Row $failure.Visible $list $failure.Reason $failure.RowHeightThreshold
        }
        else {
            Write-RowAuditFailure $null $null $list 'Timed out before the row audit could be evaluated.' $null
        }
        throw
    }
    finally {
        $script:largeInventoryRowAuditFailure = $null
    }
    $rowHeightThreshold = Get-InventoryRowHeightThreshold $realizedRows
    $fullyVisibleRows = @($realizedRows | Where-Object {
        (Test-VisibleBounds $_ $list.Current.BoundingRectangle) -and
            $_.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
    })
    if ($fullyVisibleRows.Count -eq 0) {
        $reason = 'No fully visible rows meet the viewport and full-height requirements.'
        Write-RowAuditFailure $null $false $list $reason $rowHeightThreshold
        throw 'Realized container row audit failed.'
    }
    $rowDetailIds = @($realizedRows | ForEach-Object {
        $row = $_
        $rowFullyVisible = Test-VisibleBounds $row $list.Current.BoundingRectangle
        if ($rowFullyVisible) {
            $rowFullyVisible = $row.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
        }
        $details = if ($rowFullyVisible) {
            Find-DescendantByIdPrefix $row 'ContainerDetails_'
        }
        else {
            Find-DescendantByIdPrefix $row 'ContainerDetails_' -IncludeOffscreen
        }
        if (-not $details) {
            Write-RowAuditFailure $row $rowFullyVisible $list 'A realized container row no longer exposes its ContainerDetails_ action.' $rowHeightThreshold
            throw 'Realized container row audit failed.'
        }
        $details.Current.AutomationId
    })
    if ($rowDetailIds.Count -lt 2) {
        $firstRowFullyVisible = (Test-VisibleBounds $realizedRows[0] $list.Current.BoundingRectangle) -and
            $realizedRows[0].Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
        Write-RowAuditFailure $realizedRows[0] $firstRowFullyVisible $list "Expected at least two row action ids; found $($rowDetailIds.Count)." $rowHeightThreshold
        throw 'Realized container row audit failed.'
    }
    $distinctRowIds = @($rowDetailIds | Sort-Object -Unique).Count
    if ($distinctRowIds -ne $rowDetailIds.Count) {
        $duplicateCount = $rowDetailIds.Count - $distinctRowIds
        $firstRowFullyVisible = (Test-VisibleBounds $realizedRows[0] $list.Current.BoundingRectangle) -and
            $realizedRows[0].Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
        Write-RowAuditFailure $realizedRows[0] $firstRowFullyVisible $list "Found $duplicateCount duplicate row action AutomationId value(s)." $rowHeightThreshold
        throw 'Realized container row action AutomationIds are not unique.'
    }
    Assert-PinnedInventory 'Containers' 'ContainerInventoryHeader' 'ContainerInventory'
    Write-Host 'PASS: filtering 1,000 containers stayed responsive and ran no runtime read.'

    $script:phase = 'containers unchanged refresh retention'
    Assert-RefreshRetention 'Containers' 'ContainerInventory' '^smoke-web-\d{4}$' { By-Id 'RefreshButton' } `
        4 "$connectedTrace,gate:Inventory,info,containers,images" 'ContainerInspectorName' '1,000 of 1,000 containers'

    $script:phase = 'containers mouse refresh retention'
    Assert-RefreshRetention 'Containers mouse' 'ContainerInventory' '^smoke-web-\d{4}$' { By-Id 'RefreshButton' } `
        6 "$connectedTrace,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images" `
        'ContainerInspectorName' '1,000 of 1,000 containers' -FocusRefreshButton

    $script:phase = 'images unchanged refresh retention'
    Select-Navigation 'NavigateImages' 'Images navigation after containers refresh retention'
    $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Images' } 'the Images page'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    Assert-ImageRealizedRowMinimum $imageList 2 'LargeInventory Images'
    Assert-PinnedInventory 'Images' 'ImageInventoryHeader' 'ImageInventory'
    Assert-CompactUnknownImageUsage (By-Id 'ImageInventory')
    $largeImageTrace = "$connectedTrace,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images"
    Assert-RefreshRetention 'Images' 'ImageInventory' '^smoke-\d{4}$' { By-Id 'ImagesRefreshButton' } `
        8 $largeImageTrace $null $null
    $imageFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ImagesSearch.AutomationProperties.Name')
    $imageFilter = Wait-ForUi { Get-FilterEdit 'ImagesSearch' $imageFilterName } `
        'the Images filter edit for Clear filters'
    $imageFilter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue(
        'no-image-matches-this')
    $null = Wait-ForUi { By-Id 'ImagesClearFilters' } 'the Images Clear filters action'
    Invoke-Button 'ImagesClearFilters'
    $null = Wait-ForUi { Find-RowByText (By-Id 'ImageInventory') 'smoke-0000' } 'image rows after Clear filters'
    Assert-FocusWithin 'ImagesSearch' 'focus returned to the Images filter after Clear filters'
    Assert-Calls 8 $largeImageTrace
}
