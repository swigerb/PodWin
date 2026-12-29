function Assert-AgentSandboxesSetupGuideJourney {
    Initialize-KeyboardInput
    $expectedName = Get-ResourceValue 'AgentSandboxesMcpSetupGuideLink'
    $sectionName = 'Agent Sandboxes and opt-in MCP'
    $link = Wait-InViewport {
        By-Id 'AgentSandboxesMcpSetupGuideLink'
    } 'the Agent Sandboxes MCP setup guide link'
    if ($link.Current.Name -cne $expectedName -or $link.Current.IsOffscreen) {
        [Console]::Error.WriteLine("AgentSandboxesSetupGuideLinkFailed; Expected=$expectedName; Actual=$($link.Current.Name); Offscreen=$($link.Current.IsOffscreen)")
        throw 'The Agent Sandboxes MCP setup guide link is missing or below the fold.'
    }
    Assert-VisibleBounds $link $window.Current.BoundingRectangle 'AgentSandboxesMcpSetupGuideLink'
    $link.SetFocus()
    Assert-FocusedId 'AgentSandboxesMcpSetupGuideLink' 'MCP setup guide link before Enter'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi { By-Id 'UserGuideSections' } 'the Agent Sandboxes MCP setup guide dialog'
    $selected = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and
                $focused.Current.ClassName -eq 'ListViewItem' -and
                $focused.Current.Name -ceq $sectionName -and -not $focused.Current.IsOffscreen) { return $focused }
            $sections = By-Id 'UserGuideSections'
            if (-not $sections) { return }
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $sectionName)
            $candidate = $sections.FindFirst(
                [System.Windows.Automation.TreeScope]::Descendants, $condition)
            if ($candidate -and $candidate.Current.HasKeyboardFocus -and -not $candidate.Current.IsOffscreen) {
                $candidate
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 'the Agent Sandboxes section selected and focused in the guide'
    $guideText = Wait-ForUi {
        $element = By-Id 'UserGuideText'
        if ($element) {
            $value = (Read-ElementText $element) -join ''
            if ($value -like '*Open Agent Sandboxes*') { $element }
        }
    } 'the Agent Sandboxes section text'
    Assert-VisibleBounds $selected $window.Current.BoundingRectangle 'Agent Sandboxes guide section item'
    Assert-Calls 0 $startupTrace
    Close-Dialog 'Agent Sandboxes MCP setup guide' 'AgentSandboxesMcpSetupGuideLink' -Escape -GoneId 'UserGuideSections'
    Assert-Calls 0 $startupTrace
    if ($MinimumSize) {
        $null = Wait-InViewport { By-Id 'AgentSandboxesPageReady' } 'the Agent Sandboxes page sentinel after the guide'
    }
    Write-Host 'PASS: Agent Sandboxes MCP setup guide opened from the keyboard at its section and restored link focus with zero runtime dispatch.'
}

function Assert-AgentSandboxesEmptyStateTitleReachable([string] $Theme) {
    $emptyTitle = By-Id 'AgentSandboxesEmptyStateTitle'
    if ((Get-NativeScale).Text -gt 1) {
        # At larger text the card "Agent connection" fills the window at 900 x 640, so the title is not on the first screen.
        # A person scrolls to it, and it must then be whole in the window.
        $emptyTitle = Wait-InViewport {
            By-Id 'AgentSandboxesEmptyStateTitle'
        } "the $Theme Agent Sandboxes empty-state title scrolled into view"
    }
    elseif (-not $emptyTitle -or $emptyTitle.Current.IsOffscreen) {
        throw "The $Theme Agent Sandboxes empty-state title is below the fold at 900x640."
    }
    Assert-VisibleBounds $emptyTitle $window.Current.BoundingRectangle "AgentSandboxesEmptyStateTitle $Theme"
}

