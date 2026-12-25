<#
.SYNOPSIS
Captures documentation screenshots of the fake-only NativeSmoke PodWin payload.
.DESCRIPTION
The images are synthetic fixture data produced by the fake runtime compiled into
the NativeSmoke payload. They are NOT real WSLc output and show no real
containers, images, sessions, or paths.

The script refuses to run while any PodWin process exists and launches only
-Executable with the listing scenario (--native-smoke-listing): the PodWin
session of one believable PC with WSLc 3.1.0, a web server, a database, a cache
and a worker with their images, volumes and networks, and three agent sandboxes.
No real WSLc is used. It sizes the window so that its visible frame
(DWMWA_EXTENDED_FRAME_BOUNDS) has the requested size, creates and connects the
PodWin session through its consent dialogs, and saves each destination in Light
and Dark as <OutputDirectory>\<destination>-<light|dark>.png. A container logs
view and a session flyout view (session-flyout-<light|dark>.png) are captured per
theme. The session flyout is closed for every other capture. Capture uses user32
PrintWindow with PW_RENDERFULLCONTENT on the PodWin window handle only and keeps
the visible frame of it, so the invisible resize border of Windows 11 never shows
as a black edge; the screen and other windows are never captured. Each bitmap must
not be a single color and must have no black edge. The Run form of a picture is scrolled
to a position where it begins and ends between two lines, and a picture of it is refused
when the rows of pixels at its top or bottom edge are not blank. The app is closed normally; only
the process this script launched is ever force-stopped. Exits nonzero on failure.
Run with Windows PowerShell in an exclusive desktop slot (-STA).
.PARAMETER Store
Uses the Store screenshot output contract. The default output directory is
artifacts\store-screenshots, and every saved PNG must be at least 1366x768.
Unless explicitly supplied, Store mode uses a 1366x768 DIP window, no width
cap, and the 50 MB PNG ceiling. The exact minimum dimensions keep the default
capture compatible with a 1366x768 display at 100% scale.
.PARAMETER Language
With -Store, check the displayed language and save just the six listing
screenshots in upload order in a language subfolder: Containers, Pull image,
Run, live usage, Networks and Agent sandboxes. Include the localized
CAPTIONS.txt for the release checker without replacing local edits. A picture
that fails is named at the end and the others are kept.
.PARAMETER Candidates
Also saves the other pages that a picture could show, and the Run form at other
scroll positions, in a candidates subfolder, so that one run answers which looks best.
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
    [switch] $Candidates,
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
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out RECT rect, int size);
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
        . (Join-Path $PSScriptRoot 'Test-Startup.KeyboardPalette.ps1')
        $OutputDirectory = Join-Path $OutputDirectory $Language
        # The six pictures of the Store listing in upload order. Invoke-StoreReleaseCheck.ps1 expects these names.
        $listingShots = @('01-containers-light', '02-pull-image-light', '03-run-container-light',
            '04-live-usage-dark', '05-networks-light', '06-agentsandboxes-dark')
    }
}
# Scrolling a page or a form to the part that a picture shows (Get-ScrollViewport), in both modes.
. (Join-Path $PSScriptRoot 'Test-Startup.MinimumSize.ps1')
# The texts of the app in the language of the run (Get-ResourceValue), for the check that no picture shows a feature that ships off.
. (Join-Path $PSScriptRoot 'Test-Startup.ConsentUpdate.ps1')
$process = $null
$window = $null
$stderr = $null
$failed = $false
$phase = 'preflight'
$width = 1280
$height = 800
$problems = [System.Collections.Generic.List[string]]::new()
# What the Store app of 2.0.0 does not have: Add tag, Open shell, Compact and approved destinations are off. Load archive is
# on for x64 PCs with Windows build 26300, and the pictures show such a PC, so it may be in them.
# An element with one of these ids, or with the app's own text for one of them, must not be on screen in any picture.
# SwitchedOffFeatureTextTests compares the label keys with its table of the features that ship off, so a feature that is
# switched off later has to be listed here too, and one that is switched on has to go.
$offFeatureIdPrefixes = @('ImageTagDialog', 'ImageTagUnavailable', 'ImageTagTarget', 'ImageTagReview',
    'ContainerShellAction', 'ContainerShellChoices', 'ContainerShellReview', 'EnvironmentStorageCompact', 'SandboxDestinations')
$offFeatureIdParts = @('AddTagAutomationId')
$offFeatureLabelKeys = @('ImageTagDialog.Title', 'ContainerShellAction.Text',
    'EnvironmentStorageCompact.Content', 'SandboxDestinationsHeader.Text')
$offFeatureLabels = $null
# What only a test says. The fake runtime and its fixtures must not show in a picture.
$testTexts = @('NativeSmoke', 'fake only', 'synthetic', 'UI smoke', 'smoke-', 'smoke:', 'sandbox-a', 'fixture',
    'Test-only', 'example.invalid')

function Test-UiElementUnavailable([System.Exception] $Exception) {
    $current = $Exception
    while ($current) {
        if ($current -is [System.Windows.Automation.ElementNotAvailableException]) { return $true }
        $current = $current.InnerException
    }
    $false
}

