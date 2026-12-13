function Assert-CrashPreview {
    if (-not ('PodWinCrashPreviewNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PodWinCrashPreviewNative {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct HighContrast {
        public uint Size;
        public uint Flags;
        public IntPtr DefaultScheme;
    }
    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint action, uint parameter, ref HighContrast contrast, uint init);
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)]
    public struct GuiThreadInfo {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int CaretLeft, CaretTop, CaretRight, CaretBottom;
    }
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr window);
    public static IntPtr GetFocusedWindow(IntPtr window) {
        uint processId;
        uint threadId = GetWindowThreadProcessId(window, out processId);
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return threadId != 0 && GetGUIThreadInfo(threadId, ref info) ? info.Focus : IntPtr.Zero;
    }
    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr window, IntPtr deviceContext);
    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr deviceContext, IntPtr value);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetTextExtentPoint32W(IntPtr deviceContext, string text, int length, out Size size);
    public static int MeasureText(IntPtr window, string text) {
        IntPtr deviceContext = GetDC(window);
        if (deviceContext == IntPtr.Zero) { return int.MaxValue; }
        try {
            IntPtr font = SendMessage(window, 0x0031, IntPtr.Zero, IntPtr.Zero);
            IntPtr previous = SelectObject(deviceContext, font);
            try { Size size; return GetTextExtentPoint32W(deviceContext, text, text.Length, out size) ? size.Width : int.MaxValue; }
            finally { SelectObject(deviceContext, previous); }
        }
        finally { ReleaseDC(window, deviceContext); }
    }
    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")]
    public static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")]
    public static extern bool CloseClipboard();
    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]
    public static extern bool GlobalUnlock(IntPtr memory);
    public static string ReadClipboardText() {
        if (!OpenClipboard(IntPtr.Zero)) { return null; }
        IntPtr memory = IntPtr.Zero;
        try {
            memory = GetClipboardData(13);
            IntPtr text = memory == IntPtr.Zero ? IntPtr.Zero : GlobalLock(memory);
            if (text == IntPtr.Zero) { return null; }
            try { return Marshal.PtrToStringUni(text); }
            finally { GlobalUnlock(memory); }
        }
        finally { CloseClipboard(); }
    }
}
'@
    }
    $dialog = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            $candidate = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            if ($candidate -and $candidate.Current.ClassName -eq '#32770' -and $candidate.Current.Name -eq 'PodWin') {
                $candidate
            }
        }
    } 'the PodWin crash dialog'
    $script:window = $dialog
    $message = Wait-ForUi {
        $candidate = @($dialog.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button } |
            ForEach-Object { $_.Current.Name }) -join "`n"
        if ($candidate.Contains('PodWin ran into an unexpected error and must close.')) { $candidate }
    } 'the crash dialog message text'
    $messageElement = @($dialog.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object {
            $_.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button -and
            $_.Current.Name -and
            $_.Current.Name.Contains('PodWin ran into an unexpected error and must close.') -and
            -not $_.Current.BoundingRectangle.IsEmpty
        } | Select-Object -First 1)
    if ($messageElement.Count -ne 1) {
        throw 'Could not identify the crash dialog text region for contrast measurement.'
    }
    $fixture = Join-Path (Split-Path -Parent $path) 'NativeSmokeCrashPreview'
    $commandButtons = @($dialog.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object {
            $_.Current.AutomationId -like 'CommandButton_*' -or
            ($_.Current.ClassName -eq 'Button' -and
                $_.Current.AutomationId -in @('100', '8'))
        })
    $buttonByName = {
        param([string] $Name)
        $buttonMatches = @($dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $Name)) |
            Where-Object {
                $_.Current.AutomationId -like 'CommandButton_*' -or
                ($_.Current.ClassName -eq 'Button' -and
                    $_.Current.AutomationId -in @('100', '8'))
            })
        if ($buttonMatches.Count -gt 0) { $buttonMatches[0] }
    }
    $openFolder = & $buttonByName 'Open diagnostics folder'
    $close = & $buttonByName 'Close'
    $expectedButtonIds = if ($CrashPreview -eq 'Saved') {
        @('CommandButton_100', 'CommandButton_8')
    }
    else { @('CommandButton_8') }
    $actualButtonIds = @($commandButtons | ForEach-Object {
        if ($_.Current.AutomationId -in @('100', '8')) {
            "CommandButton_$($_.Current.AutomationId)"
        }
        else { $_.Current.AutomationId }
    } | Sort-Object)
    if (($actualButtonIds -join '|') -cne ($expectedButtonIds -join '|')) {
        [Console]::Error.WriteLine("CrashPreviewButtonsFailed; Expected=$($expectedButtonIds -join '|'); Actual=$($actualButtonIds -join '|')")
        throw 'The crash preview did not expose the expected TaskDialog command buttons.'
    }
    if (-not $close -or
        $close.Current.AutomationId -cne 'CommandButton_8' -and
        $close.Current.AutomationId -cne '8') {
        throw 'The crash preview has no native Close command button.'
    }

    if ($CrashPreview -eq 'Saved') {
        foreach ($text in @('A redacted diagnostic entry was saved to:', $fixture,
                'Press Ctrl+C to copy this message, including the path.')) {
            if (-not $message.Contains($text)) {
                throw "The Saved crash preview omitted: $text"
            }
        }
        if (-not $openFolder) { throw 'The Saved crash preview has no Open diagnostics folder button.' }
    }
    else {
        $fallback = 'A diagnostic entry could not be saved. Check disk space and folder permissions for local app data, then restart PodWin.'
        if (-not $message.Contains($fallback)) {
            throw 'The Unavailable crash preview omitted the unsaved fallback.'
        }
        if ($message.Contains('was saved')) {
            throw 'The Unavailable crash preview incorrectly reported a saved diagnostic.'
        }
        if ($openFolder) {
            throw 'The Unavailable crash preview unexpectedly has an Open diagnostics folder button.'
        }
    }

    $highContrast = New-Object PodWinCrashPreviewNative+HighContrast
    $highContrast.Size = [uint32][Runtime.InteropServices.Marshal]::SizeOf($highContrast)
    if (-not [PodWinCrashPreviewNative]::SystemParametersInfoW(
            0x004A, $highContrast.Size, [ref] $highContrast, 0)) {
        throw 'Could not read the system High Contrast state for the crash preview.'
    }
    try {
        $registryHighContrastFlags = (Get-ItemProperty `
            -LiteralPath 'HKCU:\Control Panel\Accessibility\HighContrast' `
            -ErrorAction Stop).Flags
        $highContrast.Flags = $highContrast.Flags -bor [uint32]$registryHighContrastFlags
    }
    catch { }
    $usesOwnerDrawnDarkPath = $close.Current.AutomationId -ceq '8'
    $usesTaskDialogPath = $close.Current.AutomationId -clike 'CommandButton_*'
    $pathTaken = $null
    if (($highContrast.Flags -band 1) -ne 0) {
        if (-not $usesTaskDialogPath) {
            throw 'The High Contrast crash preview did not bypass the owner-drawn dark path.'
        }
        $pathTaken = 'TaskDialog High Contrast fallback'
        Write-Host 'SKIPPED: crash preview dark override under High Contrast; system colors remain authoritative.'
    }
    else {
        $client = New-Object PodWinCrashPreviewNative+Rect
        $clientOrigin = New-Object PodWinCrashPreviewNative+Point
        if (-not [PodWinCrashPreviewNative]::GetClientRect($process.MainWindowHandle, [ref] $client) -or
            -not [PodWinCrashPreviewNative]::ClientToScreen($process.MainWindowHandle, [ref] $clientOrigin)) {
            throw 'Could not measure the crash dialog client area.'
        }
        $outer = $dialog.Current.BoundingRectangle
        $left = [int]($clientOrigin.X - $outer.Left)
        $top = [int]($clientOrigin.Y - $outer.Top)
        $right = $left + $client.Right - $client.Left
        $bottom = $top + $client.Bottom - $client.Top
        Initialize-DialogCapture
        $mean = [PodWinSmoke.Capture]::MeanLuminance(
            $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            $left, $top, $right, $bottom, $null)
        if ($mean -lt 0) { throw 'Could not capture the crash dialog client area.' }
        Write-Host ('MEASURED: crash dialog client mean luminance={0:F3}' -f $mean)

        $immersiveDark = 0
        if ([PodWinCrashPreviewNative]::DwmGetWindowAttribute(
                $process.MainWindowHandle, 20, [ref] $immersiveDark, 4) -ne 0) {
            throw 'Could not read the crash dialog immersive-dark attribute.'
        }
        if ($CrashPreviewAppearance -eq 'Dark') {
            if (-not $usesOwnerDrawnDarkPath -or $usesTaskDialogPath) {
                throw 'The Dark crash preview did not use the owner-drawn dark path.'
            }
            if ($immersiveDark -ne 1 -or $mean -gt 0.25) {
                throw "The Dark crash preview did not render a dark client area (attribute=$immersiveDark, luminance=$mean)."
            }
            $pathTaken = 'owner-drawn dark dialog'
        }
        else {
            if ($usesOwnerDrawnDarkPath -or -not $usesTaskDialogPath) {
                throw 'The Light crash preview did not use the TaskDialog fallback.'
            }
            if ($immersiveDark -eq 1 -or $mean -lt 0.75) {
                throw "The Light crash preview did not remain light (attribute=$immersiveDark, luminance=$mean)."
            }
            $pathTaken = 'light TaskDialog fallback'
        }

        $textBounds = $messageElement[0].Current.BoundingRectangle
        $textContrast = [PodWinSmoke.Capture]::TextContrast(
            $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            [int][Math]::Floor($textBounds.Left - $outer.Left),
            [int][Math]::Floor($textBounds.Top - $outer.Top),
            [int][Math]::Ceiling($textBounds.Right - $outer.Left),
            [int][Math]::Ceiling($textBounds.Bottom - $outer.Top))
        if (-not $textContrast -or $textContrast.Length -ne 7) {
            throw 'Could not measure the crash dialog text contrast.'
        }
        $contrastRatio = $textContrast[0]
        Write-Host ('MEASURED: crash dialog text contrast={0:F2}:1 background=#{1:X2}{2:X2}{3:X2} foreground=#{4:X2}{5:X2}{6:X2}' -f
            $contrastRatio, [int]$textContrast[1], [int]$textContrast[2], [int]$textContrast[3],
            [int]$textContrast[4], [int]$textContrast[5], [int]$textContrast[6])
        if ($contrastRatio -lt 4.5) {
            throw "The crash dialog body text contrast is below 4.5:1 ($contrastRatio)."
        }
    }
    if ($ExpectHighContrast -and ($highContrast.Flags -band 1) -eq 0) {
        throw 'The crash preview did not observe High Contrast although -ExpectHighContrast was passed.'
    }

    if ($usesOwnerDrawnDarkPath) {
        $defaultResult = [PodWinCrashPreviewNative]::SendMessage(
            $process.MainWindowHandle, 0x0400, [IntPtr]::Zero, [IntPtr]::Zero)
        if (([int64]$defaultResult) -ne 0x534B0008) {
            throw "The crash preview default button was not Close (DM_GETDEFID=$defaultResult)."
        }
    }
    $focusedWindow = [PodWinCrashPreviewNative]::GetFocusedWindow($process.MainWindowHandle)
    if ($focusedWindow -ne [IntPtr]$close.Current.NativeWindowHandle) {
        throw "The crash preview did not initially focus Close (focused HWND=$focusedWindow)."
    }
    foreach ($button in @($openFolder, $close)) {
        if (-not $button) { continue }
        $measuredTextWidth = [PodWinCrashPreviewNative]::MeasureText(
            [IntPtr]$button.Current.NativeWindowHandle, $button.Current.Name)
        $buttonWidthPixels = $button.Current.BoundingRectangle.Width *
            [PodWinCrashPreviewNative]::GetDpiForWindow($process.MainWindowHandle) / 96.0
        $buttonName = $button.Current.Name
        Write-Host ('MEASURED: crash button {0} width={1:F1}px text={2}px' -f
            $buttonName, $buttonWidthPixels, $measuredTextWidth)
        if ($measuredTextWidth -eq [int]::MaxValue -or
            $buttonWidthPixels -lt $measuredTextWidth + 8) {
            throw "The '$($button.Current.Name)' crash button clips its measured text."
        }
    }

    Save-DetailsScreenshot "crash-preview-$($CrashPreview.ToLowerInvariant())-$($CrashPreviewAppearance.ToLowerInvariant())"
    if ($close.Current.AutomationId -eq '8') {
        [void][PodWinCrashPreviewNative]::SetFocus(
            [IntPtr]$close.Current.NativeWindowHandle)
    }
    else {
        $close.SetFocus()
    }
    if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
    Send-Chord @([uint16] 0x11) ([uint16] 0x43)
    $copied = $null
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        try { $copied = [PodWinCrashPreviewNative]::ReadClipboardText() } catch { }
        if ($copied -and $copied.Contains('PodWin ran into an unexpected error and must close.')) { break }
        Start-Sleep -Milliseconds 50
    }
    if (-not $copied -or
        -not $copied.Contains('PodWin ran into an unexpected error and must close.') -or
        -not $copied.Contains($(if ($CrashPreview -eq 'Saved') {
            'A redacted diagnostic entry was saved to:'
        } else {
            'A diagnostic entry could not be saved.'
        }))) {
        throw 'Ctrl+C did not copy the complete crash dialog text.'
    }
    if ($CrashPreview -eq 'Saved') {
        $invoke = $null
        if ($close.Current.AutomationId -eq '8') {
            [void][PodWinCrashPreviewNative]::SendMessage(
                $process.MainWindowHandle, 0x0111, [IntPtr] 8, [IntPtr]::Zero)
        }
        elseif ($close.TryGetCurrentPattern(
            [System.Windows.Automation.InvokePattern]::Pattern, [ref] $invoke)) {
            Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
        }
        else {
            [void][PodWinCrashPreviewNative]::SendMessage(
                $process.MainWindowHandle, 0x0466, [IntPtr] 8, [IntPtr]::Zero)
        }
    }
    else {
        if ($close.Current.AutomationId -ne '8') { $close.SetFocus() }
        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    }
    if (-not $process.WaitForExit($TimeoutSeconds * 1000) -or $process.ExitCode -ne 1) {
        throw "The $CrashPreview crash preview did not exit with code 1."
    }
    if ($CrashPreview -eq 'Saved') {
        $log = Join-Path $fixture 'diagnostics.log'
        if (-not (Test-Path -LiteralPath $log -PathType Leaf) -or
            -not (Select-String -LiteralPath $log -SimpleMatch -Pattern 'StartupCrash' -Quiet)) {
            throw 'The Saved crash preview did not record StartupCrash.'
        }
    }
    Write-Host "PASS: $CrashPreview $CrashPreviewAppearance crash preview used $pathTaken, focused and defaulted Close, dismissed safely, and exited 1."
}

