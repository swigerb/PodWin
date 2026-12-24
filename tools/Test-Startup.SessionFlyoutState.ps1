function Test-ElementText($element, [string] $text) {
    if ($null -eq $element) { return $false }
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    return $null -ne $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-OutcomeText([string] $Key) { Get-ExpectedUiText (Get-ResourceValue $Key) }

# WinUI names the severity icon of an InfoBar for people who can't see it, for example "Warning icon". The name is WinUI's own text, in
# the language of the run (the pseudo-locale only changes the text of PodWin, so it stays English), and only the English names are
# known here. A run in another language proves the texts and the layout of PodWin; the severity is proved by the runs in English and
# by the tests of the view models, so there the bar has to be there, and no more is asked of its icon.
function Test-OutcomeSeverity($Bar, [string] $Severity) {
    if ((Get-SmokeResourceLanguage) -notlike 'en*') { return $null -ne $Bar }
    Test-ElementText $Bar "$Severity icon"
}

# What a result on the Images page has to show depends on the room it has. The rule is on ImagesVerticalBudget; these are
# the modes that the harness checks it in.
#   Pair:   the buttons that made the result and the whole result are in view together. In English, the default window
#           has the room for that at every text size.
#   Whole:  the whole result with its own action (Refresh inventory) is in view, and the buttons that made it may be
#           scrolled out of view. The smallest window at 200% text has no room for them as well, but a short English
#           result still fits whole. So does every result in any language at the default window; there, only the
#           failed pull in German and Japanese is too long for its buttons to stay in view with it.
#   First:  the pair, or else the result from the top of the view, with its action within reach. For a result that the
#           page can't show whole, and only at the smallest window: the default window has the room in every language.
#   Legacy: the text of the result and its action are in view together. Below 200% text nothing more is asked.
#   Top:    for a page that has no buttons to keep with its result (Volumes, Containers, Networks): the whole result with
#           its action, or else its text from the top of the view with its action within reach. Their controls get a share
#           of the page, so at the smallest window at 200% text a long result, in a language with long words, can be taller
#           than the room. In English the result fits there, and the Legacy check stands.
function Get-OutcomeFramingMode(
    [double] $TextScale, [double] $WindowWidthDip, [bool] $English, [bool] $Short) {
    $smallest = $WindowWidthDip -lt 1000
    if (-not $smallest) {
        if ($English) { return 'Pair' }
        # The default window shows the whole result in every language. The relaxed 'First' check is for the smallest
        # window only, where a result may be longer than the room.
        if ($TextScale -lt 2) { return 'Legacy' }
        return 'Whole'
    }
    if ($TextScale -lt 2) { return 'Legacy' }
    if ($English -and $Short) { return 'Whole' }
    'First'
}

function Get-OutcomeFramingModeWithoutButtons(
    [double] $TextScale, [double] $WindowWidthDip, [bool] $English, [bool] $Short) {
    if ($WindowWidthDip -ge 1000 -or $TextScale -lt 2 -or ($English -and $Short)) { return 'Legacy' }
    'Top'
}

# The buttons that a result of this operation is shown with, and the height that one of them has when it is whole.
# Short is a result that the smallest window still shows whole in English: every one but a failed pull. A page whose
# result has no buttons to keep with it passes none (see Top above).
function New-OutcomeFraming([string[]] $ButtonIds, [double] $WholeButtonHeight, [switch] $Short) {
    [pscustomobject]@{ ButtonIds = $ButtonIds; WholeButtonHeight = $WholeButtonHeight; Short = [bool] $Short }
}

# The framing of a result on a page that has no buttons to keep with it: Volumes, Containers and Networks. Every result
# there fits whole at the smallest window in English.
function New-OutcomeFramingWithoutButtons { New-OutcomeFraming @() 0 -Short }

function Get-OutcomeFramingNow($Framing) {
    if (-not $Framing) { return 'Legacy' }
    $scale = Get-NativeScale
    $widthDip = $window.Current.BoundingRectangle.Width / $scale.Rasterization
    $english = -not $PseudoLocale -and ((-not $Language) -or $Language -like 'en*')
    if (@($Framing.ButtonIds).Count -eq 0) {
        return Get-OutcomeFramingModeWithoutButtons $scale.Text $widthDip $english $Framing.Short
    }
    Get-OutcomeFramingMode $scale.Text $widthDip $english $Framing.Short
}

# The last line of the text of a result is never cut off, whatever the padding below it is. UI Automation reports a
# character's area as far as it is drawn, so the area of the last character is whole only if its line is: a line that
# is cut off gives no area, an area outside the view, or one that is shorter than the lines above it. An element without
# a text pattern has only its bounds, which the caller checks.
function Test-OutcomeLastLineWhole($TextElement, $View) {
    if (-not $TextElement) { return $false }
    $pattern = $null
    if (-not $TextElement.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $pattern)) {
        return $true
    }
    $document = $pattern.DocumentRange
    $length = $document.GetText(-1).TrimEnd().Length
    if ($length -eq 0) { return $false }
    $areas = @((Get-TextCharacterRange $document ($length - 1)).GetBoundingRectangles() | Where-Object { -not $_.IsEmpty })
    if ($areas.Count -eq 0) { return $false }
    $lineHeight = (@($document.GetBoundingRectangles() | Where-Object { -not $_.IsEmpty } | ForEach-Object { $_.Height }) |
        Measure-Object -Maximum).Maximum
    @($areas | Where-Object { -not (Test-RectInside $_ $View) -or $_.Height -lt 0.8 * $lineHeight }).Count -eq 0
}

# How far the bar ends below its last part, and the least of it that must show. InfoBar lays its title, message and
# action button out in one line when they fit (a short result at 100% text), and the button then sits beside the text,
# centered in a bar that has 8 DIP of padding above and below the button. When they don't fit, the button is below the
# text, with 18 DIP left under it. A result without a button leaves 14 DIP under its last line of text. UI Automation
# reports only the visible part of an element, so a bar that is cut off ends closer to its last part than that. A bar
# that ends less than 6, 12 or 8 DIP below them is cut off. The rest is padding, never text or a button: a result may
# lose 2 of the 8, 6 of the 18 and 6 of the 14 DIP of padding. The caller checks that the text and the button are whole.
# The layouts are told apart by where the button is: beside the text it starts above the text's bottom, and below the
# text it starts under it.
function Get-OutcomeBottomGap($Bar, $Last, $Text, [bool] $LastIsButton, [double] $Raster) {
    if (-not $Last) { return [pscustomobject]@{ Beside = $false; GapDip = -1.0; LeastDip = 8.0 } }
    $beside = [bool] ($LastIsButton -and $Text -and
        $Last.Current.BoundingRectangle.Top -lt $Text.Current.BoundingRectangle.Bottom)
    [pscustomobject]@{
        Beside = $beside
        GapDip = ($Bar.Current.BoundingRectangle.Bottom - $Last.Current.BoundingRectangle.Bottom) / $Raster
        LeastDip = if ($beside) { 6.0 } elseif ($LastIsButton) { 12.0 } else { 8.0 }
    }
}