# UI Automation gives no rectangle at all for an element that goes away while it is read. Nothing of it is on screen then.
function Test-NoBounds($Bounds) { $null -eq $Bounds -or $Bounds.IsEmpty }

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
    for ($attempt = 1; ; $attempt++) {
        # A dialog that opens or closes replaces its buttons, so an element that went away is looked up again.
        $button = Wait-ForUi {
            try { $e = Find-PodWinElement $idCondition; if ($e -and $e.Current.IsEnabled -and -not $e.Current.IsOffscreen) { $e } }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        } $Id
        try {
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return
        }
        catch {
            if ($attempt -ge 3 -or -not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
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
        $contentReady = $content -and (-not $content.Current.IsOffscreen -or (Test-NoBounds $content.Current.BoundingRectangle))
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

# What a person sees of the window is its visible frame (DWMWA_EXTENDED_FRAME_BOUNDS, in physical pixels). GetWindowRect also
# holds the invisible resize border that Windows 11 puts around a window, which PrintWindow fills with black. The answer of DWM is
# written with the result, so that a run says what DWM said.
function Get-VisibleFrame([IntPtr] $Handle) {
    $frame = New-Object PodWinShot+RECT
    $size = [Runtime.InteropServices.Marshal]::SizeOf([type] 'PodWinShot+RECT')
    $result = [PodWinShot]::DwmGetWindowAttribute($Handle, 9, [ref] $frame, $size)
    if ($result -ne 0) {
        Write-Host ('NOTE: DwmGetWindowAttribute answered 0x{0:X8}; the window rectangle stands in for the visible frame.' -f $result)
        if (-not [PodWinShot]::GetWindowRect($Handle, [ref] $frame)) { throw 'GetWindowRect failed.' }
    }
    $frame
}

# The width of the columns (Left, Right) or rows (Bottom) of pure black that PrintWindow leaves where Windows 11 keeps the
# invisible resize border, counted from that edge inwards. No page starts with a black column.
function Get-BlackRun([Drawing.Bitmap] $Bitmap, [string] $Side) {
    $count = 0
    $horizontal = $Side -eq 'Bottom'
    $depth = if ($horizontal) { $Bitmap.Height } else { $Bitmap.Width }
    $length = if ($horizontal) { $Bitmap.Width } else { $Bitmap.Height }
    for ($offset = 0; $offset -lt 40 -and $offset -lt $depth; $offset++) {
        $black = $true
        for ($i = 0; $i -lt $length; $i += 4) {
            if ($Side -eq 'Left') { $pixel = $Bitmap.GetPixel($offset, $i) }
            elseif ($Side -eq 'Right') { $pixel = $Bitmap.GetPixel($Bitmap.Width - 1 - $offset, $i) }
            else { $pixel = $Bitmap.GetPixel($i, $Bitmap.Height - 1 - $offset) }
            if ($pixel.R -gt 6 -or $pixel.G -gt 6 -or $pixel.B -gt 6) { $black = $false; break }
        }
        if (-not $black) { break }
        $count++
    }
    $count
}

# The line along the top of the visible frame: PrintWindow paints it in one color, white in a light window and black in a dark one,
# and it is the border of the window and not the page. It counts when its whole run (between the black columns, when they are
# cut) is one color and the row below is not that color.
function Test-FrameLine([Drawing.Bitmap] $Bitmap, [int] $FromLeft = 0, [int] $FromRight = 0) {
    $first = $Bitmap.GetPixel($FromLeft, 0).ToArgb()
    for ($x = $FromLeft + 1; $x -lt $Bitmap.Width - $FromRight; $x += 3) {
        if ($Bitmap.GetPixel($x, 0).ToArgb() -ne $first) { return $false }
    }
    $Bitmap.GetPixel([int](($FromLeft + $Bitmap.Width - $FromRight) / 2), 1).ToArgb() -ne $first
}

# The window as PrintWindow draws it, and how much of its edges is border: black columns and rows, and the line along the top.
function Measure-WindowBorder([IntPtr] $Handle) {
    $rect = New-Object PodWinShot+RECT
    if (-not [PodWinShot]::GetWindowRect($Handle, [ref] $rect)) { throw 'GetWindowRect failed.' }
    $bitmap = [Drawing.Bitmap]::new($rect.Right - $rect.Left, $rect.Bottom - $rect.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $dc = $graphics.GetHdc()
        try { $null = [PodWinShot]::PrintWindow($Handle, $dc, 2) }
        finally { $graphics.ReleaseHdc($dc) }
        $left = Get-BlackRun $bitmap 'Left'
        $right = Get-BlackRun $bitmap 'Right'
        $top = 0
        if ($left -lt 40 -and $right -lt 40 -and (Test-FrameLine $bitmap $left $right)) { $top = 1 }
        [pscustomobject]@{
            Width = $bitmap.Width; Height = $bitmap.Height
            Left = $left; Right = $right; Bottom = Get-BlackRun $bitmap 'Bottom'; Top = $top
        }
    }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}

# Sizes the window so that what a person sees of it is as large as asked. The visible frame is what DWM says, and what is left of
# the picture of the window when its border goes. The invisible border is not part of it, so the window is asked for that
# much more until the picture is right. A window that has not drawn yet is black all over, which is no measure, so it is waited for.
function Set-VisibleWindowSize([IntPtr] $Handle, [int] $VisibleWidth, [int] $VisibleHeight) {
    $outerWidth = $VisibleWidth
    $outerHeight = $VisibleHeight
    $gotWidth = 0
    $gotHeight = 0
    for ($attempt = 0; $attempt -lt 10; $attempt++) {
        # SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE; retried because the app may settle its own size at startup.
        if (-not [PodWinShot]::SetWindowPos($Handle, [IntPtr]::Zero, 0, 0, $outerWidth, $outerHeight, 0x0016)) { throw 'SetWindowPos failed.' }
        Start-Sleep -Milliseconds 700
        $border = Measure-WindowBorder $Handle
        $frame = Get-VisibleFrame $Handle
        Write-Host ("NOTE: window asked ${outerWidth}x${outerHeight}; rectangle $($border.Width)x$($border.Height); border " +
            "left $($border.Left), right $($border.Right), bottom $($border.Bottom), top line $($border.Top); DWM frame " +
            "$($frame.Right - $frame.Left)x$($frame.Bottom - $frame.Top).")
        if ($border.Left -ge 40 -or $border.Right -ge 40 -or $border.Bottom -ge 40) { continue }
        $gotWidth = $border.Width - $border.Left - $border.Right
        $gotHeight = $border.Height - $border.Bottom - $border.Top
        if ($gotWidth -eq $VisibleWidth -and $gotHeight -eq $VisibleHeight) { return }
        $outerWidth += $VisibleWidth - $gotWidth
        $outerHeight += $VisibleHeight - $gotHeight
    }
    throw "The visible window is ${gotWidth}x${gotHeight}, expected ${VisibleWidth}x${VisibleHeight}."
}

# The name of the edge (left, right or bottom) that is pure black from end to end, or nothing. That is the invisible border of
# the window, and no page has it.
function Test-BlackEdge([Drawing.Bitmap] $Bitmap) {
    $edges = @(
        @{ Name = 'left'; X = 0; Y = -1 },
        @{ Name = 'right'; X = $Bitmap.Width - 1; Y = -1 },
        @{ Name = 'bottom'; X = -1; Y = $Bitmap.Height - 1 })
    foreach ($edge in $edges) {
        $black = $true
        $length = if ($edge.Y -lt 0) { $Bitmap.Height } else { $Bitmap.Width }
        for ($i = 0; $i -lt $length; $i += 3) {
            $pixel = if ($edge.Y -lt 0) { $Bitmap.GetPixel($edge.X, $i) } else { $Bitmap.GetPixel($i, $edge.Y) }
            if ($pixel.R -gt 6 -or $pixel.G -gt 6 -or $pixel.B -gt 6) { $black = $false; break }
        }
        if ($black) { return $edge.Name }
    }
}

function Get-OffFeatureLabels {
    if ($null -eq $script:offFeatureLabels) {
        $labels = [System.Collections.Generic.List[string]]::new()
        foreach ($key in $offFeatureLabelKeys) {
            $text = (Get-ResourceValue $key).Trim().TrimEnd([char[]] @([char] 0x2026, '.', ':', ' ')).Trim()
            if ($text.Length -ge 4) { $labels.Add($text) }
        }
        $script:offFeatureLabels = @($labels)
    }
    $script:offFeatureLabels
}

# No picture may show what the Store app of 2.0.0 does not have, or what only a test says. The elements on screen are read just
# before a picture is taken: the window, and the popups of the process, which are windows of their own.
function Assert-NothingForbiddenOnScreen([string] $Picture) {
    $labels = Get-OffFeatureLabels
    $roots = [System.Collections.Generic.List[object]]::new()
    $roots.Add($window)
    $processCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
    foreach ($popup in [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children, $processCondition)) {
        if (-not [System.Windows.Automation.Automation]::Compare($popup, $window)) { $roots.Add($popup) }
    }
    $hits = [System.Collections.Generic.List[string]]::new()
    foreach ($root in $roots) {
        foreach ($element in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)) {
            try {
                $current = $element.Current
                if ($current.IsOffscreen -or (Test-NoBounds $current.BoundingRectangle)) { continue }
                $id = [string] $current.AutomationId
                $name = [string] $current.Name
                foreach ($prefix in $offFeatureIdPrefixes) {
                    if ($id.StartsWith($prefix, [StringComparison]::Ordinal)) { $hits.Add("id $id (a feature that ships off)"); break }
                }
                foreach ($part in $offFeatureIdParts) {
                    if ($id.Contains($part)) { $hits.Add("id $id (a feature that ships off)"); break }
                }
                foreach ($label in $labels) {
                    if ($name.IndexOf($label, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                        $hits.Add("'$name' (a feature that ships off)")
                        break
                    }
                }
                foreach ($text in $testTexts) {
                    if ($name.IndexOf($text, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $hits.Add("'$name' (test text)"); break }
                }
            }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        }
    }
    if ($hits.Count -gt 0) {
        throw "$Picture shows what 2.0.0 does not have or what only a test says: $(($hits | Select-Object -Unique) -join '; ')"
    }
}

# The focus rectangles of the keyboard are not part of what a person sees in a picture, and whether a window shows them depends on
# what it heard last. One click on the empty part of the rail, below its buttons, which no page, dialog or flyout reacts to, makes the
# pointer the last input, so every picture looks the same.
function Reset-FocusVisuals {
    $rect = New-Object PodWinShot+RECT
    if (-not [PodWinShot]::GetWindowRect($process.MainWindowHandle, [ref] $rect)) { throw 'GetWindowRect failed.' }
    $null = [PodWinShot]::SetCursorPos($rect.Left + 28, $rect.Top + [int](($rect.Bottom - $rect.Top) * 0.6))
    Start-Sleep -Milliseconds 150
    # MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP
    [PodWinShot]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    [PodWinShot]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
}

function Save-Shot([string] $Name, [IntPtr] $Handle = [IntPtr]::Zero, [string] $Subfolder = '', $Form = $null) {
    $directory = $OutputDirectory
    if ($Subfolder) {
        # Other pages and positions that a picture could show, and what a failed picture looked like. Never the folder of the listing.
        $directory = Join-Path $OutputDirectory $Subfolder
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }
    Start-Sleep -Milliseconds 800
    Assert-Running
    if (-not $Subfolder) { Assert-NothingForbiddenOnScreen $Name }
    if ($Form -and -not $Subfolder) { Assert-FormBetweenLines $Name $Form }
    # A flyout closes when the pointer goes elsewhere, and a failed picture shows the window as it is.
    if ($Handle -eq [IntPtr]::Zero -and $Subfolder -ne 'failed') { Reset-FocusVisuals }
    if ($Handle -eq [IntPtr]::Zero) { $Handle = $process.MainWindowHandle }
    $compositeHandle = $Handle
    if ($Store -and $Handle -ne $process.MainWindowHandle) {
        $compositeHandle = $process.MainWindowHandle
    }
    $rect = New-Object PodWinShot+RECT
    if (-not [PodWinShot]::GetWindowRect($compositeHandle, [ref] $rect)) { throw 'GetWindowRect failed.' }
    $frame = Get-VisibleFrame $compositeHandle
    $fullWidth = $rect.Right - $rect.Left
    $fullHeight = $rect.Bottom - $rect.Top
    $full = [Drawing.Bitmap]::new($fullWidth, $fullHeight)
    $graphics = [Drawing.Graphics]::FromImage($full)
    $bitmap = $null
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
        # Keep what a person sees of the window and nothing of its invisible border: the visible frame that DWM reports. A picture
        # that still has a black edge then has the frame of something else than what is drawn, so its black edges are cut off.
        $visible = [Drawing.Rectangle]::new(
            $frame.Left - $rect.Left, $frame.Top - $rect.Top, $frame.Right - $frame.Left, $frame.Bottom - $frame.Top)
        if ($visible.Left -lt 0 -or $visible.Top -lt 0 -or $visible.Right -gt $fullWidth -or $visible.Bottom -gt $fullHeight) {
            throw "The visible frame $visible is not inside the window ${fullWidth}x${fullHeight}."
        }
        $bitmap = $full.Clone($visible, $full.PixelFormat)
        if ($Subfolder) { $full.Save((Join-Path $directory "$Name-uncropped.png"), [Drawing.Imaging.ImageFormat]::Png) }
        if (Test-BlackEdge $bitmap) {
            $cutLeft = Get-BlackRun $full 'Left'
            $cutRight = Get-BlackRun $full 'Right'
            $cutBottom = Get-BlackRun $full 'Bottom'
            Write-Host ("NOTE: the DWM frame $visible of the window ${fullWidth}x${fullHeight} kept a black edge; " +
                "cutting left $cutLeft, right $cutRight, bottom $cutBottom instead.")
            $bitmap.Dispose()
            $visible = [Drawing.Rectangle]::new($cutLeft, 0, $fullWidth - $cutLeft - $cutRight, $fullHeight - $cutBottom)
            $bitmap = $full.Clone($visible, $full.PixelFormat)
        }
        # The line that is painted along the top is the border of the window, as the black columns are, and no part of the page.
        if (Test-FrameLine $bitmap) {
            $page = $bitmap.Clone([Drawing.Rectangle]::new(0, 1, $bitmap.Width, $bitmap.Height - 1), $bitmap.PixelFormat)
            $bitmap.Dispose()
            $bitmap = $page
        }
        $w = $bitmap.Width
        $h = $bitmap.Height
        if (-not (Test-NotUniform $bitmap)) { throw "$Name capture is a single color." }
        $blackEdge = Test-BlackEdge $bitmap
        if ($blackEdge -and -not $Subfolder) { throw "$Name capture has a black edge on its $blackEdge side." }
        $path = Join-Path $directory "$Name.png"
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
    finally { $graphics.Dispose(); $full.Dispose(); if ($bitmap) { $bitmap.Dispose() } }
}

# A picture that is not for the listing: another page or another position that one run can compare, only with -Candidates.
function Save-Candidate([string] $Name) {
    if ($Candidates) { Save-Shot $Name -Subfolder 'candidates' }
}

# Waits like Wait-ForUi, and answers nothing instead of failing when the condition is not met in time.
function Wait-ForUiOrNull([scriptblock] $Condition, [int] $Seconds) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 200
    }
}

# An element that is on screen, or nothing. An element that goes away while it is read is nothing too.
function Get-ShownById([string] $Id) {
    try { $e = By-Id $Id; if ($e -and -not $e.Current.IsOffscreen) { $e } }
    catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
}

function Wait-ForAnyName([string[]] $Names, [string] $Description) {
    Wait-ForUi {
        foreach ($candidate in $Names) {
            try { $e = By-Name $candidate; if ($e) { return $e } }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        }
    } $Description
}

# The rows of a page that lists something. A page that has not read its list yet reads it when asked, as a person does, and a
# read of the PodWin session is confirmed first.
function Wait-ForInventoryRows([string[]] $RowNames, [string] $ReadButtonId, [string] $Description) {
    $found = Wait-ForUiOrNull {
        foreach ($candidate in $RowNames) { $e = By-Name $candidate; if ($e) { return $e } }
    } 8
    if (-not $found -and $ReadButtonId -and (Get-ShownById $ReadButtonId)) {
        Invoke-Enabled $ReadButtonId
        if (Wait-ForUiOrNull { Get-ShownById 'PrimaryButton' } 6) { Invoke-Enabled 'PrimaryButton' }
    }
    $null = Wait-ForAnyName $RowNames $Description
    Start-Sleep -Milliseconds 600
}

# What the window shows when a picture failed: the ids and names of the elements on screen, so that a run says what was there.
function Write-UiDump([string] $Label) {
    try {
        $lines = [System.Collections.Generic.List[string]]::new()
        foreach ($element in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.Condition]::TrueCondition)) {
            try {
                $current = $element.Current
                if ($current.IsOffscreen -or (-not $current.AutomationId -and -not $current.Name)) { continue }
                $name = [string] $current.Name -replace '\s+', ' '
                if ($name.Length -gt 70) { $name = $name.Substring(0, 70) }
                $lines.Add(('{0} | {1} | {2}' -f $current.AutomationId, $current.ClassName, $name))
            }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        }
        [Console]::Error.WriteLine("Elements on screen at ${Label}:")
        foreach ($line in ($lines | Select-Object -First 160)) { [Console]::Error.WriteLine("  $line") }
    }
    catch { [Console]::Error.WriteLine("The elements on screen could not be read: $($_.Exception.Message)") }
}

