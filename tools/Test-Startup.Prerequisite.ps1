function Assert-ToolbarControlHeight(
    [string] $Id,
    $Element,
    [double] $RasterizationScale,
    [double] $TextScale
) {
    $heightDip = $Element.Current.BoundingRectangle.Height / $RasterizationScale
    $limitDip = 48 * [Math]::Max(1, $TextScale)
    if ($heightDip -gt $limitDip) {
        throw (
            "Toolbar control $Id is $([Math]::Round($heightDip, 1)) DIP tall; " +
            "the header band must not return (limit $([Math]::Round($limitDip, 1))).")
    }
    $heightDip
}

function Assert-ContainerRowHeight(
    $Element,
    [double] $RasterizationScale,
    [double] $TextScale,
    [string] $State,
    [string] $Theme
) {
    $heightDip = $Element.Current.BoundingRectangle.Height / $RasterizationScale
    $limitDip = 80 * [Math]::Max(1, $TextScale)
    if ($heightDip -gt $limitDip) {
        throw (
            "Container row is $([Math]::Round($heightDip, 1)) DIP tall; the row template " +
            "targets MinHeight 72 DIP and must stay at or under " +
            "$([Math]::Round($limitDip, 1)) DIP ($State, $Theme).")
    }
    $heightDip
}

function Test-ContainerRowFitDecision(
    [double] $RowHeightPx,
    [double] $CombinedIntersectionHeightPx,
    [double] $InnerViewportHeightDip,
    [double] $InnerExtentHeightDip,
    [double] $InnerScrollableHeightDip,
    [bool] $HasScrollPattern,
    [bool] $InnerVerticallyScrollable,
    [double] $RowHeightDip
) {
    foreach ($value in @(
        $RowHeightPx, $CombinedIntersectionHeightPx, $InnerViewportHeightDip,
        $InnerExtentHeightDip, $InnerScrollableHeightDip, $RowHeightDip)) {
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { return $false }
    }
    if ($RowHeightPx -le 0 -or $CombinedIntersectionHeightPx -le 0 -or
        $InnerViewportHeightDip -le 0 -or $InnerExtentHeightDip -lt 0 -or
        $InnerScrollableHeightDip -lt 0 -or $RowHeightDip -le 0 -or
        -not $HasScrollPattern -or $InnerVerticallyScrollable) {
        return $false
    }
    if ($CombinedIntersectionHeightPx -lt $RowHeightPx - 1) {
        return $false
    }
    # The viewport has to show the row at the height that was measured. A row with its selection is 92 DIP high at 200% text and
    # the same row without it 90 (DialogGeometry journey); the cause of the 2 DIP is not known, and it is harmless, so no
    # height is fixed here.
    if ($InnerViewportHeightDip -lt $RowHeightDip) {
        return $false
    }
    if ($InnerExtentHeightDip -gt $InnerViewportHeightDip) { return $false }
    $InnerScrollableHeightDip -eq 0
}