# Where the nearest scroll viewer of a result is scrolled to, in DIP: its offset, its viewport and the extent of its content.
# UI Automation gives the offset as a percent of what can be scrolled and the viewport as a percent of the content. Null where
# the viewer says nothing, such as a page without one.
function Get-OutcomeScrollState($Viewer, [double] $Raster) {
    if (-not $Viewer) { return $null }
    # What a failed run prints must never fail a check that would have passed: a viewer that can't say is no reading.
    try {
        $pattern = $null
        if (-not $Viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) { return $null }
        $viewport = $Viewer.Current.BoundingRectangle.Height / $Raster
        $size = $pattern.Current.VerticalViewSize
        $extent = if ($size -gt 0) { $viewport * 100 / $size } else { $viewport }
        $percent = $pattern.Current.VerticalScrollPercent
        [pscustomobject]@{
            OffsetDip = if ($percent -ge 0) { $percent / 100 * ($extent - $viewport) } else { 0.0 }
            ViewportDip = $viewport
            ExtentDip = $extent
        }
    }
    catch { $null }
}

function Get-OutcomeElementDip($Element, [double] $Raster) {
    if ($Element) { $Element.Current.BoundingRectangle.Height / $Raster } else { [double]::NaN }
}

# How many DIP of its content a scroll viewer shows, as the app publishes it. Null where the app says nothing about this viewer,
# and where it said so before the last layout: that height doesn't fit the share of the content that UI Automation has in view.
function Get-OutcomeShownHeight($Viewer) {
    $title = By-Id 'PageTitle'
    $pattern = $null
    if (-not $title -or
        -not $Viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) { return $null }
    $id = [regex]::Escape($Viewer.Current.AutomationId)
    $match = [regex]::Match([string] $title.Current.ItemStatus,
        "(?:\||;Scrolls=)${id}:Viewport=[0-9.]+x(?<Shown>[0-9.]+),Extent=[0-9.]+x(?<Extent>[0-9.]+),")
    if (-not $match.Success) { return $null }
    $shown = [double]::Parse($match.Groups['Shown'].Value, [Globalization.CultureInfo]::InvariantCulture)
    $extent = [double]::Parse($match.Groups['Extent'].Value, [Globalization.CultureInfo]::InvariantCulture)
    if ($shown -le 0 -or $extent -le 0 -or
        [Math]::Abs(100 * $shown / $extent - $pattern.Current.VerticalViewSize) -gt 1) { return $null }
    $shown
}

# The part of a page that its scroll viewer shows. The rectangle of UI Automation can be taller than that. On Volumes at 200%
# text it starts 54 DIP above the viewer, because WinUI calls a drop-down list that is scrolled out of sight on screen, and on
# Images it ends 58 DIP below it. The app publishes the height that the viewer shows, so the view is that height at the upper or
# at the lower edge. The bar tells which one: UI Automation reports only the part of it that shows, and that is inside the view.
# A bar in the middle fits both. It says nothing then, and the rectangle stays as it is.
function Get-OutcomeView($Chain, $Bar, [double] $Raster) {
    $view = $Chain.Rect
    $viewer = @($Chain.Viewers) | Select-Object -First 1
    if (-not $viewer -or $view.IsEmpty) { return $view }
    $shown = Get-OutcomeShownHeight $viewer
    if (-not $shown -or $shown * $Raster -ge $view.Height) { return $view }
    $height = $shown * $Raster
    $holdsTheBar = @(@($view.Top, ($view.Bottom - $height)) |
        ForEach-Object { [System.Windows.Rect]::new($view.Left, $_, $view.Width, $height) } |
        Where-Object { Test-RectInside $Bar.Current.BoundingRectangle $_ })
    if ($holdsTheBar.Count -eq 1) { $holdsTheBar[0] } else { $view }
}

# Where a result and the buttons of its operation are right now. Nothing is scrolled. UI Automation reports only the
# visible part of an element, so a part that is cut off is shorter than a whole one. The bar's bottom edge is read as
# Get-OutcomeBottomGap says, and the last line of the text has to be whole whatever the padding is (LastLineWhole). The
# heights, the place of the bar and the scroll state are not judged: they are what a failed run prints
# (Format-OutcomeFramingDetail).
function Read-OutcomeFraming([string] $Id, [string] $Title, [string] $Message, $Framing, [bool] $OffersRefresh) {
    try {
        $bar = By-Id $Id
        if (-not $bar) { return $null }
        $scale = Get-NativeScale
        $raster = $scale.Rasterization
        $lineHeight = 14 * [Math]::Max(1, $scale.Text) * $raster
        $chain = Get-ViewportChain $bar { By-Id $Id } "the $Id result"
        $view = Get-OutcomeView $chain $bar $raster
        $titleElement = Find-DescendantByExactName $bar $Title
        $messageElement = Find-DescendantByExactName $bar $Message
        $refresh = if ($OffersRefresh) { By-Id "${Id}Refresh" } else { $null }
        $last = if ($OffersRefresh) { $refresh } else { $messageElement }
        $gap = Get-OutcomeBottomGap $bar $last $messageElement ([bool] $OffersRefresh) $raster
        $buttonReadings = @($Framing.ButtonIds | ForEach-Object {
            $button = By-Id $_
            $inView = [bool] ($button -and (Test-VisibleBounds $button $view))
            [pscustomobject]@{
                Id = $_
                InView = $inView
                HeightDip = Get-OutcomeElementDip $button $raster
                Whole = [bool] ($inView -and $button.Current.BoundingRectangle.Height -ge $Framing.WholeButtonHeight - 2)
            }
        })
        $buttons = @($buttonReadings | ForEach-Object { $_.Whole })
        [pscustomobject]@{
            View = $view
            UiaView = $chain.Rect
            TitleWhole = [bool] ((Test-VisibleBounds $titleElement $view) -and
                $titleElement.Current.BoundingRectangle.Height -ge $lineHeight)
            MessageWhole = [bool] ((Test-VisibleBounds $messageElement $view) -and
                $messageElement.Current.BoundingRectangle.Height -ge $lineHeight)
            LastLineWhole = [bool] (Test-OutcomeLastLineWhole $messageElement $view)
            RefreshWhole = [bool] ((-not $OffersRefresh) -or ((Test-VisibleBounds $refresh $view) -and
                $refresh.Current.BoundingRectangle.Height -ge 30 * $raster))
            BottomGapDip = $gap.GapDip
            LeastGapDip = $gap.LeastDip
            ButtonBeside = $gap.Beside
            BottomEdgeShown = $gap.GapDip -ge $gap.LeastDip
            BarHeightDip = $bar.Current.BoundingRectangle.Height / $raster
            ButtonsWhole = $buttons.Count -gt 0 -and @($buttons | Where-Object { -not $_ }).Count -eq 0
            TitleTopDip = if ($titleElement) {
                ($titleElement.Current.BoundingRectangle.Top - $view.Top) / $raster
            } else { [double]::NaN }
            BarTopDip = ($bar.Current.BoundingRectangle.Top - $view.Top) / $raster
            TitleHeightDip = Get-OutcomeElementDip $titleElement $raster
            MessageHeightDip = Get-OutcomeElementDip $messageElement $raster
            RefreshHeightDip = Get-OutcomeElementDip $refresh $raster
            ButtonReadings = $buttonReadings
            Scroll = Get-OutcomeScrollState (@($chain.Viewers) | Select-Object -First 1) $raster
        }
    }
    catch {
        if (Test-UiElementUnavailable $_.Exception) { return $null }
        throw
    }
}