# After a picture that failed: closes what is open, so that the next picture starts from a page and not from a dialog.
function Restore-Ui {
    for ($round = 0; $round -lt 6; $round++) {
        Assert-Running
        $close = $null
        foreach ($id in 'ContainerResourceUsageClose', 'CloseButton') {
            $candidate = Get-ShownById $id
            if ($candidate -and $candidate.Current.IsEnabled) { $close = $candidate; break }
        }
        if (-not $close) { break }
        try { $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
        catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        Start-Sleep -Milliseconds 700
    }
    Close-SessionFlyout
}

# One picture. A picture that fails is named at the end, what the window showed is written, and the next picture still gets its turn.
# The parameters have names that no page, theme or destination variable of a caller has: the body runs in the scope of this function.
function Invoke-Picture([string] $PictureName, [scriptblock] $Body, [switch] $Optional) {
    $script:phase = "picture $PictureName"
    try { & $Body }
    catch {
        Assert-Running
        $failure = $_.Exception.Message
        if (-not $Optional) { $problems.Add("${PictureName}: $failure") }
        [Console]::Error.WriteLine("Picture $PictureName failed during ${script:phase}: $failure")
        Write-UiDump $PictureName
        try { Save-Shot "FAILED-$PictureName" -Subfolder 'failed' }
        catch { [Console]::Error.WriteLine("The window could not be saved: $($_.Exception.Message)") }
        try { Restore-Ui }
        catch { [Console]::Error.WriteLine("The window could not be restored: $($_.Exception.Message)") }
    }
}

# The PodWin session of the listing scenario: created and connected through its two confirmations, as a person does.
function Connect-PodWinSession {
    $script:phase = 'creating and connecting the PodWin session'
    Open-SessionFlyout
    Invoke-Enabled 'CreateOwnedSessionButton'
    $null = Wait-ForUi { By-Id 'SessionSetupName' } 'the session setup'
    Invoke-Enabled 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'SessionSetupName') } 'the session setup to close'
    Invoke-Enabled 'PrimaryButton'
    $null = Wait-ForUi { By-Name 'task-worker' } 'the containers of the PodWin session'
    Start-Sleep -Seconds 1
    Close-SessionFlyout
}

