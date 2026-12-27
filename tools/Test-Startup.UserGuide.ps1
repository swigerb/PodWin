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

# The selected topic lies wholly inside the list or the strip of topics, with its whole text. The strip can't show all topics, so
# a text beside the filter says which topic of how many this is. -Last goes to the last topic first with End, the one farthest
# from the start of the strip.
function Assert-UserGuideTopicWhole([switch] $Last) {
    if ($Last) {
        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        # End goes from the selected topic to the last one. The -DialogGeometry journey checks that the dialog gives its first focus to
        # that topic; here the step puts it there itself.
        $null = Wait-ForUi {
            $sections = By-Id 'UserGuideSections'
            if (-not $sections) { return }
            $selected = @($sections.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection())
            if ($selected.Count -ne 1) { return }
            $selected[0].SetFocus()
            Start-Sleep -Milliseconds 200
            if ($selected[0].Current.HasKeyboardFocus) { $selected[0] }
        } 'the focus on the selected topic of the user guide'
        Send-Chord ([uint16[]] @()) ([uint16] 0x23)
    }
    $script:userGuideTopicDiagnostic = 'nothing measured'
    $script:userGuideTopicBounds = [System.Windows.Rect]::Empty
    try {
        $topic = Wait-ForUi {
            $sections = By-Id 'UserGuideSections'
            if (-not $sections) { return }
            $selected = @($sections.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection())
            if ($selected.Count -ne 1) { return }
            $bounds = $selected[0].Current.BoundingRectangle
            $settled = $bounds -eq $script:userGuideTopicBounds
            $script:userGuideTopicBounds = $bounds
            $view = $sections.Current.BoundingRectangle
            $script:userGuideTopicDiagnostic = "Topic=$($selected[0].Current.Name); Bounds=$bounds; List=$view"
            if ($settled -and (Test-VisibleBounds $selected[0] $view -UseRoundingTolerance)) { $selected[0] }
        } 'the selected topic wholly inside the list of topics'
    }
    catch {
        [Console]::Error.WriteLine("UserGuideTopicFailed; $script:userGuideTopicDiagnostic")
        throw
    }
    $topicName = Get-UiDiagnosticValue { $topic.Current.Name }
    Assert-ButtonTextFits $topic "the topic $topicName"
    $sections = By-Id 'UserGuideSections'
    $view = $sections.Current.BoundingRectangle
    $position = By-Id 'UserGuideTopicPosition'
    if ((Get-UserGuideStripDirection $sections) -eq [uint16] 0x28) {
        if ($position) { throw 'The wide layout of the user guide shows the text that says which topic this is.' }
        Write-Host "PASS: the topic $topicName is whole in the list of topics."
        return
    }
    if (-not $position) { throw 'The strip of topics shows no text that says how many topics there are.' }
    $positionText = $position.Current.Name
    $format = [regex]::Escape((Get-ExpectedUiText (Get-ResourceValue 'UserGuideTopicPosition')))
    $pattern = '^' + $format.Replace('\{0}', '(?<index>\d+)').Replace('\{1}', '(?<count>\d+)') + '$'
    $match = [regex]::Match($positionText, $pattern)
    if (-not $match.Success -or [int] $match.Groups['count'].Value -lt 2 -or
        ($Last -and $match.Groups['index'].Value -cne $match.Groups['count'].Value)) {
        throw "The strip of topics says '$positionText'."
    }
    Assert-TextElementFits $position 'the text that says which topic this is'
    $filter = By-Id 'UserGuideFilter'
    if ($position.Current.BoundingRectangle.IntersectsWith($filter.Current.BoundingRectangle) -or
        -not (Test-RectInside $position.Current.BoundingRectangle $window.Current.BoundingRectangle)) {
        throw 'The text that says which topic this is overlaps the filter or leaves the window.'
    }
    Write-Host "PASS: the topic $topicName is whole in the strip $view, which says '$positionText'."
}

# The guide that the app under test shows. The payload ships it at <exe folder>\docs\user-guide.rst and has no docs
# folder beside tools\, so the harness reads that file, in the VM and on the hosted runner alike.
function Get-ShippedUserGuidePath { Join-Path (Split-Path -Parent $path) 'docs\user-guide.rst' }

# What the guide window shows for one line of the guide. A link shows only its label, and the window adds an icon-font
# glyph after it that the reader sees as an icon (see Remove-UserGuideLinkGlyphs). Any other markup would need the
# renderer's rules, so it is refused instead of being compared as written.
function Get-UserGuideShownText([string] $Line) {
    $shown = [regex]::Replace($Line, '`(?<label>[^`<]+?)\s*<[^`>]+>`__?',
        [Text.RegularExpressions.MatchEvaluator] { param($match) $match.Groups['label'].Value.Trim() })
    if ($shown -match '[*`\\]') {
        throw "The line '$Line' uses markup that the guide window draws differently, so it can't be expected to show as written."
    }
    $shown
}

# The window draws the external-link icon from an icon font right after a link's label. UI Automation can report that
# icon as one private-use character, so it is taken out before the text is compared with what the guide says.
function Remove-UserGuideLinkGlyphs([string] $Text) { [regex]::Replace($Text, ' ?[\uE000-\uF8FF]', '') }