# What a reading of a result saw, on one line: which parts were whole, where the bar ends, how tall each part is, where the
# buttons are, and where the viewer is scrolled to. A run that fails prints the last reading, so that it can say why.
function Format-OutcomeFramingDetail($Reading) {
    # The view that UI Automation gave is printed where it differs from the one that the check used (Get-OutcomeView).
    $uiaView = if ($Reading.UiaView -ne $Reading.View) { "; UiaView=$($Reading.UiaView)" } else { '' }
    $detail = 'View={0}{11}; TitleWhole={1}; MessageWhole={2}; LastLineWhole={3}; RefreshWhole={4}; BottomGapDip={5:F1}; BottomEdgeShown={6}; ButtonsWhole={7}; TitleTopDip={8:F1}; LeastGapDip={9:F0}; ButtonBeside={10}' -f
        $Reading.View, $Reading.TitleWhole, $Reading.MessageWhole, $Reading.LastLineWhole, $Reading.RefreshWhole,
        $Reading.BottomGapDip, $Reading.BottomEdgeShown, $Reading.ButtonsWhole, $Reading.TitleTopDip,
        $Reading.LeastGapDip, $Reading.ButtonBeside, $uiaView
    $buttons = @($Reading.ButtonReadings | ForEach-Object {
        '{0}(whole={1}; inView={2}; heightDip={3:F1})' -f $_.Id, $_.Whole, $_.InView, $_.HeightDip
    }) -join ', '
    '{0}; BarTopDip={1:F1}; BarHeightDip={2:F1}; TitleHeightDip={3:F1}; MessageHeightDip={4:F1}; RefreshHeightDip={5:F1}; Buttons=[{6}]; Scroll=[{7}]' -f
        $detail, $Reading.BarTopDip, $Reading.BarHeightDip, $Reading.TitleHeightDip, $Reading.MessageHeightDip,
        $Reading.RefreshHeightDip, $buttons, (Format-OutcomeScroll $Reading.Scroll)
}

function Format-OutcomeScroll($Scroll) {
    if (-not $Scroll) { return 'unknown' }
    'offsetDip={0:F1}; viewportDip={1:F1}; extentDip={2:F1}' -f $Scroll.OffsetDip, $Scroll.ViewportDip, $Scroll.ExtentDip
}

# How the Images page split its height, for a failed run to print: the cap that the controls got, the usual one, the page's
# height and whether a result is open, and what the viewer of the controls measured for itself: its own height, the height
# of what it shows, its content, where it is scrolled, and for each parent up to the page "type:height:clip:past", the
# height of the parent, the height of its clip, and how far the bottom of the viewer reaches past it. A viewer that is
# higher than what shows, or a parent that cuts it, is what this tells. Empty for any other page.
function Format-OutcomePageSplit([string] $Id) {
    if ($Id -ne 'ImagesOutcome' -or -not (Get-Command Get-ImagesSplit -ErrorAction SilentlyContinue)) { return '' }
    $page = Get-ImagesSplit
    if (-not $page) { return '' }
    $viewer = if ($page.Viewer) {
        '; Viewer=[Actual={0}; Port={1}; Extent={2}; Offset={3}; Clips={4}]' -f
            $page.Viewer.Actual, $page.Viewer.Port, $page.Viewer.Extent, $page.Viewer.Offset, $page.Viewer.Clips
    } else { '' }
    '; Split=[Cap={0}; Usual={1}; Host={2}; ResultOpen={3}{4}]' -f $page.Cap, $page.Usual, $page.Host, $page.ResultOpen, $viewer
}

function Test-OutcomeFramingMet([string] $Mode, $Reading) {
    if (-not $Reading) { return $false }
    $whole = $Reading.TitleWhole -and $Reading.MessageWhole -and $Reading.LastLineWhole -and $Reading.RefreshWhole -and
        $Reading.BottomEdgeShown
    $pair = $whole -and $Reading.ButtonsWhole
    # The result's text starts at the top when the page has no room for more. 48 DIP is less than the room for a row of
    # buttons above the result, and more than the 18 DIP that InfoBar leaves above its title. Some of that room has to show: where
    # the first line of a title is scrolled away, the bar is cut off at the same edge, and no room is left above what remains.
    $fromTheTop = $Reading.TitleWhole -and $Reading.TitleTopDip -ge -1 -and $Reading.TitleTopDip -le 48 -and
        $Reading.TitleTopDip - $Reading.BarTopDip -ge 8
    switch ($Mode) {
        'Pair' { $pair }
        'Whole' { $whole }
        'First' { $pair -or $fromTheTop }
        'Top' { $whole -or $fromTheTop }
        default { throw "Unknown result framing '$Mode'." }
    }
}

# A result that was never framed as asked says what the last reading saw, and the window is saved as it was. The timeout
# alone says nothing of why.
function Write-OutcomeFramingTimeout([string] $Id, [string] $Label, [string] $Mode, $Reading) {
    $detail = if ($Reading) { Format-OutcomeFramingDetail $Reading } else { 'the result was never read' }
    [Console]::Error.WriteLine("OutcomeFramingTimedOut; Label=$Label; Mode=$Mode; $detail$(Format-OutcomePageSplit $Id)")
    Save-OutcomeTimeoutScreenshot $Label
}

function Save-OutcomeTimeoutScreenshot([string] $Label) {
    if (-not (Get-Command Save-DetailsScreenshot -ErrorAction SilentlyContinue)) { return }
    try { Save-DetailsScreenshot ('outcome-timed-out-' + (($Label -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant())) }
    catch { [Console]::Error.WriteLine("OutcomeTimeoutScreenshotFailed; Label=$Label") }
}

# The page corrects the place of a new result for 1.5 seconds. Only where it settles counts, and nothing here scrolls it.
function Assert-OutcomeFraming(
    [string] $Mode, [string] $Id, [string] $Title, [string] $Message, [string] $Label, $Framing, [bool] $OffersRefresh) {
    $seen = @{ Reading = $null }
    try {
        $null = Wait-ForUi {
            $reading = Read-OutcomeFraming $Id $Title $Message $Framing $OffersRefresh
            if ($reading) { $seen.Reading = $reading }
            Test-OutcomeFramingMet $Mode $reading
        } "the $Label result in view as '$Mode' requires"
    }
    catch {
        if ($_.Exception.Message -match 'timed out') { Write-OutcomeFramingTimeout $Id $Label $Mode $seen.Reading }
        throw
    }
    Start-Sleep -Milliseconds 1700
    $reading = Read-OutcomeFraming $Id $Title $Message $Framing $OffersRefresh
    if (-not (Test-OutcomeFramingMet $Mode $reading)) {
        $detail = if ($reading) { Format-OutcomeFramingDetail $reading } else { 'the result is gone' }
        [Console]::Error.WriteLine("OutcomeFramingFailed; Label=$Label; Mode=$Mode; $detail$(Format-OutcomePageSplit $Id)")
        throw "The $Label result did not stay in view as '$Mode' requires after the page settled."
    }
    Write-Host ('MEASURED: the {0} result, framing {1}: view={2}; title {3:F0} DIP from the top; bottom edge {4:F0} DIP below its last line; buttons whole={5}; button beside the text={6}.' -f
        $Label, $Mode, $reading.View, $reading.TitleTopDip, $reading.BottomGapDip, $reading.ButtonsWhole, $reading.ButtonBeside)
    if ($Id -eq 'ImagesOutcome') {
        # The list keeps its row too (ImagesVerticalBudget). A result that is shown whole says how much room it leaves.
        $whole = $reading.TitleWhole -and $reading.MessageWhole -and $reading.LastLineWhole -and $reading.RefreshWhole -and
            $reading.BottomEdgeShown
        Assert-ImagesListKeepsItsRow $Label $(if ($whole) { $reading.BarHeightDip } else { [double]::NaN })
    }
    if (($Mode -in 'First', 'Top') -and $OffersRefresh -and -not $reading.RefreshWhole) { Assert-OutcomeRefreshReachable $Id $Label }
}

# Puts a viewer back where it was. UI Automation gives the focus to what it scrolls, for a viewer its first control, and WinUI
# then scrolls that control into view: the search box of Volumes took a result away again. So the offset is set until it stays.
# This runs after a check, also one that failed, so it never throws; what comes next sees where the viewer is.
function Restore-OutcomeScroll($Scroll, [double] $Percent, [string] $Label) {
    if (-not $Scroll) { return }
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        $Scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $Percent)
        Start-Sleep -Milliseconds 400
        if ($Percent -lt 0 -or [Math]::Abs($Scroll.Current.VerticalScrollPercent - $Percent) -le 1) { return }
    }
    [Console]::Error.WriteLine("OutcomeScrollNotRestored; Label=$Label; Percent=$Percent; Now=$($Scroll.Current.VerticalScrollPercent)")
}

