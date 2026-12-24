function Assert-LongSessionName {
    $longName = 'UISmokeLongUnbrokenSessionName0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZTAIL'
    Set-DialogAppearance 'Light'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Containers' } 'Containers page'
    $picker = Open-SessionPickerReady
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $longName } 'long session name').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'the long session name consent value'

    # Reads the value's text and every line rectangle; returns null until the value exists.
    # FindText is unsupported by the WinUI TextBlock provider, so the last line is the greatest-Top rect.
    $readLongName = {
        $value = By-Id 'ConsentFieldValue0'
        if (-not $value) { return $null }
        $range = $value.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
        $lineRects = @($range.GetBoundingRectangles())
        [pscustomobject]@{
            Element = $value
            Name = $value.Current.Name
            Text = $range.GetText(-1)
            Lines = $lineRects
            LineTops = @($lineRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique)
            LastLine = $lineRects | Sort-Object -Property Top -Descending | Select-Object -First 1
        }
    }
    # The dialog title "Connect to {name}?" wraps like the value; its rects are read the same way.
    $readTitle = {
        # The dialog container shares this Name, so select the Text element that supports TextPattern.
        $titleCondition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, "Connect to ${longName}?"))
        $title = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $titleCondition) |
            Where-Object { -not $_.Current.IsOffscreen -and
                $_.GetSupportedPatterns() -contains [System.Windows.Automation.TextPattern]::Pattern } |
            Select-Object -First 1
        if (-not $title) { return $null }
        $range = $title.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
        $titleRects = @($range.GetBoundingRectangles())
        [pscustomobject]@{
            Element = $title
            Text = $range.GetText(-1)
            Lines = $titleRects
            LineTops = @($titleRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique)
            LastLine = $titleRects | Sort-Object -Property Top -Descending | Select-Object -First 1
        }
    }
    $null = Wait-ForUi {
        $measure = & $readLongName
        $titleMeasure = & $readTitle
        $measure -and $measure.LineTops.Count -ge 2 -and $measure.Lines.Count -gt 0 -and
            @($measure.Lines | Where-Object { $_.IsEmpty -or $_.Top -lt 0 }).Count -eq 0 -and
            $titleMeasure -and $titleMeasure.LineTops.Count -ge 2 -and $titleMeasure.Lines.Count -gt 0 -and
            @($titleMeasure.Lines | Where-Object { $_.IsEmpty -or $_.Top -lt 0 }).Count -eq 0
    } 'the wrapped long session name and title with every line rendered'

    $m = & $readLongName
    if ($m.Name -ne $longName) { throw "Long session name consent value Name was '$($m.Name)', not the full name." }
    if ($m.Text -ne $longName) { throw "Long session name TextPattern text was '$($m.Text)', not the full name." }
    if ($m.LineTops.Count -lt 2) { throw "Long session name did not wrap; found $($m.LineTops.Count) line(s)." }
    $viewers = (Get-ViewportChain $m.Element).Viewers
    if ($viewers.Count -eq 0) { throw 'Long session name has no ScrollViewer ancestor to measure against.' }
    $viewport = $viewers[0].Current.BoundingRectangle
    $dialog = (Get-DialogParts).Root.Current.BoundingRectangle
    foreach ($rect in $m.Lines) {
        $null = Assert-RectInside $rect $viewport $dialogTolerance 'long name line inside the dialog content viewport'
        $null = Assert-RectInside $rect $dialog $dialogTolerance 'long name line inside the ContentDialog horizontally'
    }

    $t = & $readTitle
    if (-not $t) { throw "Connect dialog title 'Connect to ${longName}?' was not found." }
    if ($t.Text -ne "Connect to ${longName}?") { throw "Long session name title TextPattern text was '$($t.Text)', not the full title." }
    if ($t.LineTops.Count -lt 2) { throw "Long session name title did not wrap; found $($t.LineTops.Count) line(s)." }
    foreach ($rect in $t.Lines) {
        $null = Assert-RectInside $rect $dialog $dialogTolerance 'long name title line inside the ContentDialog'
    }
    Write-Host "MEASURED long session name: valueLines=$($m.LineTops.Count); lastLineRect=$($m.LastLine); titleLines=$($t.LineTops.Count); titleLastLineRect=$($t.LastLine); viewportRect=$viewport"

    Assert-DialogGeometry 'Long session consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Close-Dialog 'Long session consent' 'ConnectButton'
    Assert-Calls 0 $startupTrace
}

