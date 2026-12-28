function Initialize-KeyboardInput {
    if ('PodWinSmoke.Keyboard' -as [type]) { return }
    Add-Type -Namespace PodWinSmoke -Name Keyboard -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public System.IntPtr dwExtraInfo; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public System.IntPtr dwExtraInfo; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
public struct INPUTUNION { [System.Runtime.InteropServices.FieldOffset(0)] public MOUSEINPUT mi; [System.Runtime.InteropServices.FieldOffset(0)] public KEYBDINPUT ki; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct INPUT { public uint type; public INPUTUNION u; }
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
public static extern uint SendInput(uint count, INPUT[] inputs, int size);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool SetForegroundWindow(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachInput);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool BringWindowToTop(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern System.IntPtr SetActiveWindow(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern void SwitchToThisWindow(System.IntPtr hWnd, bool altTab);
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
private static extern uint GetCurrentThreadId();
private delegate bool EnumWindowsProc(System.IntPtr hWnd, System.IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool EnumWindows(EnumWindowsProc callback, System.IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool IsWindowVisible(System.IntPtr hWnd);
public static System.IntPtr[] VisibleTopLevelWindows(uint processId, System.IntPtr mainWindow) {
    var windows = new System.Collections.Generic.List<System.IntPtr>();
    EnumWindows((handle, _) => {
        uint owner;
        GetWindowThreadProcessId(handle, out owner);
        if (handle != mainWindow && owner == processId && IsWindowVisible(handle)) { windows.Add(handle); }
        return true;
    }, System.IntPtr.Zero);
    return windows.ToArray();
}
public static uint Send(ushort vk, ushort scan, uint flags) {
    var input = new INPUT[1];
    input[0].type = 1;
    input[0].u.ki.wVk = vk; input[0].u.ki.wScan = scan; input[0].u.ki.dwFlags = flags;
    return SendInput(1, input, System.Runtime.InteropServices.Marshal.SizeOf(typeof(INPUT)));
}
public static bool RequestForeground(System.IntPtr hWnd) {
    if (SetForegroundWindow(hWnd)) { return true; }
    var currentThread = GetCurrentThreadId();
    uint ignored;
    var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out ignored);
    var targetThread = GetWindowThreadProcessId(hWnd, out ignored);
    var foregroundAttached = foregroundThread != 0 && foregroundThread != currentThread &&
        AttachThreadInput(foregroundThread, currentThread, true);
    var targetAttached = targetThread != 0 && targetThread != currentThread &&
        AttachThreadInput(targetThread, currentThread, true);
    try {
        BringWindowToTop(hWnd);
        SetActiveWindow(hWnd);
        if (SetForegroundWindow(hWnd)) { return true; }
        SwitchToThisWindow(hWnd, true);
        return SetForegroundWindow(hWnd);
    }
    finally {
        if (targetAttached) { AttachThreadInput(targetThread, currentThread, false); }
        if (foregroundAttached) { AttachThreadInput(foregroundThread, currentThread, false); }
    }
}
'@
}

function Assert-ForegroundWindow {
    # Every key goes through here, so a journey that sends a key has the type that sends it, whichever scenario it started from. A
    # journey that read the consent with the keyboard stopped with "Unable to find type [PodWinSmoke.Keyboard]" where nothing had
    # loaded it. The call returns at once when the type is there.
    Initialize-KeyboardInput
    # Keys go to the foreground window only; refuse to inject unless it is the launched PodWin window.
    $handle = $process.MainWindowHandle
    if ([PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $handle) {
        $null = [PodWinSmoke.Keyboard]::RequestForeground($handle)
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while ([DateTime]::UtcNow -lt $deadline -and [PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $handle) {
            Start-Sleep -Milliseconds 100
        }
    }
    $foreground = [PodWinSmoke.Keyboard]::GetForegroundWindow()
    if ($foreground -ne $handle) {
        $foregroundDiagnostics = try {
            if (-not ('PodWinSmoke.ForegroundDiagnostics' -as [type])) { Initialize-ForegroundDiagnostics }
            [PodWinSmoke.ForegroundDiagnostics]::DescribeForeground($foreground)
        } catch {
            'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'
        }
        [Console]::Error.WriteLine(
            "ForegroundDeclined; Expected=$handle; Foreground=$foreground; $foregroundDiagnostics")
        throw 'Windows declined the foreground request; keyboard injection would be unreliable, so the scenario stops.'
    }
}

function Send-Chord([uint16[]] $Modifiers, [uint16] $Key) {
    Assert-ForegroundWindow
    $keyUp = 2
    foreach ($modifier in $Modifiers) { $null = [PodWinSmoke.Keyboard]::Send($modifier, 0, 0) }
    $null = [PodWinSmoke.Keyboard]::Send($Key, 0, 0)
    $null = [PodWinSmoke.Keyboard]::Send($Key, 0, $keyUp)
    for ($i = $Modifiers.Count - 1; $i -ge 0; $i--) { $null = [PodWinSmoke.Keyboard]::Send($Modifiers[$i], 0, $keyUp) }
}

function Send-Text([string] $Text) {
    Assert-ForegroundWindow
    foreach ($character in $Text.ToCharArray()) {
        $null = [PodWinSmoke.Keyboard]::Send(0, [uint16] $character, 4)
        $null = [PodWinSmoke.Keyboard]::Send(0, [uint16] $character, 6)
    }
}

function Get-PaletteResults {
    $list = By-Id 'CommandPaletteResults'
    if (-not $list) { return @() }
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::ListItem),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'ListViewItem'))))
}

function Get-PaletteGroupHeader([string] $Name) {
    $list = By-Id 'CommandPaletteResults'
    if (-not $list) { return $null }
    $list.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'ListViewHeaderItem'),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $Name)))
}

