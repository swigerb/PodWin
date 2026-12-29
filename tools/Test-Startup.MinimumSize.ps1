function Wait-ForStableHeight([scriptblock] $Measure, [string] $Description, [scriptblock] $Extra = { $true }) {
    $script:lastHeight = -1.0
    $null = Wait-ForUi {
        $height = & $Measure
        if ($null -eq $height) {
            $script:lastHeight = -1.0
            return
        }
        $stable = [Math]::Abs($height - $script:lastHeight) -lt 0.5
        $script:lastHeight = $height
        if ((& $Extra $height) -and $stable) { $true }
    } $Description
    $script:lastHeight
}

function Set-MinimumWindow {
    param([switch] $UnderDialog)
    $script:phase = 'minimum window resize'
    $before = $window.Current.BoundingRectangle
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized.' }
    $transform.Resize(1, 1)
    $script:previousBounds = [System.Windows.Rect]::Empty
    try {
        $null = Wait-ForUi {
            $now = $window.Current.BoundingRectangle
            $same = $now -eq $script:previousBounds
            $script:previousBounds = $now
            $now.Width -le $before.Width -and $now.Height -le $before.Height -and
                ($now.Width -lt $before.Width -or $now.Height -lt $before.Height) -and $same
        } 'the window to settle at its minimum size'
    }
    catch {
        [Console]::Error.WriteLine("MinimumSize resize failed; before=$before; after=$($window.Current.BoundingRectangle)")
        throw
    }
    $after = $window.Current.BoundingRectangle
    $ratio = $after.Width / $after.Height
    if ([Math]::Abs($ratio / (900 / 640) - 1) -gt 0.03) {
        [Console]::Error.WriteLine("MinimumSize ratio mismatch; before=$before; after=$after; ratio=$ratio")
        throw 'The resized window does not match the 900 x 640 minimum aspect ratio.'
    }
    Write-Host ('MEASURED: minimum window bounds={0} (before={1}; ratio={2:F3}; expected 1.406)' -f $after, $before, $ratio)

    if ($UnderDialog) {
        Write-Host 'NOTE: the title bar has no drag region while a dialog is open, so it is not measured here. -MinimumSize measures it.'
        return
    }
    Assert-TitleBarCaptionAlignment 'minimum size'
    $buttonCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $captions = @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition) |
        Where-Object { $_.Current.Name -in 'Minimize', 'Maximize', 'Restore', 'Close' })
    foreach ($caption in $captions) {
        $captionName = Get-UiDiagnosticValue { $caption.Current.Name }
        $captionBounds = Get-UiDiagnosticValue { $caption.Current.BoundingRectangle }
        Write-Host "MEASURED: caption $captionName bounds=$captionBounds"
    }
    if (-not $captions) { Write-Host 'MEASURED: caption buttons not exposed to UIA' }
}

function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
    # One physical pixel of tolerance absorbs DPI rounding between sibling rectangles.
    -not $Inner.IsEmpty -and $Inner.Width -gt 0 -and $Inner.Height -gt 0 -and
        $Inner.Left -ge $Outer.Left - 1 -and $Inner.Top -ge $Outer.Top - 1 -and
        $Inner.Right -le $Outer.Right + 1 -and $Inner.Bottom -le $Outer.Bottom + 1
}

function Get-ScrollViewport($Element) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $parent = $walker.GetParent($Element)
    while ($parent -and -not [System.Windows.Automation.Automation]::Compare($parent, $window)) {
        $hasScroll = $null
        $isViewer = $parent.Current.ClassName -eq 'ScrollViewer' -or
            $parent.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $hasScroll)
        if ($isViewer) { return $parent }
        $parent = $walker.GetParent($parent)
    }
    return $null
}

function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label = 'viewport chain') {
    $candidate = $Element
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        try {
            # Intersection of the window and every ancestor scroll viewport, plus those viewers (nearest first).
            $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
            $rect = $window.Current.BoundingRectangle
            $viewers = [System.Collections.Generic.List[object]]::new()
            $parent = $walker.GetParent($candidate)
            while ($parent -and -not [System.Windows.Automation.Automation]::Compare($parent, $window)) {
                $hasScroll = $null
                if ($parent.Current.ClassName -eq 'ScrollViewer' -or
                    $parent.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $hasScroll)) {
                    $viewers.Add($parent)
                    $rect = [System.Windows.Rect]::Intersect($rect, $parent.Current.BoundingRectangle)
                }
                $parent = $walker.GetParent($parent)
            }
            return [pscustomobject]@{ Element = $candidate; Rect = $rect; Viewers = $viewers }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            if ($attempt -eq 2) {
                $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
                $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
                [Console]::Error.WriteLine("ViewportWalkFailed; Label=$diagnosticLabel; Phase=$diagnosticPhase")
                throw
            }
            $retryLabel = ([string] $Label) -replace '[\r\n;]', ' '
            $retryPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
            Write-Host "NOTE: ViewportWalkRetry; Label=$retryLabel; Phase=$retryPhase"
            Start-Sleep -Milliseconds 100
            if ($Reacquire) {
                try {
                    $replacement = & $Reacquire
                    if ($replacement) { $candidate = $replacement }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            }
        }
    }
}