# Scrolls the scrolling part that holds the element until the element is near the top of it, so that what follows is in view.
function Scroll-ToTop($Element, [double] $Margin = 12) {
    $viewer = Get-ScrollViewport $Element
    if (-not $viewer) { return }
    $scroll = $viewer.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if (-not $scroll.Current.VerticallyScrollable) { return }
    $bounds = $viewer.Current.BoundingRectangle
    $range = $bounds.Height * (100 / $scroll.Current.VerticalViewSize - 1)
    $offset = $scroll.Current.VerticalScrollPercent * $range / 100 +
        $Element.Current.BoundingRectangle.Top - $bounds.Top - $Margin
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll,
        [math]::Min(100.0, [math]::Max(0.0, $offset * 100 / $range)))
    Start-Sleep -Milliseconds 500
}

# ---- A form that scrolls: no picture of it begins or ends in the middle of a line ----

# The window as PrintWindow draws it, with the screen position of its top left corner. The caller disposes the bitmap.
function Get-WindowPicture {
    $handle = $process.MainWindowHandle
    $rect = New-Object PodWinShot+RECT
    if (-not [PodWinShot]::GetWindowRect($handle, [ref] $rect)) { throw 'GetWindowRect failed.' }
    $bitmap = [Drawing.Bitmap]::new($rect.Right - $rect.Left, $rect.Bottom - $rect.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $dc = $graphics.GetHdc()
        try { if (-not [PodWinShot]::PrintWindow($handle, $dc, 2)) { throw 'PrintWindow failed.' } }
        finally { $graphics.ReleaseHdc($dc) }
    }
    catch { $bitmap.Dispose(); throw }
    finally { $graphics.Dispose() }
    [pscustomobject]@{ Bitmap = $bitmap; Left = $rect.Left; Top = $rect.Top }
}