function Get-ContainerInventoryScrollEvidence([string] $ItemStatus) {
    if ([string]::IsNullOrWhiteSpace($ItemStatus)) { return $null }
    $pattern = '(?:^|[;|])(?:Scrolls=)?ContainerInventory/ScrollViewer:(?<Entry>[^;|]+)'
    $entryMatches = [regex]::Matches(
        $ItemStatus,
        $pattern,
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if ($entryMatches.Count -ne 1) { return $null }

    $entryPattern = '^Viewport=(?<ViewportWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<ViewportHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?),Extent=(?<ExtentWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<ExtentHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?),Offset=(?<OffsetWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<OffsetHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?),Scrollable=(?<ScrollableWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<ScrollableHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)$'
    $entryMatch = [regex]::Match(
        $entryMatches[0].Groups['Entry'].Value,
        $entryPattern,
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $entryMatch.Success) { return $null }

    $values = [ordered]@{}
    foreach ($name in @(
        'ViewportWidth', 'ViewportHeight', 'ExtentWidth', 'ExtentHeight',
        'OffsetWidth', 'OffsetHeight', 'ScrollableWidth', 'ScrollableHeight')) {
        $value = 0.0
        if (-not [double]::TryParse(
            $entryMatch.Groups[$name].Value,
            [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture,
            [ref] $value)) {
            return $null
        }
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { return $null }
        $values[$name] = $value
    }
    [pscustomobject]@{
        ViewportWidth = $values.ViewportWidth
        ViewportHeight = $values.ViewportHeight
        ExtentWidth = $values.ExtentWidth
        ExtentHeight = $values.ExtentHeight
        OffsetWidth = $values.OffsetWidth
        OffsetHeight = $values.OffsetHeight
        ScrollableWidth = $values.ScrollableWidth
        ScrollableHeight = $values.ScrollableHeight
    }
}

function Assert-DisabledButton([string] $Id, [string] $FailureMessage) {
    # Refresh is declared on ContainersPage, not hidden when disconnected.
    $button = Wait-ForUi { By-Id $Id } "$Id before checking disabled state"
    if ($button.Current.IsEnabled) { throw $FailureMessage }
}

# Inapplicable flyout actions are collapsed (absent from UIA), not disabled. Accept either state.
function Assert-ButtonAbsentOrDisabled([string] $Id, [string] $FailureMessage) {
    $button = By-Id $Id
    if ($button -and $button.Current.IsEnabled) { throw $FailureMessage }
}

function Assert-PrerequisiteRetry {
    $failureTitle = 'Prerequisites need attention'
    $failureMessage = 'The prerequisite check reported 1 item that blocks discovery. PodWin has not changed Windows, WSL, or WSLc.'
    $checklistRow = 'Virtual Machine Platform is missing'
    Open-SessionFlyout
    try {
        $readyState = Wait-ForUi {
            $badge = By-Id 'SessionFlyoutStatusBadge'
            $picker = By-Id 'SessionPicker'
            $discover = By-Id 'DiscoverButton'
            if ($badge -and $badge.Current.Name -eq 'Disconnected' -and
                $picker -and $picker.Current.IsEnabled -and $picker.Current.Name -eq 'Existing WSLc session' -and
                $discover -and $discover.Current.IsEnabled -and $discover.Current.Name -eq 'Retry discovery' -and
                -not (By-Name $failureTitle)) {
                [pscustomobject]@{ Badge = $badge; Picker = $picker; Discover = $discover }
            }
        } 'the ready disconnected session flyout before the explicit failure attempt'
    }
    catch {
        $readyBadge = By-Id 'SessionFlyoutStatusBadge'
        $readyPicker = By-Id 'SessionPicker'
        $readyDiscover = By-Id 'DiscoverButton'
        $badgeName = if ($readyBadge) { $readyBadge.Current.Name } else { '<missing>' }
        $pickerName = if ($readyPicker) { $readyPicker.Current.Name } else { '<missing>' }
        $discoverName = if ($readyDiscover) { $readyDiscover.Current.Name } else { '<missing>' }
        [Console]::Error.WriteLine("PrerequisiteReadyFailed; Badge=$badgeName; Picker=$pickerName; Discover=$discoverName; FailureVisible=$([bool](By-Name $failureTitle))")
        throw
    }
    $readyState.Picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'startup fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $button = By-Id 'ConnectButton'
        $button -and $button.Current.IsEnabled
    } 'startup session selected without connecting'
    Assert-Calls 0 $startupTrace

    Invoke-Button 'DiscoverButton'
    Close-SessionFlyout
    $blockedTrace = "$startupTrace,gate:Discover,prerequisite:PlatformMissing"
    Assert-Calls 0 $blockedTrace
    foreach ($name in @($failureTitle, $failureMessage)) {
        $null = Wait-InViewport { Visible-Name $name } "prerequisite notice: $name"
    }
    $null = Wait-ForUi {
        $element = Visible-Name $checklistRow
        if ($element -and (Visible-Name 'Needs attention')) { $element }
    } 'visible PlatformMissing checklist row with Needs attention status'
    $null = Wait-InViewport { Visible-Name $checklistRow } 'prerequisite checklist row'
    $help = Wait-InViewport {
        $element = By-Id 'PrerequisiteHelpPlatformMissing'
        if ($element -and $element.Current.IsEnabled -and $element.Current.Name -eq 'Microsoft WSL setup') { $element }
    } 'contextual Microsoft WSL setup help link'
    $noticeHelp = By-Id 'NoticeHelpLink'
    if ($noticeHelp -and -not $noticeHelp.Current.IsOffscreen) {
        throw 'The checklist notice still exposed the single-cause NoticeHelpLink.'
    }
    $null = Wait-InViewport {
        $element = By-Id 'PrerequisiteCheckAgain'
        if ($element -and $element.Current.IsEnabled -and $element.Current.Name -eq 'Check again for prerequisites') { $element }
    } 'Check again for prerequisites button'
    Assert-ButtonAbsentOrDisabled 'FirstRunCheckAgain' 'The prerequisite panel left the step-1 Check again action enabled.'
    $accentRetryActions = @(@('PrerequisiteCheckAgain', 'FirstRunCheckAgain') |
        ForEach-Object { By-Id $_ } |
        Where-Object { $_ -and $_.Current.IsEnabled -and -not $_.Current.IsOffscreen })
    if ($accentRetryActions.Count -ne 1) {
        throw "PrerequisiteRetry exposed $($accentRetryActions.Count) Check again accent actions; expected exactly one."
    }
    if (By-Id 'ContainersEmptyStateTitle') {
        throw 'The prerequisite panel left the redundant Containers blocked empty-state block visible.'
    }
    if (By-Id 'ContainersConnectSession') {
        throw 'Blocked prerequisites still exposed ContainersConnectSession.'
    }
    foreach ($destination in @(
            @('NavigateImages', 'ImagesPageReady', 'ImagesConnectSession'),
            @('NavigateVolumes', 'VolumesPageReady', 'VolumesConnectSession'))) {
        Select-Navigation $destination[0] "blocked $($destination[0]) destination"
        $null = Wait-ForUi { By-Id $destination[1] } "blocked $($destination[1]) destination ready"
        if (By-Id $destination[2]) {
            throw "Blocked prerequisites still exposed $($destination[2])."
        }
        $null = Wait-ForUi { Visible-Name "Can't look for sessions yet" } "blocked $($destination[0]) empty state"
        Assert-Calls 0 $blockedTrace
    }
    Select-Navigation 'NavigateContainers' 'Containers navigation after blocked destination checks'
    Open-SessionFlyout
    Assert-EmptySessionPicker 'PrerequisiteRetry failed discovery' -TextResourceKey 'SessionPickerDiscoveryFailed'
    $null = Wait-ForUi {
        $badge = By-Id 'SessionFlyoutStatusBadge'
        $button = By-Id 'DiscoverButton'
        $badge -and $badge.Current.Name -eq 'WSLc unavailable' -and
            $button -and $button.Current.IsEnabled -and $button.Current.Name -eq 'Retry discovery'
    } 'the WSLc-unavailable flyout state with Retry discovery'
    # Disconnected setup replaces the page toolbar; inapplicable actions are absent from UIA.
    Assert-ButtonAbsentOrDisabled 'ConnectButton' 'Blocked prerequisites enabled ConnectButton.'
    Assert-ButtonAbsentOrDisabled 'CreateOwnedSessionButton' 'Blocked prerequisites enabled CreateOwnedSessionButton.'
    Assert-ButtonAbsentOrDisabled 'ReconnectOwnedSessionButton' 'Blocked prerequisites enabled ReconnectOwnedSessionButton.'
    if (By-Id 'RefreshButton') {
        throw 'Blocked prerequisites exposed RefreshButton.'
    }
    Close-SessionFlyout
    Assert-Calls 0 $blockedTrace
    $captureCases = @()
    foreach ($theme in @('Light', 'Dark')) {
        $themeSuffix = $Theme.ToLowerInvariant()
        Set-DialogAppearance $theme
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation after prerequisite theme change').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $checklist = Wait-InViewport { By-Id 'PrerequisiteChecklist' } "prerequisite checklist in $Theme theme"
        $pendingAction = By-Id 'PrerequisiteCheckAgain'
        $actionInViewport = [bool]($pendingAction -and -not $pendingAction.Current.IsOffscreen -and
            (Test-RectInside $pendingAction.Current.BoundingRectangle (Get-ViewportChain $pendingAction).Rect))
        Save-DetailsScreenshot "prerequisite-checklist-$($Theme.ToLowerInvariant())"
        $null = Wait-InViewport { By-Id 'PrerequisiteCheckAgain' } "Check again in $Theme theme"
        $gapLink = Wait-InViewport { By-Id 'PrerequisiteHelpPlatformMissing' } "prerequisite help in $Theme theme"
        $gapAction = Wait-InViewport { By-Id 'PrerequisiteCheckAgain' } "prerequisite action in $Theme theme"
        $scale = Get-NativeScale
        $gapDip = ($gapAction.Current.BoundingRectangle.Top -
            $gapLink.Current.BoundingRectangle.Bottom) / $scale.Rasterization
        if ($gapDip -lt 11.9) {
            throw "Prerequisite help-to-action gap was $([Math]::Round($gapDip, 2)) DIP in $Theme theme; expected at least 12 DIP."
        }
        Save-DetailsScreenshot "prerequisite-actions-$($Theme.ToLowerInvariant())"
        if ($EvidenceDirectory) {
            $evidence = (Resolve-Path -LiteralPath $EvidenceDirectory).Path
            $checklistHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $evidence "prerequisite-checklist-$themeSuffix.png")).Hash
            $actionsHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $evidence "prerequisite-actions-$themeSuffix.png")).Hash
            if (-not $actionInViewport -and $checklistHash -eq $actionsHash) {
                throw "prerequisite-actions-$themeSuffix.png is identical to prerequisite-checklist-$themeSuffix.png although Check again was clipped at checklist capture."
            }
            $captureCases += if ($actionInViewport) { "$Theme=action already in viewport (identical allowed)" } else { "$Theme=action clipped at checklist capture (distinct)" }
        }
        Assert-Calls 0 $blockedTrace
    }
    $captureSummary = if ($EvidenceDirectory) { $captureCases -join '; ' } else { 'not compared (no EvidenceDirectory)' }
    Write-Host "PASS: PlatformMissing checklist row, contextual help, Retry discovery and one Check again for prerequisites are visible in Light and Dark; capture distinctness: $captureSummary; redundant step-1 and blocked empty-state surfaces are absent; blocked attempt dispatched no info or inventory; $blockedTrace"

    $keyboardTarget = Wait-InViewport {
        $element = By-Id 'PrerequisiteCheckAgain'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Check again for prerequisites keyboard target'
    Initialize-KeyboardInput
    Assert-ForegroundWindow
    $keyboardTarget.SetFocus()
    $null = Wait-ForUi {
        $focused = By-Id 'PrerequisiteCheckAgain'
        if ($focused -and $focused.Current.HasKeyboardFocus) { $focused }
    } 'Check again for prerequisites keyboard focus'
    Send-Chord ([uint16[]] @()) ([uint16] 0x20)
    $recoveredTrace = "$blockedTrace,gate:Discover,info"
    Assert-Calls 0 $recoveredTrace
    Open-SessionFlyout
    $null = Wait-ForUi {
        $badge = By-Id 'SessionFlyoutStatusBadge'
        $button = By-Id 'DiscoverButton'
        $checkAgain = By-Id 'PrerequisiteCheckAgain'
        $picker = By-Id 'SessionPicker'
        $badge -and $badge.Current.Name -eq 'Disconnected' -and
            $picker -and $picker.Current.IsEnabled -and $picker.Current.Name -eq 'Existing WSLc session' -and
            $button -and $button.Current.IsEnabled -and $button.Current.Name -eq 'Retry discovery' -and
            -not (By-Name $failureTitle) -and
            (-not $checkAgain -or $checkAgain.Current.IsOffscreen)
    } 'recovered notice and action replacing the prerequisite checklist'
    $recoveredPicker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled recovered session picker'
    $recoveredPicker.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'rediscovered fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $button = By-Id 'ConnectButton'
        $button -and $button.Current.IsEnabled
    } 'recovered session available to connect'
    $recoveredCard = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the recovered first-run setup card'
    Assert-VisibleBounds $recoveredCard $window.Current.BoundingRectangle 'recovered first-run setup card'
    $null = Wait-ForUi {
        if (-not (By-Id 'ContainersConnectSession')) { $true }
    } 'the recovered setup card replacing the Containers Connect action'
    if (By-Id 'RefreshButton') {
        throw 'Discovery recovery exposed the disconnected Containers RefreshButton.'
    }
    Close-SessionFlyout
    Assert-Calls 0 $recoveredTrace
    Write-Host "PASS: Check again for prerequisites recovered with exactly one new info dispatch and zero inventory reads; the checklist and its actions cleared; $recoveredTrace"
}

