function Test-ElementWithin($Element, $Root) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $Element
    while ($node) {
        if ([System.Windows.Automation.Automation]::Compare($node, $Root)) { return $true }
        $node = $walker.GetParent($node)
    }
    $false
}

# The user guide link lives in Settings > About (AboutUserGuideLink) since P4 removed it from the session flyout.
function Open-AboutUserGuide {
    Select-Navigation 'NavigateSettings' 'Settings navigation'
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'About section'
    $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $pattern.Expand()
        $null = Wait-ForUi { $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'About section expanded'
    }
    Invoke-Button 'AboutUserGuideLink'
}

# Restores the About expander to Collapsed, which Assert-SecondarySections requires as its starting state.
function Close-AboutUserGuide {
    $section = By-Id 'SettingsAboutDetails'
    if (-not $section) { return }
    $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $pattern.Collapse()
        $null = Wait-ForUi { $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'About section collapsed'
    }
}

# The first line of a section's body, read from the guide that the app shows. Reading it keeps the check from going
# stale when a sentence is reworded, and a plain first line is what the guide window shows word for word.
function Get-UserGuideSectionStart(
    [string] $Title, [string] $Guide = (Join-Path $PSScriptRoot '..\docs\user-guide.rst')) {
    $lines = [IO.File]::ReadAllLines($Guide)
    $heading = [Array]::FindIndex($lines, [Predicate[string]] { param($line) $line -ceq $Title })
    if ($heading -lt 0 -or $heading + 1 -ge $lines.Length -or $lines[$heading + 1] -notmatch '^[-=~^]{3,}$') {
        throw "The user guide has no section titled '$Title'."
    }
    $first = $null
    for ($index = $heading + 2; $index -lt $lines.Length -and -not $first; $index++) {
        if ($lines[$index].Trim().Length -gt 0) { $first = $lines[$index].Trim() }
    }
    if (-not $first -or $first -match '[*`\\]') {
        throw "The first line of the '$Title' section is missing or uses markup, so the window can't be expected to show it as written."
    }
    $first
}

function Assert-ImagePullUnavailable([string] $Theme, [int] $Calls, [string] $Trace) {
    $titleText = Get-ResourceValue 'ImagePullDialogUnavailable.Title'
    $messageText = Get-ResourceValue 'ImagePullDialogUnavailable.Message'
    Invoke-Button 'ImagesPullOpenButton'
    $warning = Wait-ForUiOptional { By-Id 'ImagePullUnavailable' } ($TimeoutSeconds * 1000)
    $title = if ($warning) { Find-DescendantByExactName $warning $titleText } else { $null }
    $message = if ($warning) { Find-DescendantByExactName $warning $messageText } else { $null }
    $start = By-Id 'ImagePullStart'
    $reference = By-Id 'ImagePullReference'
    $signpost = By-Id 'ImagePullSignpost'
    $windowRect = $window.Current.BoundingRectangle
    if (-not $warning -or -not $title -or -not (Test-VisibleBounds $title $windowRect) -or
        -not $message -or -not (Test-VisibleBounds $message $windowRect) -or
        ($start -and -not $start.Current.IsOffscreen) -or
        ($reference -and -not $reference.Current.IsOffscreen) -or
        ($signpost -and -not $signpost.Current.IsOffscreen)) {
        $titleFound = [bool] $title
        $messageFound = [bool] $message
        [Console]::Error.WriteLine("ImagePullUnavailableFailed; Theme=$Theme; TitleFound=$titleFound; MessageFound=$messageFound; StartVisible=$($start -and -not $start.Current.IsOffscreen); ReferenceVisible=$($reference -and -not $reference.Current.IsOffscreen); SignpostVisible=$($signpost -and -not $signpost.Current.IsOffscreen)")
        throw 'The pull-unavailable warning did not expose only its title, message, action and Close button.'
    }
    Write-Host "PASS: $Theme pull-unavailable warning exposed '$titleText' and its complete message without a reference or review button."
    Close-Dialog 'Pull unavailable' 'ImagesPullOpenButton' -GoneId 'ImagePullUnavailable'
    Assert-Calls $Calls $Trace
    Invoke-Button 'ImagesPullOpenButton'
    $openControls = Wait-ForUi {
        $element = By-Id 'ImagePullOpenSessionControls'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'the Open session controls action in the pull warning'
    $openControls.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'ImagePullUnavailable') -and
        (Find-VisibleSessionFlyoutElement 'SessionFlyout') } 'the pull warning opening session controls'
    if (Visible-Name 'Pull this image?') { throw 'Open session controls started pull consent.' }
    Assert-Calls $Calls $Trace
    Close-SessionFlyout
}

function Write-UserGuideInitialFocusFailure(
    [string] $Theme, [int] $Attempt, $Focused, [string] $Step) {
    $focusedDetails = Format-FocusedElementFailureDetails $Focused
    [Console]::Error.WriteLine("UserGuideInitialFocusFailed; Theme=$Theme; Attempt=$Attempt; Step=$Step; $focusedDetails")
}