# A result that is longer than the room is read from the top. Its button is reached by scrolling and with the keyboard.
# The scroll offset goes back afterwards, so that whatever comes next sees what the page showed.
function Assert-OutcomeRefreshReachable([string] $Id, [string] $Label) {
    $bar = Wait-ForUi { By-Id $Id } "the $Label result"
    $viewer = @((Get-ViewportChain $bar { By-Id $Id } "the $Label result").Viewers) | Select-Object -First 1
    $scroll = $null
    $percent = 0.0
    if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) {
        $percent = $scroll.Current.VerticalScrollPercent
    }
    try {
        $refresh = Wait-InViewport { By-Id "${Id}Refresh" } "the Refresh inventory button of the $Label result, reached by scrolling and focus"
        if (-not ($refresh.Current.IsEnabled -and $refresh.Current.IsKeyboardFocusable)) {
            throw "The Refresh inventory button of the $Label result can't be reached with the keyboard."
        }
    }
    finally {
        Restore-OutcomeScroll $scroll $percent "$Label result"
    }
    Write-Host "PASS: the Refresh inventory button of the $Label result is reached by scrolling and by keyboard focus."
}

# The element of a result that holds a container ID: the text of the bar whose name has it, and its text pattern.
function Find-OutcomeTextWithId($Bar, [string] $IdPattern) {
    foreach ($candidate in @($Bar.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition))) {
        try {
            $match = [regex]::Match($candidate.Current.Name, $IdPattern)
            $pattern = $null
            if ($match.Success -and
                $candidate.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $pattern)) {
                return [pscustomobject]@{ Element = $candidate; Pattern = $pattern; Id = $match.Value }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

# The range of the one character at an index. A range moves by units from its ends: collapse it to the start, grow it to
# the end of the character, collapse it there, and take one character back.
function Get-TextCharacterRange($Document, [int] $Index) {
    $start = [System.Windows.Automation.Text.TextPatternRangeEndpoint]::Start
    $end = [System.Windows.Automation.Text.TextPatternRangeEndpoint]::End
    $character = [System.Windows.Automation.Text.TextUnit]::Character
    $range = $Document.Clone()
    $range.MoveEndpointByRange($end, $range, $start)
    $null = $range.MoveEndpointByUnit($end, $character, $Index + 1)
    $range.MoveEndpointByRange($start, $range, $end)
    $null = $range.MoveEndpointByUnit($start, $character, -1)
    $range
}

# InfoBar breaks its text only between words, so OutcomeBar lets a word that doesn't fit wrap anywhere. It does that
# through the names of two parts of InfoBar's template, and a rename there would switch it off without a sign: a long
# container ID would be cut off at the edge of the bar. UI Automation reports a character's area as far as it is drawn,
# so the last character of the ID has an area inside the bar only if the whole ID is drawn. A character that is cut off
# has no area, or lies outside the bar. Where the page can't give the range of one character, every line of the text
# has to lie inside the bar, and an ID wider than a line has to take more than one.
function Assert-OutcomeIdDrawn([string] $BarId, [string] $IdPattern, [string] $Label) {
    $bar = Wait-ForUi { By-Id $BarId } "the $Label result"
    $found = Wait-ForUi { Find-OutcomeTextWithId $bar $IdPattern } "the text with an ID in the $Label result"
    $barBounds = $bar.Current.BoundingRectangle
    $document = $found.Pattern.DocumentRange
    $index = $document.GetText(-1).IndexOf($found.Id, [StringComparison]::Ordinal)
    if ($index -lt 0) { throw "The text of the $Label result doesn't hold the ID that its name has." }
    $lastCharacter = $null
    try {
        $range = Get-TextCharacterRange $document ($index + $found.Id.Length - 1)
        if ($range.GetText(1) -ceq [string] $found.Id[-1]) { $lastCharacter = $range }
    }
    catch {
        if (Test-UiElementUnavailable $_.Exception) { throw }
    }
    $areas = @(if ($lastCharacter) { $lastCharacter.GetBoundingRectangles() } else { $document.GetBoundingRectangles() })
    $inside = @($areas | Where-Object { Test-RectInside $_ $barBounds })
    $lines = @($areas | ForEach-Object { [Math]::Round($_.Top) } | Sort-Object -Unique).Count
    $drawn = $areas.Count -gt 0 -and $inside.Count -eq $areas.Count -and ($lastCharacter -or $lines -ge 2)
    if (-not $drawn) {
        [Console]::Error.WriteLine("OutcomeIdNotDrawn; Label=$Label; LastCharacterRange=$([bool] $lastCharacter); Bar=$barBounds; Areas=$($areas -join ' | ')")
        throw "The ID in the $Label result isn't drawn whole inside its bar."
    }
    if (-not $lastCharacter) {
        Write-Host "NOTE: the page gave no range for the last character of the ID in the $Label result, so its lines were measured."
    }
    $measured = if ($lastCharacter) { "its last character is at $($areas -join ' | ')" } else { "its text takes $lines line(s)" }
    Write-Host "PASS: the ID in the $Label result is drawn whole inside its bar; $measured."
}

# When the last result appeared. The close at the end of a scenario says how long after it came: a close within the 1.5
# seconds that a result's reveal runs is the worst moment for a timer or a queued callback of that result.
function Set-OutcomeSeen { $script:OutcomeSeenAt = [System.Diagnostics.Stopwatch]::StartNew() }

# What a part of a result looked like when a check of it timed out: whether it is whole inside the view, how tall it is
# against how tall a whole one is, and how far below the top of the view it starts. UI Automation reports only the
# visible part of an element, so a part that is cut off is shorter than a whole one.
function Format-OutcomePartReading($Part, $View, [double] $Raster) {
    if (-not $Part.Element) { return '{0}(missing)' -f $Part.Name }
    $bounds = $Part.Element.Current.BoundingRectangle
    '{0}(inView={1}; heightDip={2:F1} of {3:F1}; topDip={4:F1})' -f $Part.Name,
        [bool] ($View -and (Test-VisibleBounds $Part.Element $View)), ($bounds.Height / $Raster), ($Part.Height / $Raster),
        $(if ($View) { ($bounds.Top - $View.Top) / $Raster } else { [double]::NaN })
}

# A result whose text and button were never all on screen says what the last reading saw, and the window is saved as it was.
function Write-OutcomeLegacyTimeout([string] $Id, [string] $Label, $Seen, [double] $Raster) {
    $detail = try {
        if (-not $Seen.Parts) { 'the result was never read' } else {
            $parts = @($Seen.Parts | ForEach-Object { Format-OutcomePartReading $_ $Seen.View $Raster }) -join '; '
            $viewer = if ($Seen.Chain) { @($Seen.Chain.Viewers) | Select-Object -First 1 }
            'View={0}; Parts=[{1}]; Scroll=[{2}]' -f $Seen.View, $parts, (Format-OutcomeScroll (Get-OutcomeScrollState $viewer $Raster))
        }
    }
    catch { 'the last reading is gone' }
    [Console]::Error.WriteLine("OutcomeLegacyTimedOut; Label=$Label; $detail$(Format-OutcomePageSplit $Id)")
    Save-OutcomeTimeoutScreenshot $Label
}

# A result says what the operation did, then whether the list was read again. The text and the refresh button must be
# on screen together without scrolling. With a framing, the Images page has to show the result as its room allows.
function Assert-OperationOutcome(
    [string] $Id, [string] $Severity, [string] $Title, [string] $Message, [string] $Label, [switch] $OffersRefresh,
    $Framing = $null) {
    $refreshId = "${Id}Refresh"
    $null = Wait-ForUi {
        $bar = By-Id $Id
        (Test-ElementText $bar $Title) -and (Test-ElementText $bar $Message) -and (Test-OutcomeSeverity $bar $Severity)
    } "the $Label result: $Severity, '$Title', '$Message'"
    Set-OutcomeSeen
    $mode = Get-OutcomeFramingNow $Framing
    if ($mode -ne 'Legacy') {
        Assert-OutcomeFraming $mode $Id $Title $Message $Label $Framing ([bool] $OffersRefresh)
    } else {
        $scale = Get-NativeScale
        $lineHeight = 14 * [Math]::Max(1, $scale.Text) * $scale.Rasterization
        $seen = @{ Parts = $null; View = $null; Chain = $null }
        try {
            $null = Wait-ForUi {
                $bar = By-Id $Id
                # The bar is gone for a moment while it is replaced: it is not there yet, and the wait asks again.
                if (-not $bar) { return $false }
                $chain = Get-ViewportChain $bar { By-Id $Id } "$Label result"
                $view = $chain.Rect
                $parts = @(
                    @{ Name = 'Title'; Element = Find-DescendantByExactName $bar $Title; Height = $lineHeight }
                    @{ Name = 'Message'; Element = Find-DescendantByExactName $bar $Message; Height = $lineHeight }
                    if ($OffersRefresh) { @{ Name = 'Refresh'; Element = By-Id $refreshId; Height = 30 * $scale.Rasterization } })
                $seen.Parts = $parts
                $seen.View = $view
                $seen.Chain = $chain
                @($parts | Where-Object {
                    -not (Test-VisibleBounds $_.Element $view) -or
                        $_.Element.Current.BoundingRectangle.Height -lt $_.Height
                }).Count -eq 0
            } "the $Label result text and its refresh button on screen together"
        }
        catch {
            if ($_.Exception.Message -match 'timed out') { Write-OutcomeLegacyTimeout $Id $Label $seen $scale.Rasterization }
            throw
        }
    }
    if (-not $OffersRefresh -and (By-Id $refreshId)) { throw "The $Label result still offers to refresh the inventory." }
    Write-Host "PASS: the $Label result shows $Severity, '$Title' and '$Message'; refresh offered=$OffersRefresh."
}

# The Close button of a result bar, which is InfoBar's own. It is looked for inside the bar, so that the Close button of a
# dialog is never taken for it.
function Find-OutcomeCloseButton($Bar) {
    $id = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CloseButton')
    $name = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'Close')
    $Bar.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.OrCondition]::new($id, $name))
}

