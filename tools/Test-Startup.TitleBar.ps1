function Get-TitleBarParts([switch] $AllowHiddenBack) {
    $bar = Wait-ForUi { By-Id 'ShellTitleBar' } 'the title bar'
    $icon = $bar.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Image))
    $parts = [ordered]@{
        Bar = $bar; Back = By-Id 'PART_BackButton'; Toggle = By-Id 'PART_PaneToggleButton'; Icon = $icon; Title = By-Id 'PART_TitleText'
        Search = By-Id 'CommandPaletteButton'; Session = By-Id 'SessionStatusButton'
        # A maximized window exposes its middle caption button as Restore.
        Minimize = By-Id 'Minimize'; Maximize = $(if ($m = By-Id 'Maximize') { $m } else { By-Id 'Restore' }); Close = By-Id 'Close'
    }
    foreach ($name in $parts.Keys) {
        $allowedHidden = ($AllowHiddenBack -and $name -eq 'Back') -or $name -eq 'Title'
        if (-not $parts[$name] -and -not $allowedHidden) {
            throw "Title bar part $name is not exposed through UI Automation."
        }
    }
    $rects = [ordered]@{}
    foreach ($name in $parts.Keys) {
        $rects[$name] = if ($parts[$name]) { $parts[$name].Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    }
    return $rects
}

function Measure-TitleContrast([string] $Label) {
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $titleElement = Wait-ForUi { By-Id 'PART_TitleText' } "$Label title text"
    $title = $titleElement.Current.BoundingRectangle
    Assert-MeasurableBounds $title "$Label title text"
    $left = [int]($title.Left - $outer.Left)
    $top = [int]($title.Top - $outer.Top)
    $right = [int]($title.Right - $outer.Left)
    $bottom = [int]($title.Bottom - $outer.Top)
    $savePath = if ($EvidenceDirectory) { Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).Path ("titlebar-$Label.png") } else { $null }
    $script:lastSample = -1.0
    $null = Wait-ForUi {
        $script:sample = [PodWinSmoke.Capture]::MaxContrast($process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            $left, $top, $right, $bottom, $savePath)
        $stable = $script:sample -ge 0 -and [Math]::Abs($script:sample - $script:lastSample) -lt 0.01
        $script:lastSample = $script:sample
        $stable
    } "a stable $Label title contrast sample"
    Write-Host ('MEASURED: {0} title text contrast={1:F3} (box x={2}..{3}, y={4}..{5})' -f $Label, $script:sample, $left, $right, $top, $bottom)
    return $script:sample
}

function Get-NativeScale {
    $status = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.ItemStatus.Contains('RasterizationScale=') -and $title.Current.ItemStatus.Contains('TextScale=')) {
            $title.Current.ItemStatus
        }
    } 'the native scale status'
    $raster = [regex]::Match($status, 'RasterizationScale=([0-9.]+)').Groups[1].Value
    $text = [regex]::Match($status, 'TextScale=([0-9.]+)').Groups[1].Value
    $hc = [regex]::Match($status, 'HighContrast=(True|False)').Groups[1].Value
    $pane = [regex]::Match($status, 'OpenPaneLength=([0-9.]+)').Groups[1].Value
    if (-not $raster -or -not $text -or -not $pane) {
        throw "The native smoke status does not report RasterizationScale, TextScale and OpenPaneLength: $status"
    }
    $invariant = [System.Globalization.CultureInfo]::InvariantCulture
    return [pscustomobject]@{
        RasterizationText = $raster; TextText = $text
        Rasterization = [double]::Parse($raster, $invariant); Text = [double]::Parse($text, $invariant)
        HighContrast = if ($hc) { $hc -eq 'True' } else { $null }
        # The app's own value, so the harness can't disagree with the pane it measures.
        OpenPaneLength = [double]::Parse($pane, $invariant)
    }
}