# Whether nothing is written in the area: every pixel has the color of the first one, give or take a few levels. A letter, a border
# or a part of a control makes it fail.
function Test-AreaBlank([Drawing.Bitmap] $Bitmap, [int] $Left, [int] $Top, [int] $AreaWidth, [int] $AreaHeight) {
    if ($AreaWidth -le 0 -or $AreaHeight -le 0 -or $Left -lt 0 -or $Top -lt 0 -or
            $Left + $AreaWidth -gt $Bitmap.Width -or $Top + $AreaHeight -gt $Bitmap.Height) { return $false }
    $area = [Drawing.Rectangle]::new($Left, $Top, $AreaWidth, $AreaHeight)
    $data = $Bitmap.LockBits($area, [Drawing.Imaging.ImageLockMode]::ReadOnly, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $stride = $data.Stride
        $bytes = New-Object byte[] ($stride * $AreaHeight)
        [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    }
    finally { $Bitmap.UnlockBits($data) }
    $blue = [int] $bytes[0]
    $green = [int] $bytes[1]
    $red = [int] $bytes[2]
    for ($row = 0; $row -lt $AreaHeight; $row++) {
        $end = $row * $stride + $AreaWidth * 3
        for ($i = $row * $stride; $i -lt $end; $i += 3) {
            if ([math]::Abs([int] $bytes[$i] - $blue) -gt 6 -or [math]::Abs([int] $bytes[$i + 1] - $green) -gt 6 -or
                    [math]::Abs([int] $bytes[$i + 2] - $red) -gt 6) { return $false }
        }
    }
    $true
}

# Whether the rows next to the top edge and next to the bottom edge of the scrolling part of a form are blank, for 3 rows and for 2,
# read from the picture of the window. They are read between the borders of the card that the form is scrolled to and its scroll
# bar, so that a border of the card does not count as something written.
function Get-FormEdges($Form) {
    $picture = Get-WindowPicture
    try {
        $view = $Form.Viewer.Current.BoundingRectangle
        $card = $Form.Anchor.Current.BoundingRectangle
        $left = [int] [math]::Round($card.Left - $picture.Left) + 12
        $span = [int] [math]::Round($card.Width) - 40
        $top = [int] [math]::Ceiling($view.Top - $picture.Top)
        $bottom = [int] [math]::Floor($view.Bottom - $picture.Top)
        $edges = [ordered]@{ ViewTop = $view.Top; ViewBottom = $view.Bottom }
        foreach ($band in 3, 2) {
            $edges["Top$band"] = Test-AreaBlank $picture.Bitmap $left $top $span $band
            $edges["Bottom$band"] = Test-AreaBlank $picture.Bitmap $left ($bottom - $band) $span $band
        }
        [pscustomobject] $edges
    }
    finally { $picture.Bitmap.Dispose() }
}

# Whether a text box or a list is cut by the line at $Y (screen pixels). The label of such a control is part of it, so a line between
# the label and the box would leave a label without its box.
function Test-InputCutAt($Form, [double] $Y) {
    foreach ($type in @([System.Windows.Automation.ControlType]::Edit, [System.Windows.Automation.ControlType]::ComboBox)) {
        $condition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
        foreach ($element in $Form.Viewer.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
            try {
                $bounds = $element.Current.BoundingRectangle
                if (-not (Test-NoBounds $bounds) -and $bounds.Top + 1 -lt $Y -and $bounds.Bottom - 1 -gt $Y) { return $true }
            }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        }
    }
    $false
}

# Whether the controls that the picture is for are whole inside the scrolling part of the form.
function Test-FormShows($Form) {
    $view = $Form.Viewer.Current.BoundingRectangle
    foreach ($id in $Form.Show) {
        $element = Get-ShownById $id
        if (-not $element -or -not (Test-RectInside $element.Current.BoundingRectangle $view)) { return $false }
    }
    $true
}

# A picture of a form that scrolls must not begin or end in the middle of a line. So the rows of pixels at the top and at the bottom
# edge of the scrolling part have to be blank, and no text box may be cut there. This takes the scroll position that is nearest to
# where the form is now and satisfies that, and shows the controls of $Show whole. A form that is scrolled to the head of a group
# first keeps the head in view, at most 22 pixels further down so that its text is not cut off, then goes on to any position.
# 3 blank rows are better than 2. Close to the start the search goes one pixel at a time, further away three.
function Set-FormBetweenLines($Anchor, [string[]] $Show) {
    $viewer = Get-ScrollViewport $Anchor
    if (-not $viewer) { throw 'The form has no part that scrolls.' }
    $scroll = $viewer.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if (-not $scroll.Current.VerticallyScrollable) { throw 'The form does not scroll.' }
    $form = [pscustomobject]@{ Viewer = $viewer; Anchor = $Anchor; Show = $Show }
    $range = $viewer.Current.BoundingRectangle.Height * (100 / $scroll.Current.VerticalViewSize - 1)
    $start = $scroll.Current.VerticalScrollPercent * $range / 100
    $seen = @{}
    $rejected = @{}
    foreach ($stage in @(@{ Down = 22; Band = 3 }, @{ Down = 22; Band = 2 }, @{ Down = 150; Band = 3 }, @{ Down = 150; Band = 2 })) {
        $offsets = [System.Collections.Generic.List[double]]::new()
        $offsets.Add($start)
        for ($distance = 1; $distance -le $stage.Down; $distance += $(if ($distance -lt 24) { 1 } else { 3 })) {
            if ($distance -le 12 -and $start - $distance -ge 0) { $offsets.Add($start - $distance) }
            if ($start + $distance -le $range) { $offsets.Add($start + $distance) }
        }
        foreach ($offset in $offsets) {
            $key = [string] [math]::Round($offset)
            if ($rejected.ContainsKey($key)) { continue }
            if (-not $seen.ContainsKey($key)) {
                $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $offset * 100 / $range)
                Start-Sleep -Milliseconds 250
                $seen[$key] = Get-FormEdges $form
            }
            $band = $stage.Band
            if (-not ($seen[$key]."Top$band" -and $seen[$key]."Bottom$band")) { continue }
            # A position that passes is looked at again, with the controls, where the form really is.
            $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $offset * 100 / $range)
            Start-Sleep -Milliseconds 250
            $edges = Get-FormEdges $form
            if (-not ($edges."Top$band" -and $edges."Bottom$band")) { continue }
            if ((Test-InputCutAt $form $edges.ViewTop) -or (Test-InputCutAt $form $edges.ViewBottom) -or
                    -not (Test-FormShows $form)) {
                $rejected[$key] = $true
                continue
            }
            Write-Host ('NOTE: the form of the picture is scrolled {0:N0} pixels from the head of its group, with {1} blank rows at each edge.' -f
                ($offset - $start), $band)
            return $form
        }
    }
    throw 'No scroll position of the form begins and ends between two lines and shows what the picture is for.'
}