# The rectangle of each rendered line without the blanks at its end. A line that wraps keeps its last blank, and a mirrored
# window draws that blank outside the text, where there is nothing to cut off.
function Get-LineRectanglesWithoutEndBlanks($Range) {
    $end = [System.Windows.Automation.Text.TextPatternRangeEndpoint]::End
    $line = $Range.Clone()
    $line.MoveEndpointByRange($end, $Range, [System.Windows.Automation.Text.TextPatternRangeEndpoint]::Start)
    $line.ExpandToEnclosingUnit([System.Windows.Automation.Text.TextUnit]::Line)
    do {
        $visible = $line.Clone()
        $lineText = $visible.GetText(-1)
        $blanks = $lineText.Length - $lineText.TrimEnd().Length
        if ($blanks -gt 0) {
            $null = $visible.MoveEndpointByUnit($end, [System.Windows.Automation.Text.TextUnit]::Character, -$blanks)
        }
        $visible.GetBoundingRectangles()
    } while ($line.Move([System.Windows.Automation.Text.TextUnit]::Line, 1) -eq 1)
}

function Assert-CommandPaletteTextFit($Element, $Viewport, [string] $Label, [string] $ExpectedText) {
    Assert-VisibleBounds $Element $Viewport $Label
    $range = $Element.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    $text = $range.GetText(-1)
    if (-not [string]::Equals($text, $ExpectedText, [StringComparison]::Ordinal)) {
        throw "$Label text '$text' does not equal the expected text '$ExpectedText'."
    }
    $lineRects = @(Get-LineRectanglesWithoutEndBlanks $range)
    $lineCount = @($range.GetBoundingRectangles()).Count
    if ($lineRects.Count -eq 0) { throw "$Label returned no rendered text line rectangles." }
    if ($lineRects.Count -ne $lineCount) { throw "$Label rendered $lineCount lines, but $($lineRects.Count) were measured." }
    foreach ($rect in $lineRects) {
        if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
            throw "$Label returned an empty rendered text line rectangle."
        }
        $null = Assert-RectInside $rect $Viewport 2 "$Label rendered line"
    }
    $lastLine = $lineRects | Sort-Object -Property Top -Descending | Select-Object -First 1
    $elementBounds = $Element.Current.BoundingRectangle
    if ($lastLine.Bottom -gt $elementBounds.Bottom + 2) {
        throw "$Label's final line is clipped below the element bounds."
    }
}

function Assert-CommandPaletteInventoryNotice([string] $Label, [switch] $Connected) {
    $expected = if ($Connected) {
        $containerCount = Get-ResourceValue 'CommandPaletteContainerCountOne'
        $imageCount = Get-ResourceValue 'CommandPaletteImageCountOne'
        (Get-ResourceValue 'CommandPaletteInventoryReady') -f $containerCount, $imageCount
    }
    else {
        Get-ResourceValue 'CommandPaletteInventoryUnknown'
    }
    if ($PseudoLocale) { $expected = Get-PseudoText $expected }
    $notice = Wait-ForUi { By-Id 'CommandPaletteInventoryNotice' } "$Label command palette inventory notice"
    $viewport = $notice.Current.BoundingRectangle
    Assert-CommandPaletteTextFit $notice $viewport $Label $expected
    Write-Host "PASS: $Label command palette inventory notice matched '$expected' and all rendered lines fit."
}

function Assert-CommandPaletteDefaultResultsFit([string] $Label, [switch] $Connected) {
    $list = Wait-ForUi { By-Id 'CommandPaletteResults' } "$Label command palette results list"
    $rows = @(Wait-ForUi {
        $results = @(Get-PaletteResults)
        if ($results.Count -gt 0) { $results }
    } "$Label command palette default results")
    $expectedCount = if ($Connected) { 10 } else { 9 }
    if (-not ($rows.Count -eq $expectedCount)) {
        throw "$Label command palette should contain $expectedCount default result rows; found $($rows.Count)."
    }
    $lastRow = $rows[-1]
    $lastName = Get-UiDiagnosticValue { $lastRow.Current.Name }
    $expectedLastText = if ($Connected) { 'Refresh inventory' } else { 'Open user guide' }
    $expectedLastName = if ($PseudoLocale) { Get-PseudoText $expectedLastText } else { $expectedLastText }
    if ($lastName -cne $expectedLastName) {
        throw "$Label command palette's last default result is '$lastName'; expected '$expectedLastName'."
    }
    $scale = Get-NativeScale
    if ($scale.Text -le 1.01) {
        foreach ($row in $rows) {
            if ($row.Current.IsOffscreen -or
                -not (Test-RectInside $row.Current.BoundingRectangle $list.Current.BoundingRectangle)) {
                [Console]::Error.WriteLine(
                    "CommandPaletteResultClipped; Label=$Label; Row=$($row.Current.Name); RowBounds=$($row.Current.BoundingRectangle); List=$($list.Current.BoundingRectangle); IsOffscreen=$($row.Current.IsOffscreen)")
                throw "$Label command palette result '$($row.Current.Name)' is clipped by the results list viewport."
            }
        }
        Write-Host "PASS: $Label command palette has all $($rows.Count) default result rows fully inside the results list viewport; last='$lastName'."
        return
    }
    $initiallyVisible = -not $lastRow.Current.IsOffscreen -and
        (Test-RectInside $lastRow.Current.BoundingRectangle $list.Current.BoundingRectangle)
    if (-not $initiallyVisible) {
        $scrollIntoView = $null
        if (-not $lastRow.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollItemPattern]::Pattern, [ref] $scrollIntoView)) {
            throw "$Label command palette's last default result does not expose ScrollItemPattern."
        }
        $scrollIntoView.ScrollIntoView()
        $lastRow = Wait-ForUi {
            $candidates = @(Get-PaletteResults)
            $candidate = if ($candidates.Count -gt 0) { $candidates[-1] } else { $null }
            if ($candidate -and $candidate.Current.Name -ceq $expectedLastName -and
                -not $candidate.Current.IsOffscreen -and
                (Test-RectInside $candidate.Current.BoundingRectangle $list.Current.BoundingRectangle)) {
                $candidate
            }
        } "$Label command palette's last default result to scroll into the results viewport"
        Write-Host "PASS: $Label command palette has all $($rows.Count) expected default results; last '$lastName' became reachable by scrolling at text scale $($scale.TextText)."
        return
    }
    Write-Host "PASS: $Label command palette has all $($rows.Count) expected default results; last '$lastName' is fully inside the results list viewport at text scale $($scale.TextText)."
}