function Assert-AgentSandboxLogsShortcut([hashtable] $Sandbox, [string] $Theme, [string] $ExpectedTrace) {
    $logsId = "AgentSandboxLogs_$($Sandbox.MachineId)"
    $containerId = [string]::new([char] $Sandbox.ContainerCharacter, 64)
    $expectedContainerName = "sandbox-$($Sandbox.ContainerCharacter)"
    $logs = Wait-InViewport { By-Id $logsId } "$Theme Agent Sandboxes Logs shortcut"
    if (-not $logs.Current.IsEnabled -or -not $logs.Current.IsKeyboardFocusable) {
        throw "$Theme Agent Sandboxes did not expose a usable Logs shortcut for $containerId."
    }
    Show-Element $logs
    Assert-FocusedId $logsId "$Theme sandbox Logs focus"
    Send-Chord ([uint16[]] @()) ([uint16] [ConsoleKey]::Enter)

    $header = Wait-ForUi {
        $element = By-Id 'ContainerDetailsHeaderName'
        if ($element -and (Read-ElementText $element) -ceq $expectedContainerName) { $element }
    } "$expectedContainerName Logs dialog from the Agent Sandboxes shortcut"
    $logsTab = Wait-ForUi {
        $element = By-Id 'ContainerDetailsLogsTab'
        if ($element -and $element.GetCurrentPattern(
                [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $element }
    } 'selected container Logs tab from the Agent Sandboxes shortcut'
    Assert-Calls 2 "$ExpectedTrace,gate:Inspect,info"
    Close-Dialog 'Agent Sandboxes Logs' $logsId -Escape -GoneId 'ContainerDetailsTabs'
    Write-Host "PASS: $Theme Agent Sandboxes Logs shortcut opened $expectedContainerName with filters cleared and the Logs tab selected."

    Select-Navigation 'NavigateContainers' "$Theme Containers after Agent Sandboxes Logs"
    $containerFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ContainerFilter.AutomationProperties.Name')
    $filter = Wait-ForUi { Get-FilterEdit 'ContainerFilter' $containerFilterName } 'restored container filter after Logs'
    $onlyRunning = Wait-ForUi { By-Id 'ContainerOnlyRunning' } 'restored running-only filter after Logs'
    if ((Read-ElementText $filter) -cne 'filtered-away' -or
        $onlyRunning.GetCurrentPattern(
            [System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne
        [System.Windows.Automation.ToggleState]::On) {
        throw 'Agent Sandboxes Logs did not restore the Containers filters after close.'
    }
    Select-Navigation 'NavigateAgentSandboxes' "$Theme Agent Sandboxes after Logs"
}

# Reads the Kill Switch tag and its button in one snapshot, after the caller has scrolled the tag into view, and names every
# condition that failed. A gap under one physical pixel counts as touching, as it does in Test-RectInside.
function Measure-KillTag($Kill, $KillTag, [System.Windows.Rect] $Viewport, [string] $ExpectedTag, [string] $ExpectedHelp,
        [double] $Scale) {
    $text = [string] (Read-ElementText $KillTag)
    $help = [string] $Kill.Current.HelpText
    $tagRect = $KillTag.Current.BoundingRectangle
    $killRect = $Kill.Current.BoundingRectangle
    $offscreen = [bool] $KillTag.Current.IsOffscreen
    $tagHasBounds = -not $tagRect.IsEmpty -and $tagRect.Width -gt 0 -and $tagRect.Height -gt 0
    $killHasBounds = -not $killRect.IsEmpty -and $killRect.Width -gt 0 -and $killRect.Height -gt 0
    $failed = [System.Collections.Generic.List[string]]::new()
    if ($text -cne $ExpectedTag) { $failed.Add('TagText') }
    if ($help -cne $ExpectedHelp) { $failed.Add('ButtonHelp') }
    if (-not $tagHasBounds) { $failed.Add('TagBounds') }
    elseif ($offscreen -or -not (Test-RectInside $tagRect $Viewport)) { $failed.Add('TagInView') }
    if (-not $killHasBounds) { $failed.Add('ButtonBounds') }
    $gapText = 'n/a'
    if ($tagHasBounds -and $killHasBounds) {
        $gap = $tagRect.Top - $killRect.Bottom
        $inDip = if ($Scale -gt 0) { $gap / $Scale } else { [double]::NaN }
        $gapText = '{0}px ({1} DIP)' -f $gap.ToString('0.0', [System.Globalization.CultureInfo]::InvariantCulture),
            $inDip.ToString('0.0', [System.Globalization.CultureInfo]::InvariantCulture)
        if ($gap -lt 1) { $failed.Add('TagBelowButton') }
    }
    $shownText = $text -replace '[\r\n;]', ' '
    [pscustomobject]@{
        Failed = $failed.ToArray()
        Facts = "TagText='$shownText'; ButtonHelpMatch=$($help -ceq $ExpectedHelp); TagBounds=$tagRect; TagOffscreen=$offscreen; ButtonBounds=$killRect; Viewport=$Viewport; Gap=$gapText"
    }
}

function Assert-AgentSandboxesJourney {
    Initialize-KeyboardInput
    $expectedSandboxes = @(
        @{ MachineId = '12345678000000000000000000000001'; ContainerCharacter = 'a'; Stopping = $false },
        @{ MachineId = '12345678000000000000000000000002'; ContainerCharacter = 'b'; Stopping = $true },
        @{ MachineId = '9abcdef0000000000000000000000003'; ContainerCharacter = 'c'; Stopping = $false }
    )
    Assert-Calls 0 $startupTrace
    Select-Navigation 'NavigateContainers' 'Containers for the Agent Sandboxes Logs fixture'
    $sessionPicker = Open-SessionPickerReady
    $sessionPicker.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'Agent Sandboxes Logs fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi { By-Id 'ConnectButton' } 'Agent Sandboxes Logs connection action'
    $sessionPicker.SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId 'ConnectButton' 'Agent Sandboxes Logs connection focus'
    $null = Restore-PodWinForegroundForUiCheck 'open Agent Sandboxes Logs connection consent'
    Send-Chord ([uint16[]] @()) ([uint16] [ConsoleKey]::Enter)
    $connectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'
    $primary = Wait-ForUi {
        Visible-Name $connectTitle
        By-Id 'PrimaryButton'
    } 'Agent Sandboxes Logs connection consent'
    Assert-ConsentFocusedId 'CloseButton' 'Agent Sandboxes Logs consent default focus'
    Send-Chord ([uint16[]] @(0x10)) ([uint16] 0x09)
    Assert-FocusedId 'PrimaryButton' 'Agent Sandboxes Logs consent focus'
    Send-Chord ([uint16[]] @()) ([uint16] [ConsoleKey]::Enter)
    $connectedTrace = "$startupTrace,gate:Inventory,info,containers,images"
    Assert-Calls 2 $connectedTrace

    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "$theme Containers for Agent Sandboxes Logs filters"
        Set-UiValue 'ContainerFilter' 'filtered-away' "$theme Agent Sandboxes Logs filter"
        $onlyRunning = Wait-ForUi { By-Id 'ContainerOnlyRunning' } "$theme running-only filter"
        if ($onlyRunning.GetCurrentPattern(
                [System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq
            [System.Windows.Automation.ToggleState]::Off) {
            $onlyRunning.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        }
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $list = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $page = By-Id 'AgentSandboxesPageReady'
            $items = By-Id 'AgentSandboxesList'
            if ($title -and $title.Current.ItemStatus.Contains(";Theme=$theme;") -and
                $page -and -not $page.Current.IsOffscreen -and $items) { $items }
        } "$theme populated Agent Sandboxes page"

        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $captionFormat = Get-ExpectedUiText (Get-ResourceValue 'AgentSandboxCaptionDeadline')
        $captionPlaceholder = $captionFormat.IndexOf('{0}', [StringComparison]::Ordinal)
        if ($captionPlaceholder -lt 0) {
            throw 'The Agent Sandbox caption deadline resource must contain the {0} placeholder.'
        }
        $captionPrefix = $captionFormat.Substring(0, $captionPlaceholder)
        $captions = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object {
                $_.Current.Name.StartsWith($captionPrefix, [StringComparison]::Ordinal)
            })
        if ($captions.Count -ne $expectedSandboxes.Count) {
            $observed = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                ForEach-Object { $_.Current.Name })
            $sample = @($observed | Select-Object -First 3) -join ' | '
            [Console]::Error.WriteLine("AgentSandboxCaptionFailed; Theme=$theme; Expected=$($expectedSandboxes.Count); Actual=$($captions.Count); TextCount=$($observed.Count); TextSample=$sample")
            throw 'Every populated Agent Sandbox card must expose its localized TTL deadline caption.'
        }

        foreach ($sandbox in $expectedSandboxes) {
            # The network row and the list of destinations belong to destinations that are not available yet. With the switch off
            # a card has neither, so the page is the one that people have.
            foreach ($networkId in "AgentSandboxNetwork_$($sandbox.MachineId)", "AgentSandboxDestinations_$($sandbox.MachineId)") {
                if (By-Id $networkId) {
                    throw "The populated Agent Sandboxes page showed '$networkId' while approved destinations are off."
                }
            }
            $copySandboxId = "AgentSandboxCopyId_$($sandbox.MachineId)"
            $copyContainerId = "AgentSandboxCopyContainerId_$($sandbox.MachineId)"
            $killId = "AgentSandboxKill_$($sandbox.MachineId)"
            $containerId = [string]::new([char] $sandbox.ContainerCharacter, 64)
            $copyContainerNameFormat = Get-ExpectedUiText (
                Get-ResourceValue 'AgentSandboxCopyContainerIdName')
            $expectedName = $copyContainerNameFormat -f $containerId
            $copySandbox = Wait-ForUiOptional { By-Id $copySandboxId } 5000
            $copyContainer = Wait-ForUiOptional { By-Id $copyContainerId } 5000
            $kill = Wait-ForUiOptional { By-Id $killId } 5000
            if (-not $copySandbox -or -not $copyContainer -or -not $kill -or
                $copyContainer.Current.Name -cne $expectedName -or
                -not $copyContainer.Current.IsKeyboardFocusable) {
                $actualName = if ($copyContainer) { $copyContainer.Current.Name } else { '<missing>' }
                $focusable = if ($copyContainer) { $copyContainer.Current.IsKeyboardFocusable } else { $false }
                [Console]::Error.WriteLine("AgentSandboxCopyContainerFailed; Theme=$theme; Id=$copyContainerId; ExpectedName=$expectedName; ActualName=$actualName; KeyboardFocusable=$focusable")
                throw 'A populated sandbox did not expose its exact, focusable Copy container ID button.'
            }

            $kill = Wait-InViewport { By-Id $killId } 'the visible Kill Switch button'
            $expectedKillLabel = Get-ExpectedUiText (Get-ResourceValue $(
                    if ($sandbox.Stopping) { 'AgentSandboxKillStoppingLabel.Text' }
                    else { 'AgentSandboxKillLabel.Text' }))
            $killLabel = @( $kill.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -ceq $expectedKillLabel })
            if ($killLabel.Count -ne 1) {
                [Console]::Error.WriteLine("AgentSandboxKillLabelFailed; Theme=$theme; Id=$($sandbox.MachineId); Actual=$($killLabel.Count)")
                throw 'A populated sandbox did not expose its expected Kill Switch state label.'
            }
            if ($kill.Current.IsEnabled -eq $sandbox.Stopping) {
                [Console]::Error.WriteLine("AgentSandboxKillEnabledFailed; Theme=$theme; Id=$($sandbox.MachineId); Stopping=$($sandbox.Stopping); Enabled=$($kill.Current.IsEnabled)")
                throw 'A Stopping card did not disable Kill Switch, or a runnable card did not keep it enabled.'
            }
            # The tag is visible text under the button and part of its description, and it must not crowd the button. A person
            # scrolls to the tag before judging it, so the tag is brought into view first, and then the tag and the button
            # are measured together. The message names each condition that failed.
            $rasterizationScale = (Get-NativeScale).Rasterization
            $expectedKillTag = Get-ExpectedUiText (Get-ResourceValue 'AgentSandboxKillTag')
            $expectedKillHelp = (Get-ExpectedUiText (Get-ResourceValue $(
                    if ($sandbox.Stopping) { 'AgentSandboxKillRetryHelp' } else { 'AgentSandboxKillHelp' }))) -f $expectedKillTag
            $killTagId = "AgentSandboxKillTag_$($sandbox.MachineId)"
            if (-not (Wait-ForUiOptional { By-Id $killTagId } 5000)) {
                [Console]::Error.WriteLine("AgentSandboxKillTagFailed; Theme=$theme; Id=$($sandbox.MachineId); Failed=TagPresent")
                throw 'A populated sandbox did not expose its Kill Switch tag.'
            }
            $killTag = Wait-InViewport { By-Id $killTagId } "the Kill Switch tag of sandbox $($sandbox.MachineId)" -PreserveFocus
            $kill = Wait-ForUi { By-Id $killId } "the Kill Switch button of sandbox $($sandbox.MachineId) beside its tag"
            $tagViewport = (Get-ViewportChain $killTag { By-Id $killTagId } 'the Kill Switch tag').Rect
            $tagMeasure = Measure-KillTag $kill $killTag $tagViewport $expectedKillTag $expectedKillHelp $rasterizationScale
            if ($tagMeasure.Failed.Count -gt 0) {
                $failedNames = $tagMeasure.Failed -join ','
                [Console]::Error.WriteLine("AgentSandboxKillTagFailed; Theme=$theme; Id=$($sandbox.MachineId); Failed=$failedNames; $($tagMeasure.Facts)")
                throw "A populated sandbox's Kill Switch tag failed these conditions: $failedNames."
            }

            Show-Element $copyContainer
            $copyContainer = Wait-ForUiOptional {
                $element = By-Id $copyContainerId
                if ($element -and -not $element.Current.IsOffscreen) { $element }
            } 5000
            $containerIdTextNameFormat = Get-ExpectedUiText (
                Get-ResourceValue 'AgentSandboxContainerIdName')
            $containerIdTextName = $containerIdTextNameFormat -f $containerId
            $containerIdText = Wait-ForUiOptional {
                $element = By-Name $containerIdTextName
                if ($element -and -not $element.Current.IsOffscreen) { $element }
            } 5000
            $killParent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($kill)
            $ttlFormatPatterns = @(
                (Get-ResourceValue 'AgentSandboxTtlMinutes'),
                (Get-ResourceValue 'AgentSandboxTtlHoursMinutes')
            ) | ForEach-Object {
                $format = Get-ExpectedUiText $_
                $pattern = [regex]::Escape($format)
                $pattern = $pattern.Replace('\{0}', '\d+').Replace('\{1:00}', '\d{2}')
                "^$pattern$"
            }
            $killBounds = $kill.Current.BoundingRectangle
            $killCenterY = $killBounds.Top + $killBounds.Height / 2
            $centerTolerance = 4 * $rasterizationScale
            $ttlText = if ($killParent) {
                @($killParent.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                    Where-Object {
                        if ($_.Current.IsOffscreen) { return $false }
                        $name = $_.Current.Name
                        $matched = $false
                        foreach ($pattern in $ttlFormatPatterns) {
                            if ($name -match $pattern) { $matched = $true; break }
                        }
                        $matched
                    } |
                    Sort-Object {
                        $bounds = $_.Current.BoundingRectangle
                        [Math]::Abs(($bounds.Top + $bounds.Height / 2) - $killCenterY)
                    } |
                    Select-Object -First 1)
            } else { $null }
            $ttlBounds = if ($ttlText) { $ttlText.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
            $ttlCenterY = $ttlBounds.Top + $ttlBounds.Height / 2
            if (-not $ttlText -or [Math]::Abs($ttlCenterY - $killCenterY) -gt $centerTolerance) {
                [Console]::Error.WriteLine("AgentSandboxTtlFailed; Theme=$theme; Id=$($sandbox.MachineId); TtlFound=False")
                throw 'The populated sandbox card did not expose its TTL pill text.'
            }
            $idBounds = if ($containerIdText) { $containerIdText.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
            $containerIdTextPattern = $null
            if ($containerIdText -and $containerIdText.TryGetCurrentPattern(
                    [System.Windows.Automation.TextPattern]::Pattern, [ref] $containerIdTextPattern)) {
                $containerIdLineRects = @($containerIdTextPattern.DocumentRange.GetBoundingRectangles())
                if ($containerIdLineRects.Count -gt 0) {
                    $idBounds = $containerIdLineRects[0]
                    for ($lineIndex = 1; $lineIndex -lt $containerIdLineRects.Count; $lineIndex++) {
                        $idBounds.Union($containerIdLineRects[$lineIndex])
                    }
                }
            }
            $buttonBounds = $copyContainer.Current.BoundingRectangle
            $idCenterY = $idBounds.Top + $idBounds.Height / 2
            $buttonCenterY = $buttonBounds.Top + $buttonBounds.Height / 2
            $buttonGap = if ($RightToLeft) {
                $idBounds.Left - $buttonBounds.Right
            } else {
                $buttonBounds.Left - $idBounds.Right
            }
            $adjacencyLimit = 14 * $rasterizationScale
            $adjacent = $containerIdText -and $buttonGap -ge -1 -and $buttonGap -le $adjacencyLimit -and
                [Math]::Abs($buttonCenterY - $idCenterY) -le $centerTolerance
            $touchesTtl = $buttonBounds.IntersectsWith($ttlBounds)
            $touchesKill = $buttonBounds.IntersectsWith($killBounds)
            if (-not $adjacent -or $touchesTtl -or $touchesKill) {
                [Console]::Error.WriteLine("AgentSandboxCopyAdjacencyFailed; Theme=$theme; Id=$($sandbox.MachineId); IdBounds=$idBounds; ButtonBounds=$buttonBounds")
                throw 'The Copy container ID button is not immediately adjacent to the container ID or overlaps an adjacent action.'
            }

            Show-Element $copySandbox
            Assert-FocusedId $copySandboxId "$theme sandbox copy focus before Tab"
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId $copyContainerId "$theme container copy focus after Tab"
            if ($sandbox.Stopping) {
                Send-Chord ([uint16[]] @()) ([uint16] 0x09)
                $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                if (-not $focused -or $focused.Current.AutomationId -ceq $killId) {
                    throw 'Tab did not skip the disabled Stopping Kill Switch.'
                }
            } else {
                Send-Chord ([uint16[]] @()) ([uint16] 0x09)
                Assert-FocusedId $killId "$theme Kill Switch focus after Tab"
            }
            if ($sandbox.ContainerCharacter -ceq 'a') {
                Assert-AgentSandboxLogsShortcut $sandbox $theme $connectedTrace
                $connectedTrace += ',gate:Inspect,info,details:closed'
            }
        }
        Assert-Calls 2 $connectedTrace
        Save-DetailsScreenshot "agent-sandboxes-$($theme.ToLowerInvariant())"
        Write-Host "PASS: $theme Agent Sandboxes exposed three TTL captions and the sandbox copy, container copy, and Kill Switch focus order; Stopping skipped Kill and no action was invoked."
    }
    Write-Host "PASS: populated Agent Sandboxes passed in Light and Dark with the bounded fixture inventory and Logs shortcut."
}

function Assert-RetainedStorageJourney {
    Initialize-KeyboardInput
    $ids = [ordered]@{
        C = '9a2b3c4d111142228333944455556666'
        A = '0f8fad5bd9cb469fa16570867728950e'
        B = '7c9e6679742540de944be07fc1f90ae7'
        D = 'b3d4e5f6222243339444a55566667777'
        E = 'c4d5e6f733334444a555b66677778888'
    }
    $expectedSummary = 'Verified retained data uses 4.00 GB on this PC.'
    $cancelTrace = "$startupTrace,gate:Discover,info"
    $removedTrace = "$cancelTrace,gate:Discover,info,retained:acquire:$($ids.A),gate:Discover,info,retained:delete:$($ids.A)"
    $registeredTrace = "$removedTrace,gate:Discover,info"
    $partialTrace = "$registeredTrace,gate:Discover,info,retained:acquire:$($ids.B),gate:Discover,info,retained:delete:$($ids.B)"

    $fail = {
        param([string] $Name, [string] $Detail)
        [Console]::Error.WriteLine("$Name $Detail")
        throw $Detail
    }
    $selectPage = {
        param([string] $Theme)
        Set-DialogAppearance $Theme
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").GetCurrentPattern(
            [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $list = $null
        try {
            $list = Wait-ForUi {
                $title = By-Id 'PageTitle'
                $candidate = By-Id 'AgentSandboxesRetainedList'
                if ($title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;") -and $candidate) { $candidate }
            } "$Theme retained sandbox data list"
        }
        catch {
            $candidate = $null
            $listFound = $false
            $listOffscreen = 'unknown'
            $listBounds = 'unknown'
            $itemCount = 0
            try { $candidate = By-Id 'AgentSandboxesRetainedList' } catch { }
            if ($candidate) {
                $listFound = $true
                try {
                    $listOffscreen = $candidate.Current.IsOffscreen
                    $listBounds = [string] $candidate.Current.BoundingRectangle
                    $items = $candidate.FindAll(
                        [System.Windows.Automation.TreeScope]::Descendants,
                        [System.Windows.Automation.Condition]::TrueCondition)
                    $itemCount = @($items | Where-Object {
                        ([string] $_.Current.AutomationId).StartsWith(
                            'RetainedSandboxStatus_', [StringComparison]::Ordinal)
                    }).Count
                }
                catch { }
            }
            [Console]::Error.WriteLine(
                "RetainedStorageListWaitFailed; ListFound=$listFound; IsOffscreen=$listOffscreen; Bounds=$listBounds; ItemCount=$itemCount")
            throw
        }
        # The list is below the owned-sandbox content at the app minimum and can be offscreen.
        # Scroll to a small, focusable control rather than requiring the whole multi-card list to fit.
        $null = Wait-InViewport {
            By-Id 'AgentSandboxesRetainedRefresh'
        } "$Theme retained sandbox data refresh"
        $list
    }
    $verifyPage = {
        param([string] $Theme)
        $list = & $selectPage $Theme
        $summary = Wait-ForUi {
            $element = By-Id 'AgentSandboxesRetainedSummary'
            if ($element -and $element.Current.Name -ceq $expectedSummary) { $element }
        } "$Theme retained data summary"
        foreach ($entry in $ids.GetEnumerator()) {
            $machineId = $entry.Value
            $status = Wait-InViewport { By-Id "RetainedSandboxStatus_$machineId" } "$Theme retained status $machineId"
            $folder = Wait-ForUi { By-Id "RetainedSandboxFolder_$machineId" } "$Theme retained folder $machineId"
            $folderText = Read-ElementText $folder
            if ($folderText -cne (Get-RetainedStorageFolderText $machineId)) {
                & $fail 'RetainedStorageFolderFailed;' "$Theme folder for $machineId was '$folderText'."
            }
        }
        # The retained ItemsControl uses a StackPanel, so all five cards stay realized even below the fold.
        # UIA descendant order is the bound item order; offscreen coordinates are not a stable sort key.
        $statusElements = @($list.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                ([string] $_.Current.AutomationId).StartsWith(
                    'RetainedSandboxStatus_', [StringComparison]::Ordinal)
            })
        $observedLetters = @($statusElements | ForEach-Object {
            $machineId = ([string] $_.Current.AutomationId).Substring('RetainedSandboxStatus_'.Length)
            $letter = '?'
            foreach ($known in $ids.GetEnumerator()) {
                if ($known.Value -ceq $machineId) {
                    $letter = $known.Key
                    break
                }
            }
            $letter
        })
        $observedOrder = $observedLetters -join ','
        $observedCount = $observedLetters.Count
        if ($observedCount -ne 5 -or $observedOrder -cne 'C,A,B,D,E') {
            & $fail 'RetainedStorageOrderFailed;' (
                "$Theme expected C,A,B,D,E; ObservedOrder=$observedOrder; CardCount=$observedCount.")
        }
        foreach ($entry in @('C', 'A', 'B')) {
            $button = Wait-ForUi { By-Id "RetainedSandboxRemove_$($ids[$entry])" } "$Theme remove button $entry"
            $fullId = [Guid]::ParseExact($ids[$entry], 'N').ToString('D')
            if ($button.Current.Name -cne "Remove retained data for sandbox $fullId") {
                & $fail 'RetainedStorageRemoveNameFailed;' "$Theme remove $entry was '$($button.Current.Name)'."
            }
            $null = Wait-InViewport { By-Id "RetainedSandboxRemove_$($ids[$entry])" } "$Theme remove $entry"
            # The tag is visible text under the button and part of its description.
            $removeTag = Get-ResourceValue 'RetainedSandboxRemoveTag'
            $removeHelp = (Get-ResourceValue 'RetainedSandboxRemoveHelp') -f $removeTag
            $tagElement = Wait-InViewport { By-Id "RetainedSandboxRemoveTag_$($ids[$entry])" } "$Theme remove tag $entry"
            if ((Read-ElementText $tagElement) -cne $removeTag -or $button.Current.HelpText -cne $removeHelp) {
                & $fail 'RetainedStorageRemoveTagFailed;' "$Theme remove $entry did not show its tag under the button and in its description."
            }
        }
        foreach ($entry in @('D', 'E')) {
            if (By-Id "RetainedSandboxRemove_$($ids[$entry])") {
                & $fail 'RetainedStorageUnsafeActionFailed;' "$Theme offered Remove for card $entry."
            }
            if (By-Id "RetainedSandboxRemoveTag_$($ids[$entry])") {
                & $fail 'RetainedStorageUnsafeActionFailed;' "$Theme showed a Remove tag for card $entry."
            }
        }
        $linkDetail = Wait-ForUi {
            $element = By-Id "RetainedSandboxDetail_$($ids.E)"
            if ($element -and $element.Current.Name.Contains('contains a link or junction')) { $element }
        } "$Theme can't-verify link detail"
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $captions = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object { $_.Current.Name.StartsWith('Disk space ', [StringComparison]::Ordinal) })
        foreach ($prefix in @('Disk space 1.00 GB', 'Disk space 3.00 GB', 'Disk space 516 KB')) {
            if (-not ($captions.Current.Name | Where-Object {
                    $_.StartsWith($prefix, [StringComparison]::Ordinal) -and $_.Contains(' · Last used ')
                })) {
                & $fail 'RetainedStorageCaptionFailed;' "$Theme did not expose '$prefix' with Last used."
            }
        }
        foreach ($control in @(
            'AgentSandboxesRetainedRefresh',
            "RetainedSandboxStatus_$($ids.C)", "RetainedSandboxStatus_$($ids.A)",
            "RetainedSandboxStatus_$($ids.B)", "RetainedSandboxStatus_$($ids.D)", "RetainedSandboxStatus_$($ids.E)",
            "RetainedSandboxRemove_$($ids.C)", "RetainedSandboxRemove_$($ids.A)", "RetainedSandboxRemove_$($ids.B)",
            "RetainedSandboxRemoveTag_$($ids.C)", "RetainedSandboxRemoveTag_$($ids.A)", "RetainedSandboxRemoveTag_$($ids.B)",
            "RetainedSandboxFolder_$($ids.C)", "RetainedSandboxFolder_$($ids.A)",
            "RetainedSandboxFolder_$($ids.B)", "RetainedSandboxFolder_$($ids.D)", "RetainedSandboxFolder_$($ids.E)",
            "RetainedSandboxCopyPath_$($ids.C)", "RetainedSandboxCopyPath_$($ids.A)",
            "RetainedSandboxCopyPath_$($ids.B)", "RetainedSandboxCopyPath_$($ids.D)",
            "RetainedSandboxCopyPath_$($ids.E)")) {
            $element = Wait-InViewport { By-Id $control } "$Theme retained control $control"
            Assert-VisibleBounds $element $window.Current.BoundingRectangle "$Theme retained control $control"
            if ($element.Current.BoundingRectangle.Left -lt $window.Current.BoundingRectangle.Left -or
                $element.Current.BoundingRectangle.Right -gt $window.Current.BoundingRectangle.Right) {
                & $fail 'RetainedStorageBoundsFailed;' "$Theme control $control was horizontally outside the window."
            }
        }
        $refresh = Wait-InViewport { By-Id 'AgentSandboxesRetainedRefresh' } "$Theme retained Refresh"
        Show-Element $refresh
        Assert-FocusedId 'AgentSandboxesRetainedRefresh' "$Theme retained Refresh"
        # What Tab reaches after Refresh, in the order of the page. A control that is off is no stop: Clear selection, Remove
        # selected and the Cancel of a removal are off while nothing is selected and no removal runs. Then every card in the
        # order of the list: the check box of a sandbox that PodWin offers to remove, its Remove button and its Copy path
        # button. D and E offer no check box and no Remove, so only their Copy path is a stop.
        $tabStops = @('AgentSandboxesRetainedSelectAll')
        foreach ($entry in @('C', 'A', 'B')) {
            $tabStops += "RetainedSandboxSelect_$($ids[$entry])", "RetainedSandboxRemove_$($ids[$entry])",
                "RetainedSandboxCopyPath_$($ids[$entry])"
        }
        foreach ($entry in @('D', 'E')) {
            $tabStops += "RetainedSandboxCopyPath_$($ids[$entry])"
        }
        foreach ($stop in $tabStops) {
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId $stop "$Theme retained Tab stop $stop"
        }
        Show-Element $refresh
        Save-DetailsScreenshot "retained-storage-$Theme"
        Write-Host "PASS: $Theme retained storage listed C, A, B, D, E in order; only verified cards had exact Remove actions and every retained control fit horizontally."
        $list
    }
    $openRemove = {
        param([string] $Entry)
        $buttonId = "RetainedSandboxRemove_$($ids[$Entry])"
        $button = Wait-InViewport { By-Id $buttonId } "retained Remove $Entry"
        Show-Element $button
        Assert-FocusedId $buttonId "retained Remove $Entry"
        Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    }

    $null = & $verifyPage 'Light'
    Assert-Calls 0 $startupTrace
    $null = & $verifyPage 'Dark'
    Assert-Calls 0 $startupTrace

    $null = & $selectPage 'Light'
    & $openRemove 'A'
    $title = "Permanently remove retained data for sandbox 0f8fad5b?"
    $null = Wait-ForUi { Visible-Name $title } 'Light retained removal title'
    Assert-ConsentTone 'Retained storage consent' -Caution
    Assert-DialogGeometry 'Retained storage consent' 'Light' `
        -Ids @('ConsentConsequence', 'ConsentFieldValue0', 'ConsentFieldValue1', 'ConsentFieldValue2', 'ConsentFieldValue3',
            'ConsentFieldValue4', 'ConsentExplanation') -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    $expectedFields = @(
        '0f8fad5b-d9cb-469f-a165-70867728950e',
        (Get-RetainedStorageFolderText $ids.A),
        "owner-v2.json`r`nstorage\storage.vhdx",
        '3.00 GB (3,221,225,472 bytes)'
    )
    for ($index = 0; $index -lt $expectedFields.Count; $index++) {
        $field = By-Id "ConsentFieldValue$index"
        if (-not $field -or $field.Current.Name -cne $expectedFields[$index]) {
            & $fail 'RetainedStorageConsentFieldFailed;' "Light field $index was not '$($expectedFields[$index])'."
        }
    }
    $lastUsed = By-Id 'ConsentFieldValue4'
    if (-not $lastUsed -or [string]::IsNullOrWhiteSpace($lastUsed.Current.Name)) {
        & $fail 'RetainedStorageConsentLastUsedFailed;' 'Light consent did not expose a last-used value.'
    }
    $primaryButton = Wait-ForUi { By-Id 'PrimaryButton' } 'Light retained PrimaryButton label'
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'Light retained CloseButton label'
    if ($primaryButton.Current.Name -cne 'Remove permanently' -or
        $closeButton.Current.Name -cne 'Cancel') {
        & $fail 'RetainedStorageConsentButtonsFailed;' 'Light consent buttons did not use the exact labels.'
    }
    # The dialog states what the action does in one line, and the primary action carries the same line. The dialog describes
    # its primary button when it opens and after every layout pass, so a missing description at this point is a fault.
    # Cancel carries nothing.
    $removeTag = Get-ResourceValue 'RetainedSandboxRemoveTag'
    $consequence = By-Id 'ConsentConsequence'
    if (-not $consequence -or $consequence.Current.Name -cne $removeTag) {
        & $fail 'RetainedStorageConsentTagFailed;' 'Light consent did not show the tag as a line above the fields (ConsentConsequence).'
    }
    if ([string] $primaryButton.Current.HelpText -cne $removeTag) {
        & $fail 'RetainedStorageConsentTagFailed;' "Light consent found its primary action '$($primaryButton.Current.Name)' with the description '$($primaryButton.Current.HelpText)' instead of the tag '$removeTag'. UI Automation shows: $(Get-ConsentPrimaryFacts $title)"
    }
    if ([string] $closeButton.Current.HelpText) {
        & $fail 'RetainedStorageConsentTagFailed;' "Light consent described Cancel as '$($closeButton.Current.HelpText)'. The tag belongs only to the primary action."
    }
    Save-DetailsScreenshot 'retained-storage-consent-Light'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $canceled = Wait-ForUi {
        InfoBar-Message 'AgentSandboxesRetainedNotice' 'Removal canceled. Nothing was removed.'
    } 'Light retained cancellation notice'
    Assert-FocusedId "RetainedSandboxRemove_$($ids.A)" 'A Remove focus after default Cancel'
    Assert-Calls 0 $cancelTrace
    Write-Host 'PASS: retained consent defaulted to Cancel in Light, showed the exact ID, folder, files, size, and last-used value, removed nothing, and restored A focus.'

    $null = & $selectPage 'Dark'
    & $openRemove 'A'
    $null = Wait-ForUi { Visible-Name $title } 'Dark retained removal title'
    Assert-ConsentTone 'Retained storage consent' -Caution
    Assert-DialogGeometry 'Retained storage consent' 'Dark' -Ids @('ConsentConsequence', 'ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Save-DetailsScreenshot 'retained-storage-consent-Dark'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'Dark retained PrimaryButton'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $success = 'Removed 3.00 GB of retained data for sandbox 0f8fad5b. PodWin verified that its folder no longer exists.'
    $notice = Wait-ForUi {
        InfoBar-Message 'AgentSandboxesRetainedNotice' $success
    } 'Dark retained removal success'
    if (By-Id "RetainedSandboxStatus_$($ids.A)") {
        & $fail 'RetainedStorageRemovedCardFailed;' 'Confirmed A remained after its verified removal.'
    }
    $summary = Wait-ForUi {
        $element = By-Id 'AgentSandboxesRetainedSummary'
        if ($element -and $element.Current.Name -ceq 'Verified retained data uses 1.00 GB on this PC.') { $element }
    } 'summary after removing A'
    Assert-FocusedId 'AgentSandboxesRetainedRefresh' 'retained Refresh focus after successful A removal'
    Assert-Calls 0 $removedTrace
    Write-Host 'PASS: retained A removed exactly 3.00 GB after Dark confirmation; its exact fake acquire/delete dispatch ran once and its card disappeared.'

    & $openRemove 'C'
    $registered = Wait-ForUi {
        InfoBar-Message 'AgentSandboxesRetainedNotice' 'WSLc still lists sandbox 9a2b3c4d, so nothing was removed.' -Prefix
    } 'registered retained refusal'
    if (By-Id 'PrimaryButton') { & $fail 'RetainedStorageRegisteredDialogFailed;' 'Registered C opened a removal dialog.' }
    Assert-FocusedId "RetainedSandboxRemove_$($ids.C)" 'C Remove focus after registered refusal'
    Assert-Calls 0 $registeredTrace
    Write-Host 'PASS: registered retained C refused without a dialog or acquire dispatch.'

    & $openRemove 'B'
    $null = Wait-ForUi { Visible-Name 'Permanently remove retained data for sandbox 7c9e6679?' } 'B removal title'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'B retained PrimaryButton'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $partial = "Removal of retained data for sandbox 7c9e6679 didn't finish (0x80070091). Verified removed: 512 KB. Still in its folder: 4.00 KB. Try again, or see Troubleshooting."
    $partialNotice = Wait-ForUi {
        InfoBar-Message 'AgentSandboxesRetainedNotice' $partial
    } 'partial retained removal notice'
    $statusB = Wait-ForUi { By-Id "RetainedSandboxStatus_$($ids.B)" } 'B status after partial removal'
    $statusBText = Read-ElementText $statusB
    if ($statusBText -cne 'Partially removed') {
        & $fail 'RetainedStoragePartialStatusFailed;' "B status was '$statusBText'."
    }
    Assert-FocusedId "RetainedSandboxRemove_$($ids.B)" 'B Remove focus after partial removal'
    # The focus takes the page to the card of B, and the notice above the list says what is still there. It has to stay in sight:
    # on ARM64 the page had scrolled it away before this script read it (hosted run 51539311766). The page corrects its place for
    # a moment, so it is read again after that.
    Start-Sleep -Milliseconds 1700
    $null = Wait-ForUi {
        InfoBar-Message 'AgentSandboxesRetainedNotice' $partial
    } 'partial retained removal notice still in sight after the focus went back to B'
    Assert-Calls 0 $partialTrace
    Write-Host 'PASS: retained B reported verified 512 KB removed, 4.00 KB remaining, and stayed Partially removed.'
    Write-Host "PASS: retained storage finished with the exact fake dispatch and no other runtime trace: $partialTrace"
    Assert-RetainedBatchJourney $partialTrace
}

function Get-AgentOperationCount {
    $status = (Wait-ForUi { By-Id 'PageTitle' } 'PageTitle for the agent operation count').Current.ItemStatus
    if ($status -notmatch 'Trace=([^;]*)') {
        throw "Agent operation status has no trace: $status"
    }
    @($Matches[1].Split(',') | Where-Object {
        $_.StartsWith('agent:sandbox:', [StringComparison]::Ordinal)
    }).Count
}

# How much of its text a viewer hides, in device-independent pixels. UI Automation gives the part in view as a percentage.
function Get-ScrollOverflow($Viewer, $Pattern) {
    $size = [double] $Pattern.Current.VerticalViewSize
    if ($size -le 0) { return [double]::PositiveInfinity }
    $Viewer.Current.BoundingRectangle.Height * (100 / $size - 1) / (Get-NativeScale).Rasterization
}

# The viewer that hides some of the text. WinUI rounds the height of a text up to a whole pixel, so a text that is a fraction of
# a pixel too long makes its viewer scroll by one pixel, which hides nothing that a person could read. ConsentReadGate allows
# that one pixel (EndTolerance), and so does this. The slack is only for the arithmetic: two pixels are a text to scroll.
function Get-ConsentScroll {
    foreach ($id in 'ConsentContentScroll', 'ContentScrollViewer') {
        $viewer = By-Id $id
        $pattern = $null
        if ($viewer -and $viewer.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern) -and
            $pattern.Current.VerticallyScrollable -and
            (Get-ScrollOverflow $viewer $pattern) -gt 1.05) {
            return [pscustomobject]@{ Bounds = $viewer.Current.BoundingRectangle; Pattern = $pattern }
        }
    }
}

# Scrolls the approval the way a person does. UI Automation focuses an element before it scrolls it, so its scroll
# pattern can't show whether focus stays on Cancel.
function Scroll-ConsentTextWithWheel([string] $Label) {
    $scroll = Get-ConsentScroll
    if (-not $scroll) { return }
    $x = [int] ($scroll.Bounds.Left + $scroll.Bounds.Width / 2)
    $y = [int] ($scroll.Bounds.Top + $scroll.Bounds.Height / 2)
    # A dialog that keeps its primary action off until the text was read needs the very end in view, so go on to the end.
    for ($notch = 0; $notch -lt 60 -and $scroll.Pattern.Current.VerticalScrollPercent -lt 99.9; $notch++) {
        Invoke-PointerWheel $x $y -1
    }
    if ($scroll.Pattern.Current.VerticalScrollPercent -lt 99) {
        throw "$Label did not reach its end with the mouse wheel."
    }
    Write-Host "PASS: $Label scrolled to its end with the mouse wheel."
}

# Reads the approval with the keyboard and leaves focus on its text. The caller's Enter must still cancel.
function Read-ConsentTextWithKeyboard([string] $Label) {
    for ($tab = 0; $tab -lt 4; $tab++) {
        Send-Chord ([uint16[]] @()) ([uint16] 0x09)
        Start-Sleep -Milliseconds 150
        $text = By-Id 'ConsentContentScroll'
        if ($text -and $text.Current.HasKeyboardFocus) { break }
    }
    Assert-FocusedId 'ConsentContentScroll' "$Label text after Tab"
    foreach ($end in @(@{ Key = 0x24; Name = 'Home'; Percent = 0 }, @{ Key = 0x23; Name = 'End'; Percent = 100 })) {
        Send-Chord ([uint16[]] @()) ([uint16] $end.Key)
        if (Get-ConsentScroll) {
            $null = Wait-ForUi {
                $scroll = Get-ConsentScroll
                if ($scroll -and [Math]::Abs($scroll.Pattern.Current.VerticalScrollPercent - $end.Percent) -lt 1) { $scroll }
            } "$Label text to follow the $($end.Name) key"
        }
    }
    Assert-FocusedId 'ConsentContentScroll' "$Label text after reading it with the keyboard"
    Write-Host "PASS: $Label was read to its end with the keyboard."
}

# What UI Automation shows of every primary button and of the dialog, so that a missing description says where it went
# missing. In NativeSmoke the app writes ConsentDescribed=<count> to the ItemStatus of each button that it described, so
# an empty ItemStatus means that the app never wrote to that button, and a count with an empty description means that
# UI Automation does not show what the app wrote.
function Get-ConsentPrimaryFacts([string] $Title) {
    try {
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'PrimaryButton')
        $buttons = @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition) | ForEach-Object {
            $current = $_.Current
            "PrimaryButton[Name='$($current.Name)'; HelpText='$($current.HelpText)'; ItemStatus='$($current.ItemStatus)'; IsOffscreen=$($current.IsOffscreen)]"
        })
        $dialog = By-Name $Title
        $dialogFacts = if ($dialog) { "Dialog[HelpText='$($dialog.Current.HelpText)']" } else { 'Dialog[not found]' }
        "$($buttons.Count) PrimaryButton element(s): $($buttons -join ' ') $dialogFacts"
    }
    catch {
        "unavailable ($($_.Exception.Message))"
    }
}

# What decides the read-to-end gate, for the log of a pass and of a failure. App is what the gate itself saw in one layout pass
# when it last looked (NativeSmoke only). The rest is what UI Automation shows now.
function Get-ConsentReadFacts {
    try {
        $facts = [System.Collections.Generic.List[string]]::new()
        foreach ($id in 'ConsentContentScroll', 'ContentScrollViewer') {
            $viewer = By-Id $id
            $pattern = $null
            if (-not $viewer) { $facts.Add("$id=<missing>"); continue }
            if ($id -ceq 'ConsentContentScroll') { $facts.Add("App=[$($viewer.Current.ItemStatus)]") }
            if (-not $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) {
                $facts.Add("$id=<no scroll pattern>")
                continue
            }
            $facts.Add("$id=[Bounds=$($viewer.Current.BoundingRectangle); Scrollable=$($pattern.Current.VerticallyScrollable); ViewSize=$($pattern.Current.VerticalViewSize); Percent=$($pattern.Current.VerticalScrollPercent)]")
        }
        $explanation = By-Id 'ConsentExplanation'
        $facts.Add("ConsentExplanation=[$(if ($explanation) { $explanation.Current.BoundingRectangle } else { '<missing>' })]")
        $button = By-Id 'PrimaryButton'
        $facts.Add("PrimaryEnabled=$(if ($button) { $button.Current.IsEnabled } else { '<missing>' })")
        $facts.Add("Hint=$([bool] (By-Id 'ConsentReadToEnd'))")
        $facts -join '; '
    }
    catch {
        "unavailable ($($_.Exception.Message))"
    }
}

# A Create dialog that lists hosts keeps its primary button off until the end of its text was in view. The hint above the list
# says why. When the text fits there is nothing to read, so the button is on at once and there is no hint. A dialog that is
# known to be longer than the window (at the smallest window) must be gated: -RequireGated does not accept the branch that fits.
function Wait-ConsentReadGate([string] $Label, [string] $Primary, [switch] $RequireGated) {
    $hint = (Get-ResourceValue 'ConsentReadToEndHint') -f $Primary
    $state = try {
        Wait-ForUi {
            $button = By-Id 'PrimaryButton'
            if (-not $button) { return }
            $shown = By-Id 'ConsentReadToEnd'
            if (Get-ConsentScroll) {
                if (-not $button.Current.IsEnabled -and $shown -and $shown.Current.Name -ceq $hint) { return 'gated' }
            }
            elseif ($button.Current.IsEnabled -and -not $shown) { return 'fits' }
        } "$Label read-to-end state"
    }
    catch {
        [Console]::Error.WriteLine("ConsentReadGateFailed; Title=$Label; $(Get-ConsentReadFacts)")
        throw
    }
    Write-Host "MEASURED: $Label read-to-end state=$state; $(Get-ConsentReadFacts)"
    if ($RequireGated -and $state -cne 'gated') {
        throw "$Label fit without scrolling at the smallest window, so its read-to-end gate was never shown. The gated branch is required there."
    }
    $state
}

# One wheel notch that does not reach the end of the text changes nothing: the primary action stays off and the hint stays.
function Assert-ConsentGateHoldsAfterOneNotch([string] $Label, [string] $Primary) {
    $scroll = Get-ConsentScroll
    if (-not $scroll) { return }
    $x = [int] ($scroll.Bounds.Left + $scroll.Bounds.Width / 2)
    $y = [int] ($scroll.Bounds.Top + $scroll.Bounds.Height / 2)
    Invoke-PointerWheel $x $y -1
    Start-Sleep -Milliseconds 400
    $percent = $scroll.Pattern.Current.VerticalScrollPercent
    if ($percent -ge 99) {
        Write-Host "NOTE: $Label reached its end with one wheel notch ($percent percent), so the middle of the text cannot be checked."
        return
    }
    $button = Wait-ForUi { By-Id 'PrimaryButton' } "$Label primary action after one wheel notch"
    $hint = By-Id 'ConsentReadToEnd'
    $expectedHint = (Get-ResourceValue 'ConsentReadToEndHint') -f $Primary
    if ($button.Current.IsEnabled -or -not $hint -or $hint.Current.Name -cne $expectedHint) {
        $hintName = if ($hint) { $hint.Current.Name } else { '<missing>' }
        [Console]::Error.WriteLine(
            "ConsentGateMiddleFailed; Title=$Label; Percent=$percent; PrimaryEnabled=$($button.Current.IsEnabled); Hint=$hintName")
        throw "$Label turned its primary action on or lost its hint before the end of the text was in view."
    }
    Write-Host "PASS: $Label kept its primary action off and its hint after one wheel notch ($percent percent of the text)."
}

function Assert-ConsentReadGateOpen([string] $Label, [string] $State, [string] $Primary) {
    $done = (Get-ResourceValue 'ConsentReadToEndDone') -f $Primary
    $null = Wait-ForUi {
        $button = By-Id 'PrimaryButton'
        if (-not $button -or -not $button.Current.IsEnabled) { return }
        $shown = By-Id 'ConsentReadToEnd'
        if ($State -ceq 'gated') {
            if ($shown -and $shown.Current.Name -ceq $done) { return $true }
        }
        elseif (-not $shown) { return $true }
    } "$Label primary action to turn on after the text was read to its end"
    if ($State -ceq 'gated') { Assert-ConsentTextEndInView $Label }
}

# The primary action turns on only when the end of the text was in view, so the last paragraph is in view when it does.
function Assert-ConsentTextEndInView([string] $Label) {
    $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } "$Label explanation"
    $chain = Get-ViewportChain $explanation { By-Id 'ConsentExplanation' } "$Label explanation"
    $bounds = $chain.Element.Current.BoundingRectangle
    if ($chain.Element.Current.IsOffscreen -or $bounds.Bottom -gt $chain.Rect.Bottom + 1) {
        [Console]::Error.WriteLine("ConsentEndNotInView; Title=$Label; Bounds=$bounds; Viewport=$($chain.Rect)")
        throw "$Label turned its primary action on before its last text was in view."
    }
}

# At the smallest window everything that a person has to read or press is inside the dialog: the hint, the heading and every
# host of the list, the note when there is one, and both buttons. A theme name measures the background of the dialog too.
function Assert-ConsentDialogContained([string] $Label, [string] $Theme = '') {
    $ids = [System.Collections.Generic.List[string]]::new()
    foreach ($id in 'ConsentReadToEnd', 'ConsentHostsHeading') {
        if (By-Id $id) { $ids.Add($id) }
    }
    for ($index = 0; (By-Id "ConsentHost$index"); $index++) { $ids.Add("ConsentHost$index") }
    if (By-Id 'ConsentHostsNote') { $ids.Add('ConsentHostsNote') }
    $geometry = @{ Ids = $ids.ToArray(); Buttons = @('PrimaryButton', 'CloseButton'); CheckTheme = [bool] $Theme }
    Assert-DialogGeometry $Label $(if ($Theme) { $Theme } else { 'default' }) @geometry
}

# The requested hosts come first, each with words (and an icon that has no name of its own), in the order of the request.
function Assert-ConsentHostList([string] $Label, [object[]] $Hosts) {
    $heading = Wait-ForUi { By-Id 'ConsentHostsHeading' } "$Label destinations heading"
    if ($heading.Current.Name -cne (Get-ResourceValue 'AgentSandboxHostsHeading')) {
        throw "$Label destinations heading was '$($heading.Current.Name)'."
    }
    $notAllowed = $false
    if ($Hosts.Count -eq 0) {
        $none = Wait-ForUi { By-Id 'ConsentHostsNone' } "$Label no-network text"
        if ($none.Current.Name -cne (Get-ResourceValue 'AgentSandboxHostsNone')) {
            throw "$Label no-network text was '$($none.Current.Name)'."
        }
    }
    for ($index = 0; $index -lt $Hosts.Count; $index++) {
        $mark = Get-ResourceValue $(if ($Hosts[$index].Allowed) { 'AgentSandboxHostAllowed' } else { 'AgentSandboxHostNotAllowed' })
        if (-not $Hosts[$index].Allowed) { $notAllowed = $true }
        $expectedName = (Get-ResourceValue 'AgentSandboxHostRowName') -f $Hosts[$index].Host, $mark
        $row = Wait-ForUi { By-Id "ConsentHost$index" } "$Label destination $index"
        if ($row.Current.Name -cne $expectedName) {
            [Console]::Error.WriteLine(
                "AgentOperationConsentHostsFailed; Title=$Label; Row=$index; Expected=$expectedName; Actual=$($row.Current.Name)")
            throw "$Label destination $index did not read '$expectedName'."
        }
    }
    if (By-Id "ConsentHost$($Hosts.Count)") { throw "$Label listed more destinations than were requested." }
    $note = By-Id 'ConsentHostsNote'
    if ($notAllowed) {
        if (-not $note -or $note.Current.Name -cne (Get-ResourceValue 'AgentSandboxHostsNotAllowedNote')) {
            throw "$Label did not say that the sandbox starts without the hosts that are not allowed."
        }
    }
    elseif ($note) { throw "$Label said that hosts are not allowed although every requested host is allowed." }
    if (By-Id 'ConsentFieldLabel9') { throw "$Label showed more fields than the destinations layout has." }
}

# Hosts is $null for the layout that ships while destinations are off, an empty array for a request without hosts, and one entry
# per requested host otherwise.
# RequireGated says that the text must be longer than the window (the smallest window), ReadGatedWithKeyboard reads a gated text
# with Tab and End instead of the wheel and leaves the focus on the text, so that the caller's Enter shows that Cancel is the
# default. A theme name has the dialog measured in that theme.
function Assert-AgentOperationDialog(
    [string] $Title, [string] $Id, [string] $ContainerId, [string] $Primary,
    [string] $Command = '', [switch] $ReadWithKeyboard, [string] $Consequence = '', [object[]] $Hosts = $null,
    [switch] $RequireGated, [switch] $ReadGatedWithKeyboard, [string] $Theme = '') {
    $null = Wait-ForUi { Visible-Name $Title } "$Title consent"
    Assert-ConsentFocusedId 'CloseButton' "$Title Close button before scrolling consent"
    $listsHosts = $null -ne $Hosts
    $gate = if ($listsHosts -and $Hosts.Count -gt 0) { Wait-ConsentReadGate $Title $Primary -RequireGated:$RequireGated } else { '' }
    if ($gate -ceq 'gated') { Assert-ConsentGateHoldsAfterOneNotch "$Title consent" $Primary }
    $keyboardRead = $gate -ceq 'gated' -and $ReadGatedWithKeyboard
    if ($keyboardRead) {
        Read-ConsentTextWithKeyboard "$Title consent"
    }
    else {
        Scroll-ConsentTextWithWheel "$Title consent"
        Assert-ConsentFocusedId 'CloseButton' "$Title Close button after scrolling consent"
    }
    if ($gate) { Assert-ConsentReadGateOpen $Title $gate $Primary }
    if ($listsHosts) { Assert-ConsentHostList $Title $Hosts }
    $resources = (Get-ResourceValue 'AgentSandboxValueResources') -f `
        '2', (Get-ResourceValue 'ConsentFieldCpus'), ((Get-ResourceValue 'ConsentValueMemory') -f '1024')
    $allowedHost = (Get-ResourceValue 'AgentSandboxValueAllowedHost') -f 'api.github.com'
    $timeouts = (Get-ResourceValue 'AgentSandboxValueTimeouts') -f `
        ((Get-ResourceValue 'ConsentValueSeconds') -f '600'), ((Get-ResourceValue 'ConsentValueSeconds') -f '30')
    $output = (Get-ResourceValue 'AgentSandboxValueOutput') -f `
        ((Get-ResourceValue 'AgentSandboxValueBytes') -f '1024'), '2 KB'
    $expected = @(
        'A local agent over MCP',
        $Id,
        $ContainerId,
        'ubuntu:24.04',
        $resources
    )
    # Only a new sandbox has no container yet, and only its review names the Linux privileges. The fake runtime is WSLc 3.0.4,
    # which can't remove them.
    if ($ContainerId -ceq (Get-ResourceValue 'AgentSandboxContainerNotCreated')) {
        $expected += Get-ResourceValue 'SandboxValuePrivilegesKept'
    }
    # The destinations layout lists the hosts first and has no field for them.
    if (-not $listsHosts) { $expected += $allowedHost }
    $expected += @(
        $timeouts,
        $output,
        (Get-ResourceValue 'AgentSandboxTokenBudgetDisabled')
    )
    if ($Command) { $expected += $Command }
    for ($index = 0; $index -lt $expected.Count; $index++) {
        $value = Wait-ForUi { By-Id "ConsentFieldValue$index" } "$Title field $index"
        if ($value.Current.Name -cne $expected[$index]) {
            [Console]::Error.WriteLine(
                "AgentOperationConsentContentFailed; Title=$Title; Field=$index; Expected=$($expected[$index]); Actual=$($value.Current.Name)")
            throw "$Title field $index did not show the exact synthetic sandbox request."
        }
    }
    $primaryButton = Wait-ForUi { By-Id 'PrimaryButton' } "$Title primary action"
    if ($primaryButton.Current.Name -cne $Primary) {
        throw "$Title primary action was '$($primaryButton.Current.Name)', not '$Primary'."
    }
    # An action with a tag states it in one line above the fields and carries it in the description of its primary action.
    # The dialog describes its primary button when it opens and after every layout pass, so a missing description at this
    # point is a fault, and the message says what UI Automation shows.
    $actionTag = By-Id 'ConsentConsequence'
    if ($Consequence) {
        if (-not $actionTag -or $actionTag.Current.Name -cne $Consequence) {
            throw "$Title did not show its action tag as a line above the fields (ConsentConsequence)."
        }
        if ([string] $primaryButton.Current.HelpText -cne $Consequence) {
            throw "$Title found its primary action '$($primaryButton.Current.Name)' with the description '$($primaryButton.Current.HelpText)' instead of the action tag '$Consequence'. UI Automation shows: $(Get-ConsentPrimaryFacts $Title)"
        }
    }
    else {
        if ($actionTag) {
            throw "$Title showed an action tag that this request does not have."
        }
        if ([string] $primaryButton.Current.HelpText) {
            throw "$Title described its primary action although this request has no action tag: '$($primaryButton.Current.HelpText)'."
        }
    }
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } "$Title default Close button"
    if ([string] $closeButton.Current.HelpText) {
        throw "$Title described Cancel as '$($closeButton.Current.HelpText)'. The action tag belongs only to the primary action."
    }
    # After a read with the keyboard the focus is on the text. The caller's Enter then shows that Cancel is the default.
    if (-not $keyboardRead) { Assert-ConsentFocusedId 'CloseButton' "$Title Close button to receive default focus" }
    if (-not $closeButton.Current.IsEnabled) {
        throw "$Title Cancel is not enabled."
    }
    Write-Host "PASS: $Title showed the exact synthetic sandbox summary and focused the Cancel default."
    # UI Automation focuses what it scrolls, so the dialog that was read with the keyboard is not measured: its Enter has to show
    # that Cancel is the default. A dialog is measured when a theme is named, which the journey does for the same request in
    # Light and in Dark.
    if ($gate -ceq 'gated' -and $Theme) { Assert-ConsentDialogContained $Title $Theme }
    if ($ReadWithKeyboard) { Read-ConsentTextWithKeyboard "$Title consent" }
}

# The Create dialog that ships while the switch is off lists no destinations: the hosts are one field, the primary action is on
# at once, and the explanation says that the container has networking disabled. It is the dialog that people have, so it is
# checked in the real UI beside the destinations layout.
function Assert-LegacyCreateDialogLayout([string] $Title) {
    foreach ($id in 'ConsentHostsHeading', 'ConsentHostsNote', 'ConsentHostsNone', 'ConsentHost0', 'ConsentReadToEnd') {
        if (By-Id $id) { throw "$Title showed '$id', which belongs to the destinations layout, in the layout that ships." }
    }
    $capability = Get-ResourceValue 'AgentSandboxesCapability'
    $note = ((Get-ResourceValue 'AgentSandboxAuthorizeCreateNote') -f $capability) + ' ' +
        (Get-ResourceValue 'AgentSandboxAuthorizeCreateNetworkNote')
    $expected = (Get-ResourceValue 'AgentSandboxAuthorizeExplanation') -f $note
    $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } "$Title explanation"
    if ($explanation.Current.Name -cne $expected) {
        [Console]::Error.WriteLine(
            "AgentOperationConsentLegacyExplanationFailed; Title=$Title; Expected=$expected; Actual=$($explanation.Current.Name)")
        throw "$Title explanation was not the text that ships, which says that the container has networking disabled."
    }
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } "$Title primary action"
    if (-not $primary.Current.IsEnabled) { throw "$Title primary action was off in the layout that ships, which has no text to read to the end." }
    Write-Host "PASS: $Title kept the layout that ships: its hosts in one field, no list of destinations, the primary action on at once, and the text that says that networking is disabled."
}

