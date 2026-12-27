# Every button that the open flyout shows draws its whole text, in every language and at every text size. The buttons share two columns,
# and the flyout scrolls, so each one is scrolled into view before it is measured.
function Assert-SessionFlyoutButtonTexts([string] $Label) {
    $measured = 0
    foreach ($id in 'ConnectButton', 'SwitchSessionButton', 'ObserveOwnedSessionButton', 'DisconnectButton', 'CreateOwnedSessionButton',
        'RemoveEmptySessionRoot', 'ReconnectOwnedSessionButton', 'CheckAgainButton', 'DiscoverButton', 'TerminateOwnedSessionButton',
        'WatchSessionEventsButton') {
        if (-not (Find-SessionFlyoutElement $id)) { continue }
        Scroll-ElementIntoView (Find-SessionFlyoutElement $id) "$Label $id"
        $button = Wait-ForUi { Find-VisibleSessionFlyoutElement $id } "$Label $id in view"
        Assert-ButtonTextFits $button "$id ($Label)"
        $measured++
    }
    if ($measured -eq 0) { throw "$Label shows no button to measure." }
}

function Assert-SessionFlyoutFit([string] $Label) {
    $flyoutReopened = $false
    while ($true) {
        $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Label SessionFlyout visible"
        # The popup animates into place after UIA reports it; compare children only against a settled rectangle.
        $flyoutRect = $flyout.Current.BoundingRectangle
        $settleDeadline = [DateTime]::UtcNow.AddSeconds(5)
        do {
            Start-Sleep -Milliseconds 400
            $previousRect = $flyoutRect
            $flyout = Find-VisibleSessionFlyoutElement 'SessionFlyout'
            if (-not $flyout) { break }
            $flyoutRect = $flyout.Current.BoundingRectangle
        } while (($flyoutRect -ne $previousRect) -and [DateTime]::UtcNow -lt $settleDeadline)
        if ($flyout) { break }

        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        $foreground = [PodWinSmoke.Keyboard]::GetForegroundWindow()
        $foregroundClass = try {
            $foregroundElement = [System.Windows.Automation.AutomationElement]::FromHandle($foreground)
            if ($foregroundElement) { [string] $foregroundElement.Current.ClassName } else { '' }
        } catch { '' }
        $foregroundClass = $foregroundClass -replace '[\x00-\x1F\x7F;]', '_'
        if ([string]::IsNullOrWhiteSpace($foregroundClass)) { $foregroundClass = '<unavailable>' }
        if ($foreground -eq $process.MainWindowHandle) {
            [Console]::Error.WriteLine(
                "SessionFlyoutClosedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened")
            throw "$Label SessionFlyout closed while measuring."
        }
        [Console]::Error.WriteLine(
            "FlyoutDismissedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened")
        if ($flyoutReopened) { throw "$Label SessionFlyout closed while measuring." }

        $flyoutReopened = $true
        Restore-PodWinForeground
        Open-SessionFlyout
    }
    if ($flyoutRect.IsEmpty -or $flyoutRect.Width -le 0 -or $flyoutRect.Height -le 0) {
        throw "$Label SessionFlyout has no positive bounds."
    }
    $windowRect = $window.Current.BoundingRectangle
    if (-not (Test-RectInside $flyoutRect $windowRect)) {
        throw "$Label SessionFlyout is outside the window bounds."
    }
    $scale = Get-NativeScale
    $captions = @('Minimize', 'Maximize', 'Restore', 'Close' | ForEach-Object { By-Id $_ } |
        Where-Object { $_ -and -not $_.Current.BoundingRectangle.IsEmpty })
    if (-not $captions) { throw "$Label cannot measure the title-bar caption buttons." }
    $captionLeft = ($captions | ForEach-Object { $_.Current.BoundingRectangle.Left } |
        Measure-Object -Minimum).Minimum
    $captionRight = ($captions | ForEach-Object { $_.Current.BoundingRectangle.Right } |
        Measure-Object -Maximum).Maximum
    $captionGapDip = ($captionLeft - $flyoutRect.Right) / $scale.Rasterization
    $windowRightGapDip = ($windowRect.Right - $flyoutRect.Right) / $scale.Rasterization
    # $window is the outer Win32 rectangle; the native caption buttons end before its invisible resize border.
    $windowCaptionInsetDip = ($windowRect.Right - $captionRight) / $scale.Rasterization
    $expectedWindowRightGapDip =
        (($captionRight - $captionLeft) / $scale.Rasterization) + 16 + $windowCaptionInsetDip
    $captionPlacementInvalid = if ($RightToLeft) {
        $captionGapDip -lt 0
    }
    else {
        [Math]::Abs($captionGapDip - 16) -gt 2 -or
            [Math]::Abs($windowRightGapDip - $expectedWindowRightGapDip) -gt 2
    }
    if ($captionPlacementInvalid) {
        [Console]::Error.WriteLine(
            "SessionFlyoutPlacementFailed; Label=$Label; CaptionGapDip=$captionGapDip; WindowRightGapDip=$windowRightGapDip; ExpectedWindowRightGapDip=$expectedWindowRightGapDip")
        throw "$Label SessionFlyout is not docked 16 DIP before the caption buttons."
    }
    if ($RightToLeft) {
        $sessionButton = By-Id 'SessionStatusButton'
        if (-not $sessionButton) {
            [Console]::Error.WriteLine(
                "SessionFlyoutAnchorFailed; Label=$Label; SessionButton=missing; FlyoutRect=$flyoutRect")
            throw "$Label cannot measure the Session button for the right-to-left flyout anchor."
        }
        $sessionRect = $sessionButton.Current.BoundingRectangle
        $rtlExpectedLeadingGapDip = 16
        $rtlAnchorToleranceDip = 2
        $rtlVerticalToleranceDip = 16
        $rtlLeadingGapDip = ($sessionRect.Left - $flyoutRect.Left) / $scale.Rasterization
        $rtlVerticalGapDip = ($flyoutRect.Top - $sessionRect.Bottom) / $scale.Rasterization
        $leadingEdgeAligned =
            [Math]::Abs($rtlLeadingGapDip - $rtlExpectedLeadingGapDip) -le $rtlAnchorToleranceDip
        $belowSessionButton =
            $rtlVerticalGapDip -ge 0 -and $rtlVerticalGapDip -le $rtlVerticalToleranceDip
        if (-not ($leadingEdgeAligned -and $belowSessionButton)) {
            [Console]::Error.WriteLine(
                "SessionFlyoutAnchorFailed; Label=$Label; LeadingGapDip=$rtlLeadingGapDip; ExpectedLeadingGapDip=$rtlExpectedLeadingGapDip; LeadingToleranceDip=$rtlAnchorToleranceDip; VerticalGapDip=$rtlVerticalGapDip; VerticalToleranceDip=$rtlVerticalToleranceDip; FlyoutRect=$flyoutRect; SessionRect=$sessionRect")
            throw "$Label SessionFlyout is not anchored to the Session button in right-to-left."
        }
        Write-Host "PASS: $Label SessionFlyout is anchored to the Session button in right-to-left (LeadingGapDip=$rtlLeadingGapDip; ExpectedLeadingGapDip=$rtlExpectedLeadingGapDip; LeadingToleranceDip=$rtlAnchorToleranceDip; VerticalGapDip=$rtlVerticalGapDip; VerticalToleranceDip=$rtlVerticalToleranceDip; FlyoutRect=$flyoutRect; SessionRect=$sessionRect)."
    }
    Write-Host "PASS: $Label SessionFlyout is inside the window and its right edge clears the caption buttons by $captionGapDip DIP."
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Label SessionPicker inside SessionFlyout"
    # Flyout actions are collapsed (absent from UIA) when inapplicable, so each one is checked only when it is shown in this state.
    $actionIds = 'ConnectButton', 'SwitchSessionButton', 'ObserveOwnedSessionButton', 'DisconnectButton', 'CreateOwnedSessionButton',
        'ReconnectOwnedSessionButton', 'DiscoverButton', 'TerminateOwnedSessionButton', 'SwitchToPodWinSessionButton',
        'CheckAgainButton', 'SessionCapabilityText', 'SessionFlyoutGuidance'
    $checked = @{ SessionPicker = $picker }
    $actionTimeoutSeconds = $TimeoutSeconds
    try {
        $TimeoutSeconds = 5
        $null = Wait-ForUi {
            $checked.Clear()
            $checked['SessionPicker'] = $picker
            foreach ($actionId in $actionIds) {
                $action = Find-VisibleSessionFlyoutElement $actionId
                if ($action) { $checked[$actionId] = $action }
            }
            $checked.Count -gt 1
        } "$Label SessionFlyout action button visible"
    }
    catch {
        if ($_.Exception.Message -cne 'Native UI assertion timed out.') { throw }
        $foundActionIds = @($checked.Keys | Where-Object { $_ -ne 'SessionPicker' })
        $foundActionIdsText = if ($foundActionIds.Count -gt 0) { $foundActionIds -join ', ' } else { '<none>' }
        [Console]::Error.WriteLine(
            "SessionFlyoutActionsFailed; Looked=$($actionIds -join ', '); Found=$foundActionIdsText")
        throw "$Label SessionFlyout shows no action button to measure; expected at least one of (looked for): $($actionIds -join ', '); found: $foundActionIdsText."
    }
    finally {
        $TimeoutSeconds = $actionTimeoutSeconds
    }
    foreach ($id in $checked.Keys) {
        $element = $checked[$id]
        $bounds = $element.Current.BoundingRectangle
        if (-not (Test-RectInside $bounds $flyoutRect)) {
            Write-Host "MEASURED: $Label $id bounds=$($bounds.X),$($bounds.Y),$($bounds.Width),$($bounds.Height); flyout=$($flyoutRect.X),$($flyoutRect.Y),$($flyoutRect.Width),$($flyoutRect.Height)"
            throw "$Label $id bounds $bounds are not inside SessionFlyout bounds $flyoutRect."
        }
        # The flyout content scrolls within its MaxHeight; the control must be inside the nearest scroll viewer too.
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $viewer = $walker.GetParent($element)
        $viewerPattern = $null
        while ($viewer -and -not $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $viewerPattern)) {
            $viewer = $walker.GetParent($viewer)
        }
        if ($viewer -and -not (Test-RectInside $bounds $viewer.Current.BoundingRectangle)) {
            throw "$Label $id bounds $bounds are clipped by its scroll viewport $($viewer.Current.BoundingRectangle)."
        }
        Write-Host "PASS: $Label $id is fully inside SessionFlyout (bounds $bounds, flyout $flyoutRect)."
    }
    Assert-SessionFlyoutContentWidth $Label
}