# The guard before a picture of a form that scrolls: what it shows begins and ends between two lines.
function Assert-FormBetweenLines([string] $Picture, $Form) {
    $edges = Get-FormEdges $Form
    if (-not $edges.Top2) { throw "$Picture shows a form that begins in the middle of a line." }
    if (-not $edges.Bottom2) { throw "$Picture shows a form that ends in the middle of a line." }
}

function Close-Dialog([string] $GoneId, [string] $What) {
    Invoke-Enabled 'CloseButton'
    $null = Wait-ForUi { -not (By-Id $GoneId) } "$What to close"
}

# ---- Pull image, and Pull & run ----

function Open-PullDialog {
    Open-Destination 'Images' 'ImageInventory'
    Invoke-Enabled 'ImagesPullOpenButton'
    if (-not (Wait-ForUiOrNull { Get-ShownById 'ImagePickerList' } 6)) {
        # A person who sees no dialog presses again, and so does this step, once.
        Invoke-Enabled 'ImagesPullOpenButton'
    }
    $null = Wait-ForUi { Get-ShownById 'ImagePickerList' } 'the starters in the Pull image dialog'
}

# The category narrows the list to what belongs together. Enter on a focused row chooses it, as it does for a person without a mouse.
function Select-Starter([string] $Id, [string] $CategoryId) {
    $pill = Wait-ForUiOrNull { By-Id "ImagePickerPill_$CategoryId" } 5
    if ($pill) {
        $pill.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 600
    }
    $row = Wait-ForUiOrNull { By-Id "ImagePickerRow_$Id" } 5
    if (-not $row) {
        # The row is not in the list that the dialog shows, so the filter finds it, as a person would type its name.
        $filter = Wait-ForUi { By-Id 'ImagePickerFilter' } 'the filter box'
        $filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Id.Split('-')[0])
        $row = Wait-ForUi { By-Id "ImagePickerRow_$Id" } "the starter $Id"
    }
    if ($row.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $row.SetFocus()
    Start-Sleep -Milliseconds 300
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi { By-Id 'ImagePickerChosen' } 'the line above the buttons naming the starter'
    Start-Sleep -Milliseconds 500
}