# A person can close PodWin while the reveal of a result still runs (1.5 seconds). The scenario shows its last result
# again, by closing the bar and repeating the one click that made it, and then ends: the close comes within a few hundred
# milliseconds. A timer or a queued callback that runs after the window is gone ends the process with an error, and the
# exit code that the close is checked with is not zero then.
function Show-ResultAgainBeforeTheClose([string] $Id, [scriptblock] $Show, [string] $Label) {
    $bar = Wait-ForUi { By-Id $Id } "the $Label result before it is closed"
    $close = Find-OutcomeCloseButton $bar
    if (-not $close) { throw "The $Label result has no Close button that the harness can invoke." }
    $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id $Id) } "the $Label result to close"
    & $Show
    $null = Wait-ForUi { By-Id $Id } "the $Label result shown again"
    Set-OutcomeSeen
    Write-Host "The $Label result is shown again. The scenario ends now, so that PodWin is closed while its reveal runs."
}

# The bar ends far enough below its refresh button (Get-OutcomeBottomGap tells how far that is). UI Automation reports only
# the visible part of the bar, so a bar that is cut off at the bottom ends closer to its button. The text of the result
# says where the button is: beside it or below it. Without the text the button is taken as below it. Use it for a result
# that fits the page.
function Assert-OutcomeBottomEdgeOnScreen([string] $Id, [string] $Label, [string] $Message = '') {
    $scale = Get-NativeScale
    $seen = @{ Gap = $null }
    try {
        $null = Wait-ForUi {
            $bar = By-Id $Id
            $refresh = By-Id "${Id}Refresh"
            if (-not ($bar -and $refresh)) { return $false }
            $text = if ($Message) { Find-DescendantByExactName $bar $Message }
            $gap = Get-OutcomeBottomGap $bar $refresh $text $true $scale.Rasterization
            $seen.Gap = $gap
            $gap.GapDip -ge $gap.LeastDip
        } "the bottom edge of the $Label result on screen below its refresh button"
    }
    catch {
        if ($_.Exception.Message -match 'timed out') {
            $gapText = if ($seen.Gap) {
                'BottomGapDip={0:F1}; LeastGapDip={1:F0}; ButtonBeside={2}' -f $seen.Gap.GapDip, $seen.Gap.LeastDip, $seen.Gap.Beside
            } else { 'the bar or its button was never read' }
            [Console]::Error.WriteLine("OutcomeBottomEdgeTimedOut; Label=$Label; $gapText")
            Save-OutcomeTimeoutScreenshot $Label
        }
        throw
    }
    Write-Host "PASS: the $Label result shows its bottom edge below its refresh button."
}

# The operation worked, but the list could not be read. The result says both, and its button reads the list once.
# BeforeRefresh runs once the result is on screen and before the button is pressed, for a check that needs the person's
# pause: pressing the button at once would cancel anything that was about to be read.
function Assert-FailedRefreshRecovery(
    [string] $Id, [string] $TitleKey, [string] $Detail, [string] $Label, [string] $Screenshot,
    [string] $FailedTrace, [string] $RecoveredTrace, [int] $FailedReads, [int] $RecoveredReads, [scriptblock] $Confirm,
    [switch] $AtMinimumSize, $Framing = $null, [scriptblock] $BeforeRefresh) {
    $title = Get-OutcomeText $TitleKey
    $prefix = if ($Detail) { "$Detail " } else { '' }
    $warningTitle = (Get-OutcomeText 'OutcomeRefreshFailedTitle') -f $title
    $warningMessage = $prefix + (Get-OutcomeText 'OutcomeRefreshNeeded')
    Assert-OperationOutcome $Id 'Warning' $warningTitle $warningMessage "$Label with a failed refresh" -OffersRefresh -Framing $Framing
    Assert-Calls $FailedReads $FailedTrace
    Save-DetailsScreenshot $Screenshot
    if ($AtMinimumSize) {
        Assert-OperationOutcomeAtMinimumSize $Id 'Warning' $warningTitle $warningMessage "$Label with a failed refresh" -Framing $Framing
    }
    if ($BeforeRefresh) { & $BeforeRefresh }
    Invoke-Button "${Id}Refresh"
    if ($Confirm) { & $Confirm }
    Assert-OperationOutcome $Id 'Success' $title ($prefix + (Get-OutcomeText 'OutcomeRefreshed')) "$Label after Refresh inventory" -Framing $Framing
    Assert-Calls $RecoveredReads $RecoveredTrace
}