function Assert-MissingGuideJourney {
    Initialize-KeyboardInput
    $failedText = Get-ResourceValue 'UserGuideFailed'
    $transientTexts = @((Get-ResourceValue 'UserGuideLoading'), (Get-ResourceValue 'UserGuideReady'))
    $emptyPanes = @('UserGuideFilter', 'UserGuideText', 'UserGuideSections')
    $tab = [uint16] 0x09; $shift = [uint16] 0x10; $control = [uint16] 0x11
    $enter = [uint16] 0x0D; $keyK = [uint16] 0x4B
    if ($UnknownArchitecture) {
        $linkId = 'Arm64LearnAboutSupport'
        Invoke-Button $linkId
        $null = Wait-ForUi { Visible-Name $failedText } 'the unrecognized-architecture missing user guide failure'
        Close-Dialog 'Unrecognized-architecture missing user guide' $linkId -Escape -GoneId 'UserGuideSections'
        Assert-FocusedId $linkId 'Support guide link after the missing-guide failure'
        Assert-Calls 0 $startupTrace
    }
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme

        $script:phase = "$theme missing user guide"
        Open-AboutUserGuide
        $status = Wait-ForUi { Visible-Name $failedText } 'the user guide read-failure status'
        $errorIcon = By-Id 'UserGuideErrorIcon'
        Assert-DialogGeometry 'Missing user guide' $theme -CheckTheme
        $parts = Get-DialogParts
        if (-not $parts -or -not (Test-ElementWithin $status $parts.Root)) { throw 'The user guide read-failure status is not inside the dialog.' }
        if (-not $errorIcon -or -not (Test-ElementWithin $errorIcon $parts.Root)) {
            throw "The user guide read-failure icon is not visible inside the dialog [$theme]."
        }
        if (-not (By-Id 'UserGuideStatus')) {
            throw "The accessible user guide status is missing [$theme]."
        }
        Assert-UserGuideHighContrastForeground $errorIcon 'critical error icon' 0 1 'WindowText'
        foreach ($text in $transientTexts) {
            if (Visible-Name $text) { throw "The failed user guide still shows '$text'." }
        }
        Assert-FocusedId 'CloseButton' "initial focus on the footer Close button after the user guide failed to load [$theme]"
        $closeButton = By-Id 'CloseButton'
        if (-not $closeButton -or -not (Test-ElementWithin $closeButton $parts.Root)) {
            throw "The focused Close button is not the user guide dialog's [$theme]."
        }
        $visible = Get-DialogElements $parts.Root @([System.Windows.Automation.ControlType]::Edit, [System.Windows.Automation.ControlType]::List)
        foreach ($id in $emptyPanes) {
            $paneVisible = Get-UiDiagnosticValue {
                @($visible | Where-Object { $_.Current.AutomationId -eq $id }).Count -gt 0
            }
            Write-Host "MEASURED: missing user guide [$theme] $id visible=$paneVisible"
        }

        # Every Tab and Shift+Tab stop stays in the dialog and skips the empty panes; a cyclic order returns to Close.
        $stops = [System.Collections.Generic.List[string]]::new()
        foreach ($backward in @($false, $false, $false, $true, $true, $true)) {
            if ($backward) { Send-Chord @($shift) $tab } else { Send-Chord ([uint16[]] @()) $tab }
            Start-Sleep -Milliseconds 400
            $focused = Wait-ForUi {
                try {
                    $candidate = [System.Windows.Automation.AutomationElement]::FocusedElement
                    if ($candidate -and (Test-PodWinOwnedElement $candidate)) { return $candidate }
                    $logical = $parts.Root.FindAll(
                        [System.Windows.Automation.TreeScope]::Descendants,
                        [System.Windows.Automation.Condition]::TrueCondition) |
                        Where-Object { $_.Current.HasKeyboardFocus } |
                        Select-Object -First 1
                    if ($logical) { $logical }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } "keyboard focus inside PodWin after Tab from the failed user guide [$theme]"
            $stop = '{0}:{1}' -f $focused.Current.AutomationId, $focused.Current.ClassName
            $stops.Add($stop)
            if (-not (Test-ElementWithin $focused $parts.Root)) { throw "Tab moved focus out of the failed user guide dialog to $stop [$theme]." }
            if ($emptyPanes -ccontains $focused.Current.AutomationId -or $focused.Current.ClassName -eq 'ListViewItem') {
                throw "Tab stopped on the empty user guide pane $stop [$theme]."
            }
        }
        Write-Host "MEASURED: missing user guide [$theme] Tab x3 then Shift+Tab x3 stops: $($stops -join ' > ')"
        Assert-FocusedId 'CloseButton' "focus back on the footer Close button after Tab x3 and Shift+Tab x3 [$theme]"
        Save-DetailsScreenshot "user-guide-missing-focus-$theme"
        Close-Dialog 'Missing user guide' 'AboutUserGuideLink' -Escape
        Close-AboutUserGuide
        Assert-Calls 0 $startupTrace
    }

    $script:phase = 'Dark missing user guide from palette'
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the session controls focus anchor before the palette'
    $anchor.SetFocus()
    Send-Chord @($control) $keyK
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the palette before the missing-guide action'
    Send-Text 'user guide'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $rows.Count -eq 1 -and $rows[0].Current.Name.StartsWith('Open user guide', [StringComparison]::Ordinal)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the missing user guide action'
    Send-Chord @() $enter
    $status = Wait-ForUi { Visible-Name $failedText } 'the missing user guide opened from the palette action'
    $parts = Get-DialogParts
    if (-not $parts -or -not (Test-ElementWithin $status $parts.Root)) {
        throw 'The palette user guide read-failure status is not inside the dialog.'
    }
    Close-Dialog 'Missing user guide from palette' 'SessionStatusButton' -Escape -GoneId 'UserGuideText'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: missing user guide showed its failure status and error icon, focused Close, kept Tab and Shift+Tab inside the dialog off the empty panes, and Esc restored focus to the opener in Light and Dark with no runtime dispatch.'
}