function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
    # Window bounds alone do not prove visibility: an ancestor ScrollViewer can clip the control.
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $previous = $null
    $stableCount = 0
    $state = 'element not found'
    $detail = 'no element'
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        $element = & $Find
        if ($element) {
            if ($element.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                $element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
            }
            if (-not $PreserveFocus -and $element.Current.IsKeyboardFocusable) {
                $element.SetFocus()
            }
            $chain = Get-ViewportChain $element { & $Find } $Description
            $element = $chain.Element
            $bounds = $element.Current.BoundingRectangle
            $detail = "IsOffscreen=$($element.Current.IsOffscreen); Bounds=$bounds; Viewport=$($chain.Rect)"
            if (-not $element.Current.IsOffscreen -and (Test-RectInside $bounds $chain.Rect)) {
                if ($previous -and $previous.Equals($bounds)) { $stableCount++ } else { $stableCount = 1 }
                $previous = $bounds
                $state = 'settling'
                if ($stableCount -ge 3) {
                    Start-Sleep -Milliseconds 300
                    return $element
                }
            } else {
                $previous = $null
                $stableCount = 0
                $state = 'clipped'
                $viewer = $chain.Viewers | Where-Object { -not (Test-RectInside $bounds $_.Current.BoundingRectangle) } |
                    Select-Object -First 1
                $hasScroll = $null
                if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $hasScroll)) {
                    $scroll = $hasScroll
                    $view = $viewer.Current.BoundingRectangle
                    if ($scroll.Current.VerticallyScrollable) {
                        if ($bounds.Bottom -gt $view.Bottom) {
                            $amount = if ($bounds.Bottom - $view.Bottom -gt $view.Height / 2) { 'LargeIncrement' } else { 'SmallIncrement' }
                            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::$amount)
                        } elseif ($bounds.Top -lt $view.Top) {
                            $amount = if ($view.Top - $bounds.Top -gt $view.Height / 2) { 'LargeDecrement' } else { 'SmallDecrement' }
                            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::$amount)
                        }
                    }
                    if ($scroll.Current.HorizontallyScrollable) {
                        if ($bounds.Right -gt $view.Right) {
                            $amount = if ($bounds.Right - $view.Right -gt $view.Width / 2) { 'LargeIncrement' } else { 'SmallIncrement' }
                            $scroll.ScrollHorizontal([System.Windows.Automation.ScrollAmount]::$amount)
                        } elseif ($bounds.Left -lt $view.Left) {
                            $amount = if ($view.Left - $bounds.Left -gt $view.Width / 2) { 'LargeDecrement' } else { 'SmallDecrement' }
                            $scroll.ScrollHorizontal([System.Windows.Automation.ScrollAmount]::$amount)
                        }
                    }
                }
            }
        } else {
            $previous = $null
            $stableCount = 0
        }
        Start-Sleep -Milliseconds 100
    }
    [Console]::Error.WriteLine("ViewportWaitFailed; State=$state; $detail; Target=$Description")
    throw "$Description must settle with positive, on-screen bounds wholly inside its viewport."
}

# Opens a Details disclosure with the keyboard, runs the check of what is behind it, and closes it the same way. What is
# behind it is not in the tree while it is closed, so a check that finds a text proves that the key opened it.
function Assert-DetailsByKeyboard([string] $Id, [scriptblock] $Check, [string] $Description) {
    Initialize-KeyboardInput
    $focusable = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::IsKeyboardFocusableProperty, $true)
    foreach ($wanted in 'Expanded', 'Collapsed') {
        $null = Wait-InViewport {
            $details = By-Id $Id
            if ($details) { $details.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $focusable) }
        } "the heading of $Description"
        Assert-FocusWithin $Id "the heading of $Description"
        $details = Wait-ForUi { By-Id $Id } $Description
        $state = $details.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ([string] $state.Current.ExpandCollapseState -ceq $wanted) { throw "$Description was already $wanted." }
        Send-Chord ([uint16[]] @()) ([uint16] 0x20)
        $null = Wait-ForUi {
            $details = By-Id $Id
            if ($details -and [string] $details.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Current.ExpandCollapseState -ceq $wanted) { $details }
        } "$Description to be $wanted after Space"
        if ($wanted -ceq 'Expanded') { & $Check }
    }
    Write-Host "PASS: $Description opened and closed with Space."
}

# The text of an explanation that is in the tree, in view or not.
function Assert-DetailsText([string] $Id, [string] $Expected) {
    $element = Wait-ForUi { By-Id $Id } "the explanation $Id"
    $actual = Read-ElementText $element
    if ($actual -cne $Expected) { throw "$Id said '$actual' instead of '$Expected'." }
}

# At the smallest window a table must still show one whole row: inside its own viewport, inside the dialog and with the
# keyboard focus on it.
function Assert-WholeRowAtMinimumWindow([string] $ListId, [string] $RowText, [string] $Screenshot, [string] $Description) {
    Invoke-AtMinimumWindowSize {
        $row = Wait-InViewport { Find-RowByTextAnywhere (By-Id $ListId) $RowText } "a whole row of $Description at 900 x 640"
        Assert-FocusWithin $ListId "a whole row of $Description at 900 x 640"
        Save-DetailsScreenshot $Screenshot
        $bounds = Get-UiDiagnosticValue { $row.Current.BoundingRectangle }
        Write-Host "PASS: $Description shows a whole row at 900 x 640; row=$bounds."
    } $Description
}