function Acquire-CrashPreviewFixture {
    param([Parameter(Mandatory)][string] $Path)
    $fresh = $Path + '.acquire-' + [Guid]::NewGuid().ToString('N')
    if (Test-Path -LiteralPath $fresh) { throw "Crash preview acquisition path unexpectedly exists: $fresh" }
    $created = $false
    try {
        [void][IO.Directory]::CreateDirectory($fresh)
        $created = $true
        # Move fails atomically when the destination exists as a directory, file, or junction.
        [IO.Directory]::Move($fresh, $Path)
        return $true
    }
    catch {
        if ($created) { try { [IO.Directory]::Delete($fresh) } catch { Write-Warning "Could not remove acquisition directory: $fresh" } }
        throw "Crash preview fixture path could not be acquired exclusively: $Path. Inspect it and remove it manually; the smoke never deletes a pre-existing path."
    }
}

# Removes only the exact files this run's app writes; anything else is left for the operator.
function Remove-OwnedCrashPreviewFixture {
    param([Parameter(Mandatory)][string] $Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $item) { return }
    $reparse = [IO.FileAttributes]::ReparsePoint
    if (-not $item.PSIsContainer -or ($item.Attributes -band $reparse)) {
        Write-Warning "Crash preview fixture is not a plain directory; leaving it in place: $Path"
        return
    }
    $allowed = @('diagnostics.log', '.writer.lock', 'settings.json')
    $children = @(Get-ChildItem -LiteralPath $Path -Force -ErrorAction Stop)
    foreach ($child in $children) {
        if ($child.PSIsContainer -or ($child.Attributes -band $reparse) -or ($allowed -cnotcontains $child.Name)) {
            Write-Warning "Crash preview fixture contains an unexpected entry '$($child.Name)'; leaving everything in place: $Path"
            return
        }
    }
    foreach ($child in $children) { Remove-Item -LiteralPath $child.FullName -Force }
    Remove-Item -LiteralPath $Path -Force
}

