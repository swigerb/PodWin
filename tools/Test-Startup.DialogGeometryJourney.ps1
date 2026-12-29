function Get-UserGuideStripDirection($Sections) {
    $rect = $Sections.Current.BoundingRectangle
    if ($rect.Width -ge $rect.Height) {
        return [uint16] 0x27
    }
    return [uint16] 0x28
}

function Wait-ImageDetailsEnvironmentValue([string] $ExpectedName, [double] $TextScale) {
    $scale = if ($TextScale -gt 1) { $TextScale } else { 1 }
    $settleMilliseconds = [int] (100 * $scale)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $previous = $null
    $stableCount = 0
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        $value = Wait-InViewport {
            $candidate = By-Id 'ImageDetailsEnvironmentValue'
            if ($candidate -and $candidate.Current.Name -ceq $ExpectedName) { $candidate }
        } "Image details environment value '$ExpectedName'" -PreserveFocus
        $list = By-Id 'ImageDetailsEnvironmentList'
        $chain = Get-ViewportChain $value { By-Id 'ImageDetailsEnvironmentValue' }
        $value = $chain.Element
        $bounds = $value.Current.BoundingRectangle
        $viewport = if ($list) {
            [System.Windows.Rect]::Intersect($chain.Rect, $list.Current.BoundingRectangle)
        } else { [System.Windows.Rect]::Empty }
        if (-not $value.Current.IsOffscreen -and (Test-RectInside $bounds $viewport)) {
            if ($previous -and $previous.Equals($bounds)) { $stableCount++ } else { $stableCount = 1 }
            $previous = $bounds
            if ($stableCount -ge 2) {
                $script:imageEnvironmentStableCount = $stableCount
                return $value
            }
        } else {
            $previous = $null
            $stableCount = 0
        }
        Start-Sleep -Milliseconds $settleMilliseconds
    }
    throw "Image details environment value '$ExpectedName' did not become stable inside the environment list."
}