function Expand-DistributionDetails {
    $section = Wait-ForUi { By-Id 'SettingsDistributionDetails' } 'the distribution details expander'
    $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
        $pattern.Expand()
    }
    # The Direct section opens with its update check; the Store section has no updater, only start at sign-in.
    if ($script:NativeSmokeChannel -eq 'Store') {
        $null = Wait-ForUi { By-Id 'LaunchAtSignInToggle' } 'the Start at sign-in toggle'
    }
    else {
        $null = Wait-ForUi { By-Id 'CheckUpdates' } 'the Check for updates button'
    }
}

# The text of a resource, in the language of the run unless a language is named. A run with -Language shows every text of PodWin
# in that language, and the pseudo-locale is made out of the English text (Get-ExpectedUiText), so a step that names no language
# reads what the app shows. The parameter has the name of the parameter of the script, so the language of the run is not read
# here by name but through Get-SmokeResourceLanguage, which asks the scope of the script.
function Get-ResourceValue([string] $Name, [string] $Language = '') {
    if (-not $Language) { $Language = Get-SmokeResourceLanguage }
    $resourcePath = Join-Path $PSScriptRoot "..\src\PodWin.App\Strings\$Language\Resources.resw"
    if (-not (Test-Path -LiteralPath $resourcePath)) {
        throw "Localized resources for '$Language' were not found at '$resourcePath'."
    }
    $resources = [xml](Get-Content -LiteralPath $resourcePath -Raw -Encoding UTF8)
    $entry = @($resources.root.data | Where-Object { $_.name -eq $Name })[0]
    if (-not $entry) { throw "Resource $Name was not found in Resources.resw." }
    return [string] $entry.value
}

# The language of the strings that a run expects: the one that -Language names, and English for the default run and for the
# pseudo-locale, which Get-ExpectedUiText makes out of the English text. It reads the parameter of the script by its scope, so that
# a function with a parameter of the same name (Get-ResourceValue) still gets the language of the run.
function Get-SmokeResourceLanguage {
    $run = Get-Variable -Name Language -Scope Script -ValueOnly -ErrorAction SilentlyContinue
    if ($run -and $run -ine 'qps-ploc') { return [string] $run }
    'en-US'
}

function Assert-LanguageResources([string] $Language) {
    $expectedPageTitle = Get-ResourceValue -Name 'ShellPageTitle.Text' -Language $Language
    $expectedContainers = Get-ResourceValue `
        -Name 'ShellNavContainers.AutomationProperties.Name' -Language $Language
    $expectedImages = Get-ResourceValue `
        -Name 'ShellNavImages.AutomationProperties.Name' -Language $Language
    $null = Wait-ForUi {
        $pageTitle = By-Id 'PageTitle'
        $containers = By-Id 'NavigateContainers'
        $images = By-Id 'NavigateImages'
        if ($pageTitle -and $pageTitle.Current.Name -ceq $expectedPageTitle -and
            $containers -and $containers.Current.Name -ceq $expectedContainers -and
            $images -and $images.Current.Name -ceq $expectedImages) {
            $pageTitle
        }
    } "the $Language page title and navigation labels"
    Write-Host ("PASS: $Language localized page title='$expectedPageTitle'; " +
        "navigation='$expectedContainers','$expectedImages'.")
}

function ConvertTo-LfText([string] $Text) {
    return ($Text -replace "`r`n", "`n") -replace "`r", "`n"
}

function Wait-UpdateStatus([string] $Expected, [string] $What) {
    $null = Wait-InViewport { By-Id 'UpdatesStatus' } $What -PreserveFocus
    $null = Wait-ForUi {
        $status = By-Id 'UpdatesStatus'
        if ($status -and -not $status.Current.IsOffscreen -and (Read-ElementText $status) -ceq $Expected) { $status }
    } $What
}

