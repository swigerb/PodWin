function Connect-ImagePickerOwnedSession {
    $ownedBase = Get-ResourceValue 'SessionStatusOwnedName'
    $connectedBase = (Get-ResourceValue 'SessionStatusConnected') -f $ownedBase
    Open-SessionFlyout
    Assert-SessionFlyoutButtonTexts 'before the image picker session'
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image picker create'
    $createTitle = (Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchCreateConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'create and connect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image picker created and connected session' $connectedBase
    Close-SessionFlyout
}

# Pull image opens on Safe starters. The list is the first thing the dialog shows, so waiting for it proves the dialog is open.
# A person who presses Pull image… and sees no dialog after a few seconds presses it again, and so does this step, once. A second
# press while the first dialog still opens opens nothing more, because the page lets one dialog open at a time. The NOTE says that
# the dialog needed it, and a dialog that still does not come fails with what the page and the dialog showed.
function Open-ImagePickerDialog {
    Invoke-Button 'ImagesPullOpenButton'
    if (Wait-ForUiOptional { By-Id 'ImagePickerList' } 5000) {
        Wait-ImagePickerFirstFocus
        return
    }
    $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
    $report = Get-ImagePickerOpenReport
    Write-Host "NOTE: ImagePickerOpenRetry; Phase=$diagnosticPhase; $report"
    # A hosted run shows this one next to the job, also when the journey passes.
    Write-Host "::warning title=The Pull image dialog did not come at first::Phase=$diagnosticPhase; $report"
    Invoke-Button 'ImagesPullOpenButton'
    try {
        $null = Wait-ForUi { By-Id 'ImagePickerList' } 'the Safe starters list in the Pull image dialog'
    }
    catch {
        [Console]::Error.WriteLine("ImagePickerOpenFailed; Phase=$diagnosticPhase; $(Get-ImagePickerOpenReport)")
        throw
    }
    Wait-ImagePickerFirstFocus
}

# The dialog gives its first focus to the filter box once its content has a layout, which can be after the list is there. A step that
# is at a row before that loses the focus again, and Enter with it: the filter box takes that key and chooses nothing.
function Wait-ImagePickerFirstFocus {
    $null = Wait-ForUiOptional {
        $box = By-Id 'ImagePickerFilter'
        $title = By-Id 'PageTitle'
        ($box -and $box.Current.HasKeyboardFocus) -or
            ($title -and [string] $title.Current.ItemStatus -match '(?:^|;)Focus=ImagePickerFilter(?:;|$)')
    } 3000
}

# What the dialog and the page show while the dialog has not come: whether the dialog is in the tree, how far its opening got (the dialog
# says it in its status: created, opened, loaded), how many elements its scrolling area holds (none while its content was never laid out),
# where its Review pull button is (empty while it was never laid out), and whether Pull image… could be pressed. A part that can't be
# read says so.
function Get-ImagePickerOpenReport {
    $dialog = Get-UiDiagnosticValue { if (By-Id 'ImagePullDialog') { 'present' } else { 'absent' } }
    $stages = Get-UiDiagnosticValue { $element = By-Id 'ImagePullDialog'; if ($element) { $element.Current.ItemStatus } }
    $content = Get-UiDiagnosticValue {
        $scroll = By-Id 'ImagePickerScroll'
        if ($scroll) {
            @($scroll.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)).Count
        }
        else { 'none' }
    }
    $review = Get-UiDiagnosticValue {
        $element = By-Id 'ImagePullStart'
        if ($element) { $element.Current.BoundingRectangle } else { 'none' }
    }
    $opener = Get-UiDiagnosticValue {
        $element = By-Id 'ImagesPullOpenButton'
        if ($element) { "enabled=$($element.Current.IsEnabled)" } else { 'none' }
    }
    "Dialog=$dialog; Stages=$stages; Content=$content; Review=$review; Opener=$opener"
}

function Close-ImagePickerDialog {
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ImagePullDialog') -and -not (By-Id 'ImagePickerScroll') } 'the Pull image dialog closed'
}

function Select-ImagePickerSource([string] $ResourceKey) {
    $name = Get-ExpectedUiText (Get-ResourceValue $ResourceKey)
    $combo = Wait-ForUi { $element = By-Id 'ImagePullSource'; if ($element -and $element.Current.IsEnabled) { $element } } 'the From choice'
    $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $name } "the $name choice in From").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi { if ((Read-ImagePickerSource) -ceq $name) { $true } } "From showing $name"
}

# From is a ComboBox, and only an editable ComboBox has the Value pattern, so its choice is read through the Selection pattern, as the
# sort choices of the other pages are. The element can go away while the dialog changes, which is no answer yet.
function Read-ImagePickerSource {
    try {
        $combo = By-Id 'ImagePullSource'
        if (-not $combo) { return }
        $selected = @($combo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection())
        if ($selected.Count -eq 1) { $selected[0].Current.Name }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Get-ImagePickerRows([string] $ListId = 'ImagePickerList') {
    $list = By-Id $ListId
    if (-not $list) { return @() }
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::ListItem),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'ListViewItem'))))
}

function Wait-ImagePickerRows([string[]] $Ids, [string] $Description) {
    $expected = @($Ids | ForEach-Object { "ImagePickerRow_$_" } | Sort-Object)
    $null = Wait-ForUi {
        $actual = @(Get-ImagePickerRows | ForEach-Object { $_.Current.AutomationId } | Sort-Object)
        if ($actual.Count -eq $expected.Count -and -not (Compare-Object $actual $expected -CaseSensitive)) { $true }
    } $Description
}

function Set-ImagePickerFilter([string] $Text) {
    $box = Wait-ForUi { By-Id 'ImagePickerFilter' } 'the filter box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

function Set-ImagePickerReference([string] $Reference) {
    $box = Wait-ForUi { By-Id 'ImagePullReference' } 'the reference box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Reference)
}

function Select-ImagePickerPill([string] $Id) {
    $pill = Wait-ForUi { By-Id "ImagePickerPill_$Id" } "the $Id pill"
    $pill.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $element = By-Id "ImagePickerPill_$Id"
        if ($element -and $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $element }
    } "the $Id pill selected"
}

# Enter on a focused row chooses it: the same path that a person without a mouse takes. A row can lose the focus while the list
# changes, so this goes to the row again until it has it.
function Choose-ImagePickerRow([string] $Id) {
    $null = Wait-ForUi {
        $row = By-Id "ImagePickerRow_$Id"
        if ($row) {
            Show-Element $row
            Start-Sleep -Milliseconds 150
            $row.Current.HasKeyboardFocus
        }
    } "the $Id row with the focus"
    Assert-FocusedId "ImagePickerRow_$Id" "the $Id row before Enter"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
}

# A person who holds a key: Windows reports the first press, and every key-down that arrives while the key is still down is a
# repeat of it. The key goes up at the end. The number of repeats is fixed, so the wait is bounded.
function Send-HeldKey([uint16] $Key, [int] $Repeats = 12) {
    Assert-ForegroundWindow
    for ($press = 0; $press -le $Repeats; $press++) {
        $null = [PodWinSmoke.Keyboard]::Send($Key, 0, 0)
        Start-Sleep -Milliseconds 30
    }
    $null = [PodWinSmoke.Keyboard]::Send($Key, 0, 2)
}

function Wait-ImagePickerText([string] $Id, [string] $Expected, [string] $Description) {
    $null = Wait-ForUi {
        $element = By-Id $Id
        if ($element -and $element.Current.Name -ceq $Expected) { $element }
    } $Description
}

function Wait-ImagePickerChosen([string] $Reference) {
    $line = (Get-ExpectedUiText (Get-ResourceValue 'ImagePickerChosenLine')) -f $Reference
    Wait-ImagePickerText 'ImagePickerChosen' $line "the line above the buttons naming $Reference"
}

# After a search that failed, the line says that the reference is the earlier choice. Review pull stays on for exactly that one.
function Wait-ImagePickerStillChosen([string] $Reference) {
    $line = (Get-ExpectedUiText (Get-ResourceValue 'ImagePickerStillChosenLine')) -f $Reference
    Wait-ImagePickerText 'ImagePickerChosen' $line "the line above the buttons calling $Reference the earlier choice"
}

# A text of the scrolling area is whole: all of its lines are drawn inside it, and it is inside the scrolling area once it is scrolled
# there. Its accessible name is whole even when the drawing is cut off, so the name proves nothing here.
function Assert-ImagePickerTextWhole([string] $Id, [string] $Label) {
    $script:imagePickerWholeText = $null
    $null = Wait-ForUi {
        $element = By-Id $Id
        $scroll = By-Id 'ImagePickerScroll'
        if ($element -and $scroll) {
            Scroll-ElementIntoView $element $Label
            Start-Sleep -Milliseconds 200
            if (Test-VisibleBounds $element $scroll.Current.BoundingRectangle -UseRoundingTolerance) {
                $script:imagePickerWholeText = $element
                $true
            }
        }
    } "$Label wholly inside the scrolling area"
    $element = $script:imagePickerWholeText
    Assert-TextElementFits $element $Label
    # A text that did not wrap is wider than the area that shows it, so its drawn lines, and not only its element, have to be inside.
    $scroll = By-Id 'ImagePickerScroll'
    $viewport = $scroll.Current.BoundingRectangle
    $range = $element.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    foreach ($line in @($range.GetBoundingRectangles())) {
        if ($line.Left -lt $viewport.Left - 8 -or $line.Right -gt $viewport.Right + 8 -or
            $line.Top -lt $viewport.Top - 1 -or $line.Bottom -gt $viewport.Bottom + 1) {
            throw "$Label has a line at $line, outside the scrolling area $viewport."
        }
    }
    Write-Host "PASS: $Label is drawn whole inside the scrolling area."
}

