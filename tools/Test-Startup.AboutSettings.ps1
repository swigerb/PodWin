function Wait-ForAboutRevealElement(
    [string] $Id,
    [Diagnostics.Stopwatch] $ExpandedObserved,
    [string] $Description,
    [int] $MaximumMilliseconds = 1000) {
    $previousBounds = $null
    $stableCount = 0
    do {
        Assert-Running
        $candidate = By-Id $Id
        if ($candidate) {
            $chain = Get-ViewportChain $candidate
            if ((Test-VisibleBounds $candidate $chain.Rect) -and
                ($ExpandedObserved.ElapsedMilliseconds -le $MaximumMilliseconds)) {
                $bounds = $candidate.Current.BoundingRectangle
                if ($null -ne $previousBounds -and $previousBounds.Equals($bounds)) {
                    $stableCount++
                }
                else {
                    $stableCount = 1
                }
                $previousBounds = $bounds
                if ($stableCount -ge 3) { return $candidate }
            }
            else {
                $previousBounds = $null
                $stableCount = 0
            }
        }
        else {
            $previousBounds = $null
            $stableCount = 0
        }
        $remaining = $MaximumMilliseconds - $ExpandedObserved.ElapsedMilliseconds
        if ($remaining -le 0) { break }
        Start-Sleep -Milliseconds ([int][Math]::Min(50, $remaining))
    } while ($ExpandedObserved.ElapsedMilliseconds -le $MaximumMilliseconds)
    throw "$Description was not visible within $MaximumMilliseconds ms of Expanded being observed " +
        "(elapsed=$($ExpandedObserved.ElapsedMilliseconds) ms)."
}

function Save-AboutScreenshotAtHead([string] $Name) {
    if (-not $EvidenceDirectory) { return }
    $root = Join-Path $PSScriptRoot '..'
    $stagedHeadFile = Join-Path $root 'podwin-smoke-head.txt'
    $command = Get-Command git.exe -ErrorAction SilentlyContinue
    if ($command) {
        Push-Location -LiteralPath $root
        try {
            $resolvedHead = (& $command.Source rev-parse HEAD 2>$null).Trim()
            if ($LASTEXITCODE -ne 0 -or $resolvedHead -cnotmatch '^[0-9a-f]{40}$') {
                throw 'Could not identify the committed head for the About screenshot.'
            }
        }
        finally { Pop-Location }
    }
    else {
        if (-not (Test-Path -LiteralPath $stagedHeadFile -PathType Leaf)) {
            throw 'Could not identify the committed head for the About screenshot.'
        }
        $fileHead = Get-Content -LiteralPath $stagedHeadFile -Raw
        $resolvedHead = if ($null -eq $fileHead) { $null } else { $fileHead.Trim() }
        if (-not $resolvedHead -or $resolvedHead -cnotmatch '^[0-9a-f]{40}$') {
            throw 'Could not identify the committed head for the About screenshot.'
        }
    }
    $headSha = $resolvedHead.Substring(0, 12)
    Save-DetailsScreenshot "settings-about-expanded-$headSha-$Name"
}