# Panels and Borders have no UI Automation peer, so the content Grid is unreachable. Measure three reachable controls:
# the SessionFlyout presenter, the direct-child SessionFlyoutScroll that spans the content Grid, and the SessionPicker for its own cap.
function Assert-SessionFlyoutContentWidth([string] $Label) {
    if (-not ('PodWinSmoke.FlyoutDpi' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name FlyoutDpi -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr window);
'@
    }
    $scale = [PodWinSmoke.FlyoutDpi]::GetDpiForWindow($process.MainWindowHandle) / 96.0
    $contentCapDip = 420.0
    # Half a DIP of measurement tolerance on each stretched control.
    $contentMeasuredCapDip = $contentCapDip + 0.5
    $pickerCapDip = $contentCapDip + 0.5
    $presenterChromeMinPerSideDip = 16.0
    $presenterChromeMaxPerSideDip = 20.0
    $presenterChromeSymmetryToleranceDip = [Math]::Max(1.0, 2 / $scale)

    $presenter = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Label SessionFlyout presenter visible"
    $content = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyoutScroll' } "$Label SessionFlyout content visible for width"
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Label SessionPicker visible for width"
    $presenterRect = $presenter.Current.BoundingRectangle
    $contentRect = $content.Current.BoundingRectangle
    $presenterDip = $presenterRect.Width / $scale
    $contentDip = $contentRect.Width / $scale
    $pickerDip = $picker.Current.BoundingRectangle.Width / $scale
    $presenterBorderPaddingLeftDip = ($contentRect.Left - $presenterRect.Left) / $scale
    $presenterBorderPaddingRightDip = ($presenterRect.Right - $contentRect.Right) / $scale
    $presenterBorderPaddingDip = $presenterBorderPaddingLeftDip + $presenterBorderPaddingRightDip
    $presenterAllowanceDip = $contentCapDip + $presenterBorderPaddingDip
    $widthToleranceDip = 1.0
    $widthDetails = "Label=$Label; PresenterDip=$presenterDip; ContentDip=$contentDip; PickerDip=$pickerDip; BorderPaddingLeftDip=$presenterBorderPaddingLeftDip; BorderPaddingRightDip=$presenterBorderPaddingRightDip; BorderPaddingDip=$presenterBorderPaddingDip; ContentCapDip=$contentCapDip; PresenterAllowanceDip=$presenterAllowanceDip; WidthToleranceDip=$widthToleranceDip; SymmetryToleranceDip=$presenterChromeSymmetryToleranceDip; Scale=$scale"
    if ($contentDip -gt $contentMeasuredCapDip) {
        [Console]::Error.WriteLine("SessionFlyoutContentWidthFailed; $widthDetails")
        throw "$Label SessionFlyout content is $contentDip DIP wide; the content cap is $contentCapDip DIP."
    }
    if ($pickerDip -gt $pickerCapDip) {
        [Console]::Error.WriteLine("SessionFlyoutPickerWidthFailed; $widthDetails")
        throw "$Label SessionPicker is $pickerDip DIP wide; the picker cap is $contentCapDip DIP."
    }
    if ($presenterBorderPaddingLeftDip -lt $presenterChromeMinPerSideDip -or
        $presenterBorderPaddingRightDip -lt $presenterChromeMinPerSideDip -or
        $presenterBorderPaddingLeftDip -gt $presenterChromeMaxPerSideDip -or
        $presenterBorderPaddingRightDip -gt $presenterChromeMaxPerSideDip -or
        [Math]::Abs($presenterBorderPaddingLeftDip - $presenterBorderPaddingRightDip) -gt $presenterChromeSymmetryToleranceDip) {
        [Console]::Error.WriteLine("SessionFlyoutChromeWidthFailed; $widthDetails")
        throw "$Label SessionFlyout presenter chrome is implausible: left $presenterBorderPaddingLeftDip DIP, right $presenterBorderPaddingRightDip DIP; expected $presenterChromeMinPerSideDip-$presenterChromeMaxPerSideDip DIP per side and at most $presenterChromeSymmetryToleranceDip DIP asymmetry."
    }
    if ($presenterDip -gt ($presenterAllowanceDip + $widthToleranceDip)) {
        [Console]::Error.WriteLine("SessionFlyoutPresenterWidthFailed; $widthDetails")
        throw "$Label SessionFlyout presenter is $presenterDip DIP wide; the measured border/padding is $presenterBorderPaddingDip DIP and the allowance is $presenterAllowanceDip DIP."
    }
    Write-Host "PASS: $Label SessionFlyout presenter is $presenterDip DIP wide (measured border/padding $presenterBorderPaddingDip DIP, allowance $presenterAllowanceDip + $widthToleranceDip DIP); content is $contentDip DIP wide and SessionPicker is $pickerDip DIP wide (cap $contentCapDip DIP, scale $scale)."
}