# Pull & run asks before it pulls (step 1 of 2), and opens the Run form when the image is there.
function Start-PullAndRun {
    Invoke-Enabled 'ImagePullAndRun'
    $null = Wait-ForUi { By-Id 'ReviewTextScroll' } 'the review of the pull'
    Invoke-Enabled 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerRunDialog' } 'the Run form'
    $null = Wait-ForUi { By-Id 'ContainerRunName' } 'the name in the Run form'
}

function Open-RunGroup([string] $Id) {
    $group = Wait-ForUi { By-Id $Id } "the $Id group"
    $pattern = $group.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { $pattern.Expand() }
    $null = Wait-ForUi {
        try { $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded }
        catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
    } "the $Id group to open"
}

# A hidden value is typed in a password box, which UI Automation cannot fill in, so it goes in with the keyboard. The box shows bullets.
function Send-HiddenValue([string] $Id, [string] $Text) {
    $null = Wait-InViewport { By-Id $Id } "the hidden value box $Id"
    $null = Wait-ForUi {
        try {
            $element = By-Id $Id
            if ($element -and $element.Current.IsPassword -and $element.Current.IsKeyboardFocusable) {
                $element.SetFocus()
                $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($focused -and $focused.Current.AutomationId -ceq $Id) { $true }
            }
        }
        catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
    } "the focus in the hidden value box $Id"
    Send-Text $Text
}

# PostgreSQL asks for its password, and keeps its data in a folder that the person chooses.
function Set-RunFormValues {
    Open-RunGroup 'ContainerRunGroupEnvironment'
    Send-HiddenValue 'ContainerRunEnvValue1' 'Correct-Horse-9'
    Open-RunGroup 'ContainerRunGroupMounts'
    $browse = Wait-ForUiOrNull { By-Id 'ContainerRunMountBrowse1' } 4
    if (-not $browse) {
        $add = Wait-InViewport { By-Id 'ContainerRunAddFolder' } 'the Add a folder button'
        $add.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    $browse = Wait-InViewport { By-Id 'ContainerRunMountBrowse1' } 'the Browse button of the folder row'
    $browse.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi {
        $source = By-Id 'ContainerRunMountSource1'
        if ($source) {
            $value = $source.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
            if ($value) { $value }
        }
    } 'the folder that the picker chose'
}

# ---- Live usage ----

# One confirmation reads a snapshot of the PodWin session, a second one starts live usage, and a reading comes every two seconds.
function Show-LiveUsage {
    Open-Destination 'Containers' 'ContainerInventory'
    $null = Wait-ForUi { By-Name 'task-worker' } 'the container rows'
    Invoke-Enabled 'ContainerReadResourceUsage'
    Invoke-Enabled 'PrimaryButton'
    $toggle = Wait-ForUi {
        $e = By-Id 'ContainerResourceUsageLiveToggle'
        if ($e -and $e.Current.IsEnabled) { $e }
    } 'the live usage switch'
    $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $title = (Get-ResourceValue 'ResourceUsageLiveConsentTitle') -f 'PodWin', 70
    $titleCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $title)
    $null = Wait-ForUi { Find-PodWinElement $titleCondition } 'the confirmation of live usage'
    Invoke-Enabled 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerResourceUsageLiveTable' } 'the live usage table'
    # The charts draw the readings, so they need some.
    for ($second = 0; $second -lt 40; $second += 2) { Start-Sleep -Seconds 2; Assert-Running }
}

# ---- The pages ----

function Show-AgentSandboxes {
    Open-Destination 'AgentSandboxes' 'AgentSandboxesPageReady'
    $null = Wait-ForUi { By-Id 'AgentSandboxesList' } 'the sandbox cards'
    # The notice about earlier configurations comes once while the page is in front, and a person closes it, and so does this step.
    $notice = Get-ShownById 'AgentMcpEarlierConfigurations'
    if ($notice) {
        $closeNotice = $notice.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CloseButton'))
        if ($closeNotice) {
            $closeNotice.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            $null = Wait-ForUiOrNull { -not (Get-ShownById 'AgentMcpEarlierConfigurations') } 5
        }
    }
    Start-Sleep -Seconds 1
}

# Frames the sandbox cards: the client configuration above them stays out of the picture.
function Select-SandboxCards {
    $refresh = Wait-ForUi { By-Id 'AgentSandboxesRefresh' } 'the sandbox registry header'
    Scroll-ToTop $refresh 12
}