# The first four texts of a row are its name or time and its values. In live usage the texts of the charts follow them.
function Measure-FirstRowTexts([string] $ListId) {
    $list = By-Id $ListId
    if (-not $list) { return }
    $row = Get-RealizedListItems $list | Select-Object -First 1
    if (-not $row) { return }
    $isText = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $texts = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $isText) | Select-Object -First 4)
    if ($texts.Count -lt 4) { return }
    $viewport = (Get-ViewportChain $texts[0] $null 'the first row').Rect
    foreach ($text in $texts) {
        [pscustomobject]@{ Name = $text.Current.Name; Bounds = $text.Current.BoundingRectangle; Viewport = $viewport }
    }
}

function Wait-FirstRowTexts([string] $ListId, [string] $Description) {
    $seen = @{ Last = '' }
    Wait-ForUi {
        $texts = @(Measure-FirstRowTexts $ListId)
        $now = @($texts | ForEach-Object { "$($_.Name)=$($_.Bounds)" }) -join '; '
        $same = $texts.Count -eq 4 -and $now -ceq $seen.Last
        $seen.Last = $now
        if ($same) { $texts } else { Start-Sleep -Milliseconds 200 }
    } $Description
}

# A scroll request returns before the list has moved, and a resize of the window can still undo it. So it is repeated until
# the scrolling area says three times in a row that it is at its top.
function Set-ScrolledToTop([string] $Id) {
    $top = @{ Count = 0 }
    $null = Wait-ForUi {
        $viewer = By-Id $Id
        $scroll = $null
        if (-not $viewer -or
            -not $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) { return }
        if (-not $scroll.Current.VerticallyScrollable -or $scroll.Current.VerticalScrollPercent -le 0) {
            $top.Count++
        } else {
            $top.Count = 0
            $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        }
        Start-Sleep -Milliseconds 200
        $top.Count -ge 3
    } "the scrolling area $Id at its top"
}

# What a person sees at the smallest window with nothing scrolled: the name and the values of the first row, whole. Earlier
# steps have scrolled, so both scrolling areas go back to their top first. UI
# Automation reports only the visible part of a text, so its height is compared with the height after a scroll to the row.
function Assert-FirstRowWithoutScrolling([string] $ScrollId, [string] $ListId, [string] $Screenshot, [string] $Description) {
    Invoke-AtMinimumWindowSize {
        Set-ScrolledToTop $ListId
        Set-ScrolledToTop $ScrollId
        $before = @(Wait-FirstRowTexts $ListId "the first row of $Description at 900 x 640 before any scrolling")
        Save-DetailsScreenshot $Screenshot
        $measured = @($before | ForEach-Object { "$($_.Name)=$($_.Bounds)" }) -join '; '
        Write-Host "MEASURED: $Description at 900 x 640 before any scrolling: viewport=$($before[0].Viewport); $measured"
        foreach ($text in $before) {
            if (-not (Test-RectInside $text.Bounds $text.Viewport)) {
                throw "'$($text.Name)' in the first row of $Description did not show without scrolling at 900 x 640."
            }
        }
        $null = Wait-InViewport { Get-RealizedListItems (By-Id $ListId) | Select-Object -First 1 } "the first row of $Description"
        $after = @(Wait-FirstRowTexts $ListId "the first row of $Description after a scroll to it")
        for ($index = 0; $index -lt 4; $index++) {
            if ($after[$index].Name -cne $before[$index].Name) { throw "The first row of $Description changed during the check." }
            if ($before[$index].Bounds.Height -lt $after[$index].Bounds.Height - 2) {
                throw "'$($before[$index].Name)' in the first row of $Description was cut off without scrolling at 900 x 640."
            }
        }
        Write-Host "PASS: $Description shows the name and the values of its first row at 900 x 640 without scrolling."
    } $Description
}

function Wait-ReachabilityToSettle([scriptblock] $GetSnapshot) {
    $deadline = [DateTime]::UtcNow.AddSeconds(1.5)
    $stableCount = 0
    $previousBounds = $null
    $snapshot = $null
    while ([DateTime]::UtcNow -lt $deadline) {
        $snapshot = & $GetSnapshot
        $bounds = $snapshot.Bounds
        $reachable = (-not $snapshot.IsOffscreen) -and
            (Test-RectInside $bounds $snapshot.Viewport)
        if ($reachable) {
            if ($previousBounds -and $previousBounds.Equals($bounds)) {
                $stableCount++
            } else {
                $stableCount = 1
            }
            $previousBounds = $bounds
            if ($stableCount -ge 2) {
                return [pscustomobject]@{ Reachable = $true; Snapshot = $snapshot }
            }
        } else {
            $stableCount = 0
            $previousBounds = $null
        }
        Start-Sleep -Milliseconds 100
    }
    return [pscustomobject]@{ Reachable = $false; Snapshot = $snapshot }
}