# Start a new list is whole in the view that the dialog opens with, before anything scrolls, and so is its text. Only in the smallest
# window at larger text is the view lower than the notice; there the notice scrolls until the button is whole. UI Automation
# reports only the part of a button that shows, so a button that ends exactly at the edge of the view counts as cut off.
function Assert-ImagePickerStartNewListWhole {
    $scrolls = ($MinimumSize -or $PseudoLocale) -and (Get-NativeScale).Text -gt 1
    $script:imagePickerNoticePercent = 0
    $button = Wait-ForUi {
        $found = By-Id 'ImagePickerStartNewList'
        $scroll = By-Id 'ImagePickerScroll'
        if (-not $found -or -not $scroll) { return }
        $view = $scroll.Current.BoundingRectangle
        $bounds = $found.Current.BoundingRectangle
        if (-not $found.Current.IsOffscreen -and -not $bounds.IsEmpty -and
            $bounds.Top -gt $view.Top + 1 -and $bounds.Bottom -lt $view.Bottom - 1 -and
            $bounds.Left -ge $view.Left -and $bounds.Right -le $view.Right) { return $found }
        if ($scrolls -and $script:imagePickerNoticePercent -lt 100) {
            $script:imagePickerNoticePercent += 2
            $scroll.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(
                [System.Windows.Automation.ScrollPattern]::NoScroll, $script:imagePickerNoticePercent)
        }
    } "Start a new list whole in the notice$(if (-not $scrolls) { ', without scrolling' })"
    Assert-ButtonTextFits $button 'Start a new list'
    Write-Host "PASS: Start a new list is whole at $script:imagePickerNoticePercent% of the scrolling area."
}

# The next steps start from the top of the dialog, as a person finds it.
function Reset-ImagePickerScroll {
    if ($script:imagePickerNoticePercent -eq 0) { return }
    $scroll = By-Id 'ImagePickerScroll'
    $scroll.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(
        [System.Windows.Automation.ScrollPattern]::NoScroll, 0)
}

function Wait-ImagePickerReason([string] $Reason) {
    Wait-ImagePickerText 'ImagePickerReason' $Reason "the line above the buttons saying '$Reason'"
}

function Assert-ImagePickerReviewState([bool] $Enabled, [string] $Description) {
    $null = Wait-ForUi {
        $review = By-Id 'ImagePullStart'
        if ($review -and $review.Current.IsEnabled -eq $Enabled) { $review }
    } "Review pull $(if ($Enabled) { 'on' } else { 'off' }) $Description"
}

# The notices of the dialog are Borders, which have no UI Automation element of their own, so each is found by the text that it always
# shows while it is there.
function Find-ImagePickerListsNotice { By-Id 'ImagePickerListsNoticeText' }

function Find-ImagePickerFirstUse { By-Id 'ImagePickerFirstUseTitle' }

function Find-ImagePickerLiveBlocked { By-Id 'ImagePickerLiveBlockedText' }