# The smallest window leaves the page the least room (see ImagesVerticalBudget). There the whole result with its own
# action has to be in view, and the buttons that made it only have to be reachable. The window must return to its size,
# because the scenario goes on from it. A scenario that already runs at the smallest size has nothing left to shrink, and
# a maximized window is not resized at all. A person scrolls the whole result into view after the window shrank, so the
# harness does too, except for a result that the page can't show whole (it reads it from the top).
function Assert-OperationOutcomeAtMinimumSize(
    [string] $Id, [string] $Severity, [string] $Title, [string] $Message, [string] $Label, $Framing = $null) {
    if ($Maximize) {
        Write-Host "SKIP: the $Label result is not checked at 900 x 640, because the window is maximized."
        return
    }
    $original = $window.Current.BoundingRectangle
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized.' }
    $transform.Resize(1, 1)
    try {
        $script:smallestBounds = [System.Windows.Rect]::Empty
        $smallest = Wait-ForUi {
            $now = $window.Current.BoundingRectangle
            $same = $now -eq $script:smallestBounds
            $script:smallestBounds = $now
            if ($same -and $now.Width -le $original.Width + 2 -and $now.Height -le $original.Height + 2) { $now }
        } "the window to settle at 900 x 640 for the $Label"
        if ([Math]::Abs(($smallest.Width / $smallest.Height) / (900 / 640) - 1) -gt 0.03) {
            throw "The $Label check needs a 900 x 640 window, but the window is $smallest."
        }
        if ((Get-OutcomeFramingNow $Framing) -notin 'First', 'Top') {
            $null = Wait-InViewport { By-Id $Id } "the $Label result at 900 x 640" -PreserveFocus
        }
        Assert-OperationOutcome $Id $Severity $Title $Message "$Label at 900 x 640" -OffersRefresh -Framing $Framing
        if ($Framing -and @($Framing.ButtonIds).Count -gt 0) { Assert-OutcomeButtonsReachable $Framing "$Label at 900 x 640" }
    }
    finally {
        $transform.Resize($original.Width, $original.Height)
    }
    $null = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $original.Width) -le 2 -and [Math]::Abs($bounds.Height - $original.Height) -le 2) {
            $bounds
        }
    } "the window to return from 900 x 640 after the $Label"
}

# At the smallest window the buttons that made a result may be scrolled out of view. They have to be reachable by
# scrolling and with the keyboard. The scroll offset goes back afterwards, so that whatever comes next sees what the page
# showed.
function Assert-OutcomeButtonsReachable($Framing, [string] $Label) {
    foreach ($id in $Framing.ButtonIds) {
        $button = Wait-ForUi { By-Id $id } "the $id button of the $Label result"
        $viewer = @((Get-ViewportChain $button { By-Id $id } "the $id button of the $Label result").Viewers) |
            Select-Object -First 1
        $scroll = $null
        $percent = 0.0
        if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) {
            $percent = $scroll.Current.VerticalScrollPercent
        }
        try {
            $reached = Wait-InViewport { By-Id $id } "the $id button of the $Label result, reached by scrolling and focus"
            if (-not ($reached.Current.IsEnabled -and $reached.Current.IsKeyboardFocusable)) {
                throw "The $id button of the $Label result can't be reached with the keyboard."
            }
        }
        finally {
            Restore-OutcomeScroll $scroll $percent "$Label result"
        }
    }
    Write-Host "PASS: the buttons of the $Label result are reached by scrolling and by keyboard focus."
}

# The footer reports the failed read. It must not say that an operation failed.
function Assert-FooterReportsFailedRefresh([string] $Label) {
    $expected = @((Get-OutcomeText 'ShellSnapshotStale') -split '\{0:g\}', 2)
    $null = Wait-ForUi {
        $snapshot = By-Id 'SnapshotText'
        $snapshot -and $snapshot.Current.Name.Contains($expected[0]) -and $snapshot.Current.Name.Contains($expected[1])
    } "the footer to report the failed refresh after the $Label"
}

# Search only inside the shell Notice InfoBar (UIA AutomationId from x:Name); StatusText elsewhere can repeat the message.
function Test-ShellNotice([string] $title, [string] $message) {
    $notice = By-Id 'Notice'
    (Test-ElementText $notice $title) -and (Test-ElementText $notice $message)
}

function Open-SessionContext {
    Open-SessionFlyout
    $null = Wait-ForUi { By-Id 'ObserveOwnedSessionButton' } 'the Check state button in the session flyout'
}

function Assert-SessionFlyoutActions([string[]] $Present, [string[]] $Absent, [string] $Description) {
    # Inapplicable actions are collapsed, so an absent action must not be in the UIA tree at all.
    Open-SessionFlyout
    foreach ($id in $Present) {
        $null = Wait-ForUi { By-Id $id } "$Description action $id"
    }
    foreach ($id in $Absent) {
        if (By-Id $id) { throw "$Description must collapse $id, but it is still in the UIA tree." }
    }
}