function Convert-TitleBarRegionRects([string] $Value) {
    foreach ($entry in @($Value.Split('|', [StringSplitOptions]::RemoveEmptyEntries))) {
        $coordinates = @($entry.Split(',') | ForEach-Object { [int]::Parse($_,
            [System.Globalization.NumberStyles]::Integer, [System.Globalization.CultureInfo]::InvariantCulture) })
        if ($coordinates.Count -ne 4) { throw "Invalid native title-bar region rectangle '$entry'." }
        [System.Windows.Rect]::new($coordinates[0], $coordinates[1], $coordinates[2], $coordinates[3])
    }
}

function Get-NativeTitleBarRegions {
    $status = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.ItemStatus -match
            'PassthroughRegions=(?<Passthrough>[^;]+);CaptionRegions=(?<Caption>[^;]+)') {
            $title.Current.ItemStatus
        }
    } 'the native title-bar drag region report'
    $match = [regex]::Match($status,
        'PassthroughRegions=(?<Passthrough>[^;]+);CaptionRegions=(?<Caption>[^;]+)')
    [pscustomobject]@{
        Passthrough = @(Convert-TitleBarRegionRects $match.Groups['Passthrough'].Value)
        Caption = @(Convert-TitleBarRegionRects $match.Groups['Caption'].Value)
    }
}