function Resize-CommandPaletteProofWindow([string] $Label) {
    $original = $window.Current.BoundingRectangle
    $work = Get-WindowMonitorWorkRectangle $process.MainWindowHandle
    $scale = (Get-NativeScale).Rasterization
    $width = [int][Math]::Ceiling(1200 * $scale)
    $height = [int][Math]::Ceiling(800 * $scale)
    $workWidth = [double]($work.Right - $work.Left)
    $workHeight = [double]($work.Bottom - $work.Top)
    if ($workWidth -lt $width -or $workHeight -lt $height) {
        throw "The monitor work area cannot fit the required 1200 x 800 DIP command palette proof."
    }
    $target = [pscustomobject]@{
        Left = [int]($work.Left + ($workWidth - $width) / 2)
        Top = [int]($work.Top + ($workHeight - $height) / 2)
        Width = $width
        Height = $height
        WorkLeft = $work.Left
        WorkTop = $work.Top
        WorkRight = $work.Right
        WorkBottom = $work.Bottom
    }
    Resize-DialogGeometryWindow 'Expanded' $original $target
    [pscustomobject]@{ Original = $original; Target = $target }
}

function Assert-CommandPaletteConnectedFirstOpenFit([string] $Theme) {
    $resize = Resize-CommandPaletteProofWindow "$Theme connected palette"
    $scale = (Get-NativeScale).Rasterization
    try {
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "$Theme connected palette focus anchor"
        $anchor.SetFocus()
        Assert-FocusedId 'SessionStatusButton' "$Theme connected command palette focus anchor"
        Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
        $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "$Theme connected command palette"
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs(($bounds.Width / $scale) - 1200) -gt 0.1 -or
            [Math]::Abs(($bounds.Height / $scale) - 800) -gt 0.1) {
            throw "$Theme connected palette proof window is not 1200 x 800 DIP: $bounds at scale $scale."
        }
        Assert-CommandPaletteDefaultResultsFit "$Theme connected 1200 x 800 first open" -Connected
        Assert-CommandPaletteInventoryNotice "$Theme connected 1200 x 800 first open" -Connected
        if ($RightToLeft) { Save-DetailsScreenshot "command-palette-RightToLeft-connected-$Theme" }
        Close-Dialog 'Command palette' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
        Write-Host "PASS: $Theme connected command palette fit and inventory notice verified at 1200 x 800 DIP."
    }
    finally {
        Resize-DialogGeometryWindow 'Minimum' $resize.Original $resize.Target
    }
}

function Format-FocusedElementFailureDetails($Focused, [switch] $IncludeControlType) {
    if (-not $Focused) { return 'Process=missing' }
    try {
        if (Test-PodWinOwnedElement $Focused) {
            $focusedId = $Focused.Current.AutomationId
            $focusedClass = $Focused.Current.ClassName
            $focusedName = $Focused.Current.Name
            if ($IncludeControlType) {
                $focusedControlType = $Focused.Current.ControlType.ProgrammaticName
                return "Id=$focusedId; Class=$focusedClass; ControlType=$focusedControlType; Name=$focusedName"
            }
            return "Id=$focusedId; Class=$focusedClass; Name=$focusedName"
        }
        $otherPid = $Focused.Current.ProcessId
        $otherProcessName = 'unknown'
        $otherTitle = 'none'
        try {
            $otherProcess = Get-Process -Id $otherPid -ErrorAction SilentlyContinue
            if ($null -ne $otherProcess) {
                if ($otherProcess.ProcessName) {
                    $otherProcessName = [string] $otherProcess.ProcessName
                }
                $otherWindowTitle = [string] $otherProcess.MainWindowTitle
                if ($otherWindowTitle) {
                    $otherTitle = $otherWindowTitle -replace "[`r`n]", ' '
                    $otherTitle = $otherTitle -replace ';', ' '
                }
            }
        }
        catch {
            $otherProcessName = 'unknown'
            $otherTitle = 'none'
        }
        return "Process=other; OtherProcess=$otherProcessName; OtherPid=$otherPid; OtherTitle=$otherTitle"
    }
    catch [System.Windows.Automation.ElementNotAvailableException] {
        return 'Process=missing'
    }
    catch {
        return 'Process=missing'
    }
}