function Assert-AboutPublisherAttributionVisible(
    [Diagnostics.Stopwatch] $ExpandedObserved,
    [int] $MaximumMilliseconds = 2000) {
    # The attribution is looked for after the setup link, on the clock that began when About opened, so it gets as long
    # as the step with Release notes open has. A slow runner took 1,007 ms of the 1,000 that it had.
    $limit = "limit $MaximumMilliseconds ms"
    $attribution = if ((Get-NativeScale).Text -gt 1) {
        # At larger text sizes the setup link and this line don't fit in one small window, so people scroll to it.
        $limit = 'scrolled to, no time limit'
        Wait-InViewport { By-Id 'AboutPublisherAttribution' } 'About MightyB publisher attribution' -PreserveFocus
    }
    else {
        Wait-ForAboutRevealElement 'AboutPublisherAttribution' `
            $ExpandedObserved 'About MightyB publisher attribution' $MaximumMilliseconds
    }
    $chain = Get-ViewportChain $attribution
    Assert-VisibleBounds $attribution $chain.Rect 'About MightyB publisher attribution'
    $resourcePath = Join-Path $PSScriptRoot '..\src\PodWin.App\Strings\en-US\Resources.resw'
    $resources = [xml](Get-Content -LiteralPath $resourcePath -Raw)
    $expectedText = $resources.SelectSingleNode(
        "/root/data[@name='AboutPublisherAttribution.Text']/value").InnerText
    $actualText = $attribution.Current.Name
    if ([string]::IsNullOrWhiteSpace($expectedText)) {
        throw 'About publisher attribution resource text is empty.'
    }
    if (-not [string]::Equals($actualText, $expectedText, [StringComparison]::Ordinal)) {
        throw "About publisher attribution text was '$actualText'; expected '$expectedText'."
    }
    Write-Host ("PASS: AboutPublisherAttribution is visible within the Settings viewport: " +
        "'$actualText' (measured $($ExpandedObserved.ElapsedMilliseconds) ms after Expanded observed; $limit).")
}

function Assert-AboutSetupVisibleWithoutScroll(
    [string] $Theme,
    [Diagnostics.Stopwatch] $ExpandedObserved,
    [int] $MaximumMilliseconds = 1000) {
    if (-not $ExpandedObserved) { $ExpandedObserved = [Diagnostics.Stopwatch]::StartNew() }
    $link = Wait-ForAboutRevealElement 'AboutWslcSetupLink' $ExpandedObserved `
        "$Theme About Official Microsoft WSLc setup link" $MaximumMilliseconds
    $chain = Get-ViewportChain $link
    Assert-VisibleBounds $link $chain.Rect "$Theme About Official Microsoft WSLc setup link"
    $linkId = Get-UiDiagnosticValue { $link.Current.AutomationId }
    Write-Host ("PASS: $Theme About expansion brought $linkId wholly into view without scrolling it " +
        "in $($ExpandedObserved.ElapsedMilliseconds) ms after Expanded observed " +
        "(bound=$MaximumMilliseconds ms).")
}

function Assert-AboutSetupVisibleWithReleaseNotesOpen {
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'Settings About expander for S4'
    $sectionPattern = $section.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $notes = Wait-ForUi { By-Id 'AboutReleaseNotes' } 'About Release notes expander for S4'
    $notesPattern = $notes.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    try {
        $notesPattern.Expand()
        $null = Wait-ForUi {
            $notesPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Expanded
        } 'About Release notes expanded for S4'
        $sectionPattern.Collapse()
        $null = Wait-ForUi {
            $sectionPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        } 'Settings About collapsed for S4'
        Set-SettingsScrollTop
        $sectionPattern.Expand()
        $null = Wait-ForUi {
            $sectionPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Expanded
        } 'Settings About re-expanded for S4'
        $expandedObserved = [Diagnostics.Stopwatch]::StartNew()
        Assert-AboutSetupVisibleWithoutScroll 'S4 Release notes open' $expandedObserved 2000
    }
    finally {
        if ($notesPattern.Current.ExpandCollapseState -eq
            [System.Windows.Automation.ExpandCollapseState]::Expanded) {
            $notesPattern.Collapse()
            $null = Wait-ForUi {
                $notesPattern.Current.ExpandCollapseState -eq
                    [System.Windows.Automation.ExpandCollapseState]::Collapsed
            } 'About Release notes collapsed after S4'
        }
    }
}

function Assert-AboutRevealHonorsUserScrollWithinOneSecond {
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'Settings About expander for user-scroll check'
    $sectionPattern = $section.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($sectionPattern.Current.ExpandCollapseState -ne
        [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
        $sectionPattern.Collapse()
        $null = Wait-ForUi {
            $sectionPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        } 'Settings About collapsed for user-scroll check'
    }
    Set-SettingsScrollTop
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $sectionPattern.Expand()
    Start-Sleep -Milliseconds 750
    $from = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
    if ($from -lt 0.1) {
        throw "Settings About expansion did not scroll enough for the user-scroll check; percent=$from%."
    }
    $scroll = Get-SettingsScrollPattern
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi {
        $percent = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
        $percent -lt $from - 0.1
    } 'the Settings scroller to move up during About expansion'
    $to = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
    $stableUntil = $timer.ElapsedMilliseconds + 2000
    while ($timer.ElapsedMilliseconds -lt $stableUntil) {
        $percent = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
        if ([Math]::Abs($percent - $to) -gt 0.25) {
            throw "Settings reveal snapped back after user scroll: from=$from%; to=$to%; later=$percent%."
        }
        Start-Sleep -Milliseconds 50
    }
    Write-Host ("PASS: Settings honored user scroll within 1 s of About expansion " +
        ('({0:F2}% -> {1:F2}%, stable).' -f $from, $to))
}

function Get-SettingsScrollPattern {
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'Settings About expander'
    foreach ($viewer in (Get-ViewportChain $section).Viewers) {
        $scroll = $null
        if ($viewer.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) {
            return $scroll
        }
    }
    throw 'Settings About expander has no ScrollViewer ancestor.'
}

function Get-SettingsScrollPercent($Scroll) {
    if ($Scroll.Current.VerticallyScrollable) {
        return $Scroll.Current.VerticalScrollPercent
    }
    return 0
}

function Assert-AboutRevealHasNoCompetingAnimation {
    $settingsPath = Join-Path $PSScriptRoot '..\src\PodWin.App\SettingsPage.xaml.cs'
    $settings = Get-Content -LiteralPath $settingsPath -Raw
    $aboutBranch = $settings.IndexOf(
        'if (ReferenceEquals(section, SettingsAboutDetails))', [StringComparison]::Ordinal)
    $genericQueue = $settings.IndexOf(
        'QueueExpandedSectionIntoView(section, 4);', $aboutBranch, [StringComparison]::Ordinal)
    if ($aboutBranch -lt 0 -or $genericQueue -le $aboutBranch -or
        $settings.Substring($aboutBranch, $genericQueue - $aboutBranch).Contains('StartBringIntoView')) {
        throw 'The About expander reveal competes with StartBringIntoView.'
    }
    if ($settings.Contains('bringExpandedAboutIntoView') -or
        $settings.Contains('AboutContent_SizeChanged')) {
        throw 'The About expander reveal retained a stale SizeChanged flag.'
    }
    if (-not $settings.Substring(
        $aboutBranch, $genericQueue - $aboutBranch).Contains('return;')) {
        throw 'The About expander reveal must bypass the generic animated bring-into-view path.'
    }
    $aboutRevealStart = $settings.IndexOf(
        'private void QueueAboutExpansionTargetIntoView', [StringComparison]::Ordinal)
    $genericMethod = $settings.IndexOf(
        'private void QueueExpandedSectionIntoView', $aboutRevealStart, [StringComparison]::Ordinal)
    if ($aboutRevealStart -lt 0 -or $genericMethod -le $aboutRevealStart -or
        $settings.Substring($aboutRevealStart, $genericMethod - $aboutRevealStart).
            Contains('StartBringIntoView')) {
        throw 'The About reveal contains a competing StartBringIntoView call.'
    }
}

function Set-SettingsScrollTop {
    $scroll = Get-SettingsScrollPattern
    if ($scroll.Current.VerticallyScrollable) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    }
    $null = Wait-ForUi {
        [Math]::Abs((Get-SettingsScrollPercent (Get-SettingsScrollPattern))) -lt 0.1
    } 'the Settings scroller at 0%'
}

function Wait-ForSettingsLayoutToSettle(
    [string] $Description,
    [int] $MinimumStableMilliseconds = 250,
    [int] $MaximumMilliseconds = 3000,
    [scriptblock] $Clock = $null) {
    $textScale = [Math]::Max(1.0, (Get-NativeScale).Text)
    $MaximumMilliseconds = [int][Math]::Min(
        10000, [Math]::Ceiling($MaximumMilliseconds * $textScale))
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $startMilliseconds = if ($null -ne $Clock) {
        [int64](& $Clock)
    } else {
        $timer.ElapsedMilliseconds
    }
    $stableTimer = $null
    $previousAboutBounds = $null
    $previousPickerBounds = $null
    $previousScrollPercent = $null
    $lastSnapshot = '<none>'
    do {
        $about = By-Id 'SettingsAboutDetails'
        $picker = By-Id 'SettingsAppearancePicker'
        $scroll = Get-SettingsScrollPattern
        if ($about -and $picker -and $scroll) {
            $aboutBounds = $about.Current.BoundingRectangle
            $pickerBounds = $picker.Current.BoundingRectangle
            $scrollPercent = Get-SettingsScrollPercent $scroll
            if (-not $aboutBounds.IsEmpty -or -not $pickerBounds.IsEmpty) {
                $lastSnapshot = "{0}|{1}|{2:F3}" -f
                    $aboutBounds, $pickerBounds, $scrollPercent
                $stableBounds = $previousAboutBounds -and
                    $previousPickerBounds -and
                    $previousAboutBounds.Equals($aboutBounds) -and
                    $previousPickerBounds.Equals($pickerBounds) -and
                    [Math]::Abs($scrollPercent - $previousScrollPercent) -le 0.01
            }
            else {
                $lastSnapshot = "<empty bounds>|{0:F3}" -f $scrollPercent
                $stableBounds = $false
            }
            $previousAboutBounds = $aboutBounds
            $previousPickerBounds = $pickerBounds
            $previousScrollPercent = $scrollPercent
            if ($stableBounds) {
                if ($null -eq $stableTimer) {
                    $stableTimer = if ($null -ne $Clock) {
                        [int64](& $Clock)
                    } else {
                        [Diagnostics.Stopwatch]::StartNew()
                    }
                }
                $stableElapsedMilliseconds = if ($null -ne $Clock) {
                    [int64](& $Clock) - [int64]$stableTimer
                } else {
                    $stableTimer.ElapsedMilliseconds
                }
                if ($stableElapsedMilliseconds -ge $MinimumStableMilliseconds) {
                    return
                }
            }
            else {
                $stableTimer = $null
            }
        }
        else {
            $lastSnapshot = '<missing element>'
            $previousAboutBounds = $null
            $previousPickerBounds = $null
            $previousScrollPercent = $null
            $stableTimer = $null
        }
        Start-Sleep -Milliseconds 50
        $elapsedMilliseconds = if ($null -ne $Clock) {
            [int64](& $Clock) - $startMilliseconds
        } else {
            $timer.ElapsedMilliseconds
        }
    } while ($elapsedMilliseconds -lt $MaximumMilliseconds)
    [Console]::Error.WriteLine(
        "SettingsLayoutSettleFailed; Last=$lastSnapshot")
    throw "$Description did not finish laying out within $MaximumMilliseconds ms."
}

function Assert-SettingsScrollUnchangedAfterResize {
    $before = Get-SettingsScrollPattern
    $beforePercent = Get-SettingsScrollPercent $before
    $bounds = $window.Current.BoundingRectangle
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $transform.Resize($bounds.Width + 96, $bounds.Height + 32)
    $null = Wait-ForUi {
        $now = $window.Current.BoundingRectangle
        $now.Width -ge $bounds.Width + 95 -and $now.Height -ge $bounds.Height + 31
    } 'the Settings window to grow after About collapse'
    Start-Sleep -Milliseconds 500
    $afterPercent = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
    if ([Math]::Abs($afterPercent - $beforePercent) -ge 0.1) {
        throw "Settings scrolled after resize: before=$beforePercent%; after=$afterPercent%."
    }
    Write-Host ('PASS: Settings scroll stayed at {0:F2}% after resizing with About collapsed.' -f
        $afterPercent)
}

function Assert-SecondarySections([string] $Destination) {
    $sections = switch ($Destination) {
        'Settings' { @('SettingsDistributionDetails', 'SettingsSandboxDetails', 'SettingsPrivacyDetails', 'SettingsAboutDetails') }
        default { @() }
    }
    $requiredChildren = @{
        SettingsDistributionDetails = @(Get-DistributionControlIds $script:NativeSmokeChannel)
        SettingsSandboxDetails = @('SettingsSandboxCpuBox', 'SettingsSandboxMemoryBox')
        SettingsPrivacyDetails = @('SettingsOpenLogsFolderButton')
        SettingsAboutDetails = @(
            'AboutCopyVersion', 'AboutHelpGroup', 'AboutResourcesGroup', 'AboutLegalGroup',
            'AboutLicenseButton', 'AboutNoticeButton', 'AboutThirdPartyNoticesButton', 'AboutWslcSetupLink')
    }
    foreach ($id in $sections) {
        $section = Wait-ForUi { By-Id $id } "$id expander"
        $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
            throw "$id did not start collapsed."
        }
        if ([string]::IsNullOrWhiteSpace($section.Current.Name)) { throw "$id has no accessible name." }
        if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
            Assert-AboutRevealHasNoCompetingAnimation
            Set-DialogAppearance 'Light'
            $section = Wait-ForUi { By-Id $id } "$id expander before first expand"
            $pattern = $section.GetCurrentPattern(
                [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            Set-SettingsScrollTop
        }
        $pattern.Expand()
        try {
            $null = Wait-ForUi {
                $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded
            } "$id expanded"
            $aboutExpandedObserved = $null
            if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
                $aboutExpandedObserved = [Diagnostics.Stopwatch]::StartNew()
            }
            if ($requiredChildren.ContainsKey($id)) {
                foreach ($childId in $requiredChildren[$id]) {
                    if ($id -eq 'SettingsPrivacyDetails') {
                        $child = Wait-InViewport {
                            By-Id $childId
                        } "$id child $childId" -PreserveFocus
                    }
                    else {
                        $child = Wait-ForUi { By-Id $childId } "$id child $childId"
                    }
                    if ([string]::IsNullOrWhiteSpace($child.Current.Name)) { throw "$childId has no accessible name." }
                }
            }
            if ($id -eq 'SettingsDistributionDetails') { Assert-DistributionChannelControls }
            if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
                Assert-AboutSetupVisibleWithoutScroll 'Light first' $aboutExpandedObserved
                Assert-AboutPublisherAttributionVisible $aboutExpandedObserved
                Save-AboutScreenshotAtHead 'Light-first'
                Assert-AboutSetupVisibleWithReleaseNotesOpen
                Assert-AboutRevealHonorsUserScrollWithinOneSecond
                foreach ($theme in 'Light', 'Dark') {
                    Set-DialogAppearance $theme
                    $section = Wait-ForUi { By-Id $id } "$id expander in $theme"
                    $pattern = $section.GetCurrentPattern(
                        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                    if ($pattern.Current.ExpandCollapseState -eq
                        [System.Windows.Automation.ExpandCollapseState]::Expanded) {
                        $pattern.Collapse()
                        $null = Wait-ForUi {
                            $pattern.Current.ExpandCollapseState -eq
                                [System.Windows.Automation.ExpandCollapseState]::Collapsed
                        } "$id collapsed before $theme bring-into-view check"
                    }
                    Set-SettingsScrollTop
                    $pattern.Expand()
                    $null = Wait-ForUi {
                        $pattern.Current.ExpandCollapseState -eq
                            [System.Windows.Automation.ExpandCollapseState]::Expanded
                    } "$id expanded in $theme"
                    $expandedObserved = [Diagnostics.Stopwatch]::StartNew()
                    Assert-AboutSetupVisibleWithoutScroll $theme $expandedObserved
                    Save-DetailsScreenshot "settings-about-expanded-$theme"
                }
                Set-DialogAppearance 'Light'
                $section = Wait-ForUi { By-Id $id } "$id expander after minimum-size theme checks"
                $pattern = $section.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                if ($pattern.Current.ExpandCollapseState -ne
                    [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
                    $pattern.Collapse()
                    $null = Wait-ForUi {
                        $pattern.Current.ExpandCollapseState -eq
                            [System.Windows.Automation.ExpandCollapseState]::Collapsed
                    } "$id collapsed before resize stability check"
                }
                Set-SettingsScrollTop
                Assert-SettingsScrollUnchangedAfterResize
                Set-MinimumWindow
                $section = Wait-ForUi { By-Id $id } "$id expander after resize stability check"
                $pattern = $section.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $pattern.Expand()
                $null = Wait-ForUi {
                    $pattern.Current.ExpandCollapseState -eq
                        [System.Windows.Automation.ExpandCollapseState]::Expanded
                } "$id re-expanded after resize stability check"
                $postResizeExpandedObserved = [Diagnostics.Stopwatch]::StartNew()
            }
            if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
                Assert-AboutSetupVisibleWithoutScroll 'post-resize' $postResizeExpandedObserved
            }
            Start-Sleep -Milliseconds 300
            Assert-ControlReachability $Destination "$id expanded" $section
        }
        finally { $pattern.Collapse() }
        Write-Host "PASS: $id starts collapsed, opens, and its controls remain reachable."
    }
}