function Assert-TitleBarCaptionAlignment([string] $Label) {
    $script:phase = "$Label title bar alignment"
    $script:settledKey = $null
    $script:settledParts = $null
    # A button that changes its form for a new window width can be missing for a moment. One that stays away is named.
    $partsDeadline = [DateTime]::UtcNow.AddSeconds(5)
    $null = Wait-ForUi {
        try { $parts = Get-TitleBarParts -AllowHiddenBack }
        catch {
            if ($_.Exception.Message -notlike 'Title bar part * is not exposed through UI Automation.' -or
                [DateTime]::UtcNow -ge $partsDeadline) { throw }
            $script:settledKey = $null
            return $false
        }
        $key = ($parts.Values | ForEach-Object { $_.ToString() }) -join ';'
        $settled = $key -eq $script:settledKey
        $script:settledKey = $key
        $script:settledParts = $parts
        $settled
    } "a settled $Label title bar layout"
    $r = $script:settledParts
    $scale = Get-NativeScale
    $close = $r.Close
    # WinUI keeps the 48 DIP title bar and 32 DIP caption buttons top-anchored, so the buttons are flush with the bar top
    # and the content is centered on the bar. The caption buttons are not centered on the bar.
    $barCenter = $r.Bar.Top + $r.Bar.Height / 2
    $topDelta = [Math]::Abs($close.Top - $r.Bar.Top)
    $barHeightExcess = $close.Height - $r.Bar.Height
    $titleBarDipWidth = $r.Bar.Width / $scale.Rasterization
    $sessionDip = $r.Session.Height / $scale.Rasterization
    # Caption line height is 16 DIP; 22 DIP allows for the title-bar pill's control padding and borders.
    $oneLineMax = (16 * $scale.Text) + 22
    Write-Host ('MEASURED title bar {0}: bar={1}, close={2}, scale={3}, text={4}, session={5:F1} DIP, one-line max={6:F1} DIP' -f
        $Label, $r.Bar, $close, $scale.RasterizationText, $scale.TextText, $sessionDip, $oneLineMax)

    $failures = @()
    if ($topDelta -gt 2) { $failures += "caption buttons top differs from the bar top by $topDelta px" }
    if ($barHeightExcess -gt 2) { $failures += "caption buttons are $barHeightExcess px taller than the title bar" }
    $deltas = [ordered]@{}
    foreach ($part in 'Back', 'Toggle', 'Icon', 'Title', 'Search', 'Session') {
        $rect = $r[$part]
        if ($rect.IsEmpty) {
            $hiddenByCompactState = $part -eq 'Title' -and $titleBarDipWidth -lt 1000
            if ($part -ne 'Back' -and -not $hiddenByCompactState) {
                $failures += "$part has no on-screen bounds"; continue
            }
            $reason = if ($hiddenByCompactState) { 'the compact title-bar state' } else { 'this state' }
            Write-Host "NOTE: $Label title bar has no $part bounds (hidden in $reason); its alignment is not measured."
            continue
        }
        $delta = [Math]::Abs(($rect.Top + $rect.Height / 2) - $barCenter)
        $deltas[$part] = $delta
        if ($delta -gt 3) { $failures += "$part center is $delta px from the title bar center" }
    }
    if ($sessionDip -gt $oneLineMax) {
        $failures += "session status pill is $sessionDip DIP tall; one-line maximum is $oneLineMax DIP"
    }
    $searchDipWidth = $r.Search.Width / $scale.Rasterization
    $searchDipHeight = $r.Search.Height / $scale.Rasterization
    $searchLabelThresholdDip = 1140 * [Math]::Min([Math]::Max($scale.Text, 1), 2)
    if ($titleBarDipWidth -lt $searchLabelThresholdDip) {
        if ($searchDipWidth -lt 32 -or $searchDipHeight -lt 32) {
            $failures += "compact search target is $searchDipWidth by $searchDipHeight DIP; both dimensions must be at least 32 DIP"
        }
        if ([Math]::Abs($searchDipWidth - 40) -gt 1) {
            $failures += "search pill is $searchDipWidth DIP wide below $searchLabelThresholdDip DIP; expected 40 DIP"
        }
        if ([Math]::Abs($searchDipHeight - 40) -gt 1) {
            $failures += "search pill is $searchDipHeight DIP tall below $searchLabelThresholdDip DIP; expected 40 DIP"
        }
    }
    elseif ($searchDipWidth -lt 239 -or $searchDipWidth -gt 361) {
        $failures += "search pill is $searchDipWidth DIP wide at $titleBarDipWidth DIP window width"
    }
    if ($r.Session.Left -gt $r.Search.Left) {
        $captionStart = ($r.Minimize.Left, $r.Maximize.Left, $r.Close.Left | Measure-Object -Minimum).Minimum
        $captionGapDip = ($captionStart - $r.Session.Right) / $scale.Rasterization
        if ([Math]::Abs($captionGapDip - 16) -gt 2) {
            $failures += "session trailing edge is $captionGapDip DIP from caption buttons"
        }
        Write-Host ('MEASURED title bar {0} caption gap: {1:F1} DIP; search target: {2:F1} x {3:F1} DIP at {4:F1} DIP title bar width.' -f
            $Label, $captionGapDip, $searchDipWidth, $searchDipHeight, $titleBarDipWidth)
    }
    $windowRect = $window.Current.BoundingRectangle
    $regions = Wait-ForUi {
        $candidate = Get-NativeTitleBarRegions
        $searchCenterX = $r.Search.Left + $r.Search.Width / 2 - $windowRect.Left
        $searchCenterY = $r.Search.Top + $r.Search.Height / 2 - $windowRect.Top
        $sessionCenterX = $r.Session.Left + $r.Session.Width / 2 - $windowRect.Left
        $sessionCenterY = $r.Session.Top + $r.Session.Height / 2 - $windowRect.Top
        if (@($candidate.Passthrough | Where-Object { $_.Contains($searchCenterX, $searchCenterY) }).Count -gt 0 -and
            @($candidate.Passthrough | Where-Object { $_.Contains($sessionCenterX, $sessionCenterY) }).Count -gt 0) {
            $candidate
        }
    } "$Label native passthrough regions to contain the interactive title-bar controls"
    $nativePartRegions = [ordered]@{}
    $nativeRegionTolerancePixels = 4
    foreach ($part in 'Search', 'Session') {
        $rect = $r[$part]
        $centerX = $rect.Left + $rect.Width / 2 - $windowRect.Left
        $centerY = $rect.Top + $rect.Height / 2 - $windowRect.Top
        $nativeMatches = @($regions.Passthrough | Where-Object {
            $relative = $_
            $relative.Inflate(4, 4)
            $relative.Contains($centerX, $centerY)
        })
        if (-not $nativeMatches) {
            $failures += "$part center is not in a native Passthrough region"
            continue
        }
        $nativePartRegions[$part] = $nativeMatches[0]
        $nativeWidthDelta = [Math]::Abs($nativeMatches[0].Width - $rect.Width)
        $nativeHeightDelta = [Math]::Abs($nativeMatches[0].Height - $rect.Height)
        # The native geometry is measured in physical pixels; excess is bounded on both sides so a
        # passthrough region cannot consume the caption or drag area.
        if ($nativeWidthDelta -gt $nativeRegionTolerancePixels -or $nativeHeightDelta -gt $nativeRegionTolerancePixels) {
            $failures += "$part native Passthrough size differs by $nativeWidthDelta by $nativeHeightDelta px"
        }
    }
    if ($nativePartRegions.Contains('Search') -and $nativePartRegions.Contains('Session') -and
        $nativePartRegions.Search.IntersectsWith($nativePartRegions.Session)) {
        $failures += "Search and Session native Passthrough regions overlap"
    }
    $captionWidthDip = if ($regions.Caption.Count) {
        ($regions.Caption | ForEach-Object { $_.Width } | Measure-Object -Maximum).Maximum /
            $scale.Rasterization
    } else { 0 }
    if ($captionWidthDip -lt 48) {
        $failures += "largest native Caption region is only $captionWidthDip DIP"
    }
    $deltaText = @($deltas.Keys | ForEach-Object { '{0}={1:F1}' -f $_, $deltas[$_] }) -join ', '
    Write-Host ('MEASURED title bar {0} alignment: caption top delta={1:F1}, caption height excess={2:F1}; content center deltas to bar: {3}; passthrough={4}, caption={5}' -f
        $Label, $topDelta, $barHeightExcess, $deltaText, $regions.Passthrough.Count, $regions.Caption.Count)
    if ($failures) { throw "Title bar $Label is misaligned with the caption buttons: $($failures -join '; ')." }
    Write-Host "PASS: title bar $Label is aligned with the caption buttons at $($scale.RasterizationText) display scale."
}