function Assert-ConsentFieldText(
    [string] $Channel, [string] $SourceEffect, [string] $Impact,
    [string] $Explanation, [string] $Command = '') {
    $expected = [ordered]@{
        ConsentFieldLabel0 = 'Channel'
        ConsentFieldValue0 = $Channel
        ConsentFieldLabel1 = 'Source / Effect'
        ConsentFieldValue1 = $SourceEffect
        ConsentFieldLabel2 = 'Impact'
        ConsentFieldValue2 = $Impact
    }
    if ($Command) {
        $expected.ConsentFieldLabel3 = 'Command'
        $expected.ConsentFieldValue3 = $Command
    }
    foreach ($id in $expected.Keys) {
        $element = Wait-ForUi {
            $candidate = By-Id $id
            if ($candidate) { $candidate }
        } "consent element $id"
        if ($element.Current.Name -ne $expected[$id]) {
            throw "Consent element $id was '$($element.Current.Name)', not '$($expected[$id])'."
        }
    }
    $explanationElement = Wait-ForUi { By-Id 'ConsentExplanation' } 'ConsentExplanation'
    $actualExplanation = ConvertTo-LfText (Read-ElementText $explanationElement)
    $expectedExplanation = ConvertTo-LfText $Explanation
    if (-not [string]::Equals($actualExplanation, $expectedExplanation, [StringComparison]::Ordinal)) {
        throw "ConsentExplanation text was '$actualExplanation', not '$expectedExplanation'."
    }
}

function Assert-ConsentBoundsSettled([string] $Label, [string] $Theme) {
    # Read-only: UIA property reads only, so focus, scroll position, and dialog state are left untouched.
    $script:phase = "consent bounds: $Label ($Theme)"
    $ids = @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentExplanation')
    $script:consentRects = @{}
    $beforeFocus = [System.Windows.Automation.AutomationElement]::FocusedElement
    $beforeId = if ($beforeFocus) { $beforeFocus.Current.AutomationId } else { $null }
    $parts = Wait-ForUi {
        $found = Get-DialogParts
        if ($found) {
            $hostRect = $found.Host.Current.BoundingRectangle
            $layerRect = $found.Root.Current.BoundingRectangle
            $windowRect = $window.Current.BoundingRectangle
            $settled = $true
            foreach ($id in $ids) {
                $element = By-Id $id
                if (-not $element -or $element.Current.IsOffscreen) { $settled = $false; continue }
                $rect = $element.Current.BoundingRectangle
                if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) { $settled = $false; continue }
                $previous = $script:consentRects[$id]
                $script:consentRects[$id] = $rect
                if ($null -eq $previous -or $rect -ne $previous) { $settled = $false }
                if (-not ((Test-VisibleBounds $element $hostRect) -and (Test-VisibleBounds $element $layerRect) -and
                        (Test-VisibleBounds $element $windowRect))) { $settled = $false }
            }
            if ($settled) { $found }
        }
    } "$Label [$Theme] consent fields and explanation to settle inside the dialog viewports"
    $afterFocus = [System.Windows.Automation.AutomationElement]::FocusedElement
    $afterId = if ($afterFocus) { $afterFocus.Current.AutomationId } else { $null }
    if ($afterId -ne $beforeId) {
        $beforeFocusDetails = Format-FocusedElementFailureDetails $beforeFocus
        $afterFocusDetails = Format-FocusedElementFailureDetails $afterFocus
        [Console]::Error.WriteLine(
            "ConsentBoundsFocusFailed; Label=$Label; Theme=$Theme; Before=$beforeFocusDetails; After=$afterFocusDetails")
        throw "$Label consent bounds check moved focus."
    }
    $details = foreach ($id in $ids) { '{0}={1}' -f $id, $script:consentRects[$id] }
    $hostViewport = Get-UiDiagnosticValue { $parts.Host.Current.BoundingRectangle }
    Write-Host ('MEASURED: {0} [{1}] consent bounds {2}; host viewport={3}' -f
        $Label, $Theme, ($details -join '; '), $hostViewport)
}

function Wait-ConsentOpenerSettled([string] $OpenerId) {
    $null = Wait-ForUi { $opener = By-Id $OpenerId; if ($opener -and $opener.Current.IsEnabled) { $opener } } "the $OpenerId opener to be enabled"
}

function Test-ConsentFocusOnOpener([string] $OpenerId) {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and (Test-PodWinOwnedElement $focused) -and $focused.Current.AutomationId -eq $OpenerId) {
            return $true
        }
        $opener = By-Id $OpenerId
        if ($opener -and $opener.Current.HasKeyboardFocus) { return $true }
        (Get-UiDiagnosticItemStatus) -match "(?:^|;)Focus=$([Regex]::Escape($OpenerId))(?:;|$)"
    }
    catch [System.Windows.Automation.ElementNotAvailableException] {
        return $false
    }
}

