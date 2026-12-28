function Test-VisibleBounds(
    [System.Windows.Automation.AutomationElement] $Element,
    [System.Windows.Rect] $ViewportRect,
    [switch] $UseRoundingTolerance) {
    if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
    $bounds = $Element.Current.BoundingRectangle
    return Test-BoundsInViewport $bounds $ViewportRect -UseRoundingTolerance:$UseRoundingTolerance
}

function Test-BoundsInViewport(
    [System.Windows.Rect] $Bounds,
    [System.Windows.Rect] $Viewport,
    [switch] $UseRoundingTolerance) {
    if ($UseRoundingTolerance) { return Test-RectInside $Bounds $Viewport }
    -not $Bounds.IsEmpty -and $Bounds.Width -gt 0 -and $Bounds.Height -gt 0 -and
        $Bounds.Left -ge $Viewport.Left -and $Bounds.Top -ge $Viewport.Top -and
        $Bounds.Right -le $Viewport.Right -and $Bounds.Bottom -le $Viewport.Bottom
}

function Get-InventoryRowHeightThreshold([object[]] $Rows) {
    $maximumHeight = 0.0
    foreach ($row in $Rows) {
        $maximumHeight = [Math]::Max($maximumHeight, [double]$row.Current.BoundingRectangle.Height)
    }
    $maximumHeight
}