function Assert-CaptionGlyph([string] $Theme) {
    if ($script:highContrast) { Write-Host "SKIPPED (high contrast): $Theme caption glyph contrast gate"; return }
    $script:phase = "$Theme caption glyph"
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $minimize = Wait-ForUi { By-Id 'Minimize' } "$Theme Minimize caption button"
    $rect = $minimize.Current.BoundingRectangle
    Assert-MeasurableBounds $rect "$Theme Minimize caption button"
    $left = [int]($rect.Left - $outer.Left)
    $top = [int]($rect.Top - $outer.Top)
    $right = [int]($rect.Right - $outer.Left)
    $bottom = [int]($rect.Bottom - $outer.Top)
    # A dark glyph is darker than its background in Light; a light glyph is lighter in Dark.
    $polarity = if ($Theme -eq 'Light') { -1 } else { 1 }
    $savePath = if ($EvidenceDirectory) { Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).Path "caption-$Theme.png" } else { $null }
    $script:lastGlyph = $null
    $script:glyph = $null
    try {
        $null = Wait-ForUi {
            $stats = [PodWinSmoke.Capture]::GlyphStats($process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
                $left, $top, $right, $bottom, 6, $polarity, $savePath)
            $key = if ($stats) { '{0}|{1}' -f $stats[0], $stats[2] } else { $null }
            $stable = $key -and $key -eq $script:lastGlyph
            $script:lastGlyph = $key
            if ($stable) { $script:glyph = $stats }
            $stable
        } "a stable $Theme caption glyph capture"
    }
    catch {
        throw "Caption glyph evidence is unsupported on this host: PrintWindow returned no usable capture of the Minimize button. $($_.Exception.Message)"
    }
    $count = [int]$script:glyph[0]
    $separation = $script:glyph[1]
    $background = $script:glyph[2]
    Write-Host ('MEASURED caption glyph {0}: pixels={1}, separation={2:F3}, background={3:F3}' -f $Theme, $count, $separation, $background)
    if ($count -lt 4) { throw "The $Theme Minimize caption glyph is not visible ($count stroke pixels; at least 4 are required)." }
    Write-Host "PASS: $Theme Minimize caption glyph contrasts with its button background."
}