function Assert-ConsentFocusRestored([string] $OpenerId, [string] $Label, [string] $Theme) {
    $null = Wait-ForUi { Test-ConsentFocusOnOpener $OpenerId } "keyboard focus to return to the $OpenerId opener after declining $Label [$Theme]"
    Write-Host "PASS: focus returned to $OpenerId after declining $Label [$Theme]"
    $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    $focusedDetails = Format-FocusedElementFailureDetails $focused
    Write-Host "MEASURED: focus after declining $Label [$Theme] = $focusedDetails"
}

function Assert-ConsentPreviewJourney {
    $checkTrace = "$startupTrace,update:check"
    $downloadTrace = "$checkTrace,update:download"
    $downloadTitle = 'Download PodWin 1.2.3?'
    $restartTitle = 'Restart and apply PodWin 1.2.3?'
    $startupTitle = 'Register PodWin to start at sign-in?'
    $downloadChannel = 'Direct'
    $restartChannel = 'Direct'
    $startupChannel = 'Direct'
    $downloadSourceEffect = 'GitHub Releases'
    $restartSourceEffect = 'Restarts PodWin'
    $startupSourceEffect = 'Windows Run key'
    $downloadSummary = 'Downloads the update from GitHub Releases without installing it or restarting PodWin.'
    $restartSummary = 'Closes PodWin now, applies the downloaded update, and restarts PodWin.'
    $startupSummary = 'Registers the displayed command in your Windows Run key if Windows allows startup.'
    $startupCommand = '"C:\Example\PodWin.exe"'
    $downloadExplanation = Get-ResourceValue 'ShellUpdateDownloadMessage'
    $restartExplanation = (Get-ResourceValue 'ShellUpdateRestartNoOwned') + "`n`n" + (Get-ResourceValue 'ShellUpdateRestartMessage')
    $startupExplanation = Get-ResourceValue 'DirectStartupConsentMessage'

    $script:phase = 'consent preview setup'
    Set-MinimumWindow
    Initialize-KeyboardInput

    $accentButtonFills = @{}
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        $accentButtonFills[$theme] = Measure-CommandPaletteAccentFill $theme
        $script:phase = "$theme consent preview check update"
        Expand-DistributionDetails
        if ($theme -eq 'Light') {
            Invoke-Button 'CheckUpdates'
            Wait-UpdateStatus 'Version 1.2.3 is available. Download requires your approval.' 'the update available status'
            Assert-Calls 0 $checkTrace
        }

        $script:phase = "$theme consent preview download decline"
        $null = Restore-PodWinForegroundForUiCheck "$theme open download consent"
        Invoke-Button 'DownloadUpdate'
        $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title'
        Assert-ConsentFieldText $downloadChannel $downloadSourceEffect $downloadSummary $downloadExplanation
        Assert-ConsentBoundsSettled 'Download update' $theme
        Assert-DialogGeometry 'Download update' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-ConsentFocusedId 'CloseButton' "$theme download consent initial focus on Close"
        Assert-ConsentTone 'Download update'
        Assert-ConfirmationCloseIsNeutral 'Download update' $theme $accentButtonFills[$theme]
        if ($theme -eq 'Light') {
            Send-Chord @() ([uint16] 0x0D)
            $null = Wait-ForUi { -not (Visible-Name $downloadTitle) } 'the download confirmation to close on Enter'
        }
        else {
            Close-Dialog 'Download update' 'DownloadUpdate'
        }
        Wait-ConsentOpenerSettled 'DownloadUpdate'
        Assert-ConsentFocusRestored 'DownloadUpdate' 'download update' $theme
        Assert-Calls 0 $checkTrace
    }

    $script:phase = 'consent preview confirmed download'
    Invoke-Button 'DownloadUpdate'
    $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title before confirming'
    Invoke-Button 'PrimaryButton'
    Wait-UpdateStatus 'Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.' 'the update ready status'
    Assert-Calls 0 $downloadTrace

    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        Expand-DistributionDetails

        $script:phase = "$theme consent preview restart decline"
        Invoke-Button 'ApplyUpdate'
        $null = Wait-ForUi { Visible-Name $restartTitle } 'the restart confirmation title'
        Assert-ConsentFieldText $restartChannel $restartSourceEffect $restartSummary $restartExplanation
        Assert-ConsentBoundsSettled 'Restart and apply update' $theme
        Assert-DialogGeometry 'Restart and apply update' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-ConsentTone 'Restart and apply update'
        Close-Dialog 'Restart and apply update' 'ApplyUpdate'
        Wait-ConsentOpenerSettled 'ApplyUpdate'
        Assert-ConsentFocusRestored 'ApplyUpdate' 'restart and apply update' $theme
        Assert-Calls 0 $downloadTrace

        $script:phase = "$theme consent preview startup decline"
        $toggle = Wait-ForUi { By-Id 'DirectStartupToggle' } 'the Start at sign-in toggle'
        $toggle.SetFocus()
        $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null = Wait-ForUi { Visible-Name $startupTitle } 'the startup confirmation title'
        Assert-ConsentFieldText $startupChannel $startupSourceEffect $startupSummary $startupExplanation $startupCommand
        Assert-ConsentBoundsSettled 'Start at sign-in Direct' $theme
        $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } 'startup ConsentExplanation'
        if ((Read-ElementText $explanation).Contains($startupCommand)) {
            throw "Startup ConsentExplanation contains the separately displayed command $startupCommand."
        }
        Assert-DialogGeometry 'Start at sign-in Direct' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentFieldLabel3', 'ConsentFieldValue3', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-ConsentTone 'Start at sign-in Direct'
        Close-Dialog 'Start at sign-in Direct' 'DirectStartupToggle'
        $null = Wait-ForUi {
            $startupToggle = By-Id 'DirectStartupToggle'
            if ($startupToggle -and
                $startupToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { $startupToggle }
        } 'the Start at sign-in toggle to return to Off'
        Wait-ConsentOpenerSettled 'DirectStartupToggle'
        Assert-ConsentFocusRestored 'DirectStartupToggle' 'Start at sign-in Direct' $theme
        $null = Wait-ForUi { Visible-Name 'Off. No startup command is registered for this installation.' } 'the Off startup status'
        Assert-Calls 0 $downloadTrace
    }

    Write-Host "PASS: consent preview opened download, restart, and startup confirmations in Light and Dark; only the download was confirmed and no restart, startup, or Run key write occurred. trace=$downloadTrace"
}