function Find-ImagePickerTextContaining([string] $Fragment) {
    $texts = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text))
    foreach ($element in @($texts)) {
        try {
            if ($element.Current.Name.Contains($Fragment)) { return $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

function Assert-ImagePickerNoDispatch([string] $Trace, [string] $Description) {
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Description dispatched nothing; $Trace"
}

# The ordered fake calls of the launch so far, as the title of the page reports them. Null while the title is not there to read.
function Get-ImagePickerTrace {
    try {
        $title = By-Id 'PageTitle'
        if (-not $title) { return }
        $match = [regex]::Match($title.Current.ItemStatus, ';Trace=(?<trace>.*?);Theme=')
        if ($match.Success) { $match.Groups['trace'].Value }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# A registry text box takes its value through UI Automation, as a person types it. Typing sends nothing: only Search or Look up, or Enter, does.
function Set-ImagePickerLiveText([string] $Id, [string] $Text, [string] $Description) {
    $box = Wait-ForUi { By-Id $Id } $Description
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

function Set-ImagePickerLiveQuery([string] $Text) {
    Set-ImagePickerLiveText 'ImagePickerLiveQuery' $Text 'the search box of the registry'
}

# The status line of the registry says what is running, what it found, or why it failed. Each answer is one plain message.
function Wait-ImagePickerLiveStatus([string] $Expected, [string] $Description) {
    Wait-ImagePickerText 'ImagePickerLiveStatus' $Expected $Description
}

function Wait-ImagePickerLiveStatusStarting([string] $Prefix, [string] $Description) {
    $null = Wait-ForUi {
        $element = By-Id 'ImagePickerLiveStatus'
        if ($element -and $element.Current.Name.StartsWith($Prefix, [StringComparison]::Ordinal)) { $element }
    } $Description
}

function Find-ImagePickerListRow([string] $ListId, [string] $Name, [switch] $Prefix) {
    foreach ($row in @(Get-ImagePickerRows $ListId)) {
        try {
            $rowName = $row.Current.Name
            if ($Prefix) { if ($rowName.StartsWith($Name, [StringComparison]::Ordinal)) { return $row } }
            elseif ($rowName -ceq $Name) { return $row }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

# Enter on a repository opens its tags, and Enter on a tag chooses it: the path of a person without a mouse.
function Open-ImagePickerRepository([string] $Name) {
    $row = Wait-ForUi { Find-ImagePickerListRow 'ImagePickerRepositoryList' $Name } "the $Name repository row"
    Show-Element $row
    Assert-FocusedId 'ImagePickerRepository_' "the $Name repository row before Enter" -Prefix
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
}

function Find-ImagePickerTagRow([string] $Tag) {
    Find-ImagePickerListRow 'ImagePickerTagList' "$Tag, " -Prefix
}

function Choose-ImagePickerTag([string] $Tag) {
    $row = Wait-ForUi { Find-ImagePickerTagRow $Tag } "the $Tag tag row"
    Show-Element $row
    Assert-FocusedId 'ImagePickerTag_' "the $Tag tag row before Enter" -Prefix
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
}

function Wait-ImagePickerTagNames([string[]] $Names, [string] $Description) {
    $expected = $Names -join '|'
    $null = Wait-ForUi {
        $actual = @(Get-ImagePickerRows 'ImagePickerTagList' | ForEach-Object { $_.Current.Name.Split(',')[0] }) -join '|'
        if ($actual -ceq $expected) { $true }
    } $Description
}

function Wait-ImagePickerTagRowName([string] $Tag, [string] $Expected, [string] $Description) {
    $null = Wait-ForUi {
        $row = Find-ImagePickerTagRow $Tag
        if ($row -and $row.Current.Name -ceq $Expected) { $row }
    } $Description
}

# The review of a tag that a registry reported repeats what the dialog knew: the architecture notice and the digest. Cancel is the default.
function Assert-ImagePickerTagReview([string[]] $Fragments, [string] $Trace, [string] $Description) {
    $consentTitle = Get-ResourceValue 'ImagePullConfirmationTitle'
    $null = Restore-PodWinForegroundForUiCheck "open image pull consent: $Description"
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $consentTitle } "pull consent title ($Description)"
    foreach ($fragment in $Fragments) {
        $null = Wait-ForUi { Find-ImagePickerTextContaining $fragment } "the review repeating '$fragment' ($Description)"
    }
    Assert-ConsentFocusedId 'CloseButton' "initial keyboard focus on Cancel ($Description)"
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $consentTitle) } "pull consent closed ($Description)"
    Assert-ImagePickerNoDispatch $Trace "Cancel on the review ($Description)"
}

# The pull confirmation is the only place a pull is authorized. Reviewing shows the exact reference, and Cancel is the default.
function Assert-ImagePickerReviewOpensConsent([string] $Reference, [string] $Notice, [string] $Trace, [string] $Description) {
    $consentTitle = Get-ResourceValue 'ImagePullConfirmationTitle'
    $message = (Get-ResourceValue 'ImagePullConfirmationMessage') -f $Reference, 'PodWin'
    $null = Restore-PodWinForegroundForUiCheck "open image pull consent: $Description"
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $consentTitle } "pull consent title ($Description)"
    if ($Notice) {
        $element = Wait-ForUi { Find-ImagePickerTextContaining $Notice } "the architecture notice repeated in the review ($Description)"
        if (-not $element.Current.Name.Contains($Reference)) { throw "The review ($Description) did not name $Reference beside its notice." }
    }
    else {
        $null = Wait-ForUi { By-Name $message } "pull consent names the exact reference ($Description)"
        if (Find-ImagePickerTextContaining ((Get-ResourceValue 'ImagePickerArchitectureNotice') -f 'x64', 'ARM64')) {
            throw "The review ($Description) repeated a notice that the chosen image does not have."
        }
    }
    Assert-ConsentFocusedId 'CloseButton' "initial keyboard focus on Cancel ($Description)"
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $consentTitle) } "pull consent closed ($Description)"
    Assert-ImagePickerNoDispatch $Trace "Cancel on the review ($Description)"
}

function Assert-ImagePickerLayout([string] $Label) {
    $parts = Wait-ForUi { Get-DialogParts } "the $Label dialog card"
    $card = $parts.Host.Current.BoundingRectangle
    $reviewBounds = Wait-ForUi { $bounds = Get-ImagePickerLineBounds; if (-not $bounds.IsEmpty) { $bounds } } "the $Label line above the buttons with every text of it on screen"
    $start = Wait-ForUi { By-Id 'ImagePullStart' } "the $Label Review pull button"
    $close = Wait-ForUi { By-Id 'CloseButton' } "the $Label Cancel button"
    $windowRect = $window.Current.BoundingRectangle
    if (-not (Test-RectInside $reviewBounds $card)) {
        [Console]::Error.WriteLine("VisibleBoundsFailed; Bounds=$reviewBounds; Viewport=$card")
        throw "The $Label line above the buttons must have positive, on-screen bounds wholly inside the dialog card."
    }
    Assert-VisibleBounds $start $windowRect "the $Label Review pull button"
    Assert-VisibleBounds $close $windowRect "the $Label Cancel button"
    $startBounds = $start.Current.BoundingRectangle
    $closeBounds = $close.Current.BoundingRectangle
    # For a starter that keeps running, the first button is Pull & run. Review pull is then the second button, named Pull only.
    $runButton = By-Id 'ImagePullAndRun'
    $buttonList = [System.Collections.Generic.List[System.Windows.Rect]]::new()
    $buttonList.Add($startBounds)
    $buttonList.Add($closeBounds)
    if ($runButton) {
        Assert-VisibleBounds $runButton $windowRect "the $Label Pull & run button"
        $buttonList.Add($runButton.Current.BoundingRectangle)
    }
    foreach ($buttonBounds in $buttonList) {
        if ($reviewBounds.IntersectsWith($buttonBounds)) {
            throw "The $Label line above the buttons overlaps a dialog button."
        }
    }
    for ($first = 0; $first -lt $buttonList.Count; $first++) {
        for ($second = $first + 1; $second -lt $buttonList.Count; $second++) {
            if ($buttonList[$first].IntersectsWith($buttonList[$second])) { throw "Two buttons of the $Label dialog overlap." }
        }
    }
    $scroll = By-Id 'ImagePickerScroll'
    if ($scroll -and $scroll.Current.BoundingRectangle.IntersectsWith($reviewBounds)) {
        throw "The $Label scrolling area overlaps the line above the buttons."
    }
    Write-Host "MEASURED: $Label card=$card; line=$reviewBounds; review=$startBounds; cancel=$closeBounds; buttons=$($buttonList.Count)."
    Write-Host "PASS: the $Label line above the buttons and every button are fully visible and do not overlap."
}

# The line above the buttons is a Border, which has no UI Automation element of its own, so it is what its texts cover: the chosen
# reference, the reason that Review pull is off and the short note, whichever of them shows. A text that is off screen has been pushed
# out of the line, so the line is not whole and there are no bounds to give: the wait that asks for them keeps waiting.
function Get-ImagePickerLineBounds {
    $bounds = [System.Windows.Rect]::Empty
    foreach ($id in 'ImagePickerChosen', 'ImagePickerReason', 'ImagePickerNotice') {
        try {
            $text = By-Id $id
            if (-not $text) { continue }
            if ($text.Current.IsOffscreen) { return [System.Windows.Rect]::Empty }
            $bounds = [System.Windows.Rect]::Union($bounds, $text.Current.BoundingRectangle)
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $bounds
}

# The one short note about the chosen image is in the line above the buttons. When the window and the text size leave the list less
# than one whole row it is at the top of the scrolling area instead, and then the line holds only the reference. It is in exactly one
# of the two places, and it stays where it is while no list is shown, for example after From changes to Type a reference. At the
# default window, with the text at its usual size, it is in the line.
function Assert-ImagePickerNoticePlaced([string] $Label) {
    $null = Wait-ForUi { if ((By-Id 'ImagePickerNotice') -or (By-Id 'ImagePickerNoticeInList')) { $true } } "the $Label notice"
    $line = By-Id 'ImagePickerNotice'
    $list = By-Id 'ImagePickerNoticeInList'
    if ($line -and $list) { throw "The $Label notice showed in the line above the buttons and at the top of the list." }
    if ($line) {
        $parts = Wait-ForUi { Get-DialogParts } "the $Label dialog card"
        Assert-VisibleBounds $line $parts.Host.Current.BoundingRectangle "the $Label notice in the line above the buttons" -UseRoundingTolerance
        Write-Host "MEASURED: the $Label notice is in the line above the buttons."
        return
    }
    # The scale was read when the window opened: the dialog covers the page title that reports it.
    $textScale = if ($null -ne $scale) { $scale.Text } else { (Get-NativeScale).Text }
    if (-not $MinimumSize -and $textScale -lt 2) {
        throw "The $Label notice was at the top of the list, but the line above the buttons has room for it here."
    }
    Write-Host "MEASURED: the $Label notice is at the top of the list, because the window leaves the list less than one whole row with it in the line."
}

# At least one whole row: its first and last line are on screen inside the scrolling area after it is scrolled into view.
function Assert-ImagePickerOneWholeRow([string] $Label, [string] $ListId = 'ImagePickerList') {
    $scroll = Wait-ForUi { By-Id 'ImagePickerScroll' } "the $Label scrolling area"
    $viewport = $scroll.Current.BoundingRectangle
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $null = Wait-ForUi {
        foreach ($row in @(Get-ImagePickerRows $ListId)) {
            Scroll-ElementIntoView $row "a $Label row"
            $lines = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
            if ($lines.Count -lt 2) { continue }
            if ((Test-VisibleBounds $lines[0] $viewport) -and (Test-VisibleBounds $lines[$lines.Count - 1] $viewport)) { return $row }
        }
    } "a whole $Label row inside the scrolling area"
    Write-Host "PASS: the $Label list shows at least one whole row inside $viewport."
}

# The texts of the dialog that a longer language cuts off first: the message of a search that failed offline. The rest of the journey
# compares English text, so a run in another language or in the pseudo-locale does this part only.
# Check for updates on the Images page. The one image of this PC came from Docker Hub, whose fake offers another digest for its tag. The
# journey opens the dialog, cancels it, opens it again and checks, and then declines the review of the pull. It returns the calls so far:
# they grow by one read of the image and by one lookup, and only after Check.
function Assert-ImageUpdatesJourney([string] $Trace) {
    $registryLine = (Get-ExpectedUiText (Get-ResourceValue 'ImageUpdatesRegistryOne')) -f
        (Get-ExpectedUiText (Get-ResourceValue 'ImagePickerSourceDockerHub')), 'hub.docker.com'
    foreach ($attempt in 'canceled', 'chosen') {
        $script:phase = "Check for updates: the registries it would ask ($attempt)"
        Invoke-Button 'ImagesUpdatesOpenButton'
        $null = Wait-ForUi {
            $line = By-Id 'ImageUpdatesRegistry'
            if ($line -and $line.Current.Name -ceq $registryLine) { $line }
        } 'the registry that the check would ask'
        $null = Wait-ForUi { By-Id 'ImageUpdatesSends' } 'what the registry receives'
        Assert-ConsentFocusedId 'CloseButton' "initial keyboard focus on Cancel (Check for updates, $attempt)"
        Assert-ImagePickerNoDispatch $Trace "opening Check for updates ($attempt)"
        if ($attempt -ceq 'canceled') {
            Save-DetailsScreenshot 'image-updates-ask'
            Invoke-Button 'CloseButton'
            $null = Wait-ForUi { -not (By-Id 'ImageUpdatesDialog') -and -not (By-Id 'ImageUpdatesScroll') } 'Check for updates to close'
            Assert-FocusedId 'ImagesUpdatesOpenButton' 'the focus back on Check for updates'
            Assert-ImagePickerNoDispatch $Trace 'Cancel in Check for updates'
        }
    }

    $script:phase = 'Check for updates: the results'
    Invoke-Button 'ImageUpdatesCheck'
    $summary = (Get-ExpectedUiText (Get-ResourceValue 'ImageUpdatesSummary')) -f 1, 0, 0
    $null = Wait-ForUi {
        $status = By-Id 'ImageUpdatesStatus'
        if ($status -and $status.Current.Name -ceq $summary) { $status }
    } 'the numbers of the check'
    Assert-ConsentFocusedId 'CloseButton' 'keyboard focus on Close after the check'
    $state = Wait-ForUi { By-Id 'ImageUpdateState_0' } 'the answer for the image'
    if ($state.Current.Name -cne (Get-ExpectedUiText (Get-ResourceValue 'ImageUpdatesAvailable'))) {
        throw "The answer for the image is '$($state.Current.Name)' instead of Update available."
    }
    $detail = Wait-ForUi { By-Id 'ImageUpdateDetail_0' } 'what Docker Hub does not say'
    # Long texts put it below the part of the list that shows first.
    $detail.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    Assert-TextElementFits $detail 'the detail of the answer'
    Save-DetailsScreenshot 'image-updates-results'
    $after = Get-ImagePickerTrace
    if (-not $after -or -not $after.StartsWith("$Trace,", [StringComparison]::Ordinal) -or
        $after.Substring($Trace.Length) -cnotmatch '^(,(gate:Inspect|info|owned:image-inspect))+,lookup:hub:tag:library/alpine:latest$') {
        throw "The check did more than read one image and ask for its tag once: the calls are '$after', after '$Trace'."
    }

    $script:phase = 'Check for updates: the review of the pull'
    $pull = Wait-ForUi { By-Id 'ImageUpdatePull_0' } 'Pull… beside the answer'
    Show-Element $pull
    $pull.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $consentTitle = Get-ExpectedUiText (Get-ResourceValue 'ImagePullConfirmationTitle')
    $null = Wait-ForUi { Visible-Name $consentTitle } 'the review of the pull that the results started'
    $message = (Get-ExpectedUiText (Get-ResourceValue 'ImagePullConfirmationMessage')) -f 'alpine:latest', 'PodWin'
    $null = Wait-ForUi { By-Name $message } 'the review naming the exact image'
    Assert-ConsentFocusedId 'CloseButton' 'initial keyboard focus on Cancel (the pull of an update)'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $consentTitle) } 'the review of the pull to close'
    Assert-FocusedId 'ImagesUpdatesOpenButton' 'the focus back on Check for updates after the review'
    Assert-ImagePickerNoDispatch $after 'the declined pull of an update'
    Write-Host 'PASS: Check for updates named its registry first, asked it once and only after Check, and left the pull to its own review.'
    $script:imageUpdatesTrace = $after
}

function Assert-ImagePickerTextFitJourney {
    $nginx = 'docker.io/library/nginx:alpine'
    $script:phase = 'create and connect the owned session'
    Connect-ImagePickerOwnedSession
    Select-Navigation 'NavigateImages' 'Images navigation for the image picker'

    $script:phase = 'an offline search after an image was chosen'
    Open-ImagePickerDialog
    Assert-ImagePickerStartNewListWhole
    Save-DetailsScreenshot 'image-picker-text-fit-lists-notice'
    Reset-ImagePickerScroll
    Set-ImagePickerFilter 'nginx'
    Wait-ImagePickerRows @('nginx-alpine') 'only the nginx row for the filter'
    Choose-ImagePickerRow 'nginx-alpine'
    Wait-ImagePickerChosen $nginx
    Select-ImagePickerSource 'ImagePickerSourceMcr'
    Wait-ImagePickerChosen $nginx
    Set-ImagePickerLiveQuery 'offline'
    Invoke-Button 'ImagePickerLiveSearch'
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the first-use notice'
    Invoke-Button 'ImagePickerAllow'
    $registry = Get-ExpectedUiText (Get-ResourceValue 'ImagePickerSourceMcr')
    Wait-ImagePickerLiveStatus ((Get-ExpectedUiText (Get-ResourceValue 'ImagePickerFailOffline')) -f $registry) 'the offline answer'
    Wait-ImagePickerStillChosen $nginx
    Assert-ImagePickerReviewState $true 'for the earlier choice after a search that failed'
    Assert-ImagePickerTextWhole 'ImagePickerLiveStatus' 'the offline message'
    Save-DetailsScreenshot 'image-picker-text-fit-offline'
    $trace = Get-ImagePickerTrace
    if (-not $trace -or $trace -notmatch ',lookup:mcr:search:offline:1$') {
        throw "The one search was not the last call: '$trace'."
    }
    Close-ImagePickerDialog
    Assert-ImageUpdatesJourney $trace
    Write-Host 'PASS: the offline message is whole and the line above the buttons keeps the earlier choice.'
}

function Assert-ImagePickerJourney {
    Initialize-KeyboardInput
    if ($Language -or $PseudoLocale) {
        Assert-ImagePickerTextFitJourney
        return
    }
    $catalog = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\src\PodWin.App\Assets\Catalog\safe-starters.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $items = @($catalog.items)
    $nginx = @($items | Where-Object { $_.id -ceq 'nginx-alpine' })[0]
    $mssql = @($items | Where-Object { $_.id -ceq 'mssql-server-2022' })[0]
    $prometheus = @($items | Where-Object { $_.id -ceq 'prometheus' })[0]
    $postgres = @($items | Where-Object { $_.id -ceq 'postgres-17' })[0]
    if (-not ($nginx -and $mssql -and $prometheus -and $postgres)) { throw 'The shipped catalog lacks a starter that the image picker journey uses.' }
    $databases = @($items | Where-Object { $_.categoryId -ceq 'databases-caches' } | ForEach-Object { $_.id })
    $allIds = @($items | ForEach-Object { $_.id })
    $observeTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $archNotice = (Get-ResourceValue 'ImagePickerArchitectureNotice') -f
        (Get-ResourceValue 'ImagePickerArchNameX64'), (Get-ResourceValue 'ImagePickerArchNameArm64')
    # The line above the buttons says it in a few words, so the list keeps its room. The review has the sentence in full.
    $archShort = (Get-ResourceValue 'ImagePickerNoticeShort') -f
        (Get-ResourceValue 'ImagePickerArchNameX64'), (Get-ResourceValue 'ImagePickerArchNameArm64')
    $pulled = 'example.invalid/podwin/pulled:fixture'

    $script:phase = 'create and connect the owned session'
    Connect-ImagePickerOwnedSession
    Assert-ImagePickerNoDispatch $observeTrace 'creating and connecting the session'
    Select-Navigation 'NavigateImages' 'Images navigation for the image picker'

    $script:phase = 'open the dialog on Safe starters with a damaged lists file'
    Open-ImagePickerDialog
    Assert-FocusedId 'ImagePickerFilter' 'the filter box takes the first focus on Safe starters'
    $openingChoice = Wait-ForUiOptional { Read-ImagePickerSource } 5000
    Write-Host "MEASURED: From reads '$openingChoice' when the dialog opens."
    if ($openingChoice -cne (Get-ResourceValue 'ImagePickerSourceStarters')) {
        throw 'The dialog did not open on Safe starters.'
    }
    if (By-Id 'ImagePullReference') { throw 'The reference box showed while Safe starters was chosen.' }
    Assert-ImagePickerReviewState $false 'before anything is chosen'
    Wait-ImagePickerReason (Get-ResourceValue 'ImagePickerReasonChoose')
    Wait-ImagePickerRows $allIds 'every starter of the catalog in the list'
    foreach ($pill in 'all', 'category_microsoft-dotnet', 'category_web-proxies', 'category_databases-caches', 'category_languages-tools', 'category_sandboxes-os') {
        $null = Wait-ForUi { By-Id "ImagePickerPill_$pill" } "the $pill pill"
    }
    if ((By-Id 'ImagePickerPill_pinned') -or (By-Id 'ImagePickerPill_recent')) { throw 'Pinned or Recent showed without an entry.' }
    $null = Wait-ForUi { Find-ImagePickerListsNotice } 'the notice about the damaged lists file'
    Assert-ImagePickerStartNewListWhole
    Reset-ImagePickerScroll
    $damagedPin = Wait-ForUi { By-Id "ImagePickerPin_$($nginx.id)" } 'the nginx pin button'
    if ($damagedPin.Current.IsEnabled) { throw 'A pin button was on while the lists file could not be written.' }
    $nginxName = @(
        $nginx.displayName,
        (Get-ResourceValue 'ImagePickerBadgeDockerOfficial'),
        ((Get-ResourceValue 'ImagePickerArchitectures') -f (Get-ResourceValue 'ImagePickerArchBoth')),
        $nginx.pullReference) -join ', '
    $null = Wait-ForUi {
        $row = By-Id "ImagePickerRow_$($nginx.id)"
        if ($row -and $row.Current.Name -ceq $nginxName) { $row }
    } 'the nginx row reading name, publisher, architectures and reference in that order'
    Assert-ImagePickerNoDispatch $observeTrace 'opening the dialog'
    Save-DetailsScreenshot 'image-picker-starters'

    $script:phase = 'filter and pills'
    Set-ImagePickerFilter 'postgres'
    Wait-ImagePickerRows @($postgres.id) 'only the postgres row for the filter'
    Set-ImagePickerFilter 'no such image'
    $null = Wait-ForUi { By-Id 'ImagePickerEmpty' } 'the message that no image matches'
    Set-ImagePickerFilter ''
    Wait-ImagePickerRows $allIds 'every starter again after the filter is cleared'
    Select-ImagePickerPill 'category_databases-caches'
    Wait-ImagePickerRows $databases 'the databases and caches rows for their pill'
    (By-Id 'ImagePickerPill_category_databases-caches').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x27)
    $null = Wait-ForUi {
        $next = By-Id 'ImagePickerPill_category_languages-tools'
        if ($next -and $next.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $next }
    } 'the Right arrow choosing the next pill'
    Assert-FocusedId 'ImagePickerPill_category_languages-tools' 'the focus following the Right arrow to the next pill'
    Select-ImagePickerPill 'all'
    Wait-ImagePickerRows $allIds 'every starter again for the All pill'
    # The notice about the damaged file sits between the filter box and the pills, and Start a new list is a tab stop in it, so Tab from
    # the filter box goes there. The pills are one tab stop, and the group has its name: the next Tab reaches the chosen pill, and the
    # one after it goes past the other pills to the first row.
    $pillGroup = Wait-ForUi { By-Id 'ImagePickerPills' } 'the group of category pills'
    if ($pillGroup.Current.Name -cne (Get-ResourceValue 'ImagePickerPills.AutomationProperties.Name')) {
        throw "The group of category pills is named '$($pillGroup.Current.Name)' instead of its resource text."
    }
    (By-Id 'ImagePickerFilter').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId 'ImagePickerStartNewList' 'Tab from the filter box reaching Start a new list in the notice'
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId 'ImagePickerPill_all' 'the next Tab reaching the chosen pill'
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId 'ImagePickerRow_' 'the Tab after that passing the other pills and reaching the first row' -Prefix
    Assert-ImagePickerNoDispatch $observeTrace 'the filter and the pills'

    $script:phase = 'choose with the keyboard and review'
    Set-ImagePickerFilter 'nginx'
    Wait-ImagePickerRows @($nginx.id) 'only the nginx row for the filter'
    (By-Id 'ImagePickerFilter').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x28)
    Assert-FocusedId 'ImagePickerRow_' 'the Down arrow moving from the filter to the row' -Prefix
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Wait-ImagePickerChosen $nginx.pullReference
    if (-not (By-Id 'ImagePullDialog')) { throw 'Enter on a row closed the dialog.' }
    Assert-ImagePickerReviewState $true 'after a row is chosen'
    Assert-ImagePickerNoDispatch $observeTrace 'Enter on a row'
    Assert-ImagePickerReviewOpensConsent $nginx.pullReference $null $observeTrace 'a starter'

    $script:phase = 'an image without a build for this PC'
    Open-ImagePickerDialog
    Wait-ImagePickerChosen $nginx.pullReference
    Set-ImagePickerFilter 'mssql'
    Wait-ImagePickerRows @($mssql.id) 'only the SQL Server row for the filter'
    Choose-ImagePickerRow $mssql.id
    Wait-ImagePickerChosen $mssql.pullReference
    $null = Wait-ForUi { By-Name $archShort } 'the short notice in the line above the buttons'
    Assert-ImagePickerNoticePlaced 'Safe starters'
    if (Find-ImagePickerTextContaining $archNotice) { throw 'The line above the buttons carried the architecture notice in full: only the review has it.' }
    Assert-ImagePickerReviewState $true 'for an image that has no build for this PC'
    Assert-ImagePickerReviewOpensConsent $mssql.pullReference $archNotice $observeTrace 'an x64-only image on ARM64'

    $script:phase = 'type a reference'
    Open-ImagePickerDialog
    Select-ImagePickerSource 'ImagePickerSourceDirect'
    $null = Wait-ForUi { By-Id 'ImagePullReference' } 'the reference box under Type a reference'
    $null = Wait-ForUi { By-Id 'ImagePullSignpost' } 'the signpost under Type a reference'
    if (By-Id 'ImagePickerFilter') { throw 'The filter box showed under Type a reference.' }
    Set-ImagePickerReference ''
    Wait-ImagePickerReason (Get-ResourceValue 'ImagePickerReasonEnter')
    Assert-ImagePickerReviewState $false 'for an empty reference'
    Set-ImagePickerReference 'https://bad reference'
    Wait-ImagePickerReason (Get-ResourceValue 'ImagePullDialogInvalidReference')
    Assert-ImagePickerReviewState $false 'for a reference that fails validation'
    Set-ImagePickerReference $prometheus.pullReference
    Wait-ImagePickerReason ((Get-ResourceValue 'ImagePickerBlockedReason') -f 'quay.io')
    Assert-ImagePickerReviewState $false 'for a registry that policy blocks'
    Set-ImagePickerReference $mssql.pullReference
    Wait-ImagePickerChosen $mssql.pullReference
    $null = Wait-ForUi { By-Name $archShort } 'the notice for a typed reference that a starter lists'
    Assert-ImagePickerNoticePlaced 'Type a reference'
    Assert-ImagePickerLayout 'Type a reference'
    Save-DetailsScreenshot 'image-picker-direct'
    Select-ImagePickerSource 'ImagePickerSourceStarters'
    $null = Wait-ForUi { By-Id 'ImagePickerList' } 'the Safe starters list after the switch'
    Wait-ImagePickerChosen $mssql.pullReference

    $script:phase = 'a blocked registry in the list'
    Set-ImagePickerFilter 'prometheus'
    Wait-ImagePickerRows @($prometheus.id) 'only the prometheus row for the filter'
    $blockedName = (Get-ResourceValue 'ImagePickerBlocked')
    $null = Wait-ForUi {
        $row = By-Id "ImagePickerRow_$($prometheus.id)"
        if ($row -and $row.Current.Name.EndsWith($blockedName, [StringComparison]::Ordinal)) { $row }
    } 'the prometheus row saying Blocked by your organization'
    Choose-ImagePickerRow $prometheus.id
    Wait-ImagePickerChosen $mssql.pullReference
    Assert-ImagePickerNoDispatch $observeTrace 'Enter on a blocked row'
    Set-ImagePickerFilter ''

    $script:phase = 'registries: first use, both answers and the way from a search to a tag'
    $mcr = Get-ResourceValue 'ImagePickerSourceMcr'
    $notReported = Get-ResourceValue 'ImagePickerNotReported'
    $digest = 'sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef'
    $liveTrace = $observeTrace
    Select-ImagePickerSource 'ImagePickerSourceMcr'
    Wait-ImagePickerText 'ImagePickerLiveIntro' ((Get-ResourceValue 'ImagePickerLiveIntroSearch') -f $mcr) "the introduction of $mcr"
    if (By-Id 'ImagePickerFilter') { throw 'The filter box showed under a registry.' }
    if (Find-ImagePickerFirstUse) { throw 'The first-use notice showed before anything was searched.' }
    Set-ImagePickerLiveQuery 'dotnet'
    Assert-ImagePickerNoDispatch $liveTrace 'choosing a registry and typing in its search box'
    Invoke-Button 'ImagePickerLiveSearch'
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the first-use notice'
    Assert-FocusedId 'ImagePickerNotNow' 'Not now takes the first focus in the notice'
    Wait-ImagePickerText 'ImagePickerFirstUseTitle' ((Get-ResourceValue 'ImagePickerFirstUseTitle') -f $mcr) 'the notice naming the registry'
    Wait-ImagePickerText 'ImagePickerFirstUseBody' (Get-ResourceValue 'ImagePickerFirstUseMcr') 'the notice saying what the registry receives'
    Wait-ImagePickerText 'ImagePickerFirstUseSaveNote' (Get-ResourceValue 'ImagePickerFirstUseNotSaved') 'the notice that a damaged file cannot keep the choice'
    if (By-Id 'ImagePickerLiveQuery') { throw 'The search box showed beside the first-use notice.' }
    Assert-ImagePickerLayout 'first-use notice'
    Save-DetailsScreenshot 'image-picker-registry-notice'
    Assert-ImagePickerNoDispatch $liveTrace 'the first-use notice'
    Invoke-Button 'ImagePickerNotNow'
    $null = Wait-ForUi { -not (Find-ImagePickerFirstUse) } 'the notice gone after Not now'
    Assert-FocusedId 'ImagePickerLiveQuery' 'the search box takes the focus back after Not now'
    Assert-ImagePickerNoDispatch $liveTrace 'Not now'
    Invoke-Button 'ImagePickerLiveSearch'
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the notice again for a registry that is still not allowed'
    Invoke-Button 'ImagePickerAllow'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerRepositoriesFound') -f 3) 'three repositories for dotnet'
    Wait-ImagePickerText 'ImagePickerLiveAllowed' ((Get-ResourceValue 'ImagePickerAllowedForNow') -f $mcr) 'the allowed line that holds for this dialog only'
    $liveTrace += ',lookup:mcr:search:dotnet:1'
    Assert-ImagePickerNoDispatch $liveTrace 'the first search after Allow'

    Open-ImagePickerRepository 'dotnet/aspnet'
    Wait-ImagePickerText 'ImagePickerTagsHeading' ((Get-ResourceValue 'ImagePickerTagsHeading') -f 'dotnet/aspnet') 'the heading of the tags'
    Wait-ImagePickerTagNames @('latest', '10.0', '9.0', '8.0', '6.0') 'the tags of dotnet/aspnet'
    $latestName = @('latest', ((Get-ResourceValue 'ImagePickerArchitectures') -f $notReported),
        ((Get-ResourceValue 'ImagePickerTagSize') -f $notReported), ((Get-ResourceValue 'ImagePickerTagUpdated') -f $notReported)) -join ', '
    Wait-ImagePickerTagRowName 'latest' $latestName 'the latest row reading tag, architectures, size and date in that order'
    $liveTrace += ',lookup:mcr:tags:dotnet/aspnet::1'
    Assert-ImagePickerNoDispatch $liveTrace 'opening a repository'
    Save-DetailsScreenshot 'image-picker-registry-tags'
    Set-ImagePickerLiveText 'ImagePickerTagFilter' '10' 'the tag filter box'
    Assert-ImagePickerNoDispatch $liveTrace 'typing in the tag filter'
    Invoke-Button 'ImagePickerApplyFilter'
    Wait-ImagePickerTagNames @('10.0') 'only 10.0 for the tag filter'
    $liveTrace += ',lookup:mcr:tags:dotnet/aspnet:10:1'
    Set-ImagePickerLiveText 'ImagePickerExactTag' '10.0' 'the exact tag box'
    Invoke-Button 'ImagePickerLookUpTag'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerTagFound') -f '10.0') 'the tag found by its exact name'
    $both = (Get-ResourceValue 'ImagePickerArchitectures') -f (Get-ResourceValue 'ImagePickerArchBoth')
    $null = Wait-ForUi {
        $row = Find-ImagePickerTagRow '10.0'
        if ($row -and $row.Current.Name.StartsWith("10.0, $both", [StringComparison]::Ordinal)) { $row }
    } 'the exact tag reporting x64 and ARM64'
    $liveTrace += ',lookup:mcr:tag:dotnet/aspnet:10.0'
    Choose-ImagePickerTag '10.0'
    Wait-ImagePickerChosen 'mcr.microsoft.com/dotnet/aspnet:10.0'
    # The digest is in the review, which people read before anything happens: the line above the buttons stays short.
    if (Find-ImagePickerTextContaining $digest) { throw 'The line above the buttons carried the digest: only the review has it.' }
    Assert-ImagePickerReviewState $true 'after a tag is chosen'
    Assert-ImagePickerNoDispatch $liveTrace 'Enter on a tag'
    Invoke-Button 'ImagePickerLiveBack'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerRepositoriesFound') -f 3) 'the repositories again after Back'
    Assert-ImagePickerNoDispatch $liveTrace 'Back to results'

    $script:phase = 'registries: no results, offline, rate limit, cancel and more'
    foreach ($case in @(
            @{ Text = 'none'; Expected = (Get-ResourceValue 'ImagePickerNoRepositories') },
            @{ Text = 'offline'; Expected = ((Get-ResourceValue 'ImagePickerFailOffline') -f $mcr) })) {
        Set-ImagePickerLiveQuery $case.Text
        Invoke-Button 'ImagePickerLiveSearch'
        Wait-ImagePickerLiveStatus $case.Expected "the answer for '$($case.Text)'"
        if (@(Get-ImagePickerRows 'ImagePickerRepositoryList').Count -ne 0) { throw "Rows showed for the answer '$($case.Text)'." }
        $liveTrace += ",lookup:mcr:search:$($case.Text):1"
        Assert-ImagePickerNoDispatch $liveTrace "the search for '$($case.Text)'"
    }
    # The search that failed changes nothing about the tag that was chosen before it, and the line says so.
    Wait-ImagePickerStillChosen 'mcr.microsoft.com/dotnet/aspnet:10.0'
    Assert-ImagePickerReviewState $true 'for the earlier choice after a search that failed'
    Assert-ImagePickerTextWhole 'ImagePickerLiveStatus' 'the offline message'
    Assert-ImagePickerLayout 'offline message'
    Save-DetailsScreenshot 'image-picker-registry-error'
    Set-ImagePickerLiveQuery 'limit'
    Invoke-Button 'ImagePickerLiveSearch'
    $rateLimitedFormat = Get-ResourceValue 'ImagePickerFailRateLimitedAt'
    $rateLimitedStart = $rateLimitedFormat.Substring(0, $rateLimitedFormat.IndexOf('{1}', [StringComparison]::Ordinal)) -f $mcr
    Wait-ImagePickerLiveStatusStarting $rateLimitedStart 'the rate limit with the time to try again'
    $liveTrace += ',lookup:mcr:search:limit:1'
    Assert-ImagePickerNoDispatch $liveTrace 'the rate-limited search'

    $working = (Get-ResourceValue 'ImagePickerWorkingSearch') -f $mcr
    $canceled = (Get-ResourceValue 'ImagePickerLookupCanceled') -f $mcr
    Set-ImagePickerLiveQuery 'slow'
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus $working 'the search that waits for an answer'
    $null = Wait-ForUi { By-Id 'ImagePickerLiveCancel' } 'Cancel search while a search runs'
    Invoke-Button 'ImagePickerLiveCancel'
    Wait-ImagePickerLiveStatus $canceled 'the search canceled'
    $null = Wait-ForUi { -not (By-Id 'ImagePickerLiveCancel') } 'Cancel search gone once nothing runs'
    $liveTrace += ',lookup:mcr:search:slow:1'
    Assert-ImagePickerNoDispatch $liveTrace 'Cancel search, and no retry afterwards'
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus $working 'the search that waits again'
    (By-Id 'ImagePickerLiveQuery').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    Wait-ImagePickerLiveStatus $canceled 'Escape canceling the search'
    if (-not (By-Id 'ImagePullDialog')) { throw 'Escape closed the dialog instead of canceling the search.' }
    $liveTrace += ',lookup:mcr:search:slow:1'
    Assert-ImagePickerNoDispatch $liveTrace 'Escape on a running search'
    # Escape stops a running search wherever the focus is in the dialog: here on Cancel search, which goes with the search and
    # hands the focus to Search, and on the From choice. The dialog stays open both times.
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus $working 'the search that waits for Escape on Cancel search'
    (Wait-ForUi { By-Id 'ImagePickerLiveCancel' } 'Cancel search while the search waits').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    Wait-ImagePickerLiveStatus $canceled 'Escape on Cancel search stopping the search'
    if (-not (By-Id 'ImagePullDialog')) { throw 'Escape on Cancel search closed the dialog instead of stopping the search.' }
    Assert-FocusedId 'ImagePickerLiveSearch' 'Search takes the focus when Escape stops the search from Cancel search'
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus $working 'the search that waits for Escape on the From choice'
    (Wait-ForUi { By-Id 'ImagePullSource' } 'the From choice while the search waits').SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    Wait-ImagePickerLiveStatus $canceled 'Escape on the From choice stopping the search'
    if (-not (By-Id 'ImagePullDialog')) { throw 'Escape on the From choice closed the dialog instead of stopping the search.' }
    $liveTrace += ',lookup:mcr:search:slow:1,lookup:mcr:search:slow:1'
    Assert-ImagePickerNoDispatch $liveTrace 'Escape on Cancel search and on the From choice'

    Set-ImagePickerLiveQuery 'many'
    # A person who holds Enter in the search box searches once. A repeat of the held key would cancel this search and send it again.
    (By-Id 'ImagePickerLiveQuery').SetFocus()
    Send-HeldKey ([uint16] 0x0D)
    Wait-ImagePickerLiveStatus (((Get-ResourceValue 'ImagePickerRepositoriesFound') -f 100) + ' ' + (Get-ResourceValue 'ImagePickerMoreAvailable')) 'the first 100 repositories and a way to show more'
    $liveTrace += ',lookup:mcr:search:many:1'
    Assert-ImagePickerNoDispatch $liveTrace 'a held Enter in the search box: one search, not one for every repeat'
    # Space presses Show more the same way: one page for a held key.
    $more = Wait-ForUi { By-Id 'ImagePickerRepositoriesMore' } 'Show more'
    $more.SetFocus()
    Send-HeldKey ([uint16] 0x20)
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerRepositoriesFound') -f 120) 'all 120 repositories after Show more'
    $null = Wait-ForUi { -not (By-Id 'ImagePickerRepositoriesMore') } 'Show more gone when nothing more is left'
    $liveTrace += ',lookup:mcr:search:many:2'
    Assert-ImagePickerNoDispatch $liveTrace 'a held Space on Show more: one page, not one for every repeat'

    $script:phase = 'registries: a tag with no build for this PC'
    Set-ImagePickerLiveQuery 'mssql'
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerRepositoriesFound') -f 1) 'one repository for mssql'
    Open-ImagePickerRepository 'mssql/server'
    Wait-ImagePickerTagNames @('2022-latest', '2019-latest') 'the tags of mssql/server'
    Set-ImagePickerLiveText 'ImagePickerExactTag' '2022-latest' 'the exact tag box'
    Invoke-Button 'ImagePickerLookUpTag'
    $x64Only = (Get-ResourceValue 'ImagePickerArchitectures') -f (Get-ResourceValue 'ImagePickerArchX64Only')
    $null = Wait-ForUi {
        $row = Find-ImagePickerTagRow '2022-latest'
        if ($row -and $row.Current.Name.StartsWith("2022-latest, $x64Only", [StringComparison]::Ordinal)) { $row }
    } 'the exact tag reporting x64 only'
    Choose-ImagePickerTag '2022-latest'
    Wait-ImagePickerChosen 'mcr.microsoft.com/mssql/server:2022-latest'
    $null = Wait-ForUi { By-Name $archShort } 'the short notice for a tag that the registry reported'
    if (Find-ImagePickerTextContaining $digest) { throw 'The line above the buttons carried the digest beside the notice: only the review has it.' }
    $liveTrace += ',lookup:mcr:search:mssql:1,lookup:mcr:tags:mssql/server::1,lookup:mcr:tag:mssql/server:2022-latest'
    Assert-ImagePickerNoDispatch $liveTrace 'a tag that the registry reported'
    Assert-ImagePickerLayout "$mcr tags"
    Assert-ImagePickerNoticePlaced "$mcr tags"
    Assert-ImagePickerOneWholeRow "$mcr tags" 'ImagePickerTagList'
    Save-DetailsScreenshot 'image-picker-registry-results'
    Assert-ImagePickerTagReview @($archNotice, ((Get-ResourceValue 'ImagePullConfirmationDigest') -f $digest)) $liveTrace 'a tag that has no build for this PC'

    $script:phase = 'start a new list, pin and unpin'
    Open-ImagePickerDialog
    Invoke-Button 'ImagePickerStartNewList'
    $null = Wait-ForUi { -not (Find-ImagePickerListsNotice) } 'the lists notice gone after Start a new list'
    Assert-FocusedId 'ImagePickerFilter' 'the filter box takes the focus back when the notice and its button are gone'
    $pinName = (Get-ResourceValue 'ImagePickerPinName') -f $nginx.displayName
    $unpinName = (Get-ResourceValue 'ImagePickerUnpinName') -f $nginx.displayName
    $pin = Wait-ForUi {
        $element = By-Id "ImagePickerPin_$($nginx.id)"
        if ($element -and $element.Current.IsEnabled -and $element.Current.Name -ceq $pinName) { $element }
    } 'the nginx pin button on once the list is new'
    $pin.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'ImagePickerPill_pinned' } 'the Pinned pill after a pin'
    Select-ImagePickerPill 'pinned'
    Wait-ImagePickerRows @($nginx.id) 'only the pinned row for the Pinned pill'
    Save-DetailsScreenshot 'image-picker-pinned'
    $pin = Wait-ForUi {
        $element = By-Id "ImagePickerPin_$($nginx.id)"
        if ($element -and $element.Current.Name -ceq $unpinName) { $element }
    } 'the nginx pin button offering Unpin on the Pinned pill'
    $pin.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'ImagePickerPill_pinned') } 'the Pinned pill gone after the last unpin'
    Wait-ImagePickerRows $allIds 'every starter again once Pinned is gone'
    Assert-ImagePickerNoDispatch $liveTrace 'pinning'
    Close-ImagePickerDialog
    Assert-ImagePickerNoDispatch $liveTrace 'Cancel on the dialog'

    $script:phase = 'registries: Docker Hub, take back, a blocked registry and leaving the choice'
    $hub = Get-ResourceValue 'ImagePickerSourceDockerHub'
    Open-ImagePickerDialog
    # The new list forgot what the damaged file let the last dialog use, so the registry asks again, and now it can keep the answer.
    Select-ImagePickerSource 'ImagePickerSourceMcr'
    Set-ImagePickerLiveQuery 'dotnet'
    Invoke-Button 'ImagePickerLiveSearch'
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the first-use notice again after the new list'
    if (By-Id 'ImagePickerFirstUseSaveNote') { throw 'The notice said that the choice could not be saved after a new list was started.' }
    Invoke-Button 'ImagePickerNotNow'
    Assert-ImagePickerNoDispatch $liveTrace 'the notice after a new list'

    Select-ImagePickerSource 'ImagePickerSourceDockerHub'
    Wait-ImagePickerText 'ImagePickerLiveIntro' ((Get-ResourceValue 'ImagePickerLiveIntroLookUp') -f $hub) 'the introduction saying that Docker Hub has no search'
    $lookUp = Wait-ForUi { By-Id 'ImagePickerLiveSearch' } 'the Look up button'
    if ($lookUp.Current.Name -cne (Get-ResourceValue 'ImagePickerActionLookUp')) { throw 'Docker Hub offered Search instead of Look up.' }
    Set-ImagePickerLiveQuery 'nginx'
    # Enter in the box shows the notice, and the focus moves to Not now while the key may still be down. The repeats of that key
    # and its release must not press Not now: the notice stays until the person answers it.
    (By-Id 'ImagePickerLiveQuery').SetFocus()
    Send-HeldKey ([uint16] 0x0D)
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the first-use notice for Docker Hub'
    Start-Sleep -Milliseconds 500
    if (-not (Find-ImagePickerFirstUse)) { throw 'A held Enter pressed Not now: the first-use notice went away without an answer.' }
    Assert-FocusedId 'ImagePickerNotNow' 'Not now keeps the focus after a held Enter'
    Wait-ImagePickerText 'ImagePickerFirstUseBody' (Get-ResourceValue 'ImagePickerFirstUseDockerHub') 'the notice naming the three hosts of Docker Hub'
    $allow = Wait-ForUi { By-Id 'ImagePickerAllow' } 'Allow and look up'
    if ($allow.Current.Name -cne (Get-ResourceValue 'ImagePickerAllowLookUp')) { throw 'The notice of Docker Hub offered Allow and search instead of Allow and look up.' }
    Assert-ImagePickerNoDispatch $liveTrace 'the notice of Docker Hub'
    Invoke-Button 'ImagePickerAllow'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerTagsFound') -f 3) 'three tags for nginx'
    $sixHours = (Get-ResourceValue 'ImagePickerWindowHours') -f 6
    Wait-ImagePickerText 'ImagePickerAllowance' ((Get-ResourceValue 'ImagePickerAllowanceLeftIn') -f 87, 100, $sixHours) 'the remaining anonymous pulls, what they count and the window'
    Wait-ImagePickerText 'ImagePickerLiveAllowed' ((Get-ResourceValue 'ImagePickerAllowedStatus') -f $hub) 'Docker Hub allowed, and kept in the lists'
    if (By-Id 'ImagePickerTagFilter') { throw 'Docker Hub offered a tag filter that it does not have.' }
    if (By-Id 'ImagePickerLiveBack') { throw 'Docker Hub offered Back to results for a search that it does not have.' }
    $liveTrace += ',lookup:hub:tags:nginx::1,lookup:hub:allowance'
    Assert-ImagePickerNoDispatch $liveTrace 'the first Look up after Allow'
    Set-ImagePickerLiveText 'ImagePickerExactTag' 'alpine' 'the exact tag box'
    Invoke-Button 'ImagePickerLookUpTag'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerTagFound') -f 'alpine') 'the tag of Docker Hub found by its exact name'
    $liveTrace += ',lookup:hub:tag:nginx:alpine'
    Choose-ImagePickerTag 'legacy-amd64'
    Wait-ImagePickerChosen 'docker.io/library/nginx:legacy-amd64'
    $null = Wait-ForUi { By-Name $archShort } 'the short notice for the x64-only tag of Docker Hub'
    Assert-ImagePickerNoDispatch $liveTrace 'a tag of Docker Hub'
    Set-ImagePickerLiveQuery 'nothing'
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerFailNotFoundRepository') -f $hub) 'the answer for an unknown repository'
    if (By-Id 'ImagePickerTagList') { throw 'The tags of the last repository stayed after an unknown repository was looked up.' }
    $liveTrace += ',lookup:hub:tags:nothing::1'
    Assert-ImagePickerNoDispatch $liveTrace 'an unknown repository'

    Close-ImagePickerDialog
    Open-ImagePickerDialog
    Select-ImagePickerSource 'ImagePickerSourceDockerHub'
    Wait-ImagePickerText 'ImagePickerLiveAllowed' ((Get-ResourceValue 'ImagePickerAllowedStatus') -f $hub) 'the permission remembered when the dialog opens again'
    Set-ImagePickerLiveQuery 'nginx'
    # One Look up at Docker Hub is three requests, so a repeat of a held Enter would send all three again.
    (By-Id 'ImagePickerLiveQuery').SetFocus()
    Send-HeldKey ([uint16] 0x0D)
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerTagsFound') -f 3) 'the tags with no notice for a registry that was allowed'
    if (Find-ImagePickerFirstUse) { throw 'The first-use notice showed again for a registry that was allowed.' }
    $liveTrace += ',lookup:hub:tags:nginx::1,lookup:hub:allowance'
    Assert-ImagePickerNoDispatch $liveTrace 'a held Enter in the Look up box: one Look up, not one for every repeat'
    Invoke-Button 'ImagePickerTakeBack'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerTakenBack') -f $hub) 'the status after the permission is taken back'
    $null = Wait-ForUi { -not (By-Id 'ImagePickerLiveAllowed') } 'the allowed line gone after Take back'
    if (By-Id 'ImagePickerTagList') { throw 'The tags stayed after the permission was taken back.' }
    Invoke-Button 'ImagePickerLiveSearch'
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the first-use notice again after Take back'
    Invoke-Button 'ImagePickerNotNow'
    Assert-ImagePickerNoDispatch $liveTrace 'taking the permission back'

    Select-ImagePickerSource 'ImagePickerSourceQuay'
    $null = Wait-ForUi { Find-ImagePickerLiveBlocked } 'the notice that policy blocks quay.io'
    $null = Wait-ForUi { Find-ImagePickerTextContaining ((Get-ResourceValue 'ImagePickerLiveBlockedReason') -f 'quay.io') } 'the reason that quay.io is blocked'
    if ((By-Id 'ImagePickerLiveQuery') -or (By-Id 'ImagePickerLiveSearch')) { throw 'A registry that policy blocks offered a search.' }
    Assert-ImagePickerNoDispatch $liveTrace 'a registry that policy blocks'

    Select-ImagePickerSource 'ImagePickerSourceMcr'
    Set-ImagePickerLiveQuery 'slow'
    Invoke-Button 'ImagePickerLiveSearch'
    $null = Wait-ForUi { Find-ImagePickerFirstUse } 'the notice for the registry that was not allowed yet'
    Invoke-Button 'ImagePickerAllow'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerWorkingSearch') -f $mcr) 'the search that waits'
    Select-ImagePickerSource 'ImagePickerSourceStarters'
    $null = Wait-ForUi { By-Id 'ImagePickerList' } 'Safe starters after the person left the registry'
    Select-ImagePickerSource 'ImagePickerSourceMcr'
    $null = Wait-ForUi { By-Id 'ImagePickerLiveQuery' } 'the search box of the registry once more'
    if (By-Id 'ImagePickerLiveStatus') { throw 'A search that leaving the choice canceled still had a status when the person came back.' }
    if (By-Id 'ImagePickerLiveCancel') { throw 'Cancel search showed for a search that leaving the choice had canceled.' }
    $liveTrace += ',lookup:mcr:search:slow:1'
    Assert-ImagePickerNoDispatch $liveTrace 'leaving the choice while a search waits'
    # While a search waits, the first Escape stops it and the next one closes the dialog.
    Invoke-Button 'ImagePickerLiveSearch'
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerWorkingSearch') -f $mcr) 'the search that waits for the two Escapes'
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    Wait-ImagePickerLiveStatus ((Get-ResourceValue 'ImagePickerLookupCanceled') -f $mcr) 'the first Escape stopping the search'
    if (-not (By-Id 'ImagePullDialog')) { throw 'The first Escape closed the dialog while a search waited.' }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id 'ImagePullDialog') -and -not (By-Id 'ImagePickerScroll') } 'the next Escape closing the dialog'
    $liveTrace += ',lookup:mcr:search:slow:1'
    Assert-ImagePickerNoDispatch $liveTrace 'the two Escapes, and closing the dialog'

    $script:phase = 'the trial of a starter whose image is on this PC'
    $alpine = @($items | Where-Object { $_.id -ceq 'alpine-latest' })[0]
    if (-not $alpine -or $alpine.sandboxFriendly -ne $true) {
        throw 'The shipped catalog lacks Alpine Linux marked for the sandbox trial, which the image picker journey uses.'
    }
    Open-ImagePickerDialog
    Wait-ImagePickerRows $allIds 'every starter in the list before the link to the trial is looked for'
    # Only the image of Alpine Linux is on this PC, and the catalog marks it for the trial: its row has the link, named after the
    # starter and keeping the words of its text, and no other row has one.
    $trialName = (Get-ResourceValue 'ImagePickerTrialName') -f $alpine.displayName
    $link = Wait-ForUi {
        $candidate = By-Id "ImagePickerTrial_$($alpine.id)"
        if ($candidate -and $candidate.Current.Name -ceq $trialName) { $candidate }
    } 'the link to the trial under Alpine Linux, named after the starter'
    $linkText = (Get-ResourceValue 'ImagePickerTryInSandbox.Content').TrimEnd([char]0x2026)
    if (-not $trialName.StartsWith($linkText, [StringComparison]::Ordinal)) {
        throw "The name of the link ('$trialName') does not keep the words of its text ('$linkText')."
    }
    $others = @($items | Where-Object { $_.id -cne $alpine.id -and (By-Id "ImagePickerTrial_$($_.id)") } | ForEach-Object { $_.id })
    if ($others.Count -gt 0) { throw "These starters offered the trial although their image is not on this PC: $($others -join ', ')." }
    Assert-ImagePickerNoDispatch $liveTrace 'the link to the trial on the screen'
    Show-Element $link
    $link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    # The dialog closes without a pull, and the trial that the link started shows its own review, which is canceled here.
    $null = Wait-ForUi { -not (By-Id 'ImagePullDialog') -and -not (By-Id 'ImagePickerScroll') } 'the Pull image dialog closed by the link'
    $null = Wait-HumanTrialAppearance 'IHumanSandboxTrialConfirmation' 'the review of the trial that the link started'
    Invoke-Button 'CloseButton'
    $null = Wait-HumanTrialAppearance 'HumanSandboxTrialDialog' 'the result of the canceled trial that the link started'
    Assert-HumanTrialStatus (Get-ResourceValue 'HumanSandboxTrialCanceled') 'the canceled trial that the link started'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'HumanSandboxTrialDialog') } 'the result of the trial to close'
    # The trial read the image and nothing else: the calls have grown by the ones that name it, by PodWin's own look at what WSLc
    # can do before it inspects (gate:Inspect), and by no pull and no other change.
    $afterTrial = Wait-ForUi {
        $reported = Get-ImagePickerTrace
        if ($reported -and $reported.StartsWith("$liveTrace,", [StringComparison]::Ordinal) -and
            $reported.Contains(',owned:image-inspect')) { $reported }
    } 'the calls that read the image of the trial'
    Start-Sleep -Milliseconds 1000
    $afterTrial = Get-ImagePickerTrace
    if (-not $afterTrial -or -not $afterTrial.StartsWith("$liveTrace,", [StringComparison]::Ordinal) -or
        $afterTrial.Substring($liveTrace.Length) -notmatch '^(,(gate:Inspect|info|owned:image-inspect))+$') {
        throw "The trial that the link started did more than read its image: the calls are '$afterTrial', after '$liveTrace'."
    }
    $liveTrace = $afterTrial
    Assert-ImagePickerNoDispatch $liveTrace 'the trial that the link started'
    Assert-ImageUpdatesJourney $liveTrace
    $liveTrace = $script:imageUpdatesTrace
    $pullTrace = "$liveTrace,owned:image-pull"

    $script:phase = 'a pull is remembered as recent'
    Open-ImagePickerDialog
    Select-ImagePickerSource 'ImagePickerSourceDirect'
    Set-ImagePickerReference $pulled
    Wait-ImagePickerChosen $pulled
    Invoke-Button 'ImagePullStart'
    $consentTitle = Get-ResourceValue 'ImagePullConfirmationTitle'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'pull consent title (the pull that is remembered)'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Name (Get-OutcomeText 'ImagePullOutcomeSucceededTitle') } 'the pull completion status'
    Assert-ImagePickerNoDispatch $pullTrace 'the one confirmed pull'
    Open-ImagePickerDialog
    $null = Wait-ForUi { By-Id 'ImagePickerPill_recent' } 'the Recent pill after a finished pull'
    Select-ImagePickerPill 'recent'
    Wait-ForUi { @(Get-ImagePickerRows).Count -eq 1 } 'only the pulled image under Recent' | Out-Null
    $null = Wait-ForUi { Find-DescendantByExactName (@(Get-ImagePickerRows)[0]) $pulled } 'the pulled image named in its Recent row'
    $pulledOn = ((Get-ResourceValue 'ImagePickerPulledOn') -split '\{0\}')[0]
    $null = Wait-ForUi { Find-ImagePickerTextContaining $pulledOn } 'the date of the pull in its Recent row'
    Select-ImagePickerPill 'all'
    Wait-ImagePickerRows $allIds 'every starter again for the All pill'

    $script:phase = 'layout in each theme'
    foreach ($theme in 'Light', 'Dark') {
        Close-ImagePickerDialog
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateImages' "Images navigation ($($theme.ToLowerInvariant()))"
        Open-ImagePickerDialog
        Choose-ImagePickerRow $nginx.id
        Wait-ImagePickerChosen $nginx.pullReference
        Assert-ImagePickerLayout "Safe starters ($theme)"
        Assert-ImagePickerOneWholeRow "Safe starters ($theme)"
        Save-DetailsScreenshot "image-picker-$($theme.ToLowerInvariant())"
    }
    Close-ImagePickerDialog
    Assert-ImagePickerNoDispatch $pullTrace 'the whole image picker journey'
    # The policy of this fixture sets only a list of registries, so Environment is where the other two say Not configured.
    $script:phase = 'Environment says Not configured for the policies that are not set'
    Assert-ManagedPolicyNotConfigured
    Assert-ImagePickerNoDispatch $pullTrace 'the visit to Environment'
    Write-Host 'PASS: Safe starters, Type a reference, filter, pills, pin, recent, policy and architecture notices filled in the reference only; the review stayed the only way to pull.'
}