# The body of a section of the shipped guide: the lines after the rule under its heading, up to the next heading that
# starts a section. A heading with a '~' rule only starts a subheading inside the section, as in the guide window.
function Get-UserGuideSectionBody([string] $Title, [string] $Guide = (Get-ShippedUserGuidePath)) {
    if (-not (Test-Path -LiteralPath $Guide -PathType Leaf)) { throw "The payload has no user guide at $Guide." }
    $lines = [IO.File]::ReadAllLines($Guide)
    $heading = [Array]::FindIndex($lines, [Predicate[string]] { param($line) $line -ceq $Title })
    if ($heading -lt 0 -or $heading + 1 -ge $lines.Length -or $lines[$heading + 1] -notmatch '^[-=~^]{3,}$') {
        throw "The user guide has no section titled '$Title'."
    }
    $body = [System.Collections.Generic.List[string]]::new()
    for ($index = $heading + 2; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        if ($line.Length -gt 0 -and -not [char]::IsWhiteSpace($line[0]) -and
            -not $line.StartsWith('..', [StringComparison]::Ordinal) -and
            $index + 1 -lt $lines.Length -and $lines[$index + 1] -match '^(-{3,}|={3,})\s*$') { break }
        $body.Add($line)
    }
    $body.ToArray()
}

# The first line of a section's body, as the guide window shows it. It is read from the guide that the app ships, so the
# check can't go stale when a sentence is reworded and another section can't pass it.
function Get-UserGuideSectionStart([string] $Title, [string] $Guide = (Get-ShippedUserGuidePath)) {
    $first = @(Get-UserGuideSectionBody $Title $Guide | ForEach-Object { $_.Trim() } |
        Where-Object { $_.Length -gt 0 }) | Select-Object -First 1
    if (-not $first) { throw "The '$Title' section of the user guide has no text." }
    Get-UserGuideShownText $first
}

# The guide window opens only these HTTPS hosts. A link to any other target is drawn as plain text, and nothing in the
# window can be tabbed to for it.
function Test-UserGuideLinkTarget([string] $Target) {
    $uri = $null
    if ($Target.IndexOfAny([char[]] @(' ', "`t", "`r", "`n", '\')) -ge 0 -or
        -not [Uri]::TryCreate($Target, [UriKind]::Absolute, [ref] $uri)) { return $false }
    $uri.Scheme -ceq 'https' -and -not $uri.UserInfo -and $uri.IsDefaultPort -and
        @('podwin.app', 'apps.microsoft.com', 'learn.microsoft.com') -contains $uri.Host.TrimEnd('.').ToLowerInvariant()
}

# The label of the first link in a section that the guide window opens, which is the first hyperlink that Tab reaches in
# the section's text. A label is the guide's own text. A source line break inside it is a space, as in the window.
function Get-UserGuideFirstLinkLabel([string] $Title, [string] $Guide = (Get-ShippedUserGuidePath)) {
    $body = @(Get-UserGuideSectionBody $Title $Guide | ForEach-Object { $_.Trim() }) -join ' '
    foreach ($link in [regex]::Matches($body, '`(?<label>[^`<]+?)\s*<(?<target>[^`>]+)>`__?')) {
        if (-not (Test-UserGuideLinkTarget $link.Groups['target'].Value)) { continue }
        $label = $link.Groups['label'].Value.Trim()
        if ($label -match '[*`\\]') {
            throw "The link label '$label' uses markup that the guide window draws differently, so it can't be expected as written."
        }
        return $label
    }
    throw "The '$Title' section of the user guide has no link that the guide window opens."
}

# What UI Automation calls that link: the app's accessible-name format with the label put in. The label is the guide's
# English text, which no language and no pseudo-locale changes, so only the format is localized.
function Get-UserGuideFirstLinkName([string] $Title, [string] $NameFormat, [string] $Guide = (Get-ShippedUserGuidePath)) {
    $NameFormat -f (Get-UserGuideFirstLinkLabel $Title $Guide)
}

# Something to look for in the guide window for each kind of content in a section: its first line, its first bullet that
# has no markup, and its first literal. The guide isn't localized, so these are the same in every language.
function Get-UserGuideSectionSamples([string] $Title, [string] $Guide = (Get-ShippedUserGuidePath)) {
    $body = @(Get-UserGuideSectionBody $Title $Guide | ForEach-Object { $_.Trim() })
    $marker = [string] [char] 0x2022
    $bullet = $null
    foreach ($line in $body) {
        $item = [regex]::Match($line, '^[*-] +(?<text>\S.*)$')
        if (-not $item.Success) { continue }
        try { $bullet = "$marker " + (Get-UserGuideShownText $item.Groups['text'].Value.Trim()) }
        catch { continue }
        break
    }
    $literal = [regex]::Match(($body -join ' '), '``(?<literal>.+?)``')
    [pscustomobject]@{
        Start = Get-UserGuideSectionStart $Title $Guide
        Bullet = $bullet
        Literal = if ($literal.Success) { $literal.Groups['literal'].Value } else { $null }
    }
}

function Assert-ImagePullUnavailable([string] $Theme, [int] $Calls, [string] $Trace) {
    $titleText = Get-ResourceValue 'ImagePullDialogUnavailable.Title'
    $messageText = Get-ResourceValue 'SessionNeedAnotherProgram'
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
    $switchAction = Wait-ForUi {
        $element = By-Id 'ImagePullOpenSessionControls'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'the Switch to PodWin session action in the pull warning'
    $switchActionName = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchActionName')
    if ($switchAction.Current.Name -cne $switchActionName) {
        throw "The pull warning action is named '$($switchAction.Current.Name)', expected '$switchActionName'."
    }
    $switchAction.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    # The warning closes and the switch starts at its settings form. Cancel changes nothing.
    $setupFormTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')
    $null = Wait-ForUi { -not (By-Id 'ImagePullUnavailable') -and (Visible-Name $setupFormTitle) } `
        'the pull warning handing over to the switch settings form'
    if (Visible-Name 'Pull this image?') { throw 'The switch action started pull consent.' }
    Assert-Calls $Calls $Trace
    Invoke-Button 'CloseButton'
    Assert-Calls $Calls $Trace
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