# What the container list shows now: its bounds, the height of its rows and whether it shows all of them. UI Automation says
# how much of the content the viewport shows, as a percent of the content: 100 when nothing scrolls. A pixel of rounding is no
# more content.
function Get-ContainerListFit {
    try {
        $list = By-Id 'ContainerInventory'
        if (-not $list) { return }
        $bounds = $list.Current.BoundingRectangle
        $rowsHeight = 0.0
        foreach ($row in @(Get-ListItems $list)) { $rowsHeight += $row.Current.BoundingRectangle.Height }
        $showsAllRows = $false
        $pattern = $null
        if ($list.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) {
            $viewSize = [double] $pattern.Current.VerticalViewSize
            $showsAllRows = $viewSize -gt 0 -and ($bounds.Height * 100 / $viewSize - $bounds.Height) -le 1
        }
        [pscustomobject]@{ Bounds = $bounds; RowsHeight = $rowsHeight; ShowsAllRows = $showsAllRows }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# The container list after the selection area has closed. It is never lower than before, and it uses the room that the area
# leaves: it is taller, or wider where the area was beside it, or, at larger text only, it had no room to use. It had none
# when it showed all its rows and was no higher than they are. That is how the page leaves it at 200% text in the smallest
# window: one row (92 DIP) in the least room that the page gives, and nothing to grow into. At 100% text the list must grow,
# also when it was no higher than its rows, and so must a list that had room beyond its rows at any text size.
# A list that follows its rows is not lower. A selected row is a little higher than one that is not (92 and 90 DIP at 200%
# text), so the list of one row is 90 DIP after the clear. It is lower when it cuts a row, or when it lost more than its rows
# lost: it must still show all its rows whole, and it may be lower by no more than they are.
function Test-ContainerListUsesTheClosedArea($Before, $After, [bool] $AreaWasBeside) {
    $tolerance = 1.0
    if ($AreaWasBeside) {
        $wider = $After.Bounds.Width -gt $Before.Bounds.Width + $tolerance
        return [pscustomobject]@{ Passed = $wider; Grew = $wider; Smaller = $false; HadNoRoom = $false }
    }
    $lower = $After.Bounds.Height -lt $Before.Bounds.Height - $tolerance
    $followsItsRows = $After.ShowsAllRows -and $After.Bounds.Height -ge $After.RowsHeight - $tolerance -and
        ($Before.Bounds.Height - $After.Bounds.Height) -le ($Before.RowsHeight - $After.RowsHeight) + $tolerance
    $smaller = $lower -and -not $followsItsRows
    $grew = $After.Bounds.Height -gt $Before.Bounds.Height + $tolerance
    $hadNoRoom = (Get-NativeScale).Text -gt 1 -and $Before.ShowsAllRows -and $After.ShowsAllRows -and
        $Before.Bounds.Height -le $Before.RowsHeight + $tolerance
    [pscustomobject]@{
        Passed = (-not $smaller) -and ($grew -or $hadNoRoom); Grew = $grew; Smaller = $smaller; HadNoRoom = $hadNoRoom
    }
}

# Clears the selection with its own button. The space of the selection area is free again when none of its parts is left, and
# the list is read when it holds still, so that it is not judged before the page has laid it out.
function Assert-ContainerListAfterSelectionClears([string] $Theme, [string] $Arrangement) {
    $areaWasBeside = $Arrangement -eq 'Wide'
    $before = Wait-ForUi { Get-ContainerListFit } 'container inventory before clearing selection'
    Invoke-Button 'ContainerClearSelection'
    $null = Wait-ForUi {
        -not (By-Id 'ContainerInspectorName') -and -not (By-Id 'ContainerSelectionCount') -and
            -not (By-Id 'ContainerSelectionViewport')
    } 'selection pane collapsed after clear'
    foreach ($id in 'ContainerInspectorId', 'ContainerInspectorCopyId', 'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerInspectorLoadHint') {
        if (By-Id $id) { throw "Inspector control $id must not be present after the selection is cleared." }
    }
    $description = if ($areaWasBeside) {
        'container inventory to widen after the Wide selection pane collapses'
    } else {
        'container inventory to use the room of the Narrow selection pane after it collapses'
    }
    $seen = @{ Fit = $null; Verdict = $null }
    $state = @{ Previous = $null }
    try {
        $after = Wait-ForUi {
            $fit = Get-ContainerListFit
            if (-not $fit) { return }
            $previous = $state.Previous
            $state.Previous = $fit.Bounds
            $holdsStill = $null -ne $previous -and [Math]::Abs($fit.Bounds.Height - $previous.Height) -le 0.5 -and
                [Math]::Abs($fit.Bounds.Width - $previous.Width) -le 0.5
            $verdict = Test-ContainerListUsesTheClosedArea $before $fit $areaWasBeside
            $seen.Fit = $fit
            $seen.Verdict = $verdict
            if ($holdsStill -and $verdict.Passed) { $fit }
        } $description
    }
    catch {
        if ($_.Exception.Message -match 'timed out' -and $seen.Fit) {
            [Console]::Error.WriteLine(('ContainerListAfterClearFailed; Theme={0}; Arrangement={1}; Before={2}x{3}; After={4}x{5}; RowsHeight={6}; ShowedAllRowsBefore={7}; ShowsAllRowsAfter={8}; Grew={9}; Smaller={10}; HadNoRoom={11}; RowsHeightAfter={12}' -f
                $Theme, $Arrangement, $before.Bounds.Width, $before.Bounds.Height, $seen.Fit.Bounds.Width, $seen.Fit.Bounds.Height,
                $before.RowsHeight, $before.ShowsAllRows, $seen.Fit.ShowsAllRows, $seen.Verdict.Grew, $seen.Verdict.Smaller,
                $seen.Verdict.HadNoRoom, $seen.Fit.RowsHeight))
        }
        throw
    }
    $verdict = Test-ContainerListUsesTheClosedArea $before $after $areaWasBeside
    Write-Host ('MEASURED: container list after the {0} selection area closed ({1}): before={2}x{3}, after={4}x{5}; rows={6} -> {9}; grew={7}; had no room={8}.' -f
        $Arrangement, $Theme, $before.Bounds.Width, $before.Bounds.Height, $after.Bounds.Width, $after.Bounds.Height,
        $before.RowsHeight, $verdict.Grew, $verdict.HadNoRoom, $after.RowsHeight)
}

function Assert-DialogGeometryJourney {
    Initialize-KeyboardInput
    $containerTabs = [ordered]@{
        Overview = @('PublishedPortSchemePicker')
        Inspect = @('ContainerDetailsReveal', 'ContainerDetailsCopyJson', 'ContainerDetailsCopyVariable', 'ContainerDetailsCopyAll')
        Logs = @('ContainerLogsOptions', 'ContainerLogsSearch', 'ContainerLogsStdoutToggle', 'ContainerLogsStderrToggle', 'ContainerLogsFollowPrompt')
    }
    $containerOverviewCards = @(
        'ContainerDetailsRuntimeImageCard',
        'ContainerDetailsNetworkingMountsCard',
        'ContainerDetailsPublishedPortsCard')
    $containerInspectCards = @(
        'ContainerDetailsEnvironmentVariablesCard',
        'ContainerDetailsRawInspectJsonCard')
    $containerTabIds = @($containerTabs.Keys | ForEach-Object { "ContainerDetails${_}Tab" })
    $assertContainerRowFit = {
        param([string] $State, [string] $Theme)
        $list = Wait-ForUi { By-Id 'ContainerInventory' } 'the container inventory'
        $row = @(Get-ListItems $list)[0]
        if (-not $row) { throw "No container row to measure for $State $Theme." }
        if (($MinimumSize -or $DialogGeometry) -and
            $row.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
            $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        }
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
        $texts = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
        if ($texts.Count -lt 5) { throw "Expected name, image, state, status, and ports text in the first container row; found $($texts.Count)." }
        $chain = Get-ViewportChain $row
        $viewers = $chain.Viewers
        if ($viewers.Count -eq 0) { throw 'The container row has no ancestor scroll viewport.' }
        $viewport = $viewers[0].Current.BoundingRectangle
        $details = Find-DescendantByIdPrefix $row 'ContainerDetails_'
        $actions = Find-DescendantByIdPrefix $row 'ContainerActions_'
        $elements = [ordered]@{
            Name = $texts[0]; Image = $texts[1]; State = $texts[2]
            Status = $texts[3]; Ports = $texts[4]; Details = $details; Actions = $actions
        }
        $failures = [System.Collections.Generic.List[string]]::new()
        foreach ($key in $elements.Keys) {
            $element = $elements[$key]
            if (-not $element) { $failures.Add("$key missing"); continue }
            $bounds = $element.Current.BoundingRectangle
            if (-not (Test-RectInside $bounds $viewport)) { $failures.Add(('{0} {1}' -f $key, $bounds)) }
        }
        $rowRect = $row.Current.BoundingRectangle
        $rowScale = Get-NativeScale
        $null = Assert-ContainerRowHeight $row $rowScale.Rasterization $rowScale.Text $State $Theme
        if (($MinimumSize -or $DialogGeometry) -and $rowScale.Text -ge 2) {
            $rowHeightDip = $rowRect.Height / $rowScale.Rasterization
            $innerViewer = $viewers[0]
            $innerViewportRect = $innerViewer.Current.BoundingRectangle
            $innerScrollPattern = $null
            $hasInnerScrollPattern = $innerViewer.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $innerScrollPattern)
            if (-not $hasInnerScrollPattern -or $null -eq $innerScrollPattern) {
                [Console]::Error.WriteLine("ContainerRowScrollEvidenceFailed; State=$State; Theme=$Theme; Reason=missing-scroll-pattern")
                throw "Container row fit requires ScrollPattern evidence from the inner container-list viewport."
            }
            $innerScrollable = $innerScrollPattern.Current.VerticallyScrollable
            $innerVerticalViewSize = $innerScrollPattern.Current.VerticalViewSize
            $status = Get-UiDiagnosticItemStatus
            $logicalEvidence = Get-ContainerInventoryScrollEvidence $status
            if ($null -eq $logicalEvidence) {
                [Console]::Error.WriteLine("ContainerRowLogicalEvidenceFailed; State=$State; Theme=$Theme; Reason=missing-duplicate-or-malformed-entry")
                throw "Container row fit requires exactly one valid ContainerInventory/ScrollViewer diagnostic entry."
            }
            $innerViewportHeightDip = $logicalEvidence.ViewportHeight
            $innerExtentHeightDip = $logicalEvidence.ExtentHeight
            $innerScrollableHeightDip = $logicalEvidence.ScrollableHeight
            $ancestorRectsPx = [System.Collections.Generic.List[string]]::new()
            $scrollPatternValues = [System.Collections.Generic.List[string]]::new()
            foreach ($ancestorViewer in $viewers) {
                $ancestorRect = $ancestorViewer.Current.BoundingRectangle
                [void] $ancestorRectsPx.Add((('{0};{1};{2};{3};{4};{5}' -f
                    $ancestorRect.Left, $ancestorRect.Top, $ancestorRect.Width,
                    $ancestorRect.Height, $ancestorRect.Right, $ancestorRect.Bottom)))
                $ancestorScrollPattern = $null
                $ancestorVerticallyScrollable = $false
                $ancestorVerticalViewSize = 0
                if ($ancestorViewer.TryGetCurrentPattern(
                    [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $ancestorScrollPattern)) {
                    $ancestorVerticallyScrollable = $ancestorScrollPattern.Current.VerticallyScrollable
                    $ancestorVerticalViewSize = $ancestorScrollPattern.Current.VerticalViewSize
                }
                [void] $scrollPatternValues.Add((('{0};{1}' -f
                    ([Convert]::ToInt32($ancestorVerticallyScrollable)),
                    $ancestorVerticalViewSize)))
            }
            $combinedIntersection = [System.Windows.Rect]::Intersect($rowRect, $chain.Rect)
            $combinedIntersectionHeightPx = if ($combinedIntersection.IsEmpty) {
                0
            } else {
                $combinedIntersection.Height
            }
            $fits = Test-ContainerRowFitDecision `
                $rowRect.Height $combinedIntersectionHeightPx $innerViewportHeightDip `
                $innerExtentHeightDip $innerScrollableHeightDip $true $innerScrollable $rowHeightDip
            if (-not $fits) {
                [Console]::Error.WriteLine((('{0};{1};{2};{3};{4};{5};{6};{7};{8};{9};{10};{11};{12};{13};{14};{15};{16};{17};{18};{19};{20};{21};{22}' -f
                    $rowScale.Rasterization, $rowScale.Text,
                    $rowRect.Left, $rowRect.Top, $rowRect.Width, $rowRect.Height, $rowRect.Right, $rowRect.Bottom,
                    $innerViewportRect.Left, $innerViewportRect.Top, $innerViewportRect.Width, $innerViewportRect.Height,
                    $innerViewportRect.Right, $innerViewportRect.Bottom,
                    $combinedIntersectionHeightPx,
                    $rowHeightDip, $innerViewportHeightDip, $innerExtentHeightDip,
                    ([Convert]::ToInt32($innerScrollable)), $innerScrollableHeightDip,
                    $rowHeightDip,
                    ($ancestorRectsPx -join '|'),
                    ($scrollPatternValues -join '|'))))
                throw "Light container row is not fully visible in the inner container-list viewport ($State, $Theme)."
            }
            Write-Host ('MEASURED: Text200 inventory list viewport={0:F1} DIP row={1:F1} DIP required={2:F1} DIP' -f `
                ($innerViewportHeightDip - 0), $rowHeightDip, $rowHeightDip)
        }
        Write-Host ('MEASURED: container row fit state={0} theme={1} viewport={2:F1} row={3:F1}' -f
            $State, $Theme, $viewport.Height, $rowRect.Height)
        if ($failures.Count -gt 0) {
            [Console]::Error.WriteLine("ContainerRowFitFailed; State=$State; Theme=$Theme; Viewport=$viewport; Row=$rowRect; Elements=$($failures -join '; ')")
            throw "Container row elements must fit inside the ContainerInventory scroll viewport ($State, $Theme)."
        }
    }
    $trace = $startupTrace
    $connected = $false
    $accentButtonFills = @{}
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Containers' } 'Containers page'
        Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

        # Command palette (keyboard only, foreground-gated).
        $script:phase = "$theme command palette"
        if ($theme -eq 'Dark' -and $connected) {
            Assert-CommandPaletteConnectedFirstOpenFit 'Dark'
        }
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor'
        $anchor.SetFocus()
        Assert-FocusedId 'SessionStatusButton' 'focus on the anchor before Ctrl+K'
        Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
        Assert-DialogGeometry 'Command palette' $theme -Ids @('CommandPaletteSearch', 'CommandPaletteResults') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        $openButton = Wait-ForUi { By-Id 'PrimaryButton' } "$theme command palette Primary Open button"
        if ($openButton.Current.Name -cne 'Open') {
            throw "$theme command palette PrimaryButton is '$($openButton.Current.Name)'; expected 'Open'."
        }
        $accentButtonFills[$theme] = Measure-DialogButtonFill $openButton "$theme command palette Open" $theme
        if ($theme -eq 'Dark' -and $connected) {
            Assert-FocusedId 'CommandPaletteSearch' 'keyboard focus in the palette search box before filtering for groups'
            Send-Text 'smoke-web'
            $null = Wait-ForUi { Get-PaletteGroupHeader 'Containers' } 'the Containers group header for the smoke-web filter'
            Save-DetailsScreenshot 'command-palette-groups-Dark'
        }
        Close-Dialog 'Command palette' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
        Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

        # User guide.
        $script:phase = "$theme user guide"
        for ($guideAttempt = 1; $guideAttempt -le 3; $guideAttempt++) {
            $script:phase = "$theme user guide open $guideAttempt"
            Open-AboutUserGuide
            Assert-DialogGeometry 'User guide' $theme -Ids @('UserGuideFilter', 'UserGuideSections', 'UserGuideText') -CheckTheme
            if ($guideAttempt -eq 1) {
                Assert-ReadOnlyDialogCloseIsNeutral 'User guide' $theme $accentButtonFills[$theme]
            }
            $guideText = Wait-ForUiOptional {
                $element = By-Id 'UserGuideText'
                try {
                    if ($element -and -not [string]::IsNullOrWhiteSpace((Read-ElementText $element))) { $element }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } 5000
            if (-not $guideText) {
                [Console]::Error.WriteLine("UserGuideInitialFocusFailed; Theme=$theme; Attempt=$guideAttempt; TextReady=False")
                throw 'The first user guide section text did not load.'
            }
            $focusAtLoad = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
            if ($focusAtLoad -and (Test-PodWinOwnedElement $focusAtLoad) -and
                ($focusAtLoad.Current.AutomationId -eq 'UserGuideSections' -or
                $focusAtLoad.Current.ClassName -eq 'ListView')) {
                Write-UserGuideInitialFocusFailure $theme $guideAttempt $focusAtLoad 'InitialList'
                throw 'The settled initial focus must be a section item, never the section list.'
            }
            $firstItem = Wait-ForUiOptional {
                try {
                    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                    $selection = $null
                    if ($focused -and (Test-PodWinOwnedElement $focused) -and
                        $focused.Current.ClassName -eq 'ListViewItem' -and
                        $focused.Current.Name -eq 'PodWin user guide' -and
                        $focused.TryGetCurrentPattern(
                            [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection) -and
                        $selection.Current.IsSelected) { $focused }
                    $sections = By-Id 'UserGuideSections'
                    $condition = [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::NameProperty, 'PodWin user guide')
                    $item = if ($sections) {
                        $sections.FindFirst(
                            [System.Windows.Automation.TreeScope]::Descendants, $condition)
                    }
                    if ($item -and $item.Current.HasKeyboardFocus -and
                        $item.TryGetCurrentPattern(
                            [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection) -and
                        $selection.Current.IsSelected) { $item }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } 5000
            if (-not $firstItem) {
                $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
                Write-UserGuideInitialFocusFailure $theme $guideAttempt $focused 'InitialItem'
                throw 'The selected PodWin user guide item did not receive initial focus.'
            }

            Start-Sleep -Milliseconds 500
            $settled = try {
                [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            catch { $null }
            $stableState = try {
                $sections = By-Id 'UserGuideSections'
                $condition = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::NameProperty, 'PodWin user guide')
                $currentItem = if ($sections) {
                    $sections.FindFirst(
                        [System.Windows.Automation.TreeScope]::Descendants, $condition)
                }
                $selection = $null
                if ($currentItem -and
                    $currentItem.TryGetCurrentPattern(
                        [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection)) {
                    [pscustomobject]@{
                        Focused = $currentItem.Current.HasKeyboardFocus
                        Selected = $selection.Current.IsSelected
                    }
                }
            }
            catch { $null }
            if (-not $stableState -or -not $stableState.Focused -or -not $stableState.Selected) {
                $focusedDetails = Format-FocusedElementFailureDetails $settled
                $stableSelection = if ($stableState) { $stableState.Selected } else { $false }
                [Console]::Error.WriteLine("UserGuideSettledFocusFailed; Theme=$theme; Attempt=$guideAttempt; $focusedDetails; Selected=$stableSelection")
                throw 'The selected user guide item did not retain focus for 500 milliseconds.'
            }

            $guideFirstText = (Read-ElementText $guideText) -join ''
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId 'UserGuideText' "$theme user guide text after Tab (open $guideAttempt)"
            Send-Chord @([uint16] 0x10) ([uint16] 0x09)
            $firstItem = Wait-ForUiOptional {
                try {
                    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                    if ($focused -and (Test-PodWinOwnedElement $focused) -and
                        $focused.Current.ClassName -eq 'ListViewItem' -and
                        $focused.Current.Name -eq 'PodWin user guide') { $focused }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } 5000
            if (-not $firstItem) {
                [Console]::Error.WriteLine("UserGuideKeyboardFailed; Theme=$theme; Attempt=$guideAttempt; Step=ShiftTab; Expected=PodWin user guide")
                throw 'Shift+Tab did not return from the guide text to its selected first section.'
            }
            $guideSections = Wait-ForUi { By-Id 'UserGuideSections' } 'the user guide section strip'
            $gettingStartedStart = Get-UserGuideSectionStart 'Getting started'
            # The first hyperlink that Tab reaches in the section is the first link in the shipped guide that the window
            # opens. Its name is the app's format with that label, so the guide can change its first link.
            $firstLinkName = Get-UserGuideFirstLinkName 'Getting started' `
                (Get-ExpectedUiText (Get-ResourceValue 'UserGuideExternalLinkName'))
            $stripKey = Get-UserGuideStripDirection $guideSections
            Send-Chord ([uint16[]] @()) $stripKey
            $gettingStartedFocused = Wait-ForUiOptional {
                try {
                    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                    $guideBody = By-Id 'UserGuideText'
                    $text = if ($guideBody) { Remove-UserGuideLinkGlyphs ((Read-ElementText $guideBody) -join '') } else { '' }
                    if ($focused -and (Test-PodWinOwnedElement $focused) -and
                        $focused.Current.ClassName -eq 'ListViewItem' -and
                        $focused.Current.Name -eq 'Getting started' -and
                        $text.StartsWith($gettingStartedStart, [StringComparison]::Ordinal) -and
                        $text -cne $guideFirstText) { $focused }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                    $null
                }
            } 5000
            if (-not $gettingStartedFocused) {
                [Console]::Error.WriteLine("UserGuideKeyboardFailed; Theme=$theme; Attempt=$guideAttempt; Key=$('{0:X2}' -f $stripKey); Expected=Getting started")
                throw "Strip key $('{0:X2}' -f $stripKey) did not select the Getting started section and show its text."
            }
            $guideSecondText = Wait-ForUi {
                try {
                    $guideBody = By-Id 'UserGuideText'
                    if ($guideBody) {
                        $text = (Read-ElementText $guideBody) -join ''
                        if (-not [string]::IsNullOrWhiteSpace($text)) { $text }
                    }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            } "$theme Getting started user guide text"
            if ($guideSecondText -eq $guideFirstText) {
                [Console]::Error.WriteLine("UserGuideKeyboardFailed; Theme=$theme; Attempt=$guideAttempt; Step=TextChange")
                throw 'The user guide text did not change after selecting the Getting started section.'
            }

            Assert-UserGuideTopicWhole
            if ($guideAttempt -eq 1) { Save-DetailsScreenshot "user-guide-topics-$theme" }
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId 'UserGuideText' "$theme user guide text before its hyperlink (open $guideAttempt)"
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            $externalLink = Wait-ForUi {
                $element = By-Id 'UserGuideExternalLink'
                if ($element -and $element.Current.ControlType -eq
                    [System.Windows.Automation.ControlType]::Hyperlink -and
                    $element.Current.Name -ceq $firstLinkName) {
                    $element
                }
            } "$theme user guide external hyperlink"
            Assert-FocusedId 'UserGuideExternalLink' "$theme user guide hyperlink reached with Tab"
            Start-Sleep -Milliseconds 500
            $stillFocused = Assert-FocusedId 'UserGuideExternalLink' `
                "$theme user guide hyperlink retained focus without launching"
            $stillPresent = By-Id 'UserGuideExternalLink'
            if (-not $stillPresent -or
                $stillPresent.Current.Name -cne $firstLinkName) {
                throw 'Focusing the user guide hyperlink launched it or changed its accessible name.'
            }
            Write-Host ("PASS: $theme user guide hyperlink reached with Tab and retained focus " +
                "for 500 ms without launching (open $guideAttempt).")
            Assert-UserGuideHighContrastForeground $externalLink 'hyperlink text' 0 0.82 'HotTrack'
            Assert-UserGuideHighContrastForeground $externalLink 'external-link glyph' 0.82 1 'HotTrack'
            Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

            $filter = Wait-ForUi { By-Id 'UserGuideFilter' } "$theme user guide topic filter"
            $filter.SetFocus()
            Assert-FocusedId 'UserGuideFilter' "$theme user guide filter before typing (open $guideAttempt)"
            Send-Text 'palette'
            $filteredItem = Wait-ForUiOptional {
                try {
                    $list = By-Id 'UserGuideSections'
                    $body = By-Id 'UserGuideText'
                    $filterElement = By-Id 'UserGuideFilter'
                    $items = @(
                        if ($list) { Get-ListItems $list }
                    )
                    $text = if ($body) { (Read-ElementText $body) -join '' } else { '' }
                    $itemNames = @($items | ForEach-Object {
                        $item = $_
                        Get-UiDiagnosticValue { $item.Current.Name }
                    })
                    $value = if ($filterElement) {
                        $filterElement.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
                    }
                    else { '<missing>' }
                    $preview = if ($text.Length -gt 100) { $text.Substring(0, 100) } else { $text }
                    $script:userGuideFilterDiagnostic = "Filter=$value; Items=$($items.Count); Names=$($itemNames -join ','); Body=$preview"
                    $paletteItem = $null
                    if ($items | Where-Object { $_.Current.Name -eq 'Command palette' }) {
                        $paletteItem = $items | Where-Object { $_.Current.Name -eq 'Command palette' } |
                            Select-Object -First 1
                    }
                    if ($paletteItem -and
                        $text.StartsWith('Press Ctrl+K to open the command palette.', [StringComparison]::Ordinal)) {
                        $paletteItem
                    }
                }
                catch [System.Windows.Automation.ElementNotAvailableException] {
                    $script:userGuideFilterDiagnostic = 'transient UIA element unavailable'
                }
                catch [System.Management.Automation.PropertyNotFoundException] {
                    $script:userGuideFilterDiagnostic = 'transient UIA property unavailable'
                }
            } ($TimeoutSeconds * 1000)
            if (-not $filteredItem) {
                [Console]::Error.WriteLine("UserGuideFilterFailed; Theme=$theme; Attempt=$guideAttempt; $script:userGuideFilterDiagnostic")
                throw 'The user guide filter did not narrow the list and select the Command palette topic.'
            }
            Save-DetailsScreenshot "user-guide-focus-$theme-$guideAttempt"
            Close-Dialog 'User guide' 'AboutUserGuideLink'
            Close-AboutUserGuide
            Write-Host "PASS: $theme user guide open $guideAttempt retained selected first-item focus, then Tab, Shift+Tab, and Right worked."
        }
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Containers' } 'Containers page'
        Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

        # Connection consent: a read-only confirmation that Light confirms to load the fake inventory.
        # ConnectButton is collapsed while the owned session is connected, so the Dark pass verifies that state instead.
        $script:phase = "$theme connection consent"
        if (-not $connected) {
            (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
            (Wait-ForUi { By-Name 'UI smoke' } 'fake session').
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Invoke-Button 'ConnectButton'
            $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
            $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Connection consent'
            Assert-ConsentLayout 'Connection consent' 'UI smoke'
            Assert-DialogGeometry 'Connection consent' $theme -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
                -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
            Invoke-Button 'PrimaryButton'
            $trace = $connectedTrace
            Assert-Calls 2 $trace
            $connected = $true
            Assert-CommandPaletteConnectedFirstOpenFit 'Light'
        }
        else {
            Open-SessionFlyout
            Assert-ButtonAbsentOrDisabled 'ConnectButton' 'ConnectButton must be collapsed while the owned session is connected.'
            Close-SessionFlyout
            Assert-Calls 2 $trace
        }

        # Container details from the row actions, every tab.
        $script:phase = "$theme container details"
        $null = Wait-ForUi { Visible-Name 'smoke-web' } 'the synthetic container row'
        Invoke-Button 'ContainerDetails_' -Prefix
        $trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $trace
        $null = Wait-ForUi { By-Name 'Structured container configuration' } 'container details overview'
        Assert-DetailDialogPinnedResizeCycle 'Container details' $theme `
            'ContainerDetailsHeaderName' 'ContainerDetailsTabs'
        $first = $true
        foreach ($tab in $containerTabs.Keys) {
            Select-DialogTab "ContainerDetails${tab}Tab"
            if ($tab -eq 'Overview') {
                foreach ($cardId in $containerOverviewCards) {
                    $null = Wait-ForUi { By-Id $cardId } "$cardId overview card"
                }
                Assert-ContainerOverviewAlignment
                Save-DetailsScreenshot "container-details-overview-aligned-$theme"
                $publishedPortPicker = Wait-ForUi { By-Id 'PublishedPortSchemePicker' } 'published-port scheme picker'
                if ($publishedPortPicker.GetSupportedPatterns() -contains
                    [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                    $publishedPortPicker.GetCurrentPattern(
                        [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
                }
            }
            if ($tab -eq 'Inspect') {
                foreach ($cardId in $containerInspectCards) {
                    $null = Wait-ForUi { By-Id $cardId } "$cardId inspect card"
                }
                $null = Wait-ForUi { By-Name 'Container inspect JSON with environment values redacted by default' } 'inspect JSON'
            }
            if ($tab -eq 'Logs') {
                $logsPrompt = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'idle logs Follow prompt'
                if ($logsPrompt.Current.Name -ne 'Start following logs for this container') {
                    throw 'Dialog geometry idle logs prompt accessible name changed.'
                }
                Assert-Calls 2 $trace
            }
            Assert-DialogGeometry "Container details/$tab" $theme -Ids (@('ContainerDetailsTabs') + $containerTabIds + $containerTabs[$tab]) `
                -CheckTheme:$first
            if ($tab -eq 'Logs') {
                Invoke-Button 'ContainerLogsFollowPrompt'
                $trace += ',gate:Logs,info,logs:follow'
                Assert-Calls 2 $trace
                $logSearch = Wait-ForUi {
                    $element = By-Id 'ContainerLogsSearch'
                    if ($element -and $element.Current.IsEnabled) { $element }
                } "$theme enabled synthetic log search"
                $logSearch.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('needle')
                $null = Wait-ForUi {
                    $count = By-Name 'Log search match count'
                    if ($count -and (Read-ElementText $count) -eq '2 matches') { $count }
                } "$theme two synthetic log matches"
                $null = Wait-ForUi {
                    $output = By-Name 'Container log output with standard output and standard error labels'
                    if ($output) {
                        $text = Read-ElementText $output
                        if ($text.Contains('[stdout] smoke-web ready: needle') -and
                            $text.Contains('[stderr] smoke-web diagnostic: needle')) {
                            $output
                        }
                    }
                } "$theme distinct stdout and stderr log lines"
                Save-DetailsScreenshot "container-details-logs-stream-$($theme.ToLowerInvariant())"
            }
            if ($first) {
                Assert-ReadOnlyDialogCloseIsNeutral 'Container details' $theme $accentButtonFills[$theme]
            }
            $first = $false
        }
        Assert-DetailTabStrip 'Container details' 'ContainerDetailsTabs' $containerTabIds
        Save-DetailsScreenshot "container-details-tabs-$theme"
        Close-Dialog 'Container details' 'ContainerDetails_' -OpenerPrefix -GoneId 'ContainerDetailsTabs'
        $trace += ',details:closed'
        Assert-Calls 2 $trace

        # Image details from the real Images page: five tabs, one image-inspect per open.
        $script:phase = "$theme image details"
        Select-Navigation 'NavigateImages' "Images navigation for $theme image details"
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Images'
        } 'Images page for image details'
        $imageList = Assert-InventoryViewport 'ImageInventory'
        $smokeImage = Wait-ForUi {
            $row = Find-RowByText $imageList 'smoke'
            if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
        } 'smoke image row for details'
        (Get-SelectionItemFromAncestor $smokeImage 'The smoke image row').Select()
        $inspectBefore = Get-ImageInspectCount
        # The listener is stopped in the finally below. The dialog's own status line is the announcement that proves that
        # it hears, and it must come whichever of ContentDialog.Opened and the content's Loaded event comes first.
        Start-LiveRegionListener
        try {
            Invoke-Button 'ImagesRowActions_' -Prefix
            Invoke-Button 'ImageDetailsAction_' -Prefix -Popup
            $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'the image details tabs'
            $imageTabIds = @('ImageDetailsOverviewTab', 'ImageDetailsConfigurationTab', 'ImageDetailsEnvironmentTab', 'ImageDetailsLayersTab', 'ImageDetailsUsedByTab')
            Assert-DialogGeometry "Image details/Overview" $theme `
                -Ids (@('ImageDetailsTabs') + $imageTabIds) -CheckTheme
            Assert-ReadOnlyDialogCloseIsNeutral 'Image details' $theme $accentButtonFills[$theme]
            $overviewId = Wait-ForUi { By-Id 'ImageDetailsOverviewValue_Id' } 'the full image ID overview value'
            if ($overviewId.Current.Name -cne 'sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210') {
                throw "Image details did not expose the full digest in the ID value."
            }
            $overviewSize = Wait-ForUi { By-Id 'ImageDetailsOverviewValue_Size' } 'the image size overview value'
            if ($overviewSize.Current.Name -cne '1 MB (1,048,576 bytes)') {
                throw "Image details did not expose the readable image size."
            }
            Assert-DetailTabStrip 'Image details' 'ImageDetailsTabs' $imageTabIds
            Assert-DetailDialogPinnedResizeCycle 'Image details' $theme `
                'ImageDetailsHeaderName' 'ImageDetailsTabs'
            Assert-ImageDetailsStatusAnnounced $theme
            $imageTabMark = Get-LiveRegionMark
            Select-DialogTab 'ImageDetailsConfigurationTab'
            $null = Wait-ForUi { By-Id 'ImageDetailsConfigurationValue_Command' } 'the image command configuration value'
            Assert-LiveRegionSilent @('ImageDetailsOverviewStatus', 'ImageDetailsConfigurationStatus', 'ImageDetailsEnvironmentStatus') `
                "$theme image details after another tab was shown" -Since $imageTabMark
        }
        finally {
            Stop-LiveRegionListener
        }
        foreach ($tabAndList in @(
                @('ImageDetailsEnvironmentTab', 'ImageDetailsEnvironmentList'),
                @('ImageDetailsLayersTab', 'ImageDetailsLayerList'),
                @('ImageDetailsUsedByTab', 'ImageDetailsUsedByList'))) {
            $tabId = $tabAndList[0]
            $listId = $tabAndList[1]
            Select-DialogTab $tabId
            $list = Wait-ForUi {
                $element = By-Id $listId
                if ($element -and -not [string]::IsNullOrWhiteSpace($element.Current.Name)) {
                    $element
                }
            } "$listId accessible name"
            if ($listId -eq 'ImageDetailsEnvironmentList') {
                $textScale = (Get-NativeScale).Text
                $masked = Wait-ImageDetailsEnvironmentValue 'PATH=<redacted>' $textScale
                Assert-VisibleBounds $masked $list.Current.BoundingRectangle `
                    'the masked image environment value'
                $maskedHeight = $masked.Current.BoundingRectangle.Height
                Invoke-Button 'ImageDetailsReveal'
                $null = Wait-ForUi {
                    $reveal = By-Id 'ImageDetailsReveal'
                    if ($reveal -and -not $reveal.Current.IsEnabled -and
                        $reveal.Current.Name -ceq 'Environment values revealed for this image' -and
                        (Test-VisibleBounds $reveal $window.Current.BoundingRectangle)) {
                        $reveal
                    }
                } 'the visible image values-revealed label and state'
                $null = Wait-ForUi { By-Name 'Values revealed' } 'the visible image values-revealed text'
                $revealed = Wait-ImageDetailsEnvironmentValue 'PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/opt/podwin/tools:/home/smoke/.local/bin' $textScale
                Assert-VisibleBounds $revealed $list.Current.BoundingRectangle `
                    'the revealed image environment value'
                $revealedHeight = $revealed.Current.BoundingRectangle.Height
                if ($revealedHeight -le $maskedHeight) {
                    throw 'The long revealed image environment value did not wrap to more than one line.'
                }
                $imageWindow = $window.Current.BoundingRectangle
                Write-Host ('MEASURED: Image details environment values fit ImageDetailsEnvironmentList at window {0:F0}x{1:F0}px; the revealed long value wraps from {2:F0}px to {3:F0}px.' -f
                    $imageWindow.Width, $imageWindow.Height, $maskedHeight, $revealedHeight)
            } elseif ($listId -eq 'ImageDetailsLayerList') {
                $null = Wait-ForUi { By-Name '1' } 'the first numbered image layer'
                $null = Wait-ForUi { By-Name '2' } 'the second numbered image layer'
                $null = Wait-InViewport {
                    $copy = By-Id 'ImageDetailsLayerCopy_1'
                    if ($copy -and $copy.Current.IsKeyboardFocusable -and
                        $copy.Current.Name -ceq 'Copy layer 1 digest') {
                        $copy
                    }
                } 'the accessible inline image layer Copy button'
            } elseif ($listId -eq 'ImageDetailsUsedByList') {
                $viewContainer = Wait-ForUi { By-IdPrefix 'ImageUsedByView_' } 'the View in Containers link'
                if (-not $viewContainer.Current.IsEnabled) { throw 'The current image consumer did not enable View in Containers.' }
            }
        }
        Select-DialogTab 'ImageDetailsOverviewTab'
        # Let the ContentDialog open animation finish so the capture is not a mid-fade composite.
        Start-Sleep -Milliseconds 750
        Save-DetailsScreenshot "image-details-tabs-$theme"
        Select-DialogTab 'ImageDetailsUsedByTab'
        $viewContainer = Wait-ForUi { By-IdPrefix 'ImageUsedByView_' } 'the image consumer navigation link'
        $viewContainer.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            -not (By-Id 'ImageDetailsTabs') -and $title -and $title.Current.Name -eq 'Containers'
        } 'Containers after View in Containers'
        $containerFilter = Wait-ForUi { By-Id 'ContainerFilter' } 'the selected container filter'
        $filterInput = $containerFilter.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Edit))
        $filterText = Read-ElementText $(if ($filterInput) { $filterInput } else { $containerFilter })
        if ($filterText -ne 'smoke-container') {
            [Console]::Error.WriteLine("ContainerLinkFilterFailed; Value=$filterText")
            throw 'View in Containers did not select the container in the current snapshot.'
        }
        # PageTitle is hidden from UIA while the modal is open, so count once after navigation closes it.
        if ((Get-ImageInspectCount) -ne $inspectBefore + 1) { throw 'Opening and closing image details must record exactly one image-inspect.' }
        $trace += ',gate:Inspect,info,image-inspect'
        Assert-Calls 2 $trace
        Select-Navigation 'NavigateImages' "Images navigation after $theme View in Containers"
        Assert-ImagePullUnavailable $theme 2 $trace
        Select-Navigation 'NavigateContainers' "Containers navigation after $theme image dialogs"
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Containers'
        } 'Containers page after image details'

        # The row's More menu opens from its own button and returns focus there on Esc.
        $script:phase = "$theme container row more menu"
        Invoke-Button 'ContainerActions_' -Prefix
        $null = Wait-ForUi { By-IdPrefix 'ContainerCopyIdAction_' } 'the More menu Copy full container ID action'
        $null = Wait-ForUi { By-IdPrefix 'ContainerLogsAction_' } 'the More menu View container logs action'
        Send-Chord @() ([uint16] 0x1B)
        Assert-FocusedId 'ContainerActions_' 'focus returned to the More button after Esc' -Prefix
        Save-DetailsScreenshot "containers-rows-$($theme.ToLowerInvariant())"

        # The first row must fit its viewport before any selection, then again once a row is selected.
        $script:phase = "$theme container row fit unselected"
        if (By-Id 'ContainerInspectorName') {
            Invoke-Button 'ContainerClearSelection'
            $null = Wait-ForUi { -not (By-Id 'ContainerInspectorName') } 'cleared View in Containers selection'
        }
        $null = & $assertContainerRowFit 'Unselected' $theme
        Save-DetailsScreenshot "containers-row-unselected-$($theme.ToLowerInvariant())"

        # View logs.
        $script:phase = "$theme view logs"
        $list = Wait-ForUi { By-Id 'ContainerInventory' } 'the container inventory'
        $rows = @(Get-ListItems $list)
        $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $rows[0].SetFocus()
        # Capture before the viewport assertions move focus, so the compact pane shows the named inspector.
        $inspectorName = Wait-ForUi { By-Id 'ContainerInspectorName' } 'the container inspector name'
        if ($inspectorName.Current.Name -ne 'smoke-web') {
            throw "The ContainerInspectorName did not show smoke-web; found '$($inspectorName.Current.Name)'."
        }
        # The pane has no bounds until its first layout pass after the selection.
        $inspectorPane = Wait-ForUi {
            $element = By-Id 'ContainerSelectionViewport'
            if ($element -and -not $element.Current.BoundingRectangle.IsEmpty) { $element }
        } 'the laid out ContainerSelectionViewport of the selected container inspector'
        $paneRect = $inspectorPane.Current.BoundingRectangle
        foreach ($actionId in 'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerClearSelection') {
            $action = Wait-ForUi { By-Id $actionId } "the $actionId inspector action"
            $actionRect = $action.Current.BoundingRectangle
            $nameRect = $inspectorName.Current.BoundingRectangle
            $rightOfName = $actionRect.Left -ge $nameRect.Right - 2
            $wrappedBelowName = $actionRect.Top -ge $nameRect.Bottom - 2
            if (-not ($rightOfName -and $actionRect.Right -le $paneRect.Right + 2) -and
                -not ($wrappedBelowName -and $actionRect.Bottom -le $paneRect.Bottom + 2)) {
                throw "$actionId is outside the selection pane bounds; Name=$($inspectorName.Current.BoundingRectangle); Pane=$paneRect; Action=$actionRect"
            }
        }
        Start-Sleep -Milliseconds 500
        Save-DetailsScreenshot "containers-selection-$($theme.ToLowerInvariant())"
        $selectionArrangement = & $assertSelectionBesideList 'Narrow'
        $null = & $assertContainerRowFit 'Selected' $theme
        Invoke-Button 'ContainerInspectorLogs'
        $trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $trace
        Assert-DialogGeometry 'View logs' $theme -Ids @('ContainerDetailsTabs', 'ContainerLogsOptions', 'ContainerLogsSearch', 'ContainerLogsStdoutToggle', 'ContainerLogsStderrToggle', 'ContainerLogsFollowPrompt') -CheckTheme
        $viewLogsPrompt = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'View logs idle Follow prompt'
        if ($viewLogsPrompt.Current.Name -ne 'Start following logs for this container') {
            throw 'View logs idle prompt accessible name changed.'
        }
        Assert-Calls 2 $trace
        Close-Dialog 'View logs' 'ContainerInspectorLogs' -GoneId 'ContainerDetailsTabs'
        $trace += ',details:closed'
        Assert-Calls 2 $trace

        # Clear the selection so the next theme starts unselected.
        $script:phase = "$theme clear selection"
        # Narrow collapses the whole pane once nothing is selected (no empty card); the row keeps Details.
        Assert-ContainerListAfterSelectionClears $theme $selectionArrangement
        $null = & $assertContainerRowFit 'Cleared' $theme
    }
    Write-Host ('MEASURED: smallest dialog margin across all assertions={0:F1}px (tolerance {1}px)' -f
        ($dialogMargins | Measure-Object -Minimum).Minimum, $dialogTolerance)
    Write-Host "PASS: dialog geometry and theme verified in Light and Dark; $(Get-UiDiagnosticItemStatus)"
}