function Assert-AgentOperationConsentJourney {
    param([switch] $SmallestWindow)
    Initialize-KeyboardInput
    Initialize-PointerInput
    $createId = '95a95a95-0000-0000-0000-000000000001'
    $existingId = '95a95a95-0000-0000-0000-000000000002'
    $containerId = [string]::new([char] 'd', 64)
    $argv = '["/usr/bin/printf","%s","native-smoke-execute"]'
    # The scenario asks for the three dialogs that ship while the switch is off first (a Create with its hosts in one field,
    # Execute and Destroy), then, with destinations available, a mixed request, the same mixed request again in Light and in Dark
    # (this journey chooses each theme before it is asked), a request for a host that is not allowed, a request without hosts,
    # and last the allowed request that this journey accepts. The destinations Create dialogs list their hosts first. With
    # -SmallestWindow the mixed request is longer than the window, so its primary action has to start off. -HumanTrialBusy
    # answers the same requests in a window of the normal size, where the text can fit.
    $allowedRequest = @(@{ Host = 'api.github.com'; Allowed = $true })
    $notAllowedRequest = @(@{ Host = 'internal.example.com'; Allowed = $false })
    $mixedRequest = @($allowedRequest[0], $notAllowedRequest[0])
    $createTitle = Get-ResourceValue 'AgentSandboxAuthorizeCreateTitle'
    Assert-AgentOperationDialog `
        $createTitle $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary')
    Assert-LegacyCreateDialogLayout $createTitle
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        (Get-ResourceValue 'AgentSandboxAuthorizeExecuteTitle') $existingId $containerId `
        (Get-ResourceValue 'AgentSandboxAuthorizeExecutePrimary') $argv -ReadWithKeyboard
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        (Get-ResourceValue 'AgentSandboxAuthorizeDestroyTitle') $existingId $containerId `
        (Get-ResourceValue 'AgentSandboxAuthorizeDestroyPrimary') `
        -Consequence (Get-ResourceValue 'AgentSandboxDestroyTag')
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    # The first mixed request is read with the keyboard (Tab to the text, then End): that turns the primary action on, and the
    # Enter that follows cancels because Cancel is the default.
    Assert-AgentOperationDialog `
        $createTitle $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary') -Hosts $mixedRequest -RequireGated:$SmallestWindow -ReadGatedWithKeyboard
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Assert-AgentOperationDialog `
            $createTitle $createId 'not created' `
            (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary') -Hosts $mixedRequest -RequireGated:$SmallestWindow -Theme $theme
        # The measurement scrolls the text, and UI Automation focuses what it scrolls, so Cancel is pressed here. Its default
        # focus was asserted before the measurement.
        Invoke-Button 'CloseButton'
    }

    Assert-AgentOperationDialog `
        $createTitle $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary') -Hosts $notAllowedRequest
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        $createTitle $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary') -Hosts @()
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        $createTitle $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary') -Hosts $allowedRequest
    if ((Get-AgentOperationCount) -ne 0) {
        throw 'A canceled synthetic agent operation was recorded.'
    }
    Save-DetailsScreenshot 'agent-operation-consent'
    (Wait-ForUi { By-Id 'PrimaryButton' } 'accepted Create primary action').
        GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'PrimaryButton') } 'accepted Create consent to close'
    $count = Wait-ForUi {
        $candidate = Get-AgentOperationCount
        if ($candidate -eq 1) { $candidate }
    } 'exactly one recorded agent operation'
    if ($count -ne 1) { throw "Expected one recorded agent operation, observed $count." }
    $status = (Wait-ForUi { By-Id 'PageTitle' } 'PageTitle after accepted Create').Current.ItemStatus
    if ($status -notmatch 'Trace=([^;]*)') { throw "Agent operation status has no trace: $status" }
    $operations = @($Matches[1].Split(',') | Where-Object { $_.StartsWith('agent:sandbox:', [StringComparison]::Ordinal) })
    if ($operations.Count -ne 1 -or $operations[0] -cne 'agent:sandbox:create') {
        throw "Expected only one fake Create operation, observed: $($operations -join ',')"
    }
    Write-Host 'PASS: canceled Create, Execute, and Destroy recorded zero operations; accepted Create recorded exactly one fake operation.'
}