function Assert-SessionFlyoutBadge([string] $Expected, [string] $Description) {
    Open-SessionFlyout
    $observed = '<missing>'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        $badge = By-Id 'SessionFlyoutStatusBadge'
        if ($badge) {
            $observed = $badge.Current.Name
            if ($observed -ceq $Expected -or
                $observed.StartsWith("$Expected. ", [StringComparison]::Ordinal)) { return }
            if ($PseudoLocale) {
                    $pseudoBadge = Get-ExpectedUiText $Expected
                    $connectedOwned = (
                        Get-ResourceValue 'SessionStatusConnected') -f (
                        Get-ResourceValue 'SessionStatusOwnedName')
                    if ($Expected -ceq $connectedOwned) {
                        $pseudoBadge = (
                            Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f
                            (Get-ExpectedUiText (Get-ResourceValue 'SessionStatusOwnedName'))
                    }
                    if ($observed -ceq $pseudoBadge) { return }
                $pseudoExpected = (
                    Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityBadgeName')) -f
                        $pseudoBadge,
                    (Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityOwned'))
                if ($observed -ceq $pseudoExpected) { return }
            }
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    [Console]::Error.WriteLine(
        "SessionFlyoutBadgeFailed; Description=$Description; Expected=$Expected; Observed=$observed")
    throw "$Description expected badge '$Expected' but observed '$observed'."
}

function Assert-SessionFlyoutCapability(
        [string] $Badge, [string] $Capability, [string] $Guidance, [string] $Description) {
    Open-SessionFlyout
    $expectedBadgeName = (Get-ExpectedUiText (
        Get-ResourceValue 'SessionCapabilityBadgeName')) -f $Badge, $Capability
    $observedBadge = Wait-ForUi {
        Open-SessionFlyout
        $element = By-Id 'SessionFlyoutStatusBadge'
        if ($element -and $element.Current.Name -ceq $expectedBadgeName) { $element }
    } "$Description accessible badge"
    $capabilityPill = Wait-ForUi {
        Open-SessionFlyout
        $element = By-Id 'SessionCapabilityText'
        if ($element -and $element.Current.Name -ceq $Capability) { $element }
    } "$Description capability pill"
    Assert-VisibleBounds $capabilityPill $window.Current.BoundingRectangle "$Description capability pill"
    if ($Guidance) {
        $guidanceText = Wait-ForUi {
            Open-SessionFlyout
            $element = By-Id 'SessionFlyoutGuidance'
            if ($element -and $element.Current.Name -ceq $Guidance) { $element }
        } "$Description guidance"
        Assert-VisibleBounds $guidanceText $window.Current.BoundingRectangle "$Description guidance"
    }
    elseif (Find-VisibleSessionFlyoutElement 'SessionFlyoutGuidance') {
        throw "$Description must not show session capability guidance."
    }
    Write-Host "PASS: $Description exposed the capability '$Capability' and its expected guidance."
}

function Wait-ForSessionFlyoutToSettle(
        [string] $Description,
        [int] $MinimumStableMilliseconds = 250,
        [int] $MaximumMilliseconds = 3000) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $stableTimer = $null
    $previous = $null
    do {
        $flyout = Find-VisibleSessionFlyoutElement 'SessionFlyout'
        if ($flyout) {
            try {
                $bounds = $flyout.Current.BoundingRectangle
                $snapshot = if ($bounds.IsEmpty -or
                    -not (Test-VisibleBounds $flyout $window.Current.BoundingRectangle)) {
                    $null
                }
                else {
                    $bounds.ToString()
                }
                if ($snapshot) {
                    if ($previous -ceq $snapshot) {
                        if ($null -eq $stableTimer) {
                            $stableTimer = [Diagnostics.Stopwatch]::StartNew()
                        }
                        if ($stableTimer.ElapsedMilliseconds -ge $MinimumStableMilliseconds) {
                            return $flyout
                        }
                    }
                    else {
                        $previous = $snapshot
                        $stableTimer = [Diagnostics.Stopwatch]::StartNew()
                    }
                }
                else {
                    $previous = $null
                    $stableTimer = $null
                }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {
                $previous = $null
                $stableTimer = $null
            }
        }
        else {
            $previous = $null
            $stableTimer = $null
        }
        Start-Sleep -Milliseconds 50
    } while ($timer.ElapsedMilliseconds -lt $MaximumMilliseconds)
    throw "$Description did not become visible with stable bounds within $MaximumMilliseconds ms."
}

function Assert-SessionFlyoutCapabilityInLight(
        [string] $Badge, [string] $Capability, [string] $Guidance, [string] $Description,
        [string] $ScreenshotName, [string] $ReturnNavigationId) {
    $priorAppearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    }
    else {
        $status = (Wait-ForUi { By-Id 'PageTitle' } "$Description current appearance").Current.ItemStatus
        $appearance = [regex]::Match($status, ';Theme=([^;]+);')
        if (-not $appearance.Success) {
            throw "$Description current appearance could not be read from PageTitle ItemStatus '$status'."
        }
        $appearance.Groups[1].Value
    }
    try {
        Set-DialogAppearance 'Light'
        Assert-SessionFlyoutCapability $Badge $Capability $Guidance "$Description in Light"
        $flyout = Wait-ForSessionFlyoutToSettle "$Description Light SessionFlyout"
        Save-HoverTooltipScreenshot $ScreenshotName ($flyout.Current.BoundingRectangle)
        $captureSummary = 'screen capture was not requested'
        if ($EvidenceDirectory) {
            $screenshot = Join-Path $EvidenceDirectory "$ScreenshotName.png"
            if (-not (Test-Path -LiteralPath $screenshot -PathType Leaf)) {
                throw "$Description Light SessionFlyout screenshot was not written to '$screenshot'."
            }
            $captureSummary = "open flyout screen capture was saved to '$screenshot'"
        }
        Write-Host "PASS: $Description capability and guidance were asserted in Light; $captureSummary."
    }
    finally {
        Close-SessionFlyout
        if ($priorAppearance -ne 'Light') {
            Set-DialogAppearance $priorAppearance
        }
    }
    (Wait-ForUi { By-Id $ReturnNavigationId } "$Description navigation after Light proof").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Assert-RunningOwnedSessionFlyout(
    [string] $Description,
    [string] $ExpectedBadge = 'Detached · Running') {
    Assert-SessionFlyoutBadge $ExpectedBadge $Description
    if (Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText') {
        throw "$Description repeated the bare Running state below its Detached Running badge."
    }
    $null = Wait-ForUi { By-Id 'TerminateOwnedSessionButton' } "$Description Terminate action"
}

function Assert-StoppedOwnedSessionFlyout(
    [string] $Description,
    [bool] $ConnectedStale = $false) {
    $badge = if ($ConnectedStale) {
        Get-ResourceValue 'SessionStatusStoppedStale'
    }
    else {
        'Detached · Stopped'
    }
    Assert-SessionFlyoutBadge $badge $Description
    $expected = Get-ResourceValue 'OwnedSessionStoppedGuidance'
    $guidance = Wait-ForUi {
        $element = By-Id 'OwnedSessionStatusText'
        if ($element -and $element.Current.Name -ceq $expected) { $element }
    } "$Description stopped-session guidance"
    Assert-VisibleBounds $guidance $window.Current.BoundingRectangle "$Description stopped-session guidance"
    if ($ConnectedStale) {
        Assert-SessionFlyoutActions `
            -Present 'ObserveOwnedSessionButton', 'DisconnectButton' `
            -Absent 'TerminateOwnedSessionButton', 'DiscoverButton' `
            $Description
    }
    else {
        Assert-SessionFlyoutActions `
            -Present 'ObserveOwnedSessionButton', 'DiscoverButton' `
            -Absent 'TerminateOwnedSessionButton' `
            $Description
    }
}

function Initialize-WindowProbe {
    if (-not ('PodWinSmoke.WindowProbe' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name WindowProbe -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindow(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindowVisible(System.IntPtr window);
'@
    }
}

function Write-RetainedReusableCloseFailure(
    [string] $Variant, [IntPtr] $LaunchHandle, [string] $Reason) {
    $diagnosticVariant = $Variant -replace '[\r\n;]', ' '
    $diagnosticReason = $Reason -replace '[\r\n;]', ' '
    $isWindow = 'unavailable'
    $isWindowVisible = 'unavailable'
    try {
        Initialize-WindowProbe
        $isWindow = [PodWinSmoke.WindowProbe]::IsWindow($LaunchHandle)
        $isWindowVisible = [PodWinSmoke.WindowProbe]::IsWindowVisible($LaunchHandle)
    }
    catch { }
    $itemStatus = Get-UiDiagnosticValue { Get-UiDiagnosticItemStatus }
    $noticeName = 'missing'
    $noticeText = 'missing'
    try {
        $notice = By-Id 'Notice'
        if ($notice) {
            $noticeName = Get-UiDiagnosticValue { $notice.Current.Name }
            $noticeText = Get-UiDiagnosticValue {
                $textCondition = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Text)
                @($notice.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                    ForEach-Object { $_.Current.Name }) -join ' | '
            }
        }
    }
    catch { }
    [Console]::Error.WriteLine(
        "RetainedReusableCloseFailed; Variant=$diagnosticVariant; Reason=$diagnosticReason; IsWindow=$isWindow; IsWindowVisible=$isWindowVisible; ItemStatus=$itemStatus; NoticeName=$noticeName; NoticeText=$noticeText")
}

function Assert-RetainedReusableClose(
        [ValidateSet('Plain', 'AltF', 'Settings', 'CancelRace')] [string] $Variant) {
    $script:phase = "retained reusable $Variant close fixture"
    $launchHandle = [IntPtr]::Zero
    $failureReason = 'launch window handle'
    try {
        $launchHandle = [IntPtr] $window.Current.NativeWindowHandle
        if ($Variant -eq 'Plain') {
            $failureReason = 'Retained status did not settle'
            Assert-SessionStatusName 'Retained PodWin session available'
        }
        else {
            if ($Variant -eq 'Settings') {
                Set-MinimumWindow
                Set-DialogAppearance 'Light'
                $script:phase = "retained reusable $Variant Settings"
            }
            $failureReason = 'Retained session flyout state'
            Assert-SessionFlyoutBadge 'Retained PodWin session available' 'retained reusable flyout'
            Assert-SessionFlyoutActions @('ReconnectOwnedSessionButton', 'DiscoverButton') `
                @('CreateOwnedSessionButton') 'retained reusable flyout'
            $retainedText = Get-ResourceValue 'SessionFlyoutRetainedSession'
            $null = Wait-ForUi {
                $text = Find-VisibleSessionFlyoutElement 'RetainedSessionStatusText'
                if ($text -and $text.Current.Name -ceq $retainedText) { $text }
            } 'exact retained session status text'

            Initialize-KeyboardInput
            $reconnect = Wait-ForUi {
                $element = Find-VisibleSessionFlyoutElement 'ReconnectOwnedSessionButton'
                if ($element -and $element.Current.IsEnabled) { $element }
            } 'enabled retained-session reconnect button'
            $reconnect.SetFocus()
            $failureReason = 'Alt+M opened create consent'
            Send-Chord @([uint16] 0x12) ([uint16] 0x4D)
            Start-Sleep -Milliseconds 1500
            $createTitle = $null
            try {
                $createTitle = Visible-Name ((Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin')
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
            if ($createTitle) { throw 'Alt+M opened retained-session create consent.' }

            Open-SessionFlyout
            $reconnect = Wait-ForUi {
                $element = Find-VisibleSessionFlyoutElement 'ReconnectOwnedSessionButton'
                if ($element -and $element.Current.IsEnabled) { $element }
            } 'enabled retained-session reconnect button after Alt+M'
            $reconnect.SetFocus()
            $failureReason = 'Alt+F reconnect consent did not open'
            Send-Chord @([uint16] 0x12) ([uint16] 0x46)
            if ($Variant -eq 'AltF') {
                $null = Wait-ForUi {
                    Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin')
                } 'retained-session reconnect consent title'
                Assert-ConsentLayout 'Reconnect consent' 'PodWin'
                Assert-ConsentTone 'Reconnect consent'
                Assert-DialogGeometry 'Reconnect consent' 'Light' `
                    -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
                    -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme

                $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } 'Reconnect consent explanation'
                $expectedExplanation = Get-ResourceValue 'SessionLaunchReconnectConnectExplanation'
                if ($explanation.Current.Name -cne $expectedExplanation) {
                    throw "Reconnect consent explanation was '$($explanation.Current.Name)', not '$expectedExplanation'."
                }

                $memory = Wait-ForUi { By-Id 'ConsentFieldValue2' } 'Reconnect consent memory field'
                $expectedMemory = (Get-ResourceValue 'ConsentValueMemory') -f '2048'
                if ($memory.Current.Name -cne $expectedMemory) {
                    throw "Reconnect consent memory value was '$($memory.Current.Name)', not '$expectedMemory'."
                }

                $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Reconnect consent'
                Assert-FocusedId 'CloseButton' 'Reconnect consent close button focus'
                $failureReason = 'cancel reconnect consent'
                Invoke-Button 'CloseButton'
                $null = Wait-ForUi {
                    -not (Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin'))
                } 'retained-session reconnect consent dismissed'
                $declinedMessage = Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchConsentDeclined')
                $null = Read-OwnedStatus $declinedMessage 'reconnect declined status'
                Assert-Calls 0 $startupTrace
                $failureReason = 'post-cancel close target integrity'
                $process.Refresh()
                if ($process.MainWindowHandle -ne $launchHandle) {
                    throw 'CloseMainWindow would target a different top-level window than the launched main window.'
                }
                $failureReason = 'CloseMainWindow request'
                $closeWatch = [Diagnostics.Stopwatch]::StartNew()
                if (-not $process.CloseMainWindow()) {
                    throw 'Native smoke could not request retained-session close.'
                }
            }
            elseif ($Variant -eq 'CancelRace') {
                $null = Wait-ForUi {
                    Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin')
                } 'retained-session reconnect consent title'
                $failureReason = 'cancel-race close target integrity'
                $process.Refresh()
                if ($process.MainWindowHandle -ne $launchHandle) {
                    throw 'CloseMainWindow would target a different top-level window than the launched main window.'
                }
                $failureReason = 'cancel-race CloseMainWindow request'
                $closeWatch = [Diagnostics.Stopwatch]::StartNew()
                Invoke-Button 'CloseButton'
                if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request retained-session close.' }
            }
            else {
                $null = Wait-ForUi {
                    Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin')
                } 'retained-session reconnect consent title'
                $failureReason = 'cancel reconnect consent'
                Invoke-Button 'CloseButton'
                $null = Wait-ForUi {
                    -not (Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin'))
                } 'retained-session reconnect consent dismissed'
                $failureReason = 'post-cancel close target integrity'
                $process.Refresh()
                if ($process.MainWindowHandle -ne $launchHandle) {
                    throw 'CloseMainWindow would target a different top-level window than the launched main window.'
                }
                $failureReason = 'CloseMainWindow request'
                $closeWatch = [Diagnostics.Stopwatch]::StartNew()
                if (-not $process.CloseMainWindow()) {
                    throw 'Native smoke could not request retained-session close.'
                }
            }
        }

        if ($Variant -eq 'Plain') {
            $failureReason = 'plain close target integrity'
            $process.Refresh()
            if ($process.MainWindowHandle -ne $launchHandle) {
                throw 'CloseMainWindow would target a different top-level window than the launched main window.'
            }
            $failureReason = 'plain CloseMainWindow request'
            $closeWatch = [Diagnostics.Stopwatch]::StartNew()
            if (-not $process.CloseMainWindow()) {
                throw 'Native smoke could not request retained-session close.'
            }
        }

        $failureReason = 'unexpected owner release dialog'
        while (-not $process.WaitForExit(100)) {
            try {
                if ((Visible-Name 'Close PodWin and release its session?') -or
                    (Visible-Name 'Close PodWin and release its session after an unknown outcome?')) {
                    throw 'A release dialog appeared although PodWin owns no session.'
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
            if ($closeWatch.ElapsedMilliseconds -ge 10000) {
                $failureReason = '10-second close deadline'
                throw "PodWin did not exit within 10 s after CloseMainWindow ($Variant)."
            }
        }
        Write-Host "MEASURED: retained reusable $Variant close exited in $($closeWatch.ElapsedMilliseconds) ms"
    }
    catch {
        try {
            Write-RetainedReusableCloseFailure $Variant $launchHandle $failureReason
        }
        catch {
            [Console]::Error.WriteLine(
                "RetainedReusableCloseFailed; Variant=$Variant; Reason=diagnostic collection unavailable")
        }
        throw
    }
}