# The Store build has one distribution confirmation: Start at sign-in through the Windows startup task. It gets the same
# field, geometry, tone, and focus checks as the Direct startup confirmation, in Light and Dark, and is always declined,
# so the in-memory startup task is never asked to enable.
function Assert-StoreConsentPreviewJourney {
    $startupTitle = 'Start PodWin when you sign in to Windows?'
    $startupChannel = 'Microsoft Store'
    $startupSourceEffect = 'Windows startup task'
    $startupSummary = 'Asks Windows to start PodWin when you sign in.'
    $startupExplanation = Get-ResourceValue 'LaunchAtSignInConsentMessage'
    $offStatus = 'Off. PodWin does not start when you sign in.'

    $script:phase = 'Store consent preview setup'
    Set-MinimumWindow
    Initialize-KeyboardInput

    $accentButtonFills = @{}
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        $accentButtonFills[$theme] = Measure-CommandPaletteAccentFill $theme
        $script:phase = "$theme Store consent preview startup decline"
        Expand-DistributionDetails
        # The switch stays disabled until the page has read the Windows setting, which the Off status shows.
        $null = Wait-ForUi {
            $status = By-Id 'LaunchAtSignInStatus'
            if ($status -and $status.Current.Name -ceq $offStatus) { $status }
        } 'the Off startup status before asking'
        $toggle = Wait-ForUi {
            $candidate = By-Id 'LaunchAtSignInToggle'
            if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
        } 'the enabled Start at sign-in toggle'
        $toggle.SetFocus()
        $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null = Wait-ForUi { Visible-Name $startupTitle } 'the Store startup confirmation title'
        Assert-ConsentFieldText $startupChannel $startupSourceEffect $startupSummary $startupExplanation
        Assert-ConsentBoundsSettled 'Start at sign-in Store' $theme
        Assert-DialogGeometry 'Start at sign-in Store' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-ConsentFocusedId 'CloseButton' "$theme Store startup consent initial focus on Close"
        Assert-ConsentTone 'Start at sign-in Store'
        Assert-ConfirmationCloseIsNeutral 'Start at sign-in Store' $theme $accentButtonFills[$theme]
        Close-Dialog 'Start at sign-in Store' 'LaunchAtSignInToggle'
        $null = Wait-ForUi {
            $startupToggle = By-Id 'LaunchAtSignInToggle'
            if ($startupToggle -and
                $startupToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { $startupToggle }
        } 'the Start at sign-in toggle to return to Off'
        Wait-ConsentOpenerSettled 'LaunchAtSignInToggle'
        Assert-ConsentFocusRestored 'LaunchAtSignInToggle' 'Start at sign-in Store' $theme
        $null = Wait-ForUi {
            $status = By-Id 'LaunchAtSignInStatus'
            if ($status -and $status.Current.Name -ceq $offStatus) { $status }
        } 'the Off startup status after declining'
        Assert-Calls 0 $startupTrace
    }

    Write-Host "PASS: Store consent preview opened the Start at sign-in confirmation in Light and Dark and declined it each time; the in-memory startup task was never asked to enable. trace=$startupTrace"
}