function Assert-AgentSandboxKillJourney {
    Initialize-KeyboardInput
    $successId = 'AgentSandboxKill_12345678000000000000000000000001'
    $failureId = 'AgentSandboxKill_12345678000000000000000000000002'
    $successTrace = "$startupTrace,agent:sandbox:stop:12345678-0000-0000-0000-000000000001"
    $failureTrace = "$successTrace,agent:sandbox:stop-fail:12345678-0000-0000-0000-000000000002"

    $selectPage = {
        param([string] $Theme)
        Set-DialogAppearance $Theme
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            $page = By-Id 'AgentSandboxesPageReady'
            $list = By-Id 'AgentSandboxesList'
            if ($page -and $list -and -not $page.Current.IsOffscreen) { $list }
        } "$Theme Agent Sandbox kill fixture"
    }

    & $selectPage 'Light'
    $success = Wait-ForUiOptional { By-Id $successId } 5000
    $failure = Wait-ForUiOptional { By-Id $failureId } 5000
    if (-not $success -or -not $failure -or -not $success.Current.IsKeyboardFocusable -or
        -not $failure.Current.IsEnabled -or -not $failure.Current.IsKeyboardFocusable) {
        [Console]::Error.WriteLine(
            "AgentSandboxKillStateFailed; Step=Initial; SuccessPresent=$([bool]$success); FailurePresent=$([bool]$failure)")
        throw 'The kill fixture did not expose both exact, keyboard-focusable Kill Switch rows.'
    }
    # Each row states what Kill Switch does in one visible line and carries the same line in the button's description.
    $expectedTag = Get-ResourceValue 'AgentSandboxKillTag'
    $expectedHelp = (Get-ResourceValue 'AgentSandboxKillHelp') -f $expectedTag
    foreach ($row in @(
            @{ Button = $success; Tag = 'AgentSandboxKillTag_12345678000000000000000000000001' },
            @{ Button = $failure; Tag = 'AgentSandboxKillTag_12345678000000000000000000000002' })) {
        $tagElement = Wait-ForUiOptional { By-Id $row.Tag } 5000
        if (-not $tagElement -or (Read-ElementText $tagElement) -cne $expectedTag -or
            $row.Button.Current.HelpText -cne $expectedHelp) {
            [Console]::Error.WriteLine("AgentSandboxKillTagFailed; Step=Initial; TagPresent=$([bool]$tagElement)")
            throw 'A Kill Switch row did not show its tag as visible text and in the button description.'
        }
    }
    Show-Element $success
    Assert-FocusedId $successId 'Light Kill Switch focus before cancel'
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $canceled = Wait-ForUi {
        if ((By-Id $successId) -and (By-Id $failureId)) { $true }
    } 'both Kill Switch rows after cancel'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Agent Sandbox Kill Switch canceled without dispatch and kept both rows; $startupTrace"

    & $selectPage 'Dark'
    $success = Wait-ForUi { By-Id $successId } 'successful Agent Sandbox Kill Switch'
    Show-Element $success
    Assert-FocusedId $successId 'Dark Kill Switch focus before confirmation'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $remaining = Wait-ForUiOptional {
        $survivor = By-Id $failureId
        if ($survivor -and -not (By-Id $successId)) { $survivor }
    } 5000
    if (-not $remaining) {
        [Console]::Error.WriteLine(
            "AgentSandboxKillStateFailed; Step=Confirmed; SuccessPresent=$([bool](By-Id $successId)); FailurePresent=$([bool](By-Id $failureId))")
        throw 'Confirming the exact stop did not remove only the successful sandbox card.'
    }
    $stopConfirmed = Get-ResourceValue 'AgentSandboxesStopConfirmed'
    $action = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $stopConfirmed) { $element }
    } 5000
    if (-not $action) {
        [Console]::Error.WriteLine("AgentSandboxKillStatusFailed; Step=Confirmed; Expected=StopConfirmed")
        throw 'The confirmed stop did not say that the sandbox stopped.'
    }
    Assert-Calls 0 $successTrace
    Save-DetailsScreenshot 'agent-sandbox-kill-stopped-dark'
    Write-Host "PASS: Agent Sandbox Kill Switch confirmed one exact stop-only dispatch, removed its card, and dispatched no Destroy; $successTrace"

    Show-Element $remaining
    Assert-FocusedId $failureId 'Dark failing Kill Switch focus'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $expectedFailure = Get-ResourceValue 'AgentSandboxesStopFailed'
    $failedAction = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $expectedFailure) { $element }
    } 5000
    $detailExpander = Wait-ForUiOptional { By-Id 'AgentSandboxesActionErrorDetail' } 5000
    if ($detailExpander) {
        $detailExpander.GetCurrentPattern(
            [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    }
    $detail = Wait-ForUiOptional { By-Id 'AgentSandboxesLastActionDetail' } 5000
    $expectedDetail = (Get-ResourceValue 'AgentSandboxesStopFailedDetail') -f `
        ([InvalidOperationException]::new().HResult)
    $stillPresent = Wait-ForUiOptional { By-Id $failureId } 5000
    if (-not $failedAction -or -not $detailExpander -or -not $detail -or
        $detail.Current.Name -cne $expectedDetail -or
        $failedAction.Current.ItemStatus -cne 'Error' -or -not $stillPresent) {
        $detailMatch = [bool]($detail -and $detail.Current.Name -ceq $expectedDetail)
        [Console]::Error.WriteLine(
            "AgentSandboxKillStatusFailed; Step=Failure; ActionPresent=$([bool]$failedAction); Severity=$(if ($failedAction) { $failedAction.Current.ItemStatus } else { 'missing' }); DetailPresent=$([bool]$detail); DetailMatch=$detailMatch; CardPresent=$([bool]$stillPresent)")
        throw 'The synthetic stop failure did not show a human Error InfoBar with expandable raw detail while retaining its card.'
    }
    Assert-Calls 0 $failureTrace
    Save-DetailsScreenshot 'agent-sandbox-kill-failed-dark'
    Write-Host "PASS: Agent Sandbox Kill Switch failure used the Error InfoBar detail, retained its card, and dispatched no Destroy; $failureTrace"
}

# Reads the connection card's three configuration actions without invoking them. While MCP is off they are off and say why.
# While it is on they are on and state how long the configuration works.
function Assert-AgentConnectionActions([bool] $Serving) {
    $note = Get-ResourceValue $(if ($Serving) { 'McpCopyNoteOn' } else { 'McpCopyNoteOff' })
    $noteElement = Wait-ForUi { By-Id 'AgentMcpCopyNote' } 'the connection note'
    if ((Read-ElementText $noteElement) -cne $note) {
        [Console]::Error.WriteLine("AgentConnectionActionsFailed; Serving=$Serving; Step=Note")
        throw 'The connection card did not state the validity of the configuration, or why the actions are off.'
    }
    foreach ($id in 'AgentMcpCopyJson', 'AgentMcpCopyRaw', 'AgentMcpCopyFor') {
        $action = Wait-ForUi { By-Id $id } "the $id action"
        if ($action.Current.IsEnabled -ne $Serving -or
            -not ([string] $action.Current.HelpText).EndsWith($note, [StringComparison]::Ordinal)) {
            [Console]::Error.WriteLine("AgentConnectionActionsFailed; Serving=$Serving; Step=Action; Id=$id")
            throw 'A configuration action was not in the expected state, or its description lacked the note.'
        }
    }
    $access = Get-ResourceValue 'McpCopyAccessNote'
    $accessElement = Wait-ForUi { By-Id 'AgentMcpAccessNote' } 'the connection access note'
    if ((Read-ElementText $accessElement) -cne $access) {
        [Console]::Error.WriteLine("AgentConnectionActionsFailed; Serving=$Serving; Step=Access")
        throw 'The connection card did not say what a program with the configuration can do.'
    }
}

# Turning MCP on says that earlier configurations no longer work. The notice on the connection card is the one voice for that
# sentence: its bar says it when it opens, and the result line says only that the preference was saved. Nothing is copied in
# these journeys, so the sentence is the one for a configuration from an earlier launch.
function Assert-EarlierConfigurationsNotice([bool] $Visible) {
    $launch = Get-ResourceValue 'McpEarlierConfigurationsLaunch'
    if (-not $Visible) {
        # A closed notice has no size, and neither has an element that is scrolled out of view. So this relies on the page having just
        # been opened: it stands at its top, where an open notice is in view.
        $closed = Wait-ForUiOptional {
            $element = By-Id 'AgentMcpEarlierConfigurations'
            if (-not $element) { return $true }
            $bounds = $element.Current.BoundingRectangle
            if ($bounds.Width -le 0 -or $bounds.Height -le 0) { $true }
        } 5000
        if (-not $closed) {
            [Console]::Error.WriteLine('AgentEarlierConfigurationsFailed; Step=NoticeClosed')
            throw 'The notice about earlier configurations stayed after MCP was turned off.'
        }
        return
    }
    if (-not (Wait-ForUiOptional { By-Id 'AgentMcpEarlierConfigurations' } 5000)) {
        [Console]::Error.WriteLine('AgentEarlierConfigurationsFailed; Step=NoticeShown')
        throw 'Turning MCP on did not show the notice that earlier configurations no longer work.'
    }
    $notice = Wait-InViewport { By-Id 'AgentMcpEarlierConfigurations' } 'the notice about earlier configurations' -PreserveFocus
    $expectedName = (Get-ResourceValue 'McpEarlierConfigurationsName') -f (Get-ResourceValue 'McpEarlierConfigurationsTitle'), $launch
    if ($notice.Current.Name -cne $expectedName) {
        [Console]::Error.WriteLine("AgentEarlierConfigurationsFailed; Step=NoticeName; Name=$($notice.Current.Name)")
        throw 'The notice did not give its title and its message as its accessible name.'
    }
    $saved = Get-ResourceValue 'AgentSandboxesPreferenceSaved'
    $line = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $saved) { $element }
    } 5000
    if (-not $line) {
        $actual = By-Id 'AgentSandboxesLastAction'
        [Console]::Error.WriteLine("AgentEarlierConfigurationsFailed; Step=ResultLine; RepeatsNotice=$([bool] ($actual -and $actual.Current.Name.Contains($launch)))")
        throw 'Turning MCP on did not say in the result line that the preference was saved, and nothing else. The notice is the one voice for the earlier configurations.'
    }
}

# The status beside the "Agent connection" heading wraps below the heading when they don't fit side by side, so its whole text is
# drawn at every text size. The NativeSmoke build publishes how that text was laid out (NativeSmokeTextLayoutProbe), and the
# check requires it not to be trimmed. The page stands where the last step left it: after MCP turned on it was scrolled to the
# client configuration, and UI Automation gives an element that is scrolled out of view an empty rectangle, which reads as a
# width of -Infinity. So the status is scrolled into view first, as a person would, and the focus stays where it is.
function Assert-AgentMcpBadgeWhole([string] $ExpectedText, [string] $Label) {
    $find = {
        $element = By-Id 'AgentMcpBadge'
        if ($element -and $element.Current.Name -ceq $ExpectedText -and
            ([string] $element.Current.ItemStatus).StartsWith('NativeSmokeTextLayout;', [StringComparison]::Ordinal)) { $element }
    }
    $null = Wait-ForUi $find "$Label with its text layout"
    $badge = Wait-InViewport $find "$Label in view" -PreserveFocus
    Assert-NativeSmokeTextElementFits $badge $Label
}

function Assert-AgentSandboxMcpEnableJourney {
    $enableTrace = "$startupTrace,agent:mcp:enable"
    $disabledTrace = "$enableTrace,agent:mcp:disable"
    $expectedEndpointText = (@'
{
  "command": "{COMMAND}",
  "args": [
    "--pipe",
    "podwin-nativesmoke-synthetic-pipe",
    "--app-executable",
    "NativeSmoke:\\Synthetic\\PodWin.exe"
  ]
}
'@).Replace('{COMMAND}', (Get-ExpectedAgentCommandJson)).Replace("`r`n", "`n")
    $expectedEndpointName = Get-ResourceValue `
        'AgentSandboxesClientConfiguration.AutomationProperties.Name'
    $expectedOff = Get-ResourceValue 'AgentSandboxesMcpBadgeOff'
    $expectedOn = Get-ResourceValue 'AgentSandboxesMcpBadgeOn'
    $scope = Get-ResourceValue 'AgentSandboxValueThisLaunch'
    $notAuthorized = Get-ResourceValue 'AgentSandboxesListenerNotAuthorized'

    $selectDisabledPage = {
        param([string] $Theme)
        $currentTitle = Wait-ForUi { By-Id 'PageTitle' } "title before selecting $Theme Agent MCP"
        if ($currentTitle.Current.ItemStatus -notlike "*;Theme=$Theme;*") {
            Set-DialogAppearance $Theme
        }
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $enable = Wait-ForUi {
            $element = By-Id 'AgentMcpEnable'
            if ($element -and $element.Current.IsEnabled -and -not $element.Current.IsOffscreen) { $element }
        } "$Theme Agent MCP enable action"
        $badge = Wait-ForUi { By-Id 'AgentMcpBadge' } "$Theme Agent MCP disabled badge"
        if ($badge.Current.Name -cne $expectedOff) {
            [Console]::Error.WriteLine(
                "AgentSandboxMcpStateFailed; Theme=$Theme; Expected=$expectedOff; State=Other")
            throw 'The per-launch MCP listener did not start Disabled.'
        }
        Assert-AgentMcpBadgeWhole $expectedOff "$Theme Agent MCP off badge"
        $endpoint = By-Id 'AgentMcpEndpoint'
        if ($endpoint -and -not $endpoint.Current.IsOffscreen) {
            [Console]::Error.WriteLine(
                "AgentSandboxMcpStateFailed; Theme=$Theme; EndpointVisible=True")
            throw 'The Disabled listener exposed client configuration.'
        }
        $enable
    }

    $enable = & $selectDisabledPage 'Light'
    Assert-AgentConnectionActions $false
    Assert-Calls 0 $startupTrace
    Open-SessionFlyout
    Invoke-Button 'AgentMcpEnable'
    $null = Wait-ForUi {
        Visible-Name (Get-ResourceValue 'AgentSandboxesEnableDialogTitle')
    } 'Light Agent MCP enable consent'
    $pendingEnable = By-Id 'AgentMcpEnable'
    $pendingDisable = By-Id 'AgentMcpDisable'
    $pendingBadge = By-Id 'AgentMcpBadge'
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $pendingLabel = if ($pendingEnable) {
        $pendingEnable.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $textCondition)
    } else { $null }
    if (-not $pendingEnable -or $pendingEnable.Current.IsEnabled -or
        -not $pendingLabel -or
        $pendingLabel.Current.Name -cne (Get-ResourceValue 'AgentSandboxesEnabling') -or
        $pendingDisable -or -not $pendingBadge -or $pendingBadge.Current.Name -cne $expectedOff) {
        [Console]::Error.WriteLine(
            "AgentSandboxMcpConsentFailed; Step=Pending; EnablePresent=$([bool]$pendingEnable); DisablePresent=$([bool]$pendingDisable); BadgeState=$(if ($pendingBadge) { $pendingBadge.Current.Name } else { 'missing' })")
        throw 'Opening enable consent did not keep Enable visible as disabled Enabling while MCP stayed off.'
    }
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Light Agent MCP enable consent'
    Assert-ConsentTone 'Agent MCP enable consent'
    Assert-ConsentLayout 'Agent MCP enable consent' $scope
    Assert-DialogGeometry 'Agent MCP enable consent' 'Light' `
        -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    $declined = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $notAuthorized) { $element }
    } 5000
    $enable = By-Id 'AgentMcpEnable'
    if (-not $declined -or -not $enable -or -not $enable.Current.IsEnabled) {
        [Console]::Error.WriteLine(
            "AgentSandboxMcpConsentFailed; Step=Declined; StatusPresent=$([bool]$declined); EnablePresent=$([bool]$enable)")
        throw 'Declining listener enablement did not leave the page Disabled and actionable.'
    }
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Agent Sandboxes MCP enable declined in Light without dispatch and stayed Disabled; $startupTrace"

    $null = & $selectDisabledPage 'Dark'
    Open-SessionFlyout
    Invoke-Button 'AgentMcpEnable'
    $null = Wait-ForUi {
        Visible-Name (Get-ResourceValue 'AgentSandboxesEnableDialogTitle')
    } 'Dark Agent MCP enable consent'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Dark Agent MCP enable consent'
    Assert-ConsentTone 'Agent MCP enable consent'
    Assert-ConsentLayout 'Agent MCP enable consent' $scope
    Assert-DialogGeometry 'Agent MCP enable consent' 'Dark' `
        -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'PrimaryButton'
    $endpoint = Wait-ForUiOptional { By-Id 'AgentMcpEndpoint' } 5000
    $endpointInViewport = $false
    if ($endpoint) {
        try {
            $endpoint = Wait-InViewport { By-Id 'AgentMcpEndpoint' } `
                'serving Agent MCP client configuration'
            $endpointInViewport = $true
        }
        catch {
            # The viewport failure already reports geometry; retain the element for the sanitized match diagnostic.
            $endpoint = By-Id 'AgentMcpEndpoint'
        }
    }
    $endpointNameMatches = $endpoint -and $endpoint.Current.Name -ceq $expectedEndpointName
    $endpointText = if ($endpoint) { ConvertTo-LfText (Read-ElementText $endpoint) } else { $null }
    $endpointTextMatches = $endpoint -and
        $endpointText -ceq $expectedEndpointText
    $badge = Wait-ForUiOptional {
        $element = By-Id 'AgentMcpBadge'
        if ($element -and $element.Current.Name -ceq $expectedOn) { $element }
    } 5000
    if (-not $endpointInViewport -or -not $endpointNameMatches -or
        -not $endpointTextMatches -or -not $badge) {
        $nameShape = if (-not $endpoint) {
            'Missing'
        }
        elseif ($endpointNameMatches) {
            'Expected'
        }
        else {
            "Other:$($endpoint.Current.Name.Length)"
        }
        $textShape = if (-not $endpoint) {
            'Missing'
        }
        elseif ($endpointTextMatches) {
            'Expected'
        }
        else {
            "Other:$($endpointText.Length)"
        }
        [Console]::Error.WriteLine(
            "AgentSandboxMcpStateFailed; Step=Confirmed; EndpointPresent=$([bool]$endpoint); " +
            "EndpointInViewport=$endpointInViewport; " +
            "NameShape=$nameShape; TextShape=$textShape; " +
            "IsOffscreen=$(if ($endpoint) { $endpoint.Current.IsOffscreen } else { $true }); BadgePresent=$([bool]$badge)")
        throw 'Confirming listener enablement did not expose the exact synthetic serving state.'
    }
    Assert-VisibleBounds $endpoint $window.Current.BoundingRectangle 'synthetic MCP client configuration'
    Assert-AgentMcpBadgeWhole $expectedOn 'Dark Agent MCP on badge'
    Assert-AgentConnectionActions $true
    Assert-EarlierConfigurationsNotice $true
    $disable = Wait-ForUi { $element = By-Id 'AgentMcpDisable'; if ($element -and $element.Current.IsEnabled) { $element } } `
        'enabled Agent MCP Disable action'
    Assert-Calls 0 $enableTrace
    Write-Host "PASS: Agent Sandboxes MCP enable confirmed in Dark for this launch, exposed the synthetic client configuration, said that earlier configurations no longer work, and dispatched exactly agent:mcp:enable; $enableTrace"

    Invoke-Button 'AgentMcpDisable'
    $null = & $selectDisabledPage 'Dark'
    Assert-EarlierConfigurationsNotice $false
    Assert-Calls 0 $disabledTrace
    Write-Host "PASS: Agent Sandboxes MCP listener disabled again with exact per-launch dispatch, no notice, and no persisted live authority; $disabledTrace"
}