function Invoke-ListingPictures {
    # The light pictures come first, so that the theme changes once.
    Set-Theme 'Light'
    Invoke-Picture $listingShots[0] {
        Open-Destination 'Containers' 'ContainerInventory'
        $null = Wait-ForUi { By-Name 'task-worker' } 'the containers of the PodWin session'
        Save-Shot $listingShots[0]
    }
    Invoke-Picture $listingShots[1] {
        Open-PullDialog
        Select-Starter 'postgres-17' 'category_databases-caches'
        Save-Shot $listingShots[1]
    }
    Invoke-Picture $listingShots[2] {
        if (-not (Get-ShownById 'ImagePullAndRun')) {
            Open-PullDialog
            Select-Starter 'postgres-17' 'category_databases-caches'
        }
        Start-PullAndRun
        Set-RunFormValues
        Scroll-ToTop (Wait-ForUi { By-Id 'ContainerRunName' } 'the name in the Run form') 8
        Save-Candidate '03-run-container-light-top'
        $environment = Wait-ForUi { By-Id 'ContainerRunGroupEnvironment' } 'the Environment group'
        Scroll-ToTop $environment 8
        # The picture is for the masked password and its choice to keep it hidden. The form begins and ends between two lines in every
        # language, whatever its texts wrap to.
        $form = Set-FormBetweenLines $environment @('ContainerRunEnvName1', 'ContainerRunEnvValue1', 'ContainerRunEnvHidden1')
        Save-Shot $listingShots[2] -Form $form
        Scroll-ToTop (Wait-ForUi { By-Id 'ContainerRunGroupMounts' } 'the Folders group') 8
        Save-Candidate '03-run-container-light-folder'
        Close-Dialog 'ContainerRunDialog' 'the Run form'
    }
    Invoke-Picture $listingShots[4] {
        Open-Destination 'Networks' 'NetworksPageReady'
        Wait-ForInventoryRows @('app-net') 'NetworksRead' 'the networks of the PodWin session'
        Save-Shot $listingShots[4]
    }
    if ($Candidates) {
        Invoke-Picture 'candidate-volumes' -Optional {
            Open-Destination 'Volumes' 'VolumesPageReady'
            Wait-ForInventoryRows @('pgdata') 'VolumesRefreshButton' 'the volumes of the PodWin session'
            Save-Candidate '05-volumes-light'
        }
        Invoke-Picture 'candidate-images' -Optional {
            Open-Destination 'Images' 'ImageInventory'
            Wait-ForInventoryRows @('postgres:17-alpine', 'postgres') $null 'the images of the PodWin session'
            Save-Candidate '05-images-light'
        }
    }
    Set-Theme 'Dark'
    Invoke-Picture $listingShots[3] {
        Show-LiveUsage
        Save-Shot $listingShots[3]
        Invoke-Enabled 'ContainerResourceUsageClose'
        $null = Wait-ForUi { -not (By-Id 'ContainerResourceUsageLiveToggle') } 'the usage dialog to close'
    }
    if ($Candidates) {
        Invoke-Picture 'candidate-logs' -Optional {
            Open-Destination 'Containers' 'ContainerInventory'
            Invoke-EnabledByPrefix 'ContainerDetails_'
            Select-Item (Wait-ForUi { By-Id 'ContainerDetailsLogsTab' } 'Logs tab')
            Invoke-Enabled 'ContainerLogsFollowPrompt'
            $null = Wait-ForUi { $e = By-Id 'ContainerLogsCopy'; if ($e -and $e.Current.IsEnabled) { $e } } 'the log lines'
            Save-Candidate '04-logs-dark'
            Invoke-Enabled 'CloseButton'
            $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'the details to close'
        }
    }
    Invoke-Picture $listingShots[5] {
        Show-AgentSandboxes
        Save-Candidate '06-agentsandboxes-dark-top'
        Select-SandboxCards
        Save-Shot $listingShots[5]
    }
}

function Invoke-DocsPictures {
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
            Invoke-Picture "$($name.ToLowerInvariant())-$($theme.ToLowerInvariant())" {
                Open-Destination $name $destinations[$name]
                switch ($name) {
                    'Containers' { $null = Wait-ForUi { By-Name 'task-worker' } 'the container rows' }
                    'Images' { Wait-ForInventoryRows @('postgres:17-alpine', 'postgres') $null 'the image rows' }
                    'Volumes' { Wait-ForInventoryRows @('pgdata') 'VolumesRefreshButton' 'the volume rows' }
                    'Networks' { Wait-ForInventoryRows @('app-net') 'NetworksRead' 'the network rows' }
                    'AgentSandboxes' { Show-AgentSandboxes; Select-SandboxCards }
                }
                $script:phase = "capture $name $theme"
                Save-Shot "$($name.ToLowerInvariant())-$($theme.ToLowerInvariant())"
            }
        }

        Invoke-Picture "container-logs-$($theme.ToLowerInvariant())" {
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
        }

        Invoke-Picture "session-flyout-$($theme.ToLowerInvariant())" {
            Open-Destination 'Containers' 'ContainerInventory'
            Open-SessionFlyout
            # Connected: the flyout offers the actions of the running PodWin session.
            $null = Wait-ForUi {
                (Find-SessionFlyoutChild 'DisconnectButton') -or (Find-SessionFlyoutChild 'TerminateOwnedSessionButton')
            } 'connected session flyout actions'
            Save-Shot "session-flyout-$($theme.ToLowerInvariant())" (Get-SessionFlyoutHandle)
            Close-SessionFlyout
        }
    }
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
    # One believable PC for every picture; a language only changes the text that it shows.
    $startInfo.Arguments = '--native-smoke-listing'
    if ($Language) { $startInfo.Arguments += " --native-smoke-language=$Language" }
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
    # The window has to have drawn its page before its black edges can be measured.
    $null = Wait-ForUi { By-Id 'NavigateContainers' } 'the navigation'
    Start-Sleep -Seconds 2
    # The size that was asked for is the one that a person sees: the visible frame, without the invisible resize border.
    Set-VisibleWindowSize $handle $width $height

    Select-Item (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation')
    Connect-PodWinSession
    if ($Language) {
        # Use the compact rail so long translated menu labels aren't truncated.
        Invoke-Enabled 'PART_PaneToggleButton'
        Invoke-ListingPictures
    }
    else { Invoke-DocsPictures }

    if ($Language) {
        $phase = "prepare captions for $Language"
        $captions = Join-Path $OutputDirectory 'CAPTIONS.txt'
        if (!(Test-Path -LiteralPath $captions -PathType Leaf)) {
            [IO.File]::Copy((Join-Path $PSScriptRoot "..\store-submission\screenshot-captions\$Language.txt"), $captions)
        }
    }
    if ($problems.Count -gt 0) {
        $failed = $true
        [Console]::Error.WriteLine("These pictures were not made: $($problems -join ' | ')")
    }
    else { Write-Host 'PASS: all synthetic screenshots captured.' }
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
                # PodWin asks before it lets go of the session that it made. A person answers that to close PodWin, so this does too.
                $closeDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                while (-not $process.HasExited -and [DateTime]::UtcNow -lt $closeDeadline) {
                    try {
                        $release = By-Id 'PrimaryButton'
                        if ($release -and $release.Current.IsEnabled -and -not $release.Current.IsOffscreen) {
                            $release.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                        }
                    }
                    catch { }
                    Start-Sleep -Milliseconds 400
                    $process.Refresh()
                }
                if (-not $process.HasExited) { throw 'Normal close timed out.' }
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