function Close-CleanlyAndAssert([string] $Label) {
    $script:phase = "$Label normal close"
    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request normal close.' }
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remaining = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remaining
    Write-Host "PASS: $Label closed normally with exit code zero and no remaining top-level windows."
}

function Restore-PodWinForeground {
    # UIA SetFocus asks the launched window to activate; the foreground check then confirms it.
    (Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor').SetFocus()
    Assert-ForegroundWindow
}

function Assert-TitleBarDimming {
    Initialize-KeyboardInput
    Add-Type -AssemblyName System.Windows.Forms
    $null = Wait-ForUi { By-Id 'PART_TitleText' } 'the title text'
    $script:phase = 'active title contrast'
    Restore-PodWinForeground
    $active = Measure-TitleContrast 'active'
    if ($active -lt 0.30) { throw "The active title text has too little contrast to measure dimming ($active)." }

    $script:phase = 'inactive title contrast'
    $helper = [System.Windows.Forms.Form]::new()
    try {
        $helper.Text = 'PodWin harness helper'
        $helper.ShowInTaskbar = $false
        $helper.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
        $helper.Size = [System.Drawing.Size]::new(280, 120)
        $helper.Location = [System.Drawing.Point]::new(60, 60)
        $helper.Show()
        $null = $helper.Activate()
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while ([DateTime]::UtcNow -lt $deadline -and [PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $helper.Handle) {
            $null = [PodWinSmoke.Keyboard]::SetForegroundWindow($helper.Handle)
            [System.Windows.Forms.Application]::DoEvents()
            Start-Sleep -Milliseconds 100
        }
        if ([PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $helper.Handle) {
            throw 'Windows declined the harness helper window foreground request; inactive dimming cannot be proven.'
        }
        if ([PodWinSmoke.Keyboard]::GetForegroundWindow() -eq $process.MainWindowHandle) { throw 'PodWin is still the foreground window.' }
            $inactive = Measure-TitleContrast 'inactive'
            Write-Host ('MEASURED: inactive/active title contrast ratio={0:F3}' -f ($inactive / $active))
            if ($script:highContrast) {
                # High contrast owns the caption palette. Windows may intentionally keep active and
                # inactive caption text identical; requiring luminance dimming would reduce its contract.
                if ([Math]::Abs($inactive - $active) -gt 0.08) {
                    [Console]::Error.WriteLine("TitleDimming gate failed; active=$active; inactive=$inactive; highContrast=True")
                    throw 'The high-contrast title text did not retain the system foreground contrast while inactive.'
                }
            }
            elseif (-not ($inactive -le $active * 0.85 -and $inactive -le $active - 0.08)) {
                [Console]::Error.WriteLine("TitleDimming gate failed; active=$active; inactive=$inactive; highContrast=False")
                throw 'The title text did not dim when the window was inactive.'
            }
    }
    finally { $helper.Close(); $helper.Dispose() }

    $script:phase = 'reactivated title contrast'
    Restore-PodWinForeground
    $restored = Measure-TitleContrast 'reactivated'
    if ([Math]::Abs($restored - $active) -gt 0.08) {
        [Console]::Error.WriteLine("TitleDimming gate failed; active=$active; reactivated=$restored")
        throw 'The title text did not return to its active look.'
    }
    if ($script:highContrast) {
        Write-Host ('PASS: the high-contrast title text retained system foreground contrast while inactive ({0:F3} -> {1:F3}) and reactivated ({2:F3}).' -f $active, $inactive, $restored)
    }
    else {
        Write-Host ('PASS: the title text dimmed when inactive (contrast {0:F3} -> {1:F3}) and returned when reactivated ({2:F3}).' -f $active, $inactive, $restored)
    }
}

function Format-TitleRect($Rect) { '{0:F0}..{1:F0}' -f $Rect.Left, $Rect.Right }

function Assert-TitleBarRightToLeft($Ltr) {
    $r = Get-TitleBarParts
    $caption = [Math]::Min($r.Minimize.Left, [Math]::Min($r.Maximize.Left, $r.Close.Left))
    $parts = 'Back', 'Toggle', 'Icon', 'Title', 'Search', 'Session'
    Write-Host ('MEASURED: RTL bar={0}; caption buttons start at {1:F0}; ' -f (Format-TitleRect $r.Bar), $caption +
        (($parts | ForEach-Object { "$_=$(Format-TitleRect $r[$_])" }) -join '; '))
    Write-Host ('MEASURED: LTR bar={0}; ' -f (Format-TitleRect $Ltr.Bar) + (($parts | ForEach-Object { "$_=$(Format-TitleRect $Ltr[$_])" }) -join '; '))
    $overlap = @($parts | Where-Object { $r[$_].Right -gt $caption })
    if ($overlap) {
        [Console]::Error.WriteLine("TitleBar RTL gate failed; $($overlap -join ',') overlap the caption buttons at $caption.")
        throw 'Title bar content overlaps the caption buttons.'
    }
    $ltrOrdered = $Ltr.Back.Left -lt $Ltr.Toggle.Left -and $Ltr.Toggle.Left -lt $Ltr.Icon.Left -and $Ltr.Icon.Left -lt $Ltr.Title.Left
    $mirrored = $r.Back.Left -gt $r.Toggle.Left -and $r.Toggle.Left -gt $r.Icon.Left -and $r.Icon.Left -gt $r.Title.Left
    if (-not $ltrOrdered -or -not $mirrored) {
        [Console]::Error.WriteLine("TitleBar RTL gate failed; ltrOrdered=$ltrOrdered; mirrored=$mirrored")
        throw 'The title bar content is not mirrored for right-to-left.'
    }
    if (-not ($Ltr.Session.Left -gt $Ltr.Search.Left -and $r.Session.Left -lt $r.Search.Left)) {
        throw 'The session button does not move from the visual right of search in left-to-right to the visual left in right-to-left.'
    }
    if ($r.Session.IntersectsWith($r.Search)) {
        throw 'The right-to-left session and command palette buttons overlap.'
    }
    $center = ($r.Bar.Left + $r.Bar.Right) / 2
    $ltrCenter = ($Ltr.Bar.Left + $Ltr.Bar.Right) / 2
    if (-not ($r.Back.Left -gt $center -and $Ltr.Back.Right -lt $ltrCenter)) {
        throw 'The back button is not on the leading edge (right in right-to-left, left otherwise).'
    }
    Write-Host 'PASS: right-to-left mirrors the title-bar anatomy, places Session left of Search, and avoids caption and control overlap.'
}

function Assert-TitleBarJourney {
    Assert-TitleBarDimming
    $ltr = Get-TitleBarParts
    Assert-TitleBarCaptionAlignment 'left-to-right'
    Set-MinimumWindow
    Close-CleanlyAndAssert 'the left-to-right run'

    $script:phase = 'right-to-left launch'
    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $path
    $info.WorkingDirectory = Split-Path -Parent $path
    $info.UseShellExecute = $false
    $info.RedirectStandardError = $true
    $info.Arguments = '--native-smoke-rtl'
    $script:process.Dispose()
    $script:process = Invoke-StartupProcess $info
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the right-to-left native window'
    Assert-Calls 0 $startupTrace
    $script:phase = 'right-to-left title bar'
    Assert-TitleBarRightToLeft $ltr
    Assert-TitleBarCaptionAlignment 'right-to-left'
    Assert-AccessKeyTipsOnEveryDestination 'RightToLeft'
    Assert-Calls 0 $startupTrace
}