function Assert-UpdateRestartJourney {
    $topLevelWindows = @()
    $crashDialogs = @()
    try {
        $script:phase = 'update restart setup'
        Set-MinimumWindow
        Set-DialogAppearance 'Light'
        Expand-DistributionDetails

        $checkTrace = "$startupTrace,update:check"
        $downloadTrace = "$checkTrace,update:download"
        $downloadTitle = 'Download PodWin 1.2.3?'
        $restartTitle = 'Restart and apply PodWin 1.2.3?'

        $script:phase = 'accepted update restart check'
        Invoke-Button 'CheckUpdates'
        Wait-UpdateStatus 'Version 1.2.3 is available. Download requires your approval.' 'the update available status'
        Assert-Calls 0 $checkTrace

        $script:phase = 'accepted update restart download'
        Invoke-Button 'DownloadUpdate'
        $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title'
        Invoke-Button 'PrimaryButton'
        Wait-UpdateStatus 'Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.' 'the update ready status'
        Assert-Calls 0 $downloadTrace

        $script:phase = 'accepted update restart consent'
        Invoke-Button 'ApplyUpdate'
        $null = Wait-ForUi { Visible-Name $restartTitle } 'the restart confirmation title'

        $exitWatch = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Button 'PrimaryButton'
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Refresh()
            $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
            $crashDialogs = @($topLevelWindows | Where-Object {
                    $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
                })
            throw "The accepted update restart did not exit within $TimeoutSeconds seconds."
        }
        $exitWatch.Stop()

        $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
        $crashDialogs = @($topLevelWindows | Where-Object {
                $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
            })
        $remainingWindows = $topLevelWindows.Count
        if ($crashDialogs.Count -ne 0) {
            throw 'The accepted update restart showed the PodWin crash dialog.'
        }
        Assert-NativeSmokeExit -HasExited $process.HasExited -ExitCode $process.ExitCode `
            -RemainingWindows $remainingWindows

        $stderrText = $stderr.GetAwaiter().GetResult()
        $updateApplyMarker = 'NativeSmoke: fake update apply-on-exit requested.'
        $applyMarkers = @($stderrText -split '\r?\n' | Where-Object { $_ -ceq $updateApplyMarker })
        if ($applyMarkers.Count -ne 1) {
            throw "The fake update backend received $($applyMarkers.Count) apply-on-exit requests."
        }

        Write-Host "MEASURED: accepted Restart and apply exited in $($exitWatch.ElapsedMilliseconds) ms; fake apply markers=$($applyMarkers.Count); crash dialogs=$($crashDialogs.Count); remaining top-level windows=$remainingWindows."
        Write-Host 'PASS: accepted Restart and apply requested fake apply-on-exit exactly once with zero real Velopack or network activity.'
        Write-Host 'PASS: accepted Restart and apply exited with code 0, no crash dialog, and no remaining top-level windows.'
    }
    catch {
        $failure = $_.Exception
        $diagnosticPhase = ([string]$script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "UpdateRestartFailed; Phase=$diagnosticPhase; HResult=$($failure.HResult); Type=$($failure.GetType().Name); TopLevelWindows=$($topLevelWindows.Count); CrashDialogs=$($crashDialogs.Count)")
        throw
    }
}

function Assert-UpdateRestartFailureJourney {
    $topLevelWindows = @()
    $crashDialogs = @()
    try {
        $script:phase = 'update restart failure setup'
        Set-MinimumWindow
        Set-DialogAppearance 'Dark'
        Expand-DistributionDetails

        $checkTrace = "$startupTrace,update:check"
        $downloadTrace = "$checkTrace,update:download"
        $downloadTitle = 'Download PodWin 1.2.3?'
        $restartTitle = 'Restart and apply PodWin 1.2.3?'
        $failureTitle = Get-ResourceValue 'ShellUpdateRestartFailedTitle'
        $failureMessage = Get-ResourceValue 'ShellUpdateRestartFailedMessage'
        $failureClose = Get-ResourceValue 'ShellUpdateRestartFailedClose'

        $script:phase = 'accepted update restart failure check'
        Invoke-Button 'CheckUpdates'
        Wait-UpdateStatus 'Version 1.2.3 is available. Download requires your approval.' 'the update available status'
        Assert-Calls 0 $checkTrace

        $script:phase = 'accepted update restart failure download'
        Invoke-Button 'DownloadUpdate'
        $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title'
        Invoke-Button 'PrimaryButton'
        Wait-UpdateStatus 'Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.' 'the update ready status'
        Assert-Calls 0 $downloadTrace

        $script:phase = 'accepted update restart failure consent'
        Invoke-Button 'ApplyUpdate'
        $null = Wait-ForUi { Visible-Name $restartTitle } 'the restart confirmation title'
        Invoke-Button 'PrimaryButton'
        $null = Wait-ForUi { Visible-Name $failureTitle } 'the update restart failed dialog title'

        $script:phase = 'update restart failure dialog assertions'
        $process.Refresh()
        if ($process.HasExited) { throw 'PodWin exited before the update restart failed dialog could be closed.' }
        $message = Wait-ForUi { Visible-Name $failureMessage } 'the update restart failed dialog message'
        if ((Read-ElementText $message) -cne $failureMessage) {
            throw "The update restart failed message does not equal '$failureMessage'."
        }
        $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'the update restart failed dialog Close button'
        if ($closeButton.Current.Name -cne $failureClose) {
            throw "The update restart failed Close button is named '$($closeButton.Current.Name)' instead of '$failureClose'."
        }
        if ($EvidenceDirectory) { Save-DetailsScreenshot 'update-restart-failed-dark' }
        $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))

        $script:phase = 'update restart failure close'
        $exitWatch = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Button 'CloseButton'
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Refresh()
            $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
            $crashDialogs = @($topLevelWindows | Where-Object {
                    $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
                })
            throw "The update restart failed dialog did not close and exit within $TimeoutSeconds seconds."
        }
        $exitWatch.Stop()

        $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
        $crashDialogs = @($topLevelWindows | Where-Object {
                $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
            })
        $remainingWindows = $topLevelWindows.Count
        if ($crashDialogs.Count -ne 0) {
            throw 'The update restart failed dialog exit showed the PodWin crash dialog.'
        }
        Assert-NativeSmokeExit -HasExited $process.HasExited -ExitCode $process.ExitCode `
            -RemainingWindows $remainingWindows

        $stderrText = $stderr.GetAwaiter().GetResult()
        $updateRefusalMarker = 'NativeSmoke: fake update apply-on-exit refused.'
        $updateApplyMarker = 'NativeSmoke: fake update apply-on-exit requested.'
        $refusalMarkers = @($stderrText -split '\r?\n' | Where-Object { $_ -ceq $updateRefusalMarker })
        $applyMarkers = @($stderrText -split '\r?\n' | Where-Object { $_ -ceq $updateApplyMarker })
        if ($refusalMarkers.Count -ne 1) {
            throw "The fake update backend wrote $($refusalMarkers.Count) refusal markers."
        }
        if ($applyMarkers.Count -ne 0) {
            throw "The fake update backend wrote $($applyMarkers.Count) successful apply markers."
        }

        Write-Host "MEASURED: update restart failed dialog remained visible until Close; Close exited in $($exitWatch.ElapsedMilliseconds) ms; refusal markers=$($refusalMarkers.Count); apply markers=$($applyMarkers.Count); crash dialogs=$($crashDialogs.Count); remaining top-level windows=$remainingWindows."
        Write-Host 'PASS: dark update restart failed dialog showed exact resource text and closed PodWin with code 0, no crash dialog, and no remaining windows.'
    }
    catch {
        $failure = $_.Exception
        $diagnosticPhase = ([string]$script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "UpdateRestartFailureFailed; Phase=$diagnosticPhase; HResult=$($failure.HResult); Type=$($failure.GetType().Name); TopLevelWindows=$($topLevelWindows.Count); CrashDialogs=$($crashDialogs.Count)")
        throw
    }
}