function Assert-VisibleBounds(
    [System.Windows.Automation.AutomationElement] $Element,
    [System.Windows.Rect] $ViewportRect,
    [string] $Description,
    [switch] $UseRoundingTolerance) {
    if (Test-VisibleBounds $Element $ViewportRect -UseRoundingTolerance:$UseRoundingTolerance) { return }
    $bounds = if ($Element) { $Element.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    $offscreen = if ($Element) { $Element.Current.IsOffscreen } else { $true }
    [Console]::Error.WriteLine("VisibleBoundsFailed; IsOffscreen=$offscreen; Bounds=$bounds; Viewport=$ViewportRect")
    throw "$Description must have positive, on-screen bounds wholly inside its viewport."
}

function Wait-ScaleAwarePageSentinel(
    $Element,
    [string] $Description,
    [double] $TextScale,
    [scriptblock] $Reacquire,
    [DateTime] $Deadline = [DateTime]::MinValue,
    $StabilityState = $null,
    [scriptblock] $Clock = $null) {
    $scale = if ($TextScale -gt 1) { $TextScale } else { 1 }
    $settleMilliseconds = [int] (100 * $scale)
    $state = if ($StabilityState) {
        $StabilityState
    } else {
        [pscustomobject]@{ Previous = $null; StableCount = 0 }
    }
    $now = if ($Clock) { [DateTime] (& $Clock) } else { [DateTime]::UtcNow }
    $effectiveDeadline = if ($Deadline -gt [DateTime]::MinValue) {
        $Deadline
    } else {
        $now.AddSeconds($TimeoutSeconds)
    }
    while (($null -ne $Clock -and [DateTime] (& $Clock) -lt $effectiveDeadline) -or
        ($null -eq $Clock -and [DateTime]::UtcNow -lt $effectiveDeadline)) {
        Assert-Running
        $candidate = if ($Reacquire) { & $Reacquire } else { $Element }
        if ($candidate) {
            Scroll-ElementIntoView $candidate $Description
            $chain = Get-ViewportChain $candidate $Reacquire $Description
            $candidate = $chain.Element
            $bounds = $candidate.Current.BoundingRectangle
            if (-not $candidate.Current.IsOffscreen -and (Test-RectInside $bounds $chain.Rect)) {
                if ($state.Previous -and $state.Previous.Equals($bounds)) {
                    $state.StableCount++
                } else {
                    $state.StableCount = 1
                }
                $state.Previous = $bounds
                if ($state.StableCount -ge 2) {
                    $script:scaleAwareSentinelStableCount = $state.StableCount
                    return $candidate
                }
            } else {
                $state.Previous = $null
                $state.StableCount = 0
            }
        } else {
            $state.Previous = $null
            $state.StableCount = 0
        }
        Start-Sleep -Milliseconds $settleMilliseconds
    }
    throw "$Description did not become stable and visible after scale-aware scroll."
}

function Wait-VisiblePageContent(
    [string] $Destination,
    [string] $Sentinel,
    [string] $Description,
    [scriptblock] $Clock = $null) {
    $element = $null
    $now = if ($Clock) { [DateTime] (& $Clock) } else { [DateTime]::UtcNow }
    $discoveryDeadline = $now.AddSeconds($TimeoutSeconds)
    $sentinelDeadline = $discoveryDeadline
    $cardDeadline = $discoveryDeadline
    $sentinelStability = [pscustomobject]@{ Previous = $null; StableCount = 0 }
    # The setup card replaces the Containers content. On a PC that can't run containers, the support card is the only
    # content on every inventory page.
    $shellCardIds = @(switch ($Destination) {
        'Containers' { 'FirstRunSetupCard', 'RuntimeUnavailableActions' }
        { $_ -in 'Images', 'Volumes', 'Networks' } { 'RuntimeUnavailableActions' }
    })
    while (($null -ne $Clock -and [DateTime] (& $Clock) -lt $sentinelDeadline) -or
        ($null -eq $Clock -and [DateTime]::UtcNow -lt $sentinelDeadline)) {
        Assert-Running
        $pageReady = By-Id $Sentinel
        if ($pageReady) {
            $scale = 1
            if (Get-Command Get-NativeScale -ErrorAction SilentlyContinue) {
                $scale = (Get-NativeScale).Text
            }
            $attemptNow = if ($Clock) { [DateTime] (& $Clock) } else { [DateTime]::UtcNow }
            $attemptDeadline = $sentinelDeadline
            if ($Destination -eq 'Containers' -or ($shellCardIds -and (By-Id 'RuntimeUnavailableActions'))) {
                $remainingMilliseconds = [Math]::Max(
                    0, ($sentinelDeadline - $attemptNow).TotalMilliseconds)
                $attemptMilliseconds = [Math]::Min(300, [Math]::Min($remainingMilliseconds,
                    [Math]::Max(250, 150 * $scale)))
                $attemptDeadline = $attemptNow.AddMilliseconds($attemptMilliseconds)
            }
            try {
                $element = Wait-ScaleAwarePageSentinel $pageReady "$Description sentinel" $scale `
                    { By-Id $Sentinel } $attemptDeadline $sentinelStability $Clock
                if ($element) { break }
            }
            catch {
                if ($_.Exception.Message -notlike '*did not become stable and visible after scale-aware scroll.*') {
                    throw
                }
                $element = $null
            }
        }
        if (-not $pageReady) {
            $sentinelStability.Previous = $null
            $sentinelStability.StableCount = 0
        }
        if (-not $element -and $shellCardIds -and
            (($null -ne $Clock -and [DateTime] (& $Clock) -lt $cardDeadline) -or
            ($null -eq $Clock -and [DateTime]::UtcNow -lt $cardDeadline))) {
            foreach ($shellCardId in $shellCardIds) {
                $shellCard = By-Id $shellCardId
                if ($shellCard) {
                    Scroll-ElementIntoView $shellCard "$Description $shellCardId"
                    $shellCard = By-Id $shellCardId
                    if ($shellCard) {
                        $chain = Get-ViewportChain $shellCard { By-Id $shellCardId } "$Description $shellCardId"
                        $candidate = $chain.Element
                        $candidateBounds = $candidate.Current.BoundingRectangle
                        if (-not $candidate.Current.IsOffscreen -and (Test-RectInside $candidateBounds $chain.Rect)) {
                            $element = $candidate
                            break
                        }
                    }
                }
            }
        }
        if ($element) { break }
        Start-Sleep -Milliseconds 100
    }

    $source = if ($element) { $element.Current.AutomationId } else { $null }
    $bounds = if ($element) { $element.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    if (-not $element) {
        [Console]::Error.WriteLine("VisiblePageContentFailed; Destination=$Destination; Sentinel=$Sentinel; Bounds=$bounds")
        throw "$Description did not become visible after its bounded scroll attempt."
    }

    $source = if ($source) { $source } else { $Sentinel }
    $result = [pscustomobject]@{
        Element = $element
        Source = if ($source) { $source } else { $Sentinel }
        Bounds = $bounds
    }

    if ($Destination -eq 'Containers' -and $result.Source -ne $Sentinel) {
        if (By-Id 'ContainersConnectSession') {
            throw "Shell-gated Containers content exposed Connect action ContainersConnectSession."
        }
        foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') {
            if (By-Id $toolbarId) {
                throw "Shell-gated Containers content exposed toolbar control $toolbarId."
            }
        }
    }

    Write-Host "MEASURED: $Description satisfied by $($result.Source) bounds=$($result.Bounds)."
    $result.Element
}

function Get-InitialShellSnapshot {
    try {
        $title = By-Id 'PageTitle'
        if (-not $title -or $title.Current.IsOffscreen) { return }
        $windowBounds = $window.Current.BoundingRectangle
        if ($windowBounds.IsEmpty -or $windowBounds.Width -le 0 -or $windowBounds.Height -le 0) { return }
        if (-not (Test-VisibleBounds $title $windowBounds)) { return }
        $status = [string] $title.Current.ItemStatus
        $frame = [regex]::Match(
            $status, '(?:^|;)Frame=(?<Width>[0-9]+(?:\.[0-9]+)?)x(?<Height>[0-9]+(?:\.[0-9]+)?)',
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
        if (-not $frame.Success) { return }
        $frameWidth = [double]::Parse(
            $frame.Groups['Width'].Value, [Globalization.CultureInfo]::InvariantCulture)
        $frameHeight = [double]::Parse(
            $frame.Groups['Height'].Value, [Globalization.CultureInfo]::InvariantCulture)
        if ($frameWidth -le 0 -or $frameHeight -le 0) { return }
        $titleBounds = $title.Current.BoundingRectangle
        $values = @(
            $titleBounds.Left, $titleBounds.Top, $titleBounds.Width, $titleBounds.Height,
            $windowBounds.Left, $windowBounds.Top, $windowBounds.Width, $windowBounds.Height,
            $frameWidth, $frameHeight)
        $signature = ($values | ForEach-Object {
            [Math]::Round([double] $_, 2).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture)
        }) -join ','
        [pscustomobject]@{
            Signature = $signature
            Title = $titleBounds
            Window = $windowBounds
            FrameWidth = $frameWidth
            FrameHeight = $frameHeight
            Status = $status
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Wait-ForInitialShellReadiness {
    $state = [pscustomobject]@{
        LastSignature = $null
        StableSince = $null
        Last = $null
    }
    $ready = Wait-ForUi {
        $snapshot = Get-InitialShellSnapshot
        if (-not $snapshot) { return }
        $state.Last = $snapshot
        if ($snapshot.Signature -ne $state.LastSignature) {
            $state.LastSignature = $snapshot.Signature
            $state.StableSince = [DateTime]::UtcNow
            return
        }
        if (([DateTime]::UtcNow - $state.StableSince).TotalMilliseconds -ge 500) { $snapshot }
    } 'the PageTitle bounds, window bounds, and Frame status to remain stable after Root.Loaded'
    Write-Host "PASS: initial shell ready; PageTitle=$($ready.Title); Window=$($ready.Window); Frame=$($ready.FrameWidth)x$($ready.FrameHeight)"
    return $ready
}

function Get-InventoryViewport([string] $ItemStatus, [string] $Id) {
    $escapedId = [regex]::Escape($Id)
    $pattern = "(?:\||;Scrolls=)$escapedId/ScrollViewer:Viewport=(?<Width>[0-9]+(?:\.[0-9]+)?)x(?<Height>[0-9]+(?:\.[0-9]+)?),"
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return }
    $width = [double]::Parse($match.Groups['Width'].Value, [Globalization.CultureInfo]::InvariantCulture)
    $height = [double]::Parse($match.Groups['Height'].Value, [Globalization.CultureInfo]::InvariantCulture)
    if ($width -le 0 -or $height -le 0) { return }
    [pscustomobject]@{ Width = $width; Height = $height }
}

function Get-InventoryOffset([string] $ItemStatus, [string] $Id) {
    $pattern = "$([regex]::Escape($Id))/ScrollViewer:[^|;]*?,Offset=(?<H>[^x,]+)x(?<V>[^,]+),Scrollable="
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $offset = 0.0
    if ([double]::TryParse($match.Groups['V'].Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref] $offset)) { return $offset }
    return $null
}

function Get-InventoryScrollableHeight([string] $ItemStatus, [string] $Id) {
    $pattern = "$([regex]::Escape($Id))/ScrollViewer:[^|;]*?,Offset=[^x,]+x[^,]+,Scrollable=[^x,]+x(?<V>[^|;]+)"
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $scrollable = 0.0
    if ([double]::TryParse($match.Groups['V'].Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref] $scrollable)) { return $scrollable }
    return $null
}

function Get-InventoryExtentHeight([string] $ItemStatus, [string] $Id) {
    $pattern = "$([regex]::Escape($Id))/ScrollViewer:Viewport=[^,]+,Extent=[^x,]+x(?<V>[^,]+),Offset="
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $extent = 0.0
    if ([double]::TryParse($match.Groups['V'].Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref] $extent)) { return $extent }
    return $null
}

function Assert-InventoryViewport([string] $Id) {
    $list = Wait-ForUi { By-Id $Id } "$Id inventory list"
    Assert-VisibleBounds $list $window.Current.BoundingRectangle "$Id list"
    $inventoryState = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title) {
            $status = $title.Current.ItemStatus
            $viewport = Get-InventoryViewport $status $Id
            if ($viewport) { [pscustomobject]@{ Status = $status; Viewport = $viewport } }
        }
    } "positive inventory viewport for $Id"
    $status = $inventoryState.Status
    $viewport = $inventoryState.Viewport
    Assert-VisibleBounds $list $window.Current.BoundingRectangle "$Id list"
    Write-Host "PASS: $Id scroll viewport=$($viewport.Width)x$($viewport.Height); $status"
    return $list
}

# Before a session is connected the inventory ListView is collapsed and its EmptyStateView host is shown instead.
function Assert-InventoryOrEmptyState([string] $ListId, [string] $EmptyStateId) {
    $inventoryMode = Wait-ForUi {
        if (By-Id $ListId) { 'list' }
        elseif (By-Id $EmptyStateId) { 'empty' }
    } "$ListId list or $EmptyStateId empty state"
    if ($inventoryMode -eq 'list') { return Assert-InventoryViewport $ListId }
    Write-Host "PASS: $EmptyStateId is shown while $ListId has no items."
    return $null
}

function Assert-RowAccessibleName($List, [string] $ChildName, [string] $Expected, [string] $RecordType, [string] $Description) {
    # The row's UIA Name must be the formatted summary, not the record ToString() that the ListView fell back to.
    $row = Wait-ForUi {
        $childCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $ChildName)
        Get-ListItems $List |
            Where-Object { $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $childCondition) } |
            Select-Object -First 1
    } "$Description list item containing '$ChildName'"
    $actual = $row.Current.Name
    if ($actual.StartsWith($RecordType, [StringComparison]::Ordinal) -or $actual -cne $Expected) {
        throw "$Description name was '$actual', expected '$Expected'."
    }
    Write-Host "PASS: $Description name='$actual'"
}

function Show-Element($Element) {
    if ($Element.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $Element.SetFocus()
}

# UI Automation refuses the focus for an element that can't take it with an InvalidOperationException, and says no more.
function Test-UiFocusRefused([System.Exception] $Exception) {
    $current = $Exception
    while ($current) {
        if ($current -is [System.InvalidOperationException]) { return $true }
        $current = $current.InnerException
    }
    $false
}

# A list that shows its rows again, for example because its filter changed, replaces the buttons in them. A button that was
# found just before that can't take the focus any more. So the button is looked up again, as a person would look again. One that
# never takes the focus still fails, and its last refusal goes to the log.
function Show-ButtonThatTakesFocus([scriptblock] $Find, [string] $Description) {
    $refused = [pscustomobject]@{ Reason = $null }
    try {
        return Wait-ForUi {
            $element = & $Find
            if (-not $element) { return }
            try {
                if (-not $element.Current.IsEnabled) { return }
                Show-Element $element
                return $element
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception) -and -not (Test-UiFocusRefused $_.Exception)) { throw }
                $refused.Reason = $_.Exception.GetBaseException().Message
            }
        } "$Description taking the focus"
    }
    catch {
        if ($refused.Reason) { [Console]::Error.WriteLine("FocusRefused; Id=$Description; Reason=$($refused.Reason)") }
        throw
    }
}

function Scroll-ElementIntoView($Element, [string] $Description) {
    if ($null -eq $Element) { throw "$Description could not be realized before scrolling." }
    $supported = @($Element.GetSupportedPatterns())
    $scrollPattern = $supported | Where-Object {
        $_ -and (($_.ToString() -match 'ScrollItem') -or ($_.ProgrammaticName -match 'ScrollItem'))
    } | Select-Object -First 1
    if ($scrollPattern) {
        try {
            $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
            return
        }
        catch {
            try {
                $Element.GetCurrentPattern($scrollPattern).ScrollIntoView()
                return
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        }
    }
    Write-Host "$Description has no ScrollItemPattern; bounds=$($Element.Current.BoundingRectangle)"
}

function Assert-RawIso8601Timestamp([string] $Raw, [string] $Expected) {
    if ($Raw -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$') {
        throw "Container Created raw value was '$Raw', not an ISO-8601 timestamp."
    }
    if ($Raw -cne $Expected) {
        throw "Container Created raw value was '$Raw', expected '$Expected'."
    }
}

function Resolve-OverviewElement([scriptblock] $Find, $Card, [string] $Description) {
    Scroll-ElementIntoView $Card $Description
    $element = & $Find
    if ($element) {
        Scroll-ElementIntoView $element $Description
        # A list that has just scrolled can leave its rows out of UI Automation for a moment.
        $element = Wait-ForUiOptional $Find 3000
        if ($null -ne $element) { return $element }
        throw "$Description disappeared after scrolling it into the viewport."
    }
    $parent = $Card
    for ($depth = 0; $depth -lt 12 -and $parent; $depth++) {
        try {
            $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($parent)
        } catch { break }
        $scroll = $null
        if ($parent -and $parent.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
                $scroll.Current.VerticallyScrollable) {
            $positions = if ($Description -like 'Runtime*' -or $Description -like '*Runtime*') {
                @(0)
            } else {
                @(0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100)
            }
            foreach ($position in $positions) {
                $scroll.SetScrollPercent(
                    [System.Windows.Automation.ScrollPattern]::NoScroll,
                    $position)
                Start-Sleep -Milliseconds 75
                $element = & $Find
                if ($element) { break }
            }
            break
        }
    }
    if ($null -eq $element) {
        $element = & $Find
    }
    if ($null -eq $element) {
        throw "$Description was not realized while stepping through its overview card."
    }
    Scroll-ElementIntoView $element $Description
    $element = Wait-ForUiOptional $Find 3000
    if ($null -eq $element) {
        throw "$Description disappeared after scrolling it into the viewport."
    }
    return $element
}

function Assert-StatusText($Element, [System.Windows.Rect] $Viewport, [string] $Description) {
    if ($Element.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        $null = Wait-ForUi { Test-VisibleBounds $Element $Viewport } "visible $Description"
        Assert-VisibleBounds $Element $Viewport $Description
    } else {
        Write-Host "$Description has no ScrollItemPattern; text='$($Element.Current.Name)'; bounds=$($Element.Current.BoundingRectangle)"
    }
}

function By-NamePrefix([string] $Prefix) {
    $exact = By-Name $Prefix
    if ($exact) { return $exact }
    $text = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text) |
        Where-Object { $_.Current.Name.StartsWith($Prefix, [StringComparison]::Ordinal) } |
        Select-Object -First 1
}

function Assert-SessionStatusName([string] $Expected) {
    # Exact match: a prefix would also accept "Connected to X; inventory not current" or an appended attention sentence.
    # The status summary is the UIA Name of SessionStatusButton in the title bar; the flyout does not need to be open.
    $name = (Get-ExpectedUiText (Get-ResourceValue 'ShellSessionStatusName')) -f $Expected
    $observed = '<missing>'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        Assert-Running
        $statusButton = By-Id 'SessionStatusButton'
        if ($statusButton) {
            $observed = $statusButton.Current.Name
            if ([string]::Equals($observed, $name, [StringComparison]::Ordinal)) {
                Write-Host "PASS: session status button name is '$name' during $phase."
                return
            }
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    Write-Host "OBSERVED: session status button name '$observed' during $phase; expected '$name'."
    throw "Session status button expected the name '$name' during $phase, but observed '$observed'."
}

function Save-ShellStatusScreenshots([string] $Name, [string] $Expected) {
    if (-not $EvidenceDirectory) { return }
    $returnPhase = $phase
    $priorAppearance = if (Test-Path variable:script:dialogAppearance) { $script:dialogAppearance } else { $null }
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        $script:phase = "$returnPhase ($($theme.ToLowerInvariant()) status capture)"
        (Wait-ForUi { By-Id 'NavigateContainers' } "Containers navigation ($theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Assert-SessionStatusName $Expected
        $containersTitle = Get-ExpectedUiText (Get-ResourceValue 'ShellNavContainers.Content')
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq $containersTitle
        } "Containers title ($theme)"
        Close-SessionFlyout
        $null = Wait-InViewport { By-Id 'SessionStatusButton' } "the session status button ($theme)"
        # The theme and page transitions animate after UIA settles; capture only the finished frame.
        Start-Sleep -Milliseconds 1200
        Save-DetailsScreenshot "$Name-$($theme.ToLowerInvariant())"
    }
    # Later journey steps (for example themed dialog geometry) depend on the appearance chosen before the captures.
    if ($priorAppearance -and $priorAppearance -ne 'Dark') {
        Set-DialogAppearance $priorAppearance
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation after status captures').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Assert-SessionStatusName $Expected
    }
    $script:phase = $returnPhase
}

# A button that was just scrolled to is in place when two looks, a pause apart, find it wholly inside the window at the same
# place. One look is not enough on a page that is still settling. A result bar that has just opened corrects the scroll of the
# viewer that it shares with the toolbar, for 1.5 seconds and up to 10 on a slow PC. It takes the scroll and the focus that UI
# Automation moves for its own (docs\accessibility.rst), so one look can find the button in view and the next can find it
# scrolled away. A look that doesn't find the button in view scrolls to it again. That scroll moves no focus, which the bar takes
# for the scroll of a person who takes over, and the correction ends (ScrollRevealGuard). A button that never stays in view
# fails the wait and says where it was last, so a button that really is cut off still fails.
function Wait-ForStableBounds([scriptblock] $Find, [string] $Description) {
    $seen = [pscustomobject]@{ Bounds = $null; Reading = $null }
    try {
        return Wait-ForUi {
            $element = & $Find
            if (-not $element) { $seen.Bounds = $null; return }
            try {
                $viewport = $window.Current.BoundingRectangle
                $offscreen = $element.Current.IsOffscreen
                $bounds = $element.Current.BoundingRectangle
                $seen.Reading = "IsOffscreen=$offscreen; Bounds=$bounds; Viewport=$viewport"
                if (-not $offscreen -and -not $viewport.IsEmpty -and (Test-BoundsInViewport $bounds $viewport)) {
                    $stays = $null -ne $seen.Bounds -and
                        [Math]::Abs($seen.Bounds.Left - $bounds.Left) -le 1 -and
                        [Math]::Abs($seen.Bounds.Top - $bounds.Top) -le 1 -and
                        [Math]::Abs($seen.Bounds.Right - $bounds.Right) -le 1 -and
                        [Math]::Abs($seen.Bounds.Bottom - $bounds.Bottom) -le 1
                    $seen.Bounds = $bounds
                    if ($stays) { return $element }
                    return
                }
                $seen.Bounds = $null
                Show-Element $element
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                $seen.Bounds = $null
            }
        } $Description
    }
    catch {
        if ($seen.Reading) { [Console]::Error.WriteLine("VisibleBoundsFailed; $($seen.Reading)") }
        throw
    }
}

function Invoke-Button([string] $Id, [switch] $Popup, [switch] $DialogFooter, [switch] $Prefix) {
    $lookup = {
        if ($Prefix) { By-IdPrefix $Id; return }
        if (-not $DialogFooter) { By-Id $Id; return }
        $tabs = By-Id 'ContainerDetailsTabs'
        if (-not $tabs) { $tabs = By-Id 'ImageDetailsTabs' }
        if ($tabs) {
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
            try {
                $tabsBottom = $tabs.Current.BoundingRectangle.Bottom
                $candidates = @($window.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants, $condition))
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                return
            }
            foreach ($candidate in $candidates) {
                try {
                    if ($candidate.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                        (Test-VisibleBounds $candidate $window.Current.BoundingRectangle) -and
                        $candidate.Current.BoundingRectangle.Top -ge $tabsBottom) { return $candidate }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            }
        }
    }
    # Flyout-hosted controls live in a separate popup window, so they follow the popup bounds rules.
    $isPopup = $Popup -or ($SessionFlyoutControlIds -contains $Id)
    $button = Wait-ForUi { $element = & $lookup; if ($element -and $element.Current.IsEnabled) { $element } } $Id
    if ($isPopup) {
        if ($button.Current.ControlType -ne [System.Windows.Automation.ControlType]::MenuItem) {
            Show-Element $button
        }
        $button = Wait-ForUi {
            $element = & $lookup
            if ($element) {
                $bounds = $element.Current.BoundingRectangle
                # Native flyouts may extend outside their owner window.
                if ((Test-PodWinOwnedElement $element) -and -not $element.Current.IsOffscreen -and
                    $bounds.Width -gt 0 -and $bounds.Height -gt 0) { $element }
                # A flyout that has just opened gives the focus to its first control, and that can come after the request
                # above and scroll the button away again.
                elseif ($element.Current.ControlType -ne [System.Windows.Automation.ControlType]::MenuItem) {
                    try { Show-Element $element }
                    catch {
                        # A flyout that redraws replaces the element or refuses the focus for a moment: look it up again.
                        if (-not (Test-UiElementUnavailable $_.Exception) -and
                            -not (Test-UiFocusRefused $_.Exception)) { throw }
                    }
                }
            }
        } "$Id visible after focus request"
        Write-Host "Popup $Id bounds=$($button.Current.BoundingRectangle); owner=$($window.Current.BoundingRectangle)"
    }
    else {
        $button = Show-ButtonThatTakesFocus $lookup $Id
        if ($button.Current.ControlType -eq [System.Windows.Automation.ControlType]::Hyperlink) {
            # Reacquire and retry the owning ScrollViewer while the expanded About section settles. HyperlinkButton
            # does not expose ScrollItemPattern, so one SetFocus call can leave it clipped after an expander animation.
            $button = Wait-InViewport {
                $element = & $lookup
                if ($element -and $element.Current.IsEnabled) { $element }
            } "$Id visible after focus request"
            Assert-VisibleBounds $button $window.Current.BoundingRectangle "$Id button"
        }
        else {
            $button = Wait-ForStableBounds $lookup "$Id visible after focus request"
        }
    }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Invoke-NamedButton([string] $Name) {
    $button = Wait-ForUi {
        $element = By-Name $Name
        if ($element -and $element.Current.IsEnabled) { $element }
    } "enabled $Name"
    Show-Element $button
    $null = Wait-ForUi { Test-VisibleBounds $button $window.Current.BoundingRectangle } "visible $Name"
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Assert-Calls([int] $Count, [string] $Trace) {
    # Exact ordered fake gate/runtime calls, stable for a settle window.
    $prefix = "NativeSmoke;Reads=$Count;Trace=$Trace;Theme="
    $state = [pscustomobject]@{ LastActual = $null }
    try {
        $null = Wait-ForUi {
            try {
                $title = By-Id 'PageTitle'
                if ($title) {
                    $state.LastActual = $title.Current.ItemStatus
                    if ($state.LastActual.StartsWith($prefix, [StringComparison]::Ordinal)) { $title }
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "exactly $Count fake inventory calls after trace $Trace"
        Start-Sleep -Milliseconds 1000
        Assert-Running
        $status = Wait-ForUi {
            try {
                $title = By-Id 'PageTitle'
                if ($title) {
                    $state.LastActual = $title.Current.ItemStatus
                    $state.LastActual
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "exactly $Count fake inventory calls to remain settled after trace $Trace"
        if (-not $status.StartsWith($prefix, [StringComparison]::Ordinal)) {
            throw 'Fake runtime calls changed after the expected state settled.'
        }
    } catch {
        [Console]::Error.WriteLine("Expected=$prefix; Actual=$($state.LastActual)")
        throw
    }
}
