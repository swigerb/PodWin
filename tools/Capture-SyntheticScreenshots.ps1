<#
.SYNOPSIS
Captures documentation screenshots of the fake-only NativeSmoke PodWin payload.
.DESCRIPTION
The images are synthetic fixture data produced by the fake runtime compiled into
the NativeSmoke payload. They are NOT real WSLc output and show no real
containers, images, sessions, or paths.

The script refuses to run while any PodWin process exists, launches only
-Executable with the default fake runtime (no real WSLc),
resizes that window, connects the fake session through its consent dialog, and
saves each destination in Light and Dark as
<OutputDirectory>\<destination>-<light|dark>.png. A container logs view and a
session flyout view (session-flyout-<light|dark>.png) are captured per theme.
The session flyout is closed for every other capture. Capture uses user32 PrintWindow with PW_RENDERFULLCONTENT on
the PodWin window handle only; the screen and other windows are never captured.
Each bitmap must not be a single color. The app is closed normally; only the
process this script launched is ever force-stopped. Exits nonzero on failure.
Run with Windows PowerShell in an exclusive desktop slot (-STA).
.PARAMETER Store
Uses the Store screenshot output contract. The default output directory is
artifacts\store-screenshots, and every saved PNG must be at least 1366x768.
Unless explicitly supplied, Store mode uses a 1366x768 DIP window, no width
cap, and the 50 MB PNG ceiling. The exact minimum dimensions keep the default
capture compatible with a 1366x768 display at 100% scale.
.PARAMETER Language
With -Store, check the displayed language and save just the six listing
screenshots in upload order in a language subfolder. Include the localized
CAPTIONS.txt for the release checker without replacing local edits.
.PARAMETER Executable
NativeSmoke PodWin.exe to launch.
.PARAMETER OutputDirectory
Destination for the PNG files; created when missing. Defaults to
docs\images\synthetic, or artifacts\store-screenshots with -Store.
.PARAMETER TimeoutSeconds
Per-wait UI timeout.
.PARAMETER WindowWidth
Effective window width in device-independent pixels (DIP). Defaults to 1280 in
documentation mode and 1366 in Store mode.
.PARAMETER WindowHeight
Effective window height in device-independent pixels (DIP). Defaults to 800 in
documentation mode and 768 in Store mode.
.PARAMETER MaxWidth
Maximum PNG width in effective pixels. Defaults to 1280 in documentation mode
and 0 in Store mode; use 0 for no cap.
.PARAMETER MaxBytes
Maximum PNG size in bytes. Defaults to 300,000 in documentation mode and
50,000,000 in Store mode; the maximum is 50 MB.
.EXAMPLE
powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Capture-SyntheticScreenshots.ps1
.EXAMPLE
powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Capture-SyntheticScreenshots.ps1 -Store
.EXAMPLE
powershell.exe -NoProfile -NonInteractive -STA -File .\tools\Capture-SyntheticScreenshots.ps1 -Store -Language de-DE
#>
[CmdletBinding()]
param(
    [switch] $Store,
    [ValidateSet('en-US', 'de-DE', 'es-ES', 'fr-FR', 'ja-JP')]
    [string] $Language,
    [string] $Executable,
    [string] $OutputDirectory,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 30,
    [ValidateRange(1, 10000)]
    [int] $WindowWidth = 1280,
    [ValidateRange(1, 10000)]
    [int] $WindowHeight = 800,
    [ValidateRange(0, 10000)]
    [int] $MaxWidth = 1280,
    [ValidateRange(50000, 50000000)]
    [int] $MaxBytes = 300000
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing

if ($Language -and !$Store) { throw '-Language requires -Store.' }
if ($Store) {
    # Exact Store minimums are sufficient at 100% scale without requiring a larger display.
    if (-not $PSBoundParameters.ContainsKey('WindowWidth')) { $WindowWidth = 1366 }
    if (-not $PSBoundParameters.ContainsKey('WindowHeight')) { $WindowHeight = 768 }
    if (-not $PSBoundParameters.ContainsKey('MaxWidth')) { $MaxWidth = 0 }
    if (-not $PSBoundParameters.ContainsKey('MaxBytes')) { $MaxBytes = 50000000 }
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PodWinShot {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
}
'@

if (-not $Executable) { $Executable = Join-Path $PSScriptRoot '..\artifacts\native-smoke\PodWin.exe' }
if (-not $OutputDirectory) {
    $OutputDirectory = if ($Store) {
        Join-Path $PSScriptRoot '..\artifacts\store-screenshots'
    }
    else {
        Join-Path $PSScriptRoot '..\docs\images\synthetic'
    }
}
if ($Store) {
    $outputPath = [IO.Path]::GetFullPath($OutputDirectory)
    $docsImagesPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\docs\images'))
    $docsImagesPrefix = $docsImagesPath.TrimEnd('\') + '\'
    if ($outputPath.Equals($docsImagesPath, [StringComparison]::OrdinalIgnoreCase) -or
            $outputPath.StartsWith($docsImagesPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Store screenshot capture cannot write under docs\images.'
    }
    if ($Language) {
        . (Join-Path $PSScriptRoot 'Test-Startup.ConsentUpdate.ps1')
        . (Join-Path $PSScriptRoot 'Test-Startup.MinimumSize.ps1')
        $OutputDirectory = Join-Path $OutputDirectory $Language
        $listingShots = @('containers-light', 'container-logs-dark', 'session-flyout-light',
            'images-light', 'networks-light', 'agentsandboxes-dark')
    }
}
$process = $null
$window = $null
$stderr = $null
$failed = $false
$phase = 'preflight'
$width = 1280
$height = 800

function Assert-Running {
    $process.Refresh()
    if ($process.HasExited) { throw "PodWin exited during $phase (exit code $($process.ExitCode))." }
}

function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 200
    }
    [Console]::Error.WriteLine("Timed out waiting for $Description during $phase.")
    throw 'Native UI assertion timed out.'
}

function By-Id([string] $Id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function By-Name([string] $Name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Select-Item($Element) {
    # SelectorBarItem exposes SelectionItem; fall back to Invoke when only Invoke is available.
    $selection = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection)) {
        $selection.Select()
        return
    }
    $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# Popups such as the session flyout and combo dropdowns are top-level windows, so search them after the PodWin window.
function Find-PodWinElement([System.Windows.Automation.Condition] $Condition) {
    $found = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $Condition)
    if ($found) { return $found }
    $processCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    $popups = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $processCondition)
    foreach ($popup in $popups) {
        $found = $popup.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $Condition)
        if ($found) { return $found }
    }
    return $null
}