function Assert-FocusedId([string] $Id, [string] $Description, [switch] $Prefix) {
    $focused = Wait-ForUiOptional {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused)) {
                $focusedId = $focused.Current.AutomationId
                if ($Prefix) {
                    if ([bool] $focusedId -and $focusedId.StartsWith($Id, [System.StringComparison]::Ordinal)) { return $focused }
                }
                elseif ($focusedId -eq $Id) { return $focused }
            }
            $candidate = if ($Prefix) { By-IdPrefix $Id } else { By-Id $Id }
            if ($candidate -and $candidate.Current.HasKeyboardFocus) { $candidate }
            $title = By-Id 'PageTitle'
            if ($title -and [string] $title.Current.ItemStatus -match '(?:^|;)Focus=(?<Id>[^;]*)') {
                $nativeFocus = $Matches.Id
                $matchesExpected = if ($Prefix) {
                    $nativeFocus -and $nativeFocus.StartsWith($Id, [StringComparison]::Ordinal)
                }
                else { $nativeFocus -eq $Id }
                if ($matchesExpected -and $candidate) { $candidate }
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } ($TimeoutSeconds * 1000)
    if ($focused) { return }
    $actual = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    $focusedDetails = Format-FocusedElementFailureDetails $actual
    [Console]::Error.WriteLine("FocusedIdFailed; Expected=$Id; $focusedDetails; Description=$Description")
    throw "The focused UIA element did not match $Id."
}

function Assert-ConsentFocusedId([string] $Id, [string] $Description, [switch] $Prefix) {
    $null = Restore-PodWinForegroundForUiCheck "consent focus: $Description"
    Assert-FocusedId $Id $Description -Prefix:$Prefix
}