function Measure-Reachability($Element, [string] $Destination, [string] $State, $Scrolled, [ref] $ScrolledCount) {
    $types = [System.Windows.Automation.ControlType]
    # Keep the enumerated AutomationElement reference: AutomationId values are not unique in WinUI templates.
    $current = $Element.Current
    if (-not $current.IsEnabled) { return [pscustomobject]@{ Outcome = 'skipped' } }
    # Caption buttons are system chrome owned by the window frame, not by PodWin UI.
    if ($current.ControlType -eq $types::Button -and $current.Name -in 'Minimize', 'Maximize', 'Restore', 'Close' -and
        $current.AutomationId -eq '' -and $current.ClassName -ne 'Button') { return [pscustomobject]@{ Outcome = 'skipped' } }
    # ScrollBar RepeatButtons are template parts whose reachability is covered by ScrollPattern.
    if ($current.ControlType -eq $types::Button) {
        $parent = $null
        try { $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element) } catch { }
        if ($parent -and $parent.Current.ControlType -eq $types::ScrollBar) { return [pscustomobject]@{ Outcome = 'skipped' } }
    }
    $windowRect = $window.Current.BoundingRectangle
    $chain = Get-ViewportChain $Element
    $viewportRect = $chain.Rect
    $bounds = $current.BoundingRectangle
    $reachable = (-not $current.IsOffscreen) -and (Test-RectInside $bounds $viewportRect)
    $settled = $null
    if (-not $reachable -and $chain.Viewers.Count) {
        # Record each viewer's original offsets once, before any scrolling.
        foreach ($viewer in $chain.Viewers) {
            $known = $false
            foreach ($entry in $Scrolled) { if ([System.Windows.Automation.Automation]::Compare($entry.Viewer, $viewer)) { $known = $true; break } }
            if ($known) { continue }
            $pattern = $null
            if ($viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) {
                $info = $pattern.Current
                $Scrolled.Add([pscustomobject]@{
                    Viewer = $viewer; Pattern = $pattern
                    Horizontal = $info.HorizontalScrollPercent; Vertical = $info.VerticalScrollPercent
                    HorizontallyScrollable = $info.HorizontallyScrollable; VerticallyScrollable = $info.VerticallyScrollable })
            }
        }
        $target = $Element
        while (-not $reachable -and $target -and
            -not [System.Windows.Automation.Automation]::Compare($target, $window)) {
            $item = $null
            if (-not $target.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollItemPattern]::Pattern, [ref] $item)) {
                $target = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($target)
                continue
            }
            $item.ScrollIntoView()
            $settled = Wait-ReachabilityToSettle {
                $chain = Get-ViewportChain $Element
                $now = $Element.Current
                [pscustomobject]@{
                    IsOffscreen = $now.IsOffscreen
                    Bounds = $now.BoundingRectangle
                    Viewport = $chain.Rect
                    Current = $now
                }
            }
            $reachable = $settled.Reachable
            $snapshot = $settled.Snapshot
            $viewportRect = $snapshot.Viewport
            $bounds = $snapshot.Bounds
            $current = $snapshot.Current
            $ScrolledCount.Value++
            Write-Host ('MEASURED: {0} ({1}) scrolled into view: AutomationId=''{2}''; Name=''{3}''' -f $Destination, $State, $current.AutomationId, $current.Name)
            $target = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($target)
        }
    }
    $detail = ("AutomationId='{0}'; Name='{1}'; ControlType={2}; Offscreen={3}; Bounds={4}; Viewport={5}; Window={6}" -f
        $current.AutomationId, $current.Name, $current.ControlType.ProgrammaticName, $current.IsOffscreen, $bounds, $viewportRect, $windowRect)
    return [pscustomobject]@{ Outcome = $(if ($reachable) { 'checked' } else { 'failed' }); Detail = $detail }
}