function Find-SessionFlyoutElement {
    Find-PodWinElement ([System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SessionFlyout'))
}

function Find-SessionFlyoutChild([string] $Id) {
    $flyout = Find-SessionFlyoutElement
    if (-not $flyout) { return $null }
    $flyout.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id))
}

function Invoke-Enabled([string] $Id) {
    $idCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $button = Wait-ForUi { $e = Find-PodWinElement $idCondition; if ($e -and $e.Current.IsEnabled -and -not $e.Current.IsOffscreen) { $e } } $Id
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# Per-row ids carry the container id suffix (for example ContainerDetails_<full 64-hex id>, or a hashed "id-" suffix for non-hex ids), so match by prefix.
function Invoke-EnabledByPrefix([string] $Prefix) {
    $all = [System.Windows.Automation.Condition]::TrueCondition
    $button = Wait-ForUi {
        $candidates = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $all)
        foreach ($candidate in $candidates) {
            $automationId = $candidate.Current.AutomationId
            if ($automationId -and $automationId.StartsWith($Prefix, [StringComparison]::Ordinal) `
                    -and $candidate.Current.IsEnabled -and -not $candidate.Current.IsOffscreen) {
                return $candidate
            }
        }
    } "$Prefix row action"
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

# Returns the top-level window that hosts the flyout (its popup when separate), else the PodWin main window.
function Get-SessionFlyoutHandle {
    $flyout = Find-SessionFlyoutElement
    if (-not $flyout) { return $process.MainWindowHandle }
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $flyout
    while ($true) {
        $parent = $walker.GetParent($node)
        if (-not $parent -or [System.Windows.Automation.AutomationElement]::RootElement.Equals($parent)) { break }
        $node = $parent
    }
    $handle = [int]$node.Current.NativeWindowHandle
    if ($handle -ne 0) { return [IntPtr]$handle }
    return $process.MainWindowHandle
}

function Open-SessionFlyout {
    if (Find-SessionFlyoutElement) { return }
    $button = Wait-ForUi { $e = By-Id 'SessionStatusButton'; if ($e -and $e.Current.IsEnabled -and -not $e.Current.IsOffscreen) { $e } } 'the session status button'
    $expand = $null
    if ($button.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $expand)) {
        $expand.Expand()
    }
    else {
        $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    $null = Wait-ForUi { Find-SessionFlyoutElement } 'the session flyout to open'
}

function Close-SessionFlyout {
    $flyout = Find-SessionFlyoutElement
    if (-not $flyout) { return }
    $button = By-Id 'SessionStatusButton'
    $expand = $null
    if ($button.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $expand)) {
        $expand.Collapse()
    }
    else {
        Select-Item (By-Id 'NavigateContainers')
    }
    $null = Wait-ForUi { -not (Find-SessionFlyoutElement) } 'the session flyout to close'
}

function Set-Theme([string] $Theme) {
    $phase = "$Theme theme"
    Select-Item (Wait-ForUi { By-Id 'NavigateSettings' } 'Settings navigation')
    $picker = Wait-ForUi { By-Id 'SettingsAppearancePicker' } 'appearance picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Select-Item (Wait-ForUi { By-Id "SettingsAppearance$Theme" } "$Theme appearance choice")
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;")
    } "actual $Theme theme"
}

# Waits for the navigation item to be selected and for a stable page id (readiness marker or inventory list); falls back to PageDescription when no id is given.
function Open-Destination([string] $Name, [string] $ContentId) {
    $phase = "navigation to $Name"
    $nav = Wait-ForUi { By-Id "Navigate$Name" } "$Name navigation item"
    Select-Item $nav
    $observed = [ordered]@{}
    try { $null = Wait-ForUi {
        $selected = $nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
        $content = if ($ContentId) { By-Id $ContentId } else { By-Id 'PageDescription' }
        $observed.Selected = $selected
        $observed.ContentId = if ($ContentId) { $ContentId } else { 'PageDescription' }
        $observed.ContentFound = [bool]$content
        if ($content) { $observed.ContentOffscreen = $content.Current.IsOffscreen; $observed.ContentBounds = $content.Current.BoundingRectangle.ToString() }
        # An empty ItemsControl has no bounds and reports IsOffscreen, so accept it once the page description is on screen.
        $description = By-Id 'PageDescription'
        $contentReady = $content -and (-not $content.Current.IsOffscreen -or $content.Current.BoundingRectangle.IsEmpty)
        $selected -and $contentReady -and $description -and -not $description.Current.IsOffscreen
    } "$Name page" }
    catch {
        [Console]::Error.WriteLine("Last observed navigation state: $(($observed.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join '; ')")
        throw
    }
}

function Test-NotUniform([Drawing.Bitmap] $Bitmap) {
    $first = $null
    for ($y = 0; $y -lt $Bitmap.Height; $y += 8) {
        for ($x = 0; $x -lt $Bitmap.Width; $x += 8) {
            $argb = $Bitmap.GetPixel($x, $y).ToArgb()
            if ($null -eq $first) { $first = $argb } elseif ($argb -ne $first) { return $true }
        }
    }
    return $false
}

function Save-Shot([string] $Name, [IntPtr] $Handle = [IntPtr]::Zero) {
    if ($Language) {
        $index = [array]::IndexOf($listingShots, $Name)
        if ($index -lt 0) { return }
        $Name = '{0:D2}-{1}' -f ($index + 1), $Name
        if ($Name -eq '06-agentsandboxes-dark') {
            # Frame the sample sandbox cards rather than the fixture's client configuration.
            $refresh = Wait-ForUi { By-Id 'AgentSandboxesRefresh' } 'sandbox registry header'
            $viewer = Get-ScrollViewport $refresh
            $scroll = $viewer.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
            if ($scroll.Current.VerticallyScrollable) {
                $bounds = $viewer.Current.BoundingRectangle
                $range = $bounds.Height * (100 / $scroll.Current.VerticalViewSize - 1)
                $offset = $refresh.Current.BoundingRectangle.Top - $bounds.Top - 12
                $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll,
                    [math]::Min(100.0, [math]::Max(0.0, $offset * 100 / $range)))
            }
        }
    }
    Start-Sleep -Milliseconds 800
    Assert-Running
    if ($Handle -eq [IntPtr]::Zero) { $Handle = $process.MainWindowHandle }
    $compositeHandle = $Handle
    if ($Store -and $Handle -ne $process.MainWindowHandle) {
        $compositeHandle = $process.MainWindowHandle
    }
    $rect = New-Object PodWinShot+RECT
    if (-not [PodWinShot]::GetWindowRect($compositeHandle, [ref] $rect)) { throw 'GetWindowRect failed.' }
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    $bitmap = [Drawing.Bitmap]::new($w, $h)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $dc = $graphics.GetHdc()
        try {
            # PW_RENDERFULLCONTENT (2) includes WinUI composition content.
            if (-not [PodWinShot]::PrintWindow($compositeHandle, $dc, 2)) { throw "PrintWindow failed for $Name." }
        }
        finally { $graphics.ReleaseHdc($dc) }
        if ($compositeHandle -ne $Handle) {
            $popupRect = New-Object PodWinShot+RECT
            if (-not [PodWinShot]::GetWindowRect($Handle, [ref] $popupRect)) { throw 'GetWindowRect failed for the popup.' }
            $popup = [Drawing.Bitmap]::new(
                $popupRect.Right - $popupRect.Left,
                $popupRect.Bottom - $popupRect.Top)
            $popupGraphics = [Drawing.Graphics]::FromImage($popup)
            try {
                $popupDc = $popupGraphics.GetHdc()
                try {
                    if (-not [PodWinShot]::PrintWindow($Handle, $popupDc, 2)) {
                        throw "PrintWindow failed for $Name popup."
                    }
                }
                finally { $popupGraphics.ReleaseHdc($popupDc) }
                $graphics.DrawImage(
                    $popup,
                    $popupRect.Left - $rect.Left,
                    $popupRect.Top - $rect.Top,
                    $popup.Width,
                    $popup.Height)
            }
            finally { $popupGraphics.Dispose(); $popup.Dispose() }
        }
        if (-not (Test-NotUniform $bitmap)) { throw "$Name capture is a single color." }
        $path = Join-Path $OutputDirectory "$Name.png"
        $scale = if ($MaxWidth -gt 0) { [math]::Min(1.0, $MaxWidth / [double]$w) } else { 1.0 }
        while ($true) {
            $out = $bitmap
            if ($scale -lt 1.0) {
                $out = [Drawing.Bitmap]::new([int]($w * $scale), [int]($h * $scale))
                $g2 = [Drawing.Graphics]::FromImage($out)
                $g2.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $g2.DrawImage($bitmap, 0, 0, $out.Width, $out.Height)
                $g2.Dispose()
            }
            $outWidth = $out.Width
            $outHeight = $out.Height
            if ($Store -and ($outWidth -lt 1366 -or $outHeight -lt 768)) {
                if ($out -ne $bitmap) { $out.Dispose() }
                throw "$Name is ${outWidth}x${outHeight}; Store screenshots must be at least 1366x768."
            }
            try { $out.Save($path, [Drawing.Imaging.ImageFormat]::Png) }
            finally { if ($out -ne $bitmap) { $out.Dispose() } }
            $size = (Get-Item -LiteralPath $path).Length
            if ($size -le $MaxBytes) { break }
            $scale = $scale * 0.85
            if ($scale -lt 0.4) { throw "$Name cannot be reduced under $MaxBytes bytes." }
        }
        Write-Host "PASS: $Name.png ${w}x${h} scale=$scale bytes=$size"
    }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}

try {
    $path = (Resolve-Path -LiteralPath $Executable).Path
    & (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path (Split-Path -Parent $path) 'PodWin.dll') -Mode NativeSmoke
    $running = @(Get-Process -Name 'PodWin' -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        throw "A PodWin process is already running (PID $($running.Id -join ', ')); close it first. Nothing was launched or stopped."
    }
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
    $OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).Path
    # Per-monitor v2 keeps window rects and bitmaps in physical pixels.
    $null = [PodWinShot]::SetProcessDpiAwarenessContext([IntPtr]::new(-4))

    $phase = 'launch'
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $path
    if ($Language) {
        $startInfo.Arguments = "--native-smoke-language=$Language --native-smoke-agent-sandboxes-populated"
    }
    $startInfo.WorkingDirectory = Split-Path -Parent $path
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardError = $true
    $process = [System.Diagnostics.Process]::Start($startInfo)
    $stderr = $process.StandardError.ReadToEndAsync()
    Write-Host "Started PodWin PID $($process.Id): $path"

    $window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the native window'
    if ($Language) { Assert-LanguageResources $Language }

    $phase = 'window sizing'
    $handle = $process.MainWindowHandle
    $null = [PodWinShot]::ShowWindow($handle, 9)
    # Device-independent pixels, so the app minimum size never clamps the request.
    $dpi = [PodWinShot]::GetDpiForWindow($handle)
    $width = [int]([math]::Round($WindowWidth * $dpi / 96))
    $height = [int]([math]::Round($WindowHeight * $dpi / 96))
    $rect = New-Object PodWinShot+RECT
    for ($attempt = 0; $attempt -lt 5; $attempt++) {
        # SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE; retried because the app may settle its own size at startup.
        if (-not [PodWinShot]::SetWindowPos($handle, [IntPtr]::Zero, 0, 0, $width, $height, 0x0016)) { throw 'SetWindowPos failed.' }
        Start-Sleep -Milliseconds 500
        $null = [PodWinShot]::GetWindowRect($handle, [ref] $rect)
        if (($rect.Right - $rect.Left) -eq $width -and ($rect.Bottom - $rect.Top) -eq $height) { break }
    }
    if (($rect.Right - $rect.Left) -ne $width -or ($rect.Bottom - $rect.Top) -ne $height) {
        throw "Window is $($rect.Right - $rect.Left)x$($rect.Bottom - $rect.Top), expected ${width}x${height}."
    }

    $phase = 'connecting the fake session'
    Select-Item (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation')
    Open-SessionFlyout
    $picker = Wait-ForUi { $e = Find-SessionFlyoutChild 'SessionPicker'; if ($e -and $e.Current.IsEnabled) { $e } } 'session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Select-Item (Wait-ForUi { Find-PodWinElement ([System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'UI smoke')) } 'fake session')
    # ConnectButton is collapsed until a session is picked, so wait for it to appear before invoking.
    $null = Wait-ForUi { $e = Find-SessionFlyoutChild 'ConnectButton'; if ($e -and $e.Current.IsEnabled) { $e } } 'enabled Connect button'
    Invoke-Enabled 'ConnectButton'
    # Consent hides the flyout, so connect happens through the dialog and the flyout is only closed if it is still open.
    Invoke-Enabled 'PrimaryButton'
    Close-SessionFlyout
    $sampleContainer = if ($Language) { 'sandbox-a' } else { 'smoke-web' }
    $null = Wait-ForUi { By-Name $sampleContainer } 'synthetic container inventory'
    if ($Language) {
        # Use the compact rail so long translated menu labels aren't truncated.
        Invoke-Enabled 'PART_PaneToggleButton'
    }

    # Stable readiness ids on every page; the Environment card and empty-state hosts have their own ids.
    $destinations = [ordered]@{
        Containers = 'ContainerInventory'
        Images = 'ImageInventory'
        Volumes = 'VolumesPageReady'
        Networks = 'NetworksPageReady'
        Environment = 'EnvironmentPageReady'
        AgentSandboxes = 'AgentSandboxesPageReady'
        Settings = 'SettingsAppearancePicker'
    }

    foreach ($theme in 'Light', 'Dark') {
        Set-Theme $theme
        foreach ($name in $destinations.Keys) {
            Open-Destination $name $destinations[$name]
            if ($name -eq 'Containers') { $null = Wait-ForUi { By-Name $sampleContainer } 'synthetic container rows' }
            $phase = "capture $name $theme"
            Save-Shot "$($name.ToLowerInvariant())-$($theme.ToLowerInvariant())"
        }

        $phase = "container logs $theme"
        Open-Destination 'Containers' $destinations['Containers']
        Invoke-EnabledByPrefix 'ContainerDetails_'
        Select-Item (Wait-ForUi { By-Id 'ContainerDetailsLogsTab' } 'Logs tab')
        $null = Wait-ForUi { $e = By-Id 'ContainerLogsFollowPrompt'; if ($e -and -not $e.Current.IsOffscreen) { $e } } 'logs view'
        Save-Shot "container-logs-$($theme.ToLowerInvariant())"
        $tabs = Wait-ForUi { By-Id 'ContainerDetailsTabs' } 'details tabs'
        $closeCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CloseButton')
        $close = Wait-ForUi {
            $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $closeCondition) |
                Where-Object { -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Top -ge $tabs.Current.BoundingRectangle.Bottom } |
                Select-Object -First 1
        } 'details close button'
        $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'details close'

        $phase = "session flyout $theme"
        Open-Destination 'Containers' 'ContainerInventory'
        Open-SessionFlyout
        # Connected: DisconnectButton is shown and ConnectButton is collapsed, so wait for the connected actions.
        $null = Wait-ForUi { Find-SessionFlyoutChild 'DisconnectButton' } 'connected session flyout actions'
        Save-Shot "session-flyout-$($theme.ToLowerInvariant())" (Get-SessionFlyoutHandle)
        Close-SessionFlyout
    }
    if ($Language) {
        $phase = "prepare captions for $Language"
        $captions = Join-Path $OutputDirectory 'CAPTIONS.txt'
        if (!(Test-Path -LiteralPath $captions -PathType Leaf)) {
            [IO.File]::Copy((Join-Path $PSScriptRoot "..\store-submission\screenshot-captions\$Language.txt"), $captions)
        }
    }
    Write-Host 'PASS: all synthetic screenshots captured.'
}
catch {
    $failed = $true
    [Console]::Error.WriteLine("Screenshot capture failed during ${phase}: $($_.Exception.Message)")
}
finally {
    if ($process) {
        try {
            if (-not $process.HasExited) {
                if (-not $process.CloseMainWindow()) { throw 'Could not request normal close.' }
                if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { throw 'Normal close timed out.' }
            }
            if ($process.ExitCode -ne 0 -and -not $failed) { throw "Exit code $($process.ExitCode)." }
        }
        catch {
            $failed = $true
            [Console]::Error.WriteLine("Normal close failed: $($_.Exception.Message)")
        }
        finally {
            if (-not $process.HasExited) {
                Stop-Process -Id $process.Id -Force -ErrorAction Stop
                $null = $process.WaitForExit(5000)
            }
            $process.Dispose()
        }
    }
}
if ($failed) { exit 1 }