function Assert-FocusWithin([string] $HostId, [string] $Description) {
    $focused = Wait-ForUiOptional {
        try {
            $candidate = [System.Windows.Automation.AutomationElement]::FocusedElement
            if (-not $candidate -or -not (Test-PodWinOwnedElement $candidate)) { return }
            $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
            while ($candidate) {
                if ($candidate.Current.AutomationId -eq $HostId) { return $candidate }
                $candidate = $walker.GetParent($candidate)
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } ($TimeoutSeconds * 1000)
    if ($focused) { return }
    $actual = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    $focusedDetails = Format-FocusedElementFailureDetails $actual
    [Console]::Error.WriteLine(
        "FocusWithinFailed; Expected=$HostId; $focusedDetails; Description=$Description")
    throw "The focused UIA element was not within $HostId."
}

# A wait asks with what it found a moment before. A root that is not there yet, or that was replaced since, has no such
# descendant yet: the answer is nothing, and the wait asks again.
function Find-DescendantByExactName($Root, [string] $Name) {
    if ($null -eq $Root) { return }
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    try {
        $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Assert-InfoFlyoutKeyboard([string] $OpenerId, [string] $ExpectedName, [string[]] $ExpectedTexts,
    [string] $Label) {
    $opener = Wait-ForUiOptional { By-Id $OpenerId } ($TimeoutSeconds * 1000)
    if (-not $opener -or -not $opener.Current.IsEnabled -or -not $opener.Current.IsKeyboardFocusable -or
        $opener.Current.Name -cne $ExpectedName) {
        $actualName = if ($opener) { $opener.Current.Name } else { '<missing>' }
        $enabled = if ($opener) { $opener.Current.IsEnabled } else { $false }
        $focusable = if ($opener) { $opener.Current.IsKeyboardFocusable } else { $false }
        [Console]::Error.WriteLine("InfoFlyoutOpenerFailed; Label=$Label; Id=$OpenerId; ExpectedName=$ExpectedName; ActualName=$actualName; Enabled=$enabled; KeyboardFocusable=$focusable")
        throw "$Label flyout opener is missing, disabled, not focusable, or misnamed."
    }
    Show-Element $opener
    Assert-FocusedId $OpenerId "$Label flyout opener before Enter"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    $presenter = Wait-ForUiOptional { Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout' } 5000
    if (-not $presenter) {
        [Console]::Error.WriteLine("InfoFlyoutOpenFailed; Label=$Label; Id=$OpenerId; ExpectedPresenter=PodWinInfoFlyout")
        throw "$Label did not open PodWinInfoFlyout from Enter."
    }
    $focusInside = Wait-ForUiOptional {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and
                (Test-ElementWithin $focused $presenter)) { $focused }
        } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 5000
    if (-not $focusInside) {
        $focusInside = $presenter.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.HasKeyboardFocus } |
            Select-Object -First 1
    }
    if (-not $focusInside -and
        (Get-UiDiagnosticItemStatus) -match '(?:^|;)Focus=PodWinInfoFlyout(?:;|$)') {
        $focusInside = $presenter
    }
    if (-not $focusInside) {
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        $focusedDetails = Format-FocusedElementFailureDetails $focused
        [Console]::Error.WriteLine("InfoFlyoutFocusFailed; Label=$Label; OpenerId=$OpenerId; $focusedDetails; Presenter=PodWinInfoFlyout")
        throw "$Label did not move keyboard focus into PodWinInfoFlyout."
    }
    foreach ($expectedText in $ExpectedTexts) {
        $text = Wait-ForUiOptional {
            $element = Find-DescendantByExactName $presenter $expectedText
            if ($element -and -not $element.Current.IsOffscreen) { $element }
        } 5000
        if (-not $text) {
            $available = @($presenter.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Text)) |
                ForEach-Object { $_.Current.Name }) -join ' | '
            [Console]::Error.WriteLine("InfoFlyoutTextFailed; Label=$Label; Id=$OpenerId; Expected=$expectedText; Available=$available")
            throw "$Label did not expose the expected flyout text."
        }
    }
    Start-Sleep -Milliseconds 300
    $flyoutBounds = $presenter.Current.BoundingRectangle
    $presenterAndDescendants = @($presenter) + @($presenter.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
    foreach ($scrollElement in $presenterAndDescendants) {
        $horizontalScroll = $null
        if (-not $scrollElement.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $horizontalScroll)) { continue }
        $horizontalScrollable = [bool] $horizontalScroll.Current.HorizontallyScrollable
        $horizontalViewSize = [double] $horizontalScroll.Current.HorizontalViewSize
        if ($horizontalScrollable -or $horizontalViewSize -lt 100) {
            [Console]::Error.WriteLine("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontallyScrollable=$horizontalScrollable; HorizontalViewSize=$horizontalViewSize")
            throw "$Label exposes horizontal scrolling in PodWinInfoFlyout."
        }
    }
    $horizontalScrollBar = $presenter.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'HorizontalScrollBar'))
    if ($horizontalScrollBar) {
        [Console]::Error.WriteLine("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontalScrollBar=True")
        throw "$Label exposes a horizontal scrollbar in PodWinInfoFlyout."
    }
    $flyoutTextCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $flyoutTextElements = @($presenter.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $flyoutTextCondition))
    for ($textIndex = 0; $textIndex -lt $flyoutTextElements.Count; $textIndex++) {
        $flyoutText = $flyoutTextElements[$textIndex]
        $textBounds = $flyoutText.Current.BoundingRectangle
        if (-not (Test-RectInside $textBounds $flyoutBounds)) {
            $textIdentity = $flyoutText.Current.AutomationId
            if ([string]::IsNullOrWhiteSpace($textIdentity)) { $textIdentity = $textIndex.ToString() }
            [Console]::Error.WriteLine("InfoFlyoutTextClippedFailed; Flyout=$OpenerId; Text=$textIdentity; TextBounds=$textBounds; FlyoutBounds=$flyoutBounds")
            throw "$Label has text outside the flyout presenter bounds."
        }
    }
    Write-Host "PASS: $Label $ExpectedName opened by Enter, focused PodWinInfoFlyout, and exposed $($ExpectedTexts.Count) exact text element(s)."

    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $closed = Wait-ForUiOptional { if (-not (Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout')) { $true } } 5000
    if (-not $closed) {
        [Console]::Error.WriteLine("InfoFlyoutCloseFailed; Label=$Label; Id=$OpenerId; Presenter=PodWinInfoFlyout")
        throw "$Label did not close PodWinInfoFlyout after Escape."
    }
    Assert-FocusedId $OpenerId "$Label opener focus restored after Escape"
}

function Get-AccessKeyTipWindows {
    Initialize-KeyboardInput
    $tips = [System.Collections.Generic.List[object]]::new()
    foreach ($handle in @([PodWinSmoke.Keyboard]::VisibleTopLevelWindows(
        [uint32] $process.Id, $process.MainWindowHandle))) {
        try {
            $element = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
            if (-not $element -or $element.Current.IsOffscreen) { continue }
            if ($element.Current.ControlType -eq [System.Windows.Automation.ControlType]::ToolTip -or
                $element.Current.ClassName -like '*ToolTip*') { continue }
            $tooltip = $element.FindFirst([System.Windows.Automation.TreeScope]::Subtree,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::ToolTip))
            if ($tooltip) { continue }
            $keyNames = @($element.FindAll(
                [System.Windows.Automation.TreeScope]::Subtree,
                [System.Windows.Automation.Condition]::TrueCondition) |
                ForEach-Object { $_.Current.Name } |
                Where-Object { $_ -cmatch '^[A-Z0-9]$' } |
                Sort-Object -Unique)
            if ($keyNames.Count -gt 0) {
                $tips.Add([pscustomobject]@{
                    Element = $element
                    Keys = $keyNames
                    Handle = $handle
                })
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $tips.ToArray()
}

function Toggle-AccessKeyTips {
    $toggle = Wait-ForUi { By-Id 'NativeSmokeAccessKeyToggle' } 'native smoke access-key toggle'
    $toggle.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Assert-AccessKeyTipBounds([string] $Label) {
    Initialize-KeyboardInput
    $requiredKeys = @('C', 'I', 'V', 'N', 'E', 'A', 'G', 'S')
    Toggle-AccessKeyTips
    $tips = @(Wait-ForUi {
        $visible = @(Get-AccessKeyTipWindows)
        $present = @($visible | ForEach-Object { $_.Keys } | Sort-Object -Unique)
        if (@($requiredKeys | Where-Object { $present -notcontains $_ }).Count -eq 0) { $visible }
    } "the access-key tips for $Label")
    $keys = @($tips | ForEach-Object { $_.Keys } | Sort-Object -Unique)
    foreach ($key in $requiredKeys) {
        if (-not ($keys -ccontains $key)) {
            [Console]::Error.WriteLine("AccessKeyTipMissing; Label=$Label; Key=$key; Found=$($keys -join ',')")
            throw "The access-key tips for $Label did not expose key $key."
        }
    }
    $main = $window.Current.BoundingRectangle
    foreach ($tip in $tips) {
        $bounds = $tip.Element.Current.BoundingRectangle
        if (-not (Test-RectInside $bounds $main)) {
            [Console]::Error.WriteLine(
                "AccessKeyTipBoundsFailed; Label=$Label; Handle=$($tip.Handle); Keys=$($tip.Keys -join ','); Tip=$bounds; Window=$main")
            throw "An access-key tip for $Label leaves the PodWin window."
        }
    }
    # A tip is a window of its own, which PrintWindow leaves out, so the picture is a copy of the screen. One destination for
    # each layout and theme is enough: the tips are those of the navigation, which every destination shares.
    if ($Label.EndsWith('/Containers', [StringComparison]::Ordinal)) {
        Save-HoverTooltipScreenshot "access-key-tips-$(($Label -replace '/Containers$' -replace '/', '-').ToLowerInvariant())" `
            $tips[0].Element.Current.BoundingRectangle
    }
    Write-Host "PASS: $Label access-key tips stay inside $main; windows=$($tips.Count); keys=$($keys -join ',')."
    Toggle-AccessKeyTips
    $null = Wait-ForUi {
        if (@(Get-AccessKeyTipWindows).Count -eq 0) { $true }
    } "the access-key tips to close with Esc after $Label"
    Assert-Calls 0 $startupTrace
}

function Assert-AccessKeyTipsOnEveryDestination([string] $Label) {
    $composeNavigation = Wait-ForUiOptional { By-Id 'NavigateCompose' } 1000
    if ($composeNavigation) {
        throw "NavigateCompose must be absent before the access-key-tip check for $Label."
    }
    $accessKeyDestinations = [ordered]@{
        NavigateContainers = @('Containers', 'ContainersPageReady')
        NavigateImages = @('Images', 'ImagesPageReady')
        NavigateVolumes = @('Volumes', 'VolumesPageReady')
        NavigateNetworks = @('Networks', 'NetworksPageReady')
        NavigateEnvironment = @('Environment', 'EnvironmentPageReady')
        NavigateAgentSandboxes = @('Agent Sandboxes', 'AgentSandboxesPageReady')
        NavigateSettings = @('Settings', 'SettingsAppearancePicker')
    }
    foreach ($id in $accessKeyDestinations.Keys) {
        $item = Wait-ForUi { By-Id $id } "$id navigation for access-key tips"
        $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $expected = $accessKeyDestinations[$id]
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            if ($title -and $title.Current.Name -eq $expected[0] -and (By-Id $expected[1])) { $title }
        } "$($expected[0]) title for access-key tips"
        $null = Wait-VisiblePageContent $expected[0] $expected[1] `
            "$($expected[0]) page for access-key tips"
        Assert-InventoryHeaderHidden $expected[0]
        Assert-AccessKeyTipBounds "$Label/$($expected[0])"
    }
}

function Set-AccessKeyTipsLayout([string] $Layout) {
    $windowPattern = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    if ($Layout -eq 'Maximized') {
        $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
        $null = Wait-ForUi {
            if ($windowPattern.Current.WindowVisualState -eq [System.Windows.Automation.WindowVisualState]::Maximized) {
                $window.Current.BoundingRectangle
            }
        } 'the maximized access-key-tip layout'
        return
    }
    if ($windowPattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Normal) {
        $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
    }
    if ($Layout -eq 'Minimum') {
        Set-MinimumWindow
        return
    }
    $scale = (Get-NativeScale).Rasterization
    $targetWidth = [int][Math]::Ceiling(1280 * $scale)
    $targetHeight = [int][Math]::Ceiling(800 * $scale)
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized for access-key tips.' }
    $transform.Resize($targetWidth, $targetHeight)
    $null = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $targetWidth) -le 2 -and
            [Math]::Abs($bounds.Height - $targetHeight) -le 2) { $bounds }
    } 'the 1280 by 800 access-key-tip layout'
}

function Assert-AccessKeyNavigation {
    $routes = [ordered]@{
        NavigateContainers = @('Containers', 0x43)
        NavigateImages = @('Images', 0x49)
        NavigateVolumes = @('Volumes', 0x56)
        NavigateNetworks = @('Networks', 0x4E)
        NavigateEnvironment = @('Environment', 0x45)
        NavigateAgentSandboxes = @('Agent Sandboxes', 0x41)
        NavigateSettings = @('Settings', 0x53)
    }
    foreach ($id in $routes.Keys) {
        $startId = if ($id -eq 'NavigateSettings') { 'NavigateContainers' } else { 'NavigateSettings' }
        (Wait-ForUi { By-Id $startId } "$startId before access-key $id").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $startName = if ($startId -eq 'NavigateSettings') { 'Settings' } else { 'Containers' }
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            if ($title -and $title.Current.Name -eq $startName) { $title }
        } "$startName before access-key $id"
        $expected = $routes[$id]
        Toggle-AccessKeyTips
        Send-Chord @() ([uint16] $expected[1])
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $target = By-Id $id
            if ($title -and $title.Current.Name -eq $expected[0] -and $target -and
                $target.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $target }
        } "Alt+$([char] $expected[1]) selects $($expected[0])"
        Write-Host "PASS: Alt+$([char] $expected[1]) selected $($expected[0])."
    }
    Assert-Calls 0 $startupTrace
}

