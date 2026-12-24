function Initialize-ForegroundDiagnostics {
    if ('PodWinSmoke.ForegroundDiagnostics' -as [type]) { return }
    Add-Type -Namespace PodWinSmoke -Name ForegroundDiagnostics -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern int GetClassName(System.IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

private static string Sanitize(string value, string unavailable) {
    if (string.IsNullOrWhiteSpace(value)) { return unavailable; }
    var chars = value.ToCharArray();
    for (var i = 0; i < chars.Length; i++) {
        if (chars[i] <= 0x1f || chars[i] == 0x7f || chars[i] == ';') { chars[i] = '_'; }
    }
    var sanitized = new string(chars).Trim();
    return string.IsNullOrEmpty(sanitized) ? unavailable : sanitized;
}

public static string DescribeForeground(System.IntPtr handle) {
    if (handle == System.IntPtr.Zero) {
        return "ForegroundPid=0; ForegroundProcess=<none>; ForegroundClass=<none>";
    }
    uint processId = 0;
    var processName = "<unavailable>";
    var className = "<unavailable>";
    try {
        GetWindowThreadProcessId(handle, out processId);
    } catch {
        processId = 0;
    }
    if (processId != 0) {
        try {
            processName = Sanitize(
                System.Diagnostics.Process.GetProcessById((int)processId).ProcessName,
                "<unavailable>");
        } catch {
            processName = "<unavailable>";
        }
    } else {
        processName = "<unavailable>";
    }
    try {
        var buffer = new System.Text.StringBuilder(512);
        if (GetClassName(handle, buffer, buffer.Capacity) > 0) {
            className = Sanitize(buffer.ToString(), "<unavailable>");
        }
    } catch {
        className = "<unavailable>";
    }
    var processIdText = processId == 0
        ? "<unavailable>"
        : processId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    return "ForegroundPid=" + processIdText +
        "; ForegroundProcess=" + processName +
        "; ForegroundClass=" + className;
}
'@
}

function Initialize-WindowOwnershipProbe {
    if ('PodWinSmoke.WindowOwnership' -as [type]) { return }
    Add-Type -Namespace PodWinSmoke -Name WindowOwnership -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Rect {
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}
public delegate bool EnumWindowsProc(System.IntPtr window, System.IntPtr parameter);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool EnumWindows(EnumWindowsProc callback, System.IntPtr parameter);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindowVisible(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool GetWindowRect(System.IntPtr window, out Rect bounds);

public static string[] VisibleBoundsForProcess(uint processId) {
    var visible = new System.Collections.Generic.List<string>();
    EnumWindows((window, parameter) => {
        uint owner;
        Rect bounds;
        GetWindowThreadProcessId(window, out owner);
        if (owner == processId && IsWindowVisible(window) && GetWindowRect(window, out bounds) &&
            bounds.Right > bounds.Left && bounds.Bottom > bounds.Top) {
            visible.Add(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "0x{0:X}:{1},{2},{3}x{4}",
                window.ToInt64(), bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
        }
        return true;
    }, System.IntPtr.Zero);
    return visible.ToArray();
}
'@
}

function Assert-NoVisibleTopLevelWindow([uint32] $ProcessId) {
    $visible = @([PodWinSmoke.WindowOwnership]::VisibleBoundsForProcess($ProcessId))
    if ($visible.Count -ne 0) {
        throw "PodWin PID $ProcessId owns a visible top-level window: $($visible -join '; ')."
    }
}

function Assert-SecondInstance {
    Initialize-WindowOwnershipProbe
    $pattern = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    $pattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)
    $null = Wait-ForUi { $pattern.Current.WindowVisualState -eq [System.Windows.Automation.WindowVisualState]::Minimized } 'the first window minimized'

    $secondStartInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $secondStartInfo.FileName = $path
    $secondStartInfo.WorkingDirectory = Split-Path -Parent $path
    $secondStartInfo.UseShellExecute = $false
    $secondStartInfo.RedirectStandardError = $true
    $secondStartInfo.Arguments = '--native-smoke-single-instance'
    $script:secondProcess = Invoke-StartupProcess $secondStartInfo
    $secondStderr = $script:secondProcess.StandardError.ReadToEndAsync()
    $secondPid = $script:secondProcess.Id

    $script:phase = 'second launch exit'
    $secondExitDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $visibleWindowChecks = 0
    $secondExited = $false
    while ([DateTime]::UtcNow -lt $secondExitDeadline) {
        Assert-NoVisibleTopLevelWindow $secondPid
        $visibleWindowChecks++
        if ($script:secondProcess.WaitForExit(50)) {
            $secondExited = $true
            break
        }
    }
    if (-not $secondExited) {
        throw 'The second PodWin launch did not exit with code zero.'
    }
    Assert-NoVisibleTopLevelWindow $secondPid
    $visibleWindowChecks++
    $secondExitCode = $script:secondProcess.ExitCode
    Write-Host "SecondInstancePid=$secondPid; SecondInstanceExitCode=$secondExitCode; VisibleWindowChecks=$visibleWindowChecks"
    if ($secondExitCode -ne 0) { throw 'The second PodWin launch did not exit with code zero.' }

    $null = Wait-ForUi { $pattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Minimized } 'the existing window restored by the second launch'
    $null = Wait-ForInitialShellReadiness
    Assert-Running

    $instances = @(Get-Process -Name PodWin -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path })
    if ($instances.Count -ne 1) { throw "Expected exactly one PodWin process for $path; found $($instances.Count)." }
    Assert-Calls 0 $startupTrace

    Initialize-ForegroundDiagnostics
    $foreground = [PodWinSmoke.ForegroundDiagnostics]::GetForegroundWindow()
    $foregroundIsPrimary = $foreground -eq $process.MainWindowHandle
    Write-Host "SecondInstanceForeground=$foregroundIsPrimary"
    if (-not $foregroundIsPrimary) {
        $foregroundDiagnostics = try {
            [PodWinSmoke.ForegroundDiagnostics]::DescribeForeground($foreground)
        } catch {
            'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'
        }
        [Console]::Error.WriteLine(
            ("ForegroundDeclinedSecondInstance; Expected=$($process.MainWindowHandle); Foreground=$foreground; " +
                $foregroundDiagnostics))
        throw 'The second launch did not make the existing PodWin window foreground.'
    }
    $secondStderrText = $secondStderr.Result
    if ($secondStderrText) { Write-Host "SecondInstanceStderr=$secondStderrText" }

    Save-DetailsScreenshot 'second-launch-exit'
    Write-Host 'PASS: a second launch exited with code zero, restored the existing window, and started no second instance or runtime read.'
}

function Assert-OffscreenPlacement {
    Add-Type -Namespace PodWinSmoke -Name Placement -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct RECT { public int Left, Top, Right, Bottom; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public struct MONITORINFOEX { public int Size; public RECT Monitor; public RECT Work; public uint Flags; [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr window, out RECT rect);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr MonitorFromWindow(System.IntPtr window, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] public static extern bool GetMonitorInfo(System.IntPtr monitor, ref MONITORINFOEX info);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr SetThreadDpiAwarenessContext(System.IntPtr context);
'@
    # Physical pixels regardless of this host's own DPI awareness.
    $previous = [PodWinSmoke.Placement]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
    try {
        $handle = $process.MainWindowHandle
        $rect = New-Object PodWinSmoke.Placement+RECT
        if (-not [PodWinSmoke.Placement]::GetWindowRect($handle, [ref]$rect)) { throw 'GetWindowRect failed.' }
        $info = New-Object PodWinSmoke.Placement+MONITORINFOEX
        $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf([type]'PodWinSmoke.Placement+MONITORINFOEX')
        $monitor = [PodWinSmoke.Placement]::MonitorFromWindow($handle, 2)
        if ($monitor -eq [IntPtr]::Zero -or -not [PodWinSmoke.Placement]::GetMonitorInfo($monitor, [ref]$info)) { throw 'No monitor owns the window.' }
        $scale = [PodWinSmoke.Placement]::GetDpiForWindow($handle) / 96.0
    }
    finally { $null = [PodWinSmoke.Placement]::SetThreadDpiAwarenessContext($previous) }

    # MONITOR_DEFAULTTONEAREST (2) keeps an off-screen window from yielding no monitor.
    $work = $info.Work
    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    $text = "saved=(20000,15000,1200x800 on \\.\DISPLAY99); resolved=($($rect.Left),$($rect.Top),${width}x${height}); work=($($work.Left),$($work.Top),$($work.Right),$($work.Bottom)); dpiScale=$scale"
    $inside = $rect.Left -ge $work.Left -and $rect.Top -ge $work.Top -and $rect.Right -le $work.Right -and $rect.Bottom -le $work.Bottom
    $minimum = $width -ge [Math]::Floor(900 * $scale) -and $height -ge [Math]::Floor(640 * $scale)
    if (-not $inside) { [Console]::Error.WriteLine("OffscreenPlacement gate failed; window outside the work area; $text"); throw 'off-screen window' }
    if (-not $minimum) { [Console]::Error.WriteLine("OffscreenPlacement gate failed; window below the effective minimum; $text"); throw 'undersized window' }
    # A discarded seed would fall back to the centered default instead of clamping to the bottom-right corner.
    if ($rect.Right -ne $work.Right -or $rect.Bottom -ne $work.Bottom) { [Console]::Error.WriteLine("OffscreenPlacement gate failed; seeded placement not applied and clamped to the work-area corner; $text"); throw 'unclamped placement' }
    Assert-Running
    Write-Host "PASS: an off-screen saved placement on a missing monitor opened fully inside a visible work area at least minimum size; $text"
}

function Read-ElementText($Element) {
    $pattern = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) {
        return @($pattern.Current.Value) -join ''
    }
    return @($Element.GetCurrentPattern(
        [System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)) -join ''
}

function Save-WindowCapture([string] $Path) {
    if (-not ('PodWinDetailsCapture' -as [type])) {
        Add-Type -AssemblyName System.Drawing
        $compiler = [CodeDom.Compiler.CompilerParameters]::new()
        $compiler.GenerateInMemory = $true
        $compiler.TempFiles = [CodeDom.Compiler.TempFileCollection]::new(
            (Resolve-Path -LiteralPath ([System.IO.Path]::GetDirectoryName($Path))).Path, $false)
        Add-Type -CompilerParameters $compiler -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PodWinDetailsCapture {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
}
'@
    }
    $bounds = $window.Current.BoundingRectangle
    $bitmap = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $dc = $graphics.GetHdc()
        try {
            if (-not [PodWinDetailsCapture]::PrintWindow($process.MainWindowHandle, $dc, 2)) {
                throw 'Could not capture the synthetic application window.'
            }
        }
        finally { $graphics.ReleaseHdc($dc) }
        $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}

function Save-DetailsScreenshot([string] $Name) {
    if (-not $EvidenceDirectory) { return }
    Save-WindowCapture (Join-Path $EvidenceDirectory "$Name.png")
}

function Initialize-PointerInput {
    if (-not ('PodWinSmoke.Pointer' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name Pointer -ReferencedAssemblies System.Drawing -MemberDefinition @'
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct MONITORINFO { public int Size; public RECT Monitor; public RECT Work; public uint Flags; }
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point point);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, System.UIntPtr extra);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr MonitorFromWindow(System.IntPtr window, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetMonitorInfo(System.IntPtr monitor, ref MONITORINFO info);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr SetThreadDpiAwarenessContext(System.IntPtr context);
'@
    }
}

function Get-VirtualScreenRectangle {
    Initialize-PointerInput
    $left = [PodWinSmoke.Pointer]::GetSystemMetrics(76)
    $top = [PodWinSmoke.Pointer]::GetSystemMetrics(77)
    $width = [PodWinSmoke.Pointer]::GetSystemMetrics(78)
    $height = [PodWinSmoke.Pointer]::GetSystemMetrics(79)
    [pscustomobject]@{
        Left = $left
        Top = $top
        Right = $left + $width
        Bottom = $top + $height
        Width = $width
        Height = $height
    }
}

function Get-PointerResetPoint($WindowRectangle, $MonitorRectangle) {
    $left = [Math]::Max([double]$WindowRectangle.Left, [double]$MonitorRectangle.Left)
    $top = [Math]::Max([double]$WindowRectangle.Top, [double]$MonitorRectangle.Top)
    $right = [Math]::Min([double]$WindowRectangle.Right, [double]$MonitorRectangle.Right)
    $bottom = [Math]::Min([double]$WindowRectangle.Bottom, [double]$MonitorRectangle.Bottom)
    $inset = 8
    $sweepLead = 3
    $x = [int][Math]::Ceiling($left + $inset)
    $y = [int][Math]::Ceiling($top + $inset)
    if ($right - $left -le $inset -or $bottom - $top -le $inset -or
        $x - $sweepLead -lt $MonitorRectangle.Left -or $x -ge $right -or
        $y -lt $MonitorRectangle.Top -or $y -ge $bottom) {
        throw 'Cannot reset the pointer: the window and monitor intersection is too small for an 8-pixel inset and 3-pixel sweep.'
    }
    [pscustomobject]@{ X = $x; Y = $y }
}

function Get-WindowMonitorRectangle($WindowHandle) {
    Initialize-PointerInput
    $previous = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
    try {
        $info = New-Object PodWinSmoke.Pointer+MONITORINFO
        $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf(
            [type]'PodWinSmoke.Pointer+MONITORINFO')
        $monitor = [PodWinSmoke.Pointer]::MonitorFromWindow($WindowHandle, 2)
        if ($monitor -eq [IntPtr]::Zero -or
            -not [PodWinSmoke.Pointer]::GetMonitorInfo($monitor, [ref]$info)) {
            throw 'Cannot reset the pointer: no monitor owns the PodWin window.'
        }
        $rect = $info.Monitor
        [pscustomobject]@{
            Left = $rect.Left
            Top = $rect.Top
            Right = $rect.Right
            Bottom = $rect.Bottom
        }
    }
    finally {
        $null = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext($previous)
    }
}

function Assert-MinimumDisplay([string] $Scenario, [double] $RasterizationScale, $WindowHandle) {
    if ($RasterizationScale -le 0) { throw 'The rasterization scale must be positive for the display preflight.' }
    $monitor = Get-WindowMonitorRectangle $WindowHandle
    $physicalWidth = [double]($monitor.Right - $monitor.Left)
    $physicalHeight = [double]($monitor.Bottom - $monitor.Top)
    $effectiveWidth = [int][Math]::Floor($physicalWidth / $RasterizationScale)
    $effectiveHeight = [int][Math]::Floor($physicalHeight / $RasterizationScale)
    $diagnosticScenario = ([string] $Scenario) -replace '[\r\n;]', ' '
    if ($effectiveWidth -lt 1920 -or $effectiveHeight -lt 1080) {
        [Console]::Error.WriteLine(
            "DisplayTooSmall; Scenario=$diagnosticScenario; Required=1920x1080; Found=${effectiveWidth}x${effectiveHeight}")
        throw 'The PodWin display work area is too small for this NativeSmoke scenario.'
    }
    Write-Host "PASS: $diagnosticScenario display preflight found ${effectiveWidth}x${effectiveHeight} effective pixels (required 1920x1080)."
}

function Get-WindowMonitorWorkRectangle($WindowHandle) {
    Initialize-PointerInput
    $previous = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
    try {
        $info = New-Object PodWinSmoke.Pointer+MONITORINFO
        $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf(
            [type]'PodWinSmoke.Pointer+MONITORINFO')
        $monitor = [PodWinSmoke.Pointer]::MonitorFromWindow($WindowHandle, 2)
        if ($monitor -eq [IntPtr]::Zero -or
            -not [PodWinSmoke.Pointer]::GetMonitorInfo($monitor, [ref]$info)) {
            [Console]::Error.WriteLine("DialogResizeMonitorFailed; HandlePresent=$($WindowHandle -ne [IntPtr]::Zero)")
            throw 'Cannot resize for dialog geometry: no monitor owns the PodWin window.'
        }
        $rect = $info.Work
        [pscustomobject]@{
            Left = $rect.Left
            Top = $rect.Top
            Right = $rect.Right
            Bottom = $rect.Bottom
        }
    }
    finally {
        $null = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext($previous)
    }
}

function Get-DialogGeometryResizeTarget(
    $WindowRectangle, $WorkRectangle, [double] $RasterizationScale) {
    if ($RasterizationScale -le 0) {
        throw 'The rasterization scale must be positive for dialog geometry.'
    }
    $workWidth = [double]($WorkRectangle.Right - $WorkRectangle.Left)
    $workHeight = [double]($WorkRectangle.Bottom - $WorkRectangle.Top)
    if ($workWidth -le 0 -or $workHeight -le 0) {
        throw 'The monitor work area must have positive dimensions for dialog geometry.'
    }
    $width = [int][Math]::Min([Math]::Ceiling(1280 * $RasterizationScale), $workWidth)
    $height = [int][Math]::Min([Math]::Ceiling(1000 * $RasterizationScale), $workHeight)
    [pscustomobject]@{
        Left = $WorkRectangle.Left
        Top = $WorkRectangle.Top
        Width = $width
        Height = $height
        CanExpand = $width -gt $WindowRectangle.Width -and $height -gt $WindowRectangle.Height
        WorkLeft = $WorkRectangle.Left
        WorkTop = $WorkRectangle.Top
        WorkRight = $WorkRectangle.Right
        WorkBottom = $WorkRectangle.Bottom
    }
}

function Get-WindowPointerResetPoint($WindowHandle, $WindowRectangle) {
    Get-PointerResetPoint $WindowRectangle (Get-WindowMonitorRectangle $WindowHandle)
}

function Set-PointerPosition([int] $X, [int] $Y) {
    $virtualScreen = Get-VirtualScreenRectangle
    # Coordinates use this thread's default space, the same one as the UIA bounding rectangles.
    if (-not [PodWinSmoke.Pointer]::SetCursorPos($X, $Y)) { throw "SetCursorPos($X, $Y) failed." }
    # SetCursorPos alone does not raise XAML pointer hover, so finish with a short real absolute-move sweep onto the point
    # (MOUSEEVENTF_MOVE | MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE over the virtual screen).
    foreach ($offset in -3..0) {
        $sweepX = [Math]::Min([Math]::Max($X + $offset, $virtualScreen.Left), $virtualScreen.Right - 1)
        $sweepY = [Math]::Min([Math]::Max($Y, $virtualScreen.Top), $virtualScreen.Bottom - 1)
        $absoluteX = [int](($sweepX - $virtualScreen.Left) * 65535 / ($virtualScreen.Width - 1))
        $absoluteY = [int](($sweepY - $virtualScreen.Top) * 65535 / ($virtualScreen.Height - 1))
        [PodWinSmoke.Pointer]::mouse_event(0xC001, $absoluteX, $absoluteY, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
    }
    $point = New-Object System.Drawing.Point
    if (-not [PodWinSmoke.Pointer]::GetCursorPos([ref]$point) -or [Math]::Abs($point.X - $X) -gt 1 -or [Math]::Abs($point.Y - $Y) -gt 1) {
        throw "The pointer did not reach ($X, $Y)."
    }
}

function Invoke-PointerDoubleClick([int] $X, [int] $Y) {
    Assert-ForegroundWindow
    Set-PointerPosition $X $Y
    for ($click = 0; $click -lt 2; $click++) {
        [PodWinSmoke.Pointer]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        [PodWinSmoke.Pointer]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
    }
}

function Invoke-PointerWheel([int] $X, [int] $Y, [int] $Notches) {
    Assert-ForegroundWindow
    Set-PointerPosition $X $Y
    # A negative amount scrolls down. mouse_event takes the same bits as an unsigned value.
    $amount = [BitConverter]::ToUInt32([BitConverter]::GetBytes([int] (120 * $Notches)), 0)
    [PodWinSmoke.Pointer]::mouse_event(0x0800, 0, 0, $amount, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
}

function Get-RowBodyPointerPoint($Bounds) {
    # The trailing actions column mirrors to the visual left under RightToLeft, so aim at the leading edge.
    $x = if ($RightToLeft) { $Bounds.Left + $Bounds.Width - 12 } else { $Bounds.Left + 12 }
    [pscustomobject]@{ X = [int]$x; Y = [int]($Bounds.Top + $Bounds.Height / 2) }
}

function Get-PodWinToolTipText($ToolTip) {
    $text = $ToolTip.Current.Name
    if (-not $text) {
        # A string tooltip may expose its text only on a child text element.
        $text = (@($ToolTip.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text)) | ForEach-Object { $_.Current.Name }) -join '')
    }
    $text
}

function Find-PodWinToolTip([string] $Text, [object[]] $TopLevel = $null) {
    # Tooltips may be top-level popups (desktop children) or part of the PodWin window subtree. Match the exact text so a
    # different visible tooltip is never accepted by a tooltip assertion.
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ToolTip)
    if ($null -eq $TopLevel) {
        try {
            $TopLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, $condition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            $TopLevel = @()
        }
    }
    try {
        $windowCandidates = @($window.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants, $condition))
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $windowCandidates = @()
    }
    $candidates = @($TopLevel) + $windowCandidates
    foreach ($candidate in $candidates) {
        try {
            if ($candidate -and (Test-PodWinOwnedElement $candidate) -and
                (Get-PodWinToolTipText $candidate) -ceq $Text) { return $candidate }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

function Save-HoverTooltipScreenshot([string] $Name, $ToolTipBounds) {
    # PrintWindow cannot capture a popup outside the window, so copy the screen over the window and tooltip union. Only
    # PodWin pixels are kept: everything outside the visible window frame and the tooltip is masked, so neighboring
    # windows never enter the evidence.
    if (-not $EvidenceDirectory) { return }
    Add-Type -AssemblyName System.Drawing
    if (-not ('PodWinSmoke.Frame' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name Frame -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct RECT { public int Left, Top, Right, Bottom; }
[System.Runtime.InteropServices.DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(System.IntPtr window, int attribute, out RECT value, int size);
'@
    }
    # DWMWA_EXTENDED_FRAME_BOUNDS (9) excludes the invisible resize borders included in the UIA window rectangle.
    $frame = New-Object PodWinSmoke.Frame+RECT
    if ([PodWinSmoke.Frame]::DwmGetWindowAttribute($process.MainWindowHandle, 9, [ref]$frame, 16) -ne 0) { throw 'DwmGetWindowAttribute failed.' }
    $frameRect = [Drawing.Rectangle]::FromLTRB($frame.Left, $frame.Top, $frame.Right, $frame.Bottom)
    $toolTipRect = [Drawing.Rectangle]::FromLTRB([int][Math]::Floor($ToolTipBounds.Left), [int][Math]::Floor($ToolTipBounds.Top),
        [int][Math]::Ceiling($ToolTipBounds.Right), [int][Math]::Ceiling($ToolTipBounds.Bottom))
    $union = [Drawing.Rectangle]::Union($frameRect, $toolTipRect)
    $bitmap = [Drawing.Bitmap]::new($union.Width, $union.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(128, 128, 128))
    try {
        $graphics.CopyFromScreen($union.Left, $union.Top, 0, 0, $bitmap.Size)
        $frameRect.Offset(-$union.Left, -$union.Top)
        $toolTipRect.Offset(-$union.Left, -$union.Top)
        $graphics.ExcludeClip($frameRect)
        $graphics.ExcludeClip($toolTipRect)
        $graphics.FillRectangle($brush, 0, 0, $bitmap.Width, $bitmap.Height)
        $bitmap.Save((Join-Path $EvidenceDirectory "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $brush.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
}