function Assert-RuntimeUnavailableGuide([string] $LinkId) {
    $link = Wait-InViewport { By-Id $LinkId } "the $LinkId support link"
    $link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'UserGuideSections' } "the Limits guide opened from $LinkId"
    $selected = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and
                $focused.Current.ClassName -eq 'ListViewItem' -and
                $focused.Current.Name -ceq 'Limits' -and -not $focused.Current.IsOffscreen) { $focused }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } "the Limits section selected from $LinkId"
    $null = Wait-ForUi {
        $text = By-Id 'UserGuideText'
        if ($text -and (Read-ElementText $text).IndexOf(
                'cannot recognize the processor architecture', [StringComparison]::Ordinal) -ge 0) { $text }
    } "the unrecognized-architecture Limits text opened from $LinkId"
    Assert-Calls 0 $startupTrace
    Close-Dialog 'Support guide' $LinkId -Escape -GoneId 'UserGuideSections'
    Assert-FocusedId $LinkId "focus restored to $LinkId"
    Assert-Calls 0 $startupTrace
}

function Assert-UnknownArchitectureJourney {
    Initialize-KeyboardInput
    $null = Wait-InViewport { By-Id 'RuntimeUnavailableActions' } 'the support card actions'
    if (By-Id 'PrerequisiteChecklist') {
        throw 'An unrecognized architecture exposed the prerequisite checklist instead of the shell-level notice.'
    }
    if (By-Id 'FirstRunSetupCard') {
        throw 'An unrecognized architecture exposed the four-step first-run setup card.'
    }
    foreach ($setupAction in @('FirstRunSessionAction', 'FirstRunStorageAction', 'FirstRunCheckAgain')) {
        if (By-Id $setupAction) {
            throw "An unrecognized architecture exposed the first-run action $setupAction."
        }
    }
    $noticeTitle = Get-ExpectedUiText (Get-ResourceValue 'DiscoveryRuntimeUnavailableTitle')
    $noticeMessage = Get-ExpectedUiText (Get-ResourceValue 'DiscoveryRuntimeUnavailableSummary')
    $checklistTitle = Get-ExpectedUiText (
        Get-ResourceValue 'DiscoveryPrerequisiteUnsupportedArchitectureTitle')
    $checklistMessage = Get-ExpectedUiText (
        Get-ResourceValue 'DiscoveryPrerequisiteUnsupportedArchitectureMessage')
    $null = Wait-InViewport { Visible-Name $noticeTitle } `
        'the informational unrecognized-architecture notice'
    $null = Wait-InViewport { Visible-Name $noticeMessage } `
        'the informational unrecognized-architecture notice summary'
    if ((Visible-Name $checklistTitle) -or (Visible-Name $checklistMessage)) {
        throw 'An unrecognized architecture exposed hidden prerequisite checklist copy.'
    }
    if (By-Id 'PrerequisiteCheckAgain') {
        throw 'An unrecognized architecture exposed the non-retryable Check again action.'
    }
    $pages = @(
        @('NavigateContainers', 'ContainersPageReady', 'ContainersConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateImages', 'ImagesPageReady', 'ImagesConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateVolumes', 'VolumesPageReady', 'VolumesConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateNetworks', 'NetworksPageReady', 'NetworksConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateAgentSandboxes', 'AgentSandboxesPageReady', 'AgentMcpEnable',
            'Arm64LearnAboutSupport'))
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        foreach ($page in $pages) {
            Select-Navigation $page[0] "$($page[0]) destination in $theme"
            $pageName = $page[0].Substring('Navigate'.Length)
            $null = Wait-VisiblePageContent $pageName $page[1] `
                "$($page[1]) page ready and visible in $theme"
            if ($page[0] -in 'NavigateContainers', 'NavigateImages', 'NavigateVolumes', 'NavigateNetworks') {
                $toolbarIds = switch ($page[0]) {
                    'NavigateContainers' { @('ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') }
                    'NavigateImages' { @('ImagesSearch', 'ImagesRefreshButton', 'ImagesSort', 'ImagesDangling') }
                    'NavigateVolumes' { @('VolumesSearch', 'VolumesSort', 'VolumesRefreshButton', 'VolumesCreateButton', 'VolumesDetails') }
                    'NavigateNetworks' { @('NetworksSearch', 'NetworksSort', 'NetworksRead') }
                }
                foreach ($toolbarId in $toolbarIds) {
                    if (By-Id $toolbarId) {
                        throw "An unrecognized architecture exposed toolbar control $toolbarId in $theme."
                    }
                }
            }
            Assert-ButtonAbsentOrDisabled $page[2] "An unrecognized architecture exposed $($page[2]) in $theme."
            if (By-Id $page[2]) { throw "An unrecognized architecture still exposed $($page[2]) in $theme." }
            Assert-RuntimeUnavailableGuide $page[3]
        }
        Save-DetailsScreenshot "unknown-architecture-agent-sandboxes-$($theme.ToLowerInvariant())"
    }
    Select-Navigation 'NavigateEnvironment' 'Environment destination'
    $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } 'Environment page ready'
    Assert-RuntimeUnavailableGuide 'Arm64LearnAboutSupport'
    $unavailableValue = Get-ExpectedUiText (
        Get-ResourceValue 'EnvironmentRuntimeUnavailableValue')
    $nameCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $unavailableValue)
    $unavailableValues = @(Wait-ForUi {
        try {
            $values = @($window.FindAll(
                [System.Windows.Automation.TreeScope]::Descendants, $nameCondition))
            if ($values.Count -ge 4) { $values }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 'Environment unavailable values')
    if (Visible-Name 'Unavailable on Arm64 PCs in this version') {
        throw 'Environment still displayed the verbose Arm64 value.'
    }
    $discoveryFailedValue = Get-ExpectedUiText (
        Get-ResourceValue 'EnvironmentDiscoveryFailedValue')
    if (Visible-Name $discoveryFailedValue) {
        throw 'Environment still displayed a discovery-failed warning for an unrecognized architecture.'
    }
    Assert-Calls 0 $startupTrace
    Save-DetailsScreenshot 'unknown-architecture-environment'
    Write-Host "PASS: An unrecognized architecture exposed one shell-level unavailable card, no setup card or Connect/MCP Enable actions, and the offline Limits link on every destination; $startupTrace"
}
