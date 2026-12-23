function Assert-EnvironmentContent {
    foreach ($name in @(
        'Inventory connection',
        'External WSLc sessions',
        'Session manager version',
        'WSL version',
        'Not reported',
        'WSLc version',
        '3.0.4'
    )) {
        $null = Wait-InViewport { By-Name $name } "visible Environment content: $name"
    }
}

function Assert-EnvironmentActions {
    # No policy is set in this scenario, so Managed by your organization is not on the page at all.
    if ((By-Id 'EnvironmentManagedRefresh') -or (By-Id 'EnvironmentManagedRows')) {
        throw 'Environment showed Managed by your organization although no policy is set.'
    }
    Write-Host 'PASS: Environment has no Managed by your organization section when no policy is set.'
    $hostBuild = [Environment]::OSVersion.Version.Build
    $hostArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    $capabilityExpectations = Get-EnvironmentCapabilityExpectations $hostBuild $hostArchitecture
    Initialize-KeyboardInput
    Assert-ForegroundWindow
    $keyboardAnchor = Wait-InViewport {
        $element = By-Id 'EnvironmentDiscoverButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Environment keyboard focus anchor'
    $keyboardAnchor.SetFocus()
    $null = Wait-ForUi {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentDiscoverButton') { $focused }
    } 'Environment keyboard focus anchor'

    $capabilityRow = $null
    for ($tabCount = 1; $tabCount -le 30; $tabCount++) {
        Send-Chord ([uint16[]] @()) ([uint16] 0x09)
        Start-Sleep -Milliseconds 120
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentCapability_DiscoveryInventory') {
            $capabilityRow = $focused
            break
        }
    }
    if (-not $capabilityRow) {
        for ($tabCount = 1; $tabCount -le 30; $tabCount++) {
            Send-Chord ([uint16[]] ([uint16] 0x10)) ([uint16] 0x09)
            Start-Sleep -Milliseconds 120
            $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
            if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentCapability_DiscoveryInventory') {
                $capabilityRow = $focused
                break
            }
        }
    }
    if (-not $capabilityRow) {
        throw 'Keyboard Tab/Shift+Tab traversal did not reach EnvironmentCapability_DiscoveryInventory within 30 Tab presses.'
    }
    if (-not $capabilityRow.Current.IsKeyboardFocusable) {
        throw 'EnvironmentCapability_DiscoveryInventory was reached by UIA but is not keyboard-focusable.'
    }
    if ($capabilityRow.Current.IsOffscreen) {
        throw 'EnvironmentCapability_DiscoveryInventory is keyboard-focused but offscreen.'
    }
    $capabilityRow = Wait-InViewport {
        $element = By-Id 'EnvironmentCapability_DiscoveryInventory'
        if ($element -and $element.Current.HasKeyboardFocus -and -not $element.Current.IsOffscreen) { $element }
    } 'focused Environment capability row'

    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $rect = $capabilityRow.Current.BoundingRectangle
    $left = [int][Math]::Max(0, [Math]::Floor($rect.Left - $outer.Left))
    $top = [int][Math]::Max(0, [Math]::Floor($rect.Top - $outer.Top))
    $right = [int][Math]::Min([int]$outer.Width, [Math]::Ceiling($rect.Right - $outer.Left))
    $bottom = [int][Math]::Min([int]$outer.Height, [Math]::Ceiling($rect.Bottom - $outer.Top))
    $baselinePath = Join-Path $PSScriptRoot '..\artifacts\environment-capability-focus-before.png'
    $null = [System.IO.Directory]::CreateDirectory((Split-Path -Parent $baselinePath))
    Remove-Item -LiteralPath $baselinePath -Force -ErrorAction SilentlyContinue

    $keyboardAnchor.SetFocus()
    $null = Wait-ForUi {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentDiscoverButton') { $focused }
    } 'Environment keyboard anchor for focus-visual baseline'
    Start-Sleep -Milliseconds 180
    $scale = Get-NativeScale
    $baseline = [PodWinSmoke.Capture]::BorderPixelDifference(
        $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
        $left, $top, $right, $bottom, $scale.Rasterization, $baselinePath)
    if ($baseline -ne -1) {
        throw 'Environment capability focus baseline capture did not initialize.'
    }

    $returnTabCount = 0
    $focusedAgain = $false
    for ($tabCount = 1; $tabCount -le 30; $tabCount++) {
        Send-Chord ([uint16[]] @()) ([uint16] 0x09)
        Start-Sleep -Milliseconds 120
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentCapability_DiscoveryInventory') {
            $returnTabCount = $tabCount
            $focusedAgain = $true
            break
        }
    }
    if (-not $focusedAgain) {
        throw 'Keyboard Tab traversal could not return to EnvironmentCapability_DiscoveryInventory within 30 Tab presses.'
    }
    $afterRect = Wait-InViewport {
        $element = By-Id 'EnvironmentCapability_DiscoveryInventory'
        if ($element -and $element.Current.HasKeyboardFocus -and -not $element.Current.IsOffscreen) { $element }
    } 'refocused Environment capability row'
    $after = $afterRect.Current.BoundingRectangle
    $left = [int][Math]::Max(0, [Math]::Floor($after.Left - $outer.Left))
    $top = [int][Math]::Max(0, [Math]::Floor($after.Top - $outer.Top))
    $right = [int][Math]::Min([int]$outer.Width, [Math]::Ceiling($after.Right - $outer.Left))
    $bottom = [int][Math]::Min([int]$outer.Height, [Math]::Ceiling($after.Bottom - $outer.Top))
    $changedBorderPixels = [PodWinSmoke.Capture]::BorderPixelDifference(
        $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
        $left, $top, $right, $bottom, $scale.Rasterization, $baselinePath)
    Remove-Item -LiteralPath $baselinePath -Force -ErrorAction SilentlyContinue
    if ($changedBorderPixels -lt 20) {
        throw "EnvironmentCapability_DiscoveryInventory gained keyboard focus but showed no measurable focus border change (changed=$changedBorderPixels)."
    }
    Write-Host "PASS: Keyboard Tab reached EnvironmentCapability_DiscoveryInventory within $returnTabCount Tab press(es) and drew a visible focus border (changed=$changedBorderPixels border pixels)."

    foreach ($expectation in $capabilityExpectations) {
        $row = Wait-InViewport { By-Id $expectation[0] } "$($expectation[0]) capability row"
        if (-not $row.Current.Name.StartsWith($expectation[1], [System.StringComparison]::Ordinal)) {
            throw "$($expectation[0]) exposed '$($row.Current.Name)' instead of '$($expectation[1])'."
        }
    }
    Invoke-Button 'EnvironmentCopyDiagnosticsButton'
    Assert-Calls 0 $startupTrace
    $discover = Wait-InViewport { By-Id 'EnvironmentDiscoverButton' } 'Environment Discover action'
    if ($discover.Current.Name -ne 'Retry discovery' -or -not $discover.Current.IsEnabled) {
        throw "Environment Retry discovery action was '$($discover.Current.Name)' or disabled."
    }
    $connect = Wait-InViewport { By-Id 'EnvironmentSessionConnect_69' } 'Environment session Connect action'
    if ($connect.Current.Name -ne 'Connect to UI smoke' -or -not $connect.Current.IsEnabled) {
        throw "Environment Connect action was '$($connect.Current.Name)' or disabled."
    }
    $viewport = $window.Current.BoundingRectangle
    Assert-VisibleBounds $connect $viewport 'EnvironmentSessionConnect_69'
    $row = $null
    try {
        $walk = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $parent = $walk.GetParent($connect)
        for ($depth = 0; $depth -lt 16 -and $parent; $depth++) {
            if ($parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::DataItem -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::Group -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::Custom) {
                $row = $parent
                break
            }
            $parent = $walk.GetParent($parent)
        }
    } catch {}
    if (-not $row) {
        throw 'The environment session Connect action was not contained by a discoverable session row.'
    }
    Assert-VisibleBounds $row $viewport 'environment-session-row'
    Save-DetailsScreenshot 'environment-session-row'
    Write-Host 'PASS: environment-session-row capture is visible and Connect is inside the viewport and unclipped.'

    Invoke-Button 'EnvironmentSessionConnect_69'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'Environment connection consent title'
    Assert-Calls 0 $startupTrace
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi {
        if (-not (Visible-Name 'Connect to UI smoke?') -and -not (By-Id 'CloseButton')) { $true }
    } 'Environment connection consent to close'
    $null = Wait-ForUi {
        $button = By-Id 'EnvironmentSessionConnect_69'
        if ($button -and $button.Current.IsEnabled) { $button }
    } 'Environment Connect action after declining consent'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: Environment capability rows and Copy diagnostics use existing observations; opening/copying dispatches nothing.'
    Write-Host 'PASS: Environment Discover and per-session Connect are explicit; declining consent dispatches nothing.'
}