function Assert-AccessKeyTipsJourney {
    Initialize-KeyboardInput
    $navigationChecked = $false
    foreach ($layout in 'Default', 'Minimum', 'Maximized') {
        Set-AccessKeyTipsLayout $layout
        foreach ($theme in 'Light', 'Dark') {
            Set-DialogAppearance $theme
            Assert-AccessKeyTipsOnEveryDestination "$layout/$theme"
            if (-not $navigationChecked -and $layout -eq 'Default' -and $theme -eq 'Light') {
                Assert-AccessKeyNavigation
                $navigationChecked = $true
            }
        }
    }
    Write-Host 'PASS: access-key tips fit at 1280 x 800, minimum, and maximized in Light and Dark; destination access keys navigate with no dispatch.'
}

function Assert-CommandPalette {
    Initialize-KeyboardInput
    $control = [uint16] 0x11; $escape = [uint16] 0x1B; $enter = [uint16] 0x0D
    $space = [uint16] 0x20; $keyK = [uint16] 0x4B
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor before opening the palette'
    $startingTitle = Wait-ForUi { By-Id 'PageTitle' } 'the page title before opening the palette'
    $before = $startingTitle.Current.Name
    if ($before -ne 'Containers') { throw "Expected the palette journey to start on Containers; found $before." }

    $script:phase = 'Ctrl+5 Environment shortcut'
    $anchor.SetFocus()
    Assert-FocusedId 'SessionStatusButton' 'focus on PodWin before checking the Ctrl+5 Environment shortcut'
    Send-Chord @($control) ([uint16] 0x35)
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.Name -eq 'Environment') { $title }
    } 'Environment after Ctrl+5'
    Assert-Calls 0 $startupTrace
    Send-Chord @($control) ([uint16] 0x31)
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.Name -eq 'Containers') { $title }
    } 'Containers restored after Ctrl+5'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: Ctrl+5 selected Environment and performed no runtime dispatch.'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "Containers before $theme first-open palette"
        $script:phase = "$theme first-open command palette fit"
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "the focus anchor before $theme first-open palette"
        $anchor.SetFocus()
        Start-Sleep -Milliseconds 1500
        if (Find-PodWinToolTip 'Ctrl+1') {
            $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
            throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip before the first palette open.'
        }
        Send-Chord @($control) $keyK
        $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "the $theme command palette search box"
        Assert-CommandPaletteDefaultResultsFit "$theme disconnected first open"
        Assert-CommandPaletteInventoryNotice "$theme disconnected first open"
        if ($RightToLeft) { Save-DetailsScreenshot "command-palette-RightToLeft-$theme" }
        Close-Dialog 'Command palette' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
    }
    $script:phase = 'command palette open'
    $anchor.SetFocus()
    Assert-FocusedId 'SessionStatusButton' 'keyboard focus on the anchor before Ctrl+K'
    Start-Sleep -Milliseconds 1500
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after programmatic focus.'
    }
    Send-Chord @($control) $keyK
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the command palette search box after Ctrl+K'
    Assert-FocusedId 'CommandPaletteSearch' 'keyboard focus in the palette search box'
    $allRows = @(Wait-ForUi {
        $rows = @(Get-PaletteResults)
        if ($rows.Count -eq 9) { $rows }
    } 'the seven available unfiltered palette destinations and two actions')
    $all = $allRows.Count
    $pageRows = @($allRows | Where-Object { $_.Current.Name.Contains('Shortcut: Ctrl+') })
    if ($pageRows.Count -ne 7) {
        throw "The command palette should contain seven available page shortcuts; found $($pageRows.Count)."
    }
    $actionRows = @($allRows | Where-Object { -not $_.Current.Name.Contains('Shortcut: Ctrl+') })
    if ($actionRows.Count -ne 2 -or
        @($actionRows | Where-Object { $_.Current.Name -in 'Open session controls', 'Open user guide' }).Count -ne 2) {
        throw "The command palette should contain the two quick actions; found $($actionRows.Count)."
    }
    if (@($allRows | Where-Object { $_.Current.Name.StartsWith('Compose', [StringComparison]::Ordinal) }).Count -ne 0) {
        throw 'The command palette must not contain a Compose destination.'
    }
    Assert-CommandPaletteDefaultResultsFit 'Default'
    $null = Wait-ForUi { Get-PaletteGroupHeader 'Pages' } 'the Pages group header in the command palette'
    $null = Wait-ForUi { Get-PaletteGroupHeader 'Actions' } 'the Actions group header in the command palette'
    $firstRow = @(Get-PaletteResults)[0]
    if (-not $firstRow.Current.Name.Contains('Shortcut: Ctrl+1')) { throw "The first palette result should show Ctrl+1; found '$($firstRow.Current.Name)'." }
    Write-Host "PASS: Ctrl+K opened the command palette with focus in the search box; unfiltered results=$all, Pages group and Ctrl+1 shortcut present."

    $script:phase = 'command palette no-match Open state'
    Send-Text 'no-such-command-palette-result'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $summary = By-Id 'CommandPaletteResultSummary'
            $rows.Count -eq 0 -and $summary -and $summary.Current.Name -eq '0 results'
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the palette to reach zero results'
    $openButton = Wait-ForUi { By-Id 'PrimaryButton' } 'the palette Open button at zero results'
    if ($openButton.Current.IsEnabled) {
        throw 'The command palette Open button must be disabled at zero results.'
    }
    Send-Chord @() $enter
    if (-not (Wait-ForUiOptional { By-Id 'CommandPaletteSearch' } 3000)) {
        throw 'Enter must keep the command palette open when there are zero results.'
    }
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: no-match filtering disabled Open, and Enter kept the palette open with no runtime dispatch.'

    Send-Chord @($control) ([uint16] 0x41)
    $script:phase = 'command palette filter'
    Send-Text 'Volumes'
    # The list is built again while the text is typed, so the one row is read in the same look that finds it.
    $volumesResult = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            if ($rows.Count -ne 1) { return $null }
            $name = $rows[0].Current.Name
            if ($name -and $name.StartsWith('Volumes', [StringComparison]::Ordinal)) { [pscustomobject]@{ Name = $name } }
        } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 'the palette filtered to the single Volumes result'
    if (-not $volumesResult.Name.Contains('Ctrl+3')) { throw 'The filtered Volumes result should show Ctrl+3.' }
    Write-Host "PASS: typing 'Volumes' narrowed the palette from $all results to 1 with its Ctrl+3 shortcut."

    $script:phase = 'command palette Enter navigation'
    Send-Chord @() $enter
    $null = Wait-ForUi { -not (By-Id 'CommandPaletteSearch') } 'the palette to close after Enter'
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $content = By-Id 'VolumesPageReady'
        $navigation = By-Id 'NavigateVolumes'
        $title -and $title.Current.Name -eq 'Volumes' -and $content -and -not $content.Current.IsOffscreen -and
            $navigation -and $navigation.GetCurrentPattern(
                [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
    } 'Volumes selected after Enter'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Enter ran the selected command; destination changed from $before to Volumes with no runtime dispatch."

    $script:phase = 'command palette user guide action'
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor before opening the user guide action'
    $anchor.SetFocus()
    Assert-FocusedId 'SessionStatusButton' 'keyboard focus on the anchor before the user guide action'
    Start-Sleep -Milliseconds 1500
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after programmatic focus.'
    }
    Send-Chord @($control) $keyK
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the palette opened for the user guide action'
    Send-Text 'user guide'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $rows.Count -eq 1 -and $rows[0].Current.Name.StartsWith('Open user guide', [StringComparison]::Ordinal)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the palette filtered to the Open user guide action'
    Send-Chord @() $enter
    $null = Wait-ForUi { -not (By-Id 'CommandPaletteSearch') } 'the palette to close before opening the user guide'
    $null = Wait-ForUi { By-Id 'UserGuideText' } 'the user guide opened by the palette action'
    Assert-Calls 0 $startupTrace
    Send-Chord @() $escape
    $null = Wait-ForUi { -not (By-Id 'UserGuideText') } 'the user guide to close after Escape'
    Assert-FocusedId 'SessionStatusButton' 'focus restored after closing the user guide action'
    Write-Host 'PASS: Open user guide ran from the command palette after the palette closed, and Escape restored focus with no runtime dispatch.'

    $script:phase = 'command palette Escape focus restore'
    $anchor = Wait-ForUi { By-Id 'CommandPaletteButton' } 'the title-bar command palette button on Volumes'
    $anchor.SetFocus()
    Assert-FocusedId 'CommandPaletteButton' 'keyboard focus on the title-bar command palette button before Space'
    Start-Sleep -Milliseconds 1500
    Assert-FocusedId 'CommandPaletteButton' `
        'keyboard focus remains on the title-bar command palette button before Space'
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after programmatic focus.'
    }
    Send-Chord @() $space
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the command palette opened by the title-bar button'
    Assert-FocusedId 'CommandPaletteSearch' 'keyboard focus in the reopened palette'
    Send-Chord @() 0x28
    $null = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $images = @(Get-PaletteResults) |
                Where-Object { $_.Current.Name.StartsWith('Images', [StringComparison]::Ordinal) } |
                Select-Object -First 1
            ($focused -and (Test-PodWinOwnedElement $focused) -and
                $focused.Current.ClassName -eq 'ListViewItem' -and
                $focused.Current.Name.StartsWith('Images', [StringComparison]::Ordinal)) -or
                ($images -and $images.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'Down to move keyboard focus to the Images page result'
    Write-Host 'PASS: Down moved keyboard focus from Containers to the Images result in the palette.'
    Send-Chord @() $escape
    $null = Wait-ForUi { -not (By-Id 'CommandPaletteSearch') } 'the palette to close after Escape'
    Assert-FocusedId 'CommandPaletteButton' 'focus restored to the title-bar command palette button'
    Start-Sleep -Milliseconds 1500
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after focus restoration.'
    }
    $title = Wait-ForUi {
        $element = By-Id 'PageTitle'
        if ($element -and $element.Current.Name -eq 'Volumes') { $element }
    } 'Volumes page after closing the command palette'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Escape closed the palette, restored focus to CommandPaletteButton, and kept Volumes with no runtime dispatch; $startupTrace"
}

function Assert-CommandPalettePseudoLocale {
    Initialize-KeyboardInput
    $control = [uint16] 0x11; $keyK = [uint16] 0x4B
    $null = Resize-CommandPaletteProofWindow 'pseudo-locale palette'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "Containers before $theme pseudo-locale palette"
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "$theme pseudo-locale palette focus anchor"
        $anchor.SetFocus()
        Assert-ForegroundWindow
        Send-Chord @($control) $keyK
        $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "$theme pseudo-locale command palette"
        Assert-CommandPaletteDefaultResultsFit "$theme pseudo-locale first open"
        Assert-CommandPaletteInventoryNotice "$theme pseudo-locale first open"
        $rows = @(Get-PaletteResults)
        $pseudoRows = @($rows | Where-Object { $_.Current.Name -match '^\[.+~\]' })
        if ($pseudoRows.Count -ne $rows.Count) {
            throw "$theme pseudo-locale palette exposed plain result text."
        }
        Save-DetailsScreenshot "command-palette-pseudo-$($theme.ToLowerInvariant())"
        Close-Dialog 'Pseudo-locale command palette' 'SessionStatusButton' `
            -Escape -GoneId 'CommandPaletteSearch'
    }
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: pseudo-locale command palette rows and inventory notice rendered without clipping in Light and Dark; zero dispatch.'
}