function Assert-ControlReachability([string] $Destination, [string] $State, $Root = $window) {
    $script:phase = "control reachability for $Destination ($State)"
    $types = [System.Windows.Automation.ControlType]
    $any = [System.Windows.Automation.OrCondition]::new([System.Windows.Automation.Condition[]]@(
        foreach ($type in $types::Button, $types::ComboBox, $types::Edit, $types::CheckBox, $types::Hyperlink,
            $types::ListItem, $types::DataItem, $types::RadioButton) {
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
        }))
    $found = @($Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $any))
    $safetyCap = 5000
    if ($found.Count -gt $safetyCap) {
        [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); enumerated $($found.Count) elements, above the safety cap of $safetyCap.")
        throw "$Destination ($State) enumerated more than $safetyCap controls; reachability cannot be proven."
    }
    $failures = [System.Collections.Generic.List[string]]::new()
    $scrolled = [System.Collections.Generic.List[object]]::new()
    $checked = 0; $skipped = 0; $scrolledIn = [ref] 0; $unreadable = 0
    $restoreErrors = [System.Collections.Generic.List[string]]::new()
    try {
        foreach ($element in $found) {
            $result = $null
            for ($attempt = 1; $attempt -le 2 -and -not $result; $attempt++) {
                try { $result = Measure-Reachability $element $Destination $State $scrolled $scrolledIn }
                catch { if ($attempt -eq 1) { Start-Sleep -Milliseconds 150 } else { $lastError = $_.Exception.Message } }
            }
            if (-not $result) {
                $unreadable++
                $failures.Add("Unreadable element after retry (runtimeId=$($element.GetHashCode())); error=$lastError")
            }
            elseif ($result.Outcome -eq 'skipped') { $skipped++ }
            elseif ($result.Outcome -eq 'checked') { $checked++ }
            else { $checked++; $failures.Add($result.Detail) }
        }
    }
    finally {
        $noScroll = [System.Windows.Automation.ScrollPattern]::NoScroll
        foreach ($entry in $scrolled) {
            try {
                $h = if ($entry.HorizontallyScrollable) { $entry.Horizontal } else { $noScroll }
                $v = if ($entry.VerticallyScrollable) { $entry.Vertical } else { $noScroll }
                $entry.Pattern.SetScrollPercent($h, $v)
            }
            catch { $restoreErrors.Add($_.Exception.Message) }
        }
    }
    if ($restoreErrors.Count) {
        foreach ($restoreError in $restoreErrors) { [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); scroll restore failed: $restoreError") }
        throw "$Destination ($State) could not restore the original scroll offsets."
    }
    Write-Host "MEASURED: $Destination ($State) reachability enumerated=$($found.Count); checked=$checked; skipped=$skipped; unreadable=$unreadable; scrolledIntoView=$($scrolledIn.Value); failures=$($failures.Count)"
    if ($checked + $skipped + $unreadable -ne $found.Count) {
        [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); unaccounted elements: enumerated=$($found.Count); checked=$checked; skipped=$skipped; unreadable=$unreadable")
        throw "$Destination ($State) left enumerated controls unchecked."
    }
    if ($failures.Count) {
        foreach ($failure in $failures) { [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); $failure") }
        throw "$Destination ($State) has $($failures.Count) interactive control(s) clipped, zero-size, unreadable, or unreachable at the minimum window size."
    }
}

function Assert-MinimumSizeImagesScaleAware([double] $TextScale, [bool] $HighContrast) {
    $applied = $HighContrast -and $TextScale -ge 2
    if (-not $applied) {
        return [pscustomobject]@{ Applied = $false }
    }

    $list = Wait-InViewport {
        $element = By-Id 'ImageInventory'
        if (-not $element) { $element = By-Id 'ImagesEmptyStateTitle' }
        $element
    } 'HCT200 minimum-size Images inventory or empty state' -PreserveFocus
    foreach ($id in @('ImagesPullOpenButton', 'ImagesRefreshButton', 'ImagesSort')) {
        $control = Wait-InViewport { By-Id $id } "HCT200 minimum-size $id" -PreserveFocus
        if (-not $control) { throw "HCT200 minimum-size Images missing $id." }
    }
    Write-Host ('MEASURED: HCT200 MinimumSize Images TextScale={0:F1}; HighContrast=True; inventory/empty-state visible={1}; controls pinned.' -f
        $TextScale, ($null -ne $list))
    return [pscustomobject]@{ Applied = $true }
}

function Measure-PageLayout([string] $Destination, [string] $Sentinel, [switch] $Pseudo) {
    # The Frame has no UIA peer. The page region runs from the bottom of the shell page header (PageDescription, or an open ShellActionNotices block) to the status row.
    # A mid-page sentinel is not a page top, so it is only used for visibility.
    $frame = {
        $description = By-Id 'PageDescription'
        $snapshot = By-Id 'SnapshotText'
        if (-not $description -or -not $snapshot) { return $null }
        $headerBottom = $description.Current.BoundingRectangle.Bottom
        $notices = By-Id 'ShellActionNotices'
        if ($notices) {
            $noticeBounds = $notices.Current.BoundingRectangle
            if (-not $noticeBounds.IsEmpty -and $noticeBounds.Bottom -le $window.Current.BoundingRectangle.Bottom) {
                $headerBottom = [Math]::Max($headerBottom, $noticeBounds.Bottom)
            }
        }
        $snapshot.Current.BoundingRectangle.Top - $headerBottom
    }
    # A page that was just resized can leave the tree for a moment while it is laid out again, so each part gets some time.
    $missingLayoutIds = @(foreach ($id in 'SnapshotText', $Sentinel, 'SessionStatusButton') {
        if (-not (Wait-ForUiOptional { By-Id $id } 5000)) { $id }
    })
    if ($missingLayoutIds.Count) {
        [Console]::Error.WriteLine("LayoutControlsMissing; Destination=$Destination; Missing=$($missingLayoutIds -join ',')")
        throw "$Destination layout controls are missing: $($missingLayoutIds -join ', ')."
    }
    Close-SessionFlyout
    $viewport = $window.Current.BoundingRectangle
    $pageHeight = Wait-ForStableHeight $frame "$Destination page height with the session flyout closed"
    $snapshot = Wait-ForUi { By-Id 'SnapshotText' } "$Destination status row after closing the flyout"
    $sentinelElement = Wait-VisiblePageContent $Destination $Sentinel `
        "$Destination readiness marker after closing the flyout"
    Assert-VisibleBounds $snapshot $viewport "$Destination status row (flyout closed)"
    Assert-VisibleBounds $sentinelElement $viewport "$Destination readiness marker (flyout closed)"
    Assert-ControlReachability $Destination 'flyout-closed'

    # The session controls live in the title-bar flyout; measure that they fit the window instead of the page height.
    Open-SessionFlyout
    Assert-SessionFlyoutFit "$Destination session flyout"
    $flyoutBounds = (Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' }).Current.BoundingRectangle
    if (-not (Test-RectInside $flyoutBounds $viewport)) {
        throw "$Destination SessionFlyout bounds $flyoutBounds are not inside the window $viewport."
    }
    Write-Host "MEASURED: $Destination SessionFlyout bounds=$flyoutBounds; window=$viewport"
    Close-SessionFlyout

    $windowHeight = $viewport.Height
    Write-Host ('MEASURED: {0} page content height={1:F0} ({2:P0}) of window height {3:F0} physical px, flyout closed' -f
        $Destination, $pageHeight, ($pageHeight / $windowHeight), $windowHeight)
    if (-not ($pageHeight / $windowHeight -gt 0.5)) {
        [Console]::Error.WriteLine("MinimumSize gate failed; $Destination pageHeight=$pageHeight; window=$windowHeight")
        throw "$Destination page content does not exceed half the window height."
    }

    Assert-PageDescriptionFit $Destination -Pseudo:$Pseudo
}

function Assert-ContainerToolbarAlignment([string] $Theme) {
    $filter = Wait-ForUi { By-Id 'ContainerFilter' } "$Theme container filter"
    $running = Wait-ForUi { By-Id 'ContainerOnlyRunning' } "$Theme Running only check box"
    $sort = Wait-ForUi { By-Id 'ContainerSort' } "$Theme container sort"
    $refresh = Wait-ForUi { By-Id 'RefreshButton' } "$Theme container refresh"
    $viewport = Wait-ForUi { By-Id 'ContainersPageViewport' } "$Theme Containers page viewport"
    $resourceUsage = Wait-ForUi { By-Id 'ContainerReadResourceUsage' } "$Theme container resource usage"
    $scale = Get-NativeScale
    $tolerance = $scale.Rasterization
    $filterRect = $filter.Current.BoundingRectangle
    $runningRect = $running.Current.BoundingRectangle
    $sortRect = $sort.Current.BoundingRectangle
    $refreshRect = $refresh.Current.BoundingRectangle
    # The WinUI ComboBox automation peer includes the template's 4-DIP outer inset on each side.
    $comboBoxAutomationInsetDip = 4
    $comboBoxAutomationInset = $comboBoxAutomationInsetDip * $scale.Rasterization
    $visibleSortRect = [pscustomobject]@{
        Left = $sortRect.Left + $comboBoxAutomationInset
        Top = $sortRect.Top + $comboBoxAutomationInset
        Right = $sortRect.Right - $comboBoxAutomationInset
        Bottom = $sortRect.Bottom - $comboBoxAutomationInset
        Height = $sortRect.Height - (2 * $comboBoxAutomationInset)
    }
    $rightDeltaDip = [Math]::Abs($visibleSortRect.Right - $refreshRect.Right) /
        $scale.Rasterization
    $leftDeltaDip = [Math]::Abs($runningRect.Left - $filterRect.Left) / $scale.Rasterization
    $heightDeltaDip = [Math]::Abs($visibleSortRect.Height - $refreshRect.Height) /
        $scale.Rasterization
    Save-DetailsScreenshot "containers-toolbar-minimum-$($Theme.ToLowerInvariant())"
    $failed = $runningRect.Top -lt $filterRect.Bottom - $tolerance -or
        $rightDeltaDip -gt 1 -or $leftDeltaDip -gt 1 -or $heightDeltaDip -gt 1
    foreach ($control in @(
            @{ Id = 'ContainerFilter'; Element = $filter },
            @{ Id = 'ContainerOnlyRunning'; Element = $running },
            @{ Id = 'ContainerSort'; Element = $sort },
            @{ Id = 'RefreshButton'; Element = $refresh },
            @{ Id = 'ContainerReadResourceUsage'; Element = $resourceUsage })) {
        Assert-VisibleBounds $control.Element $viewport.Current.BoundingRectangle `
            "$Theme $($control.Id) inside the Containers page viewport" -UseRoundingTolerance
        Assert-VisibleBounds $control.Element $window.Current.BoundingRectangle `
            "$Theme $($control.Id) inside the minimum-size window"
    }
    Write-Host "MEASURED: $Theme Containers toolbar row-2 left delta=$([Math]::Round($leftDeltaDip, 2)) DIP; right delta=$([Math]::Round($rightDeltaDip, 2)) DIP; Sort.Height - Refresh.Height=$([Math]::Round($heightDeltaDip, 2)) DIP."
    if ($failed) {
        [Console]::Error.WriteLine(
            "ContainerToolbarAlignmentFailed; Theme=$Theme; Filter=$filterRect; Running=$runningRect; Sort=$sortRect; VisibleSort=$visibleSortRect; Refresh=$refreshRect; RightDeltaDip=$rightDeltaDip; LeftDeltaDip=$leftDeltaDip; HeightDeltaDip=$heightDeltaDip")
    }
    else {
        Write-Host "PASS: $Theme Containers toolbar controls are fully contained in the page viewport at the minimum size."
    }
    return [pscustomobject] @{
        Theme = $Theme
        Failed = [bool] $failed
        RightDeltaDip = $rightDeltaDip
        LeftDeltaDip = $leftDeltaDip
        HeightDeltaDip = $heightDeltaDip
        FilterRect = $filterRect
        RunningRect = $runningRect
        SortRect = $sortRect
        VisibleSortRect = $visibleSortRect
        RefreshRect = $refreshRect
    }
}

function Assert-MinimumSizeContainerToolbar {
    Select-Navigation 'NavigateContainers' 'minimum-size Containers navigation'
    Open-SessionFlyout
    $picker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'minimum-size fake session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $session = Wait-ForUi { By-Name 'UI smoke' } 'minimum-size fake session'
    $session.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Assert-Calls 0 $startupTrace
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'minimum-size connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    $null = Wait-ForUi {
        $refresh = By-Id 'RefreshButton'
        if ($refresh -and $refresh.Current.IsEnabled) { $refresh }
    } 'minimum-size connected Containers refresh'
    $lightResult = Assert-ContainerToolbarAlignment 'Light'
    Set-DialogAppearance 'Dark'
    try {
        Select-Navigation 'NavigateContainers' 'Dark Containers'
        $null = Wait-ForUi {
            $refresh = By-Id 'RefreshButton'
            if ($refresh -and $refresh.Current.IsEnabled) { $refresh }
        } 'Dark connected Containers refresh'
        $darkResult = Assert-ContainerToolbarAlignment 'Dark'
    }
    finally {
        Set-DialogAppearance 'Light'
        Select-Navigation 'NavigateContainers' 'Light Containers'
        $null = Wait-ForUi {
            $refresh = By-Id 'RefreshButton'
            if ($refresh -and $refresh.Current.IsEnabled) { $refresh }
        } 'Light connected Containers refresh'
    }
    if ($lightResult.Failed -or $darkResult.Failed) {
        throw "The narrow Containers toolbar failed: Light right=$($lightResult.RightDeltaDip) DIP left=$($lightResult.LeftDeltaDip) DIP height=$($lightResult.HeightDeltaDip) DIP; Dark right=$($darkResult.RightDeltaDip) DIP left=$($darkResult.LeftDeltaDip) DIP height=$($darkResult.HeightDeltaDip) DIP."
    }
    Assert-H2cSelectedContainerHeaderAlignment 'MinimumSize'
}

function Assert-PageDescriptionFit([string] $Destination, [switch] $Pseudo) {
    # PageDescription wraps, so only the lower bound guards against clipping; the full UIA name must match the resource text.
    $description = Wait-ForUi { By-Id 'PageDescription' } "$Destination PageDescription"
    $expected = Get-ExpectedPageDescription $Destination -Pseudo:$Pseudo
    if ($expected -and -not [string]::Equals($description.Current.Name, $expected, [StringComparison]::Ordinal)) {
        throw "$Destination PageDescription name '$($description.Current.Name)' does not equal the expected description '$expected'."
    }
    $descriptionBounds = $description.Current.BoundingRectangle
    $viewportBounds = $window.Current.BoundingRectangle
    Write-Host "MEASURED: $Destination PageDescription bounds=$descriptionBounds; window=$viewportBounds"
    Assert-VisibleBounds $description $viewportBounds "$Destination PageDescription"
    if ($descriptionBounds.Height -le 0) {
        throw "$Destination PageDescription has no rendered height; the description is missing or clipped."
    }
    # Element bounds cannot show a clipped last line, so read the rendered text and each line rectangle via TextPattern.
    $range = $description.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    $text = $range.GetText(-1)
    if ($expected -and -not [string]::Equals($text, $expected, [StringComparison]::Ordinal)) {
        throw "$Destination PageDescription TextPattern text '$text' does not equal the expected description '$expected'."
    }
    $lineRects = @($range.GetBoundingRectangles())
    if ($lineRects.Count -eq 0) {
        throw "$Destination PageDescription TextPattern returned no line rectangles; the text did not render."
    }
    foreach ($rect in $lineRects) {
        if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
            throw "$Destination PageDescription line rectangle $rect is empty; the text did not render."
        }
        $null = Assert-RectInside $rect $viewportBounds 2 "$Destination PageDescription line inside the window"
    }
    # The last line has the greatest Top; FindText is unsupported by the WinUI TextBlock provider.
    $lastLine = $lineRects | Sort-Object -Property Top -Descending | Select-Object -First 1
    if ($lastLine.Bottom -gt $descriptionBounds.Bottom + 2) {
        throw "$Destination PageDescription last line bottom $($lastLine.Bottom) is below the description bounds $descriptionBounds; the final words are clipped."
    }
    Write-Host "MEASURED: $Destination PageDescription lines=$(@($lineRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique).Count); lastLineRect=$lastLine"
}

function Assert-DefaultPageDescription([string] $Destination) {
    # Same PageDescription checks as Measure-PageLayout, run at the default window size.
    Assert-PageDescriptionFit $Destination
}

function Get-ExpectedPageDescription([string] $Destination, [switch] $Pseudo) {
    $key = switch ($Destination) {
        'Containers' { 'ShellDescriptionContainers' }
        'Images' { 'ShellDescriptionImages' }
        'Volumes' { 'ShellDescriptionVolumes' }
        'Networks' { 'ShellDescriptionNetworks' }
        'Environment' { 'ShellDescriptionEnvironment' }
        'AgentSandboxes' { 'AgentSandboxesDescription' }
        default { $null }
    }
    if (-not $key) { return $null }
    $text = Get-ResourceValue $key
    if ($Pseudo) { return Get-PseudoText $text }
    return $text
}

function Get-PseudoText([string] $Text) {
    & (Join-Path $PSScriptRoot 'New-PseudoLocale.ps1') -Text $Text
}

function Get-ExpectedUiText([string] $Text) {
    if ($PseudoLocale) { return Get-PseudoText $Text }
    return $Text
}

function Wait-ContainersToolbarScrollState([bool] $Expected) {
    Wait-ForUi {
        $candidate = By-Id 'ContainersPageViewport'
        if (-not $candidate) { return }
        $pattern = $null
        if (-not $candidate.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) { return }
        if ($pattern.Current.VerticallyScrollable -eq $Expected) { $candidate }
    } "the Containers controls viewport scroll state $Expected"
}

# The pseudo-locale's text is about 40 percent longer than English, and it always runs in the smallest window. At 200%
# text a page can't hold all of it, and its controls scroll there. No acceptance criterion asks for that combination.
# What has to hold is that the text starts at the top and that the buttons can be reached. At 100% text every check
# stays as strict as it is.
function Test-PseudoLocaleAtLargeText { [bool] ($PseudoLocale -and (Get-NativeScale).Text -ge 2) }

# The one enabled action of the first-run card is the accent button.
function Get-FirstRunAccentAction {
    $accentActions = @(@('FirstRunCheckAgain', 'FirstRunStorageAction', 'FirstRunSessionAction') |
        ForEach-Object { By-Id $_ } |
        Where-Object { $_ -and $_.Current.IsEnabled })
    if ($accentActions.Count -ne 1) {
        throw "The first-run setup card exposed $($accentActions.Count) actions; expected exactly one accent action."
    }
    $accentActions[0]
}

function Get-HeightOnlyResizePlan(
    [double] $WorkAreaTop, [double] $WorkAreaBottom, [double] $WindowTop,
    [double] $OriginalHeight, [double] $Growth) {
    $workAreaHeight = $WorkAreaBottom - $WorkAreaTop
    $requiredHeight = $OriginalHeight + $Growth
    $requiredBottom = $WindowTop + $requiredHeight
    $canResize = $workAreaHeight -gt 0 -and $WindowTop -ge $WorkAreaTop -and
        $requiredBottom -le $WorkAreaBottom
    $skipMessage = $null
    if (-not $canResize) {
        $skipMessage = "SKIP: Containers height-only resize does not fit in the monitor work area; work-area top={0:F0}px; bottom={1:F0}px; height={2:F0}px; window top={3:F0}px; original height={4:F0}px; required height={5:F0}px." -f
            $WorkAreaTop, $WorkAreaBottom, $workAreaHeight, $WindowTop, $OriginalHeight, $requiredHeight
    }
    [pscustomobject]@{
        CanResize = $canResize
        WorkAreaHeight = $workAreaHeight
        WindowTop = $WindowTop
        OriginalHeight = $OriginalHeight
        RequiredHeight = $requiredHeight
        TargetHeight = $requiredHeight
        RequiredBottom = $requiredBottom
        SkipMessage = $skipMessage
    }
}

function Assert-ContainersToolbarHeightResize {
    $script:phase = 'Containers toolbar height-only resize baseline'
    if (Test-PseudoLocaleAtLargeText) {
        # At 200% text the first-run card takes all but a 48 DIP strip of the page, so the Containers controls scroll
        # there, and no acceptance criterion asks for that combination. What has to hold is that the one action of the
        # card can be reached. Whether the viewport is uncapped after a height-only growth has nothing to show here.
        $null = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the first-run setup card'
        $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the setup card'
        $null = Wait-InViewport { Get-FirstRunAccentAction } 'the first-run setup accent action, reached by scrolling' -PreserveFocus
        Write-Host 'PASS: pseudo-locale at 200% text: the Containers controls scroll, and the setup card has one accent action that can be reached.'
        Write-Host 'SKIP: Containers height-only resize is not checked in the pseudo-locale at 200% text, because its controls scroll.'
        return
    }
    $original = $window.Current.BoundingRectangle
    # #89 caps the first-run card at half the page row; the capped transition is covered by ResponsiveToolbarTests and ResponsivePageSourceContractTests.
    $null = Wait-ContainersToolbarScrollState $false
    $setupCard = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the first-run setup card'
    Assert-VisibleBounds $setupCard $window.Current.BoundingRectangle 'first-run setup card before resize'
    $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the setup card'
    $action = Get-FirstRunAccentAction
    $scrollPattern = $null
    if ($action.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$scrollPattern)) {
        $scrollPattern.ScrollIntoView()
    }
    $null = Wait-ForUi { Test-VisibleBounds $action $window.Current.BoundingRectangle } 'visible first-run setup accent action'
    Assert-VisibleBounds $action $window.Current.BoundingRectangle 'first-run setup accent action'
    Write-Host "PASS: Containers controls viewport is not capped at the minimum height; the setup card is the single CTA surface."

    $work = Get-WindowMonitorWorkRectangle $process.MainWindowHandle
    $resizePlan = Get-HeightOnlyResizePlan $work.Top $work.Bottom $original.Top $original.Height 200
    if (-not $resizePlan.CanResize) {
        Write-Host $resizePlan.SkipMessage
        return
    }

    $script:phase = 'Containers toolbar height-only resize expanded'
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized for the Containers toolbar check.' }
    $expandedHeight = $resizePlan.TargetHeight
    $transform.Resize($original.Width, $expandedHeight)
    $expanded = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $original.Width) -le 1 -and
            [Math]::Abs($bounds.Height - $expandedHeight) -le 1) { $bounds }
    } 'the Containers window height-only expansion'
    $null = Wait-ContainersToolbarScrollState $false
    Write-Host ('PASS: Containers controls viewport uncapped after height-only growth to {0:F0}px; width stayed {1:F0}px; VerticallyScrollable=False.' -f $expanded.Height, $expanded.Width)

    $script:phase = 'Containers toolbar height-only resize restored'
    $transform.Resize($original.Width, $original.Height)
    $restored = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $original.Width) -le 1 -and
            [Math]::Abs($bounds.Height - $original.Height) -le 1) { $bounds }
    } 'the Containers window height restoration'
    $null = Wait-ContainersToolbarScrollState $false
    $restoredCard = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the restored first-run setup card'
    Assert-VisibleBounds $restoredCard $window.Current.BoundingRectangle 'first-run setup card after restoration'
    $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the restored setup card'
    Write-Host ('PASS: Containers controls viewport stays uncapped after height restoration to {0:F0}px; the setup card remains the single CTA surface; VerticallyScrollable=False.' -f $restored.Height)
}