# Lists a directory tree without following links; any reparse point, including the root, is refused.
function Get-PlainTree {
    param([Parameter(Mandatory)][string] $Root)
    $reparse = [IO.FileAttributes]::ReparsePoint
    $rootInfo = [IO.DirectoryInfo]::new($Root)
    if (-not $rootInfo.Exists -or ($rootInfo.Attributes -band $reparse)) { throw "Not a plain directory: $Root" }
    $prefix = $rootInfo.FullName.TrimEnd('\') + '\'
    $pending = [System.Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push($rootInfo)
    $entries = [System.Collections.Generic.List[object]]::new()
    while ($pending.Count -gt 0) {
        foreach ($entry in $pending.Pop().GetFileSystemInfos()) {
            if ($entry.Attributes -band $reparse) { throw "Refusing a link or reparse point: $($entry.FullName)" }
            $isDirectory = [bool]($entry.Attributes -band [IO.FileAttributes]::Directory)
            $entries.Add([pscustomobject]@{
                Relative = $entry.FullName.Substring($prefix.Length); FullName = $entry.FullName; IsDirectory = $isDirectory })
            if ($isDirectory) { $pending.Push([IO.DirectoryInfo] $entry) }
        }
    }
    $entries.ToArray()
}

# Copies the payload to an owned temporary directory without docs\user-guide.rst; the source is never modified.
function New-MissingGuidePayload {
    param([Parameter(Mandatory)][string] $SourceExecutable)
    $source = Split-Path -Parent $SourceExecutable
    $relativeGuide = 'docs\user-guide.rst'
    $sourceGuide = Join-Path $source $relativeGuide
    if (-not (Test-Path -LiteralPath $sourceGuide -PathType Leaf)) {
        throw "The source payload has no $relativeGuide, so a missing-guide run would prove nothing."
    }
    $tree = @(Get-PlainTree $source)
    $target = Join-Path ([IO.Path]::GetTempPath()) ('PodWinMissingGuide-' + [Guid]::NewGuid().ToString('N'))
    $fresh = $target + '.acquire-' + [Guid]::NewGuid().ToString('N')
    if (Test-Path -LiteralPath $fresh) { throw "Missing-guide acquisition path unexpectedly exists: $fresh" }
    [void][IO.Directory]::CreateDirectory($fresh)
    try {
        # Move fails atomically when the destination exists as a directory, file, or junction.
        [IO.Directory]::Move($fresh, $target)
    }
    catch {
        try { [IO.Directory]::Delete($fresh) } catch { Write-Warning "Could not remove acquisition directory: $fresh" }
        throw "Missing-guide payload directory could not be acquired exclusively: $target"
    }
    $script:missingGuideDirectory = $target
    $script:missingGuideOwned = $true

    foreach ($entry in $tree) {
        $destination = Join-Path $target $entry.Relative
        if ($entry.IsDirectory) { [void][IO.Directory]::CreateDirectory($destination); continue }
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
        [IO.File]::Copy($entry.FullName, $destination, $false)
    }
    $copyGuide = Join-Path $target $relativeGuide
    if (-not (Test-Path -LiteralPath $copyGuide -PathType Leaf)) { throw "The payload copy lacks $relativeGuide before its removal." }
    Remove-Item -LiteralPath $copyGuide -Force
    if (Test-Path -LiteralPath $copyGuide) { throw "The payload copy still has $relativeGuide." }
    if (-not (Test-Path -LiteralPath $sourceGuide -PathType Leaf)) { throw "The source payload lost $relativeGuide." }

    $executableName = Split-Path -Leaf $SourceExecutable
    foreach ($name in @('PodWin.dll', $executableName)) {
        $expected = (Get-FileHash -LiteralPath (Join-Path $source $name) -Algorithm SHA256).Hash
        $actual = (Get-FileHash -LiteralPath (Join-Path $target $name) -Algorithm SHA256).Hash
        if ($actual -ne $expected) { throw "The payload copy's $name differs from the source payload." }
    }
    $sourceFiles = @($tree | Where-Object { -not $_.IsDirectory }).Count
    $copyFiles = @(Get-PlainTree $target | Where-Object { -not $_.IsDirectory }).Count
    if ($copyFiles -ne $sourceFiles - 1) { throw "Expected $($sourceFiles - 1) files in the missing-guide copy; found $copyFiles." }
    & (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path $target 'PodWin.dll') -Mode NativeSmoke | Out-Host
    Write-Host "Missing-guide payload: $copyFiles of $sourceFiles files copied without $relativeGuide; PodWin.dll and $executableName hashes match the source."
    Join-Path $target $executableName
}

# Removes only this run's plain PodWinMissingGuide-<id> directory directly under the temporary folder.
function Remove-OwnedMissingGuidePayload {
    param([Parameter(Mandatory)][string] $Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $item) { return }
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    $parent = [IO.Path]::GetDirectoryName($item.FullName.TrimEnd('\'))
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $parent -ne $tempRoot -or $item.Name -cnotmatch '^PodWinMissingGuide-[0-9a-f]{32}$') {
        Write-Warning "Missing-guide payload is not this run's plain temporary directory; leaving it in place: $Path"
        return
    }
    try { $null = Get-PlainTree $item.FullName }
    catch {
        Write-Warning "Missing-guide payload contains a link or reparse point; leaving it in place: $Path"
        return
    }
    # The exited app can hold image handles briefly; retry a few times before reporting.
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try { Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction Stop; break }
        catch { if ($attempt -eq 5) { throw } else { Start-Sleep -Milliseconds 500 } }
    }
    if (Test-Path -LiteralPath $item.FullName) { throw "Missing-guide payload still exists after removal: $Path" }
    Write-Host "Removed the owned missing-guide payload: $Path"
}
