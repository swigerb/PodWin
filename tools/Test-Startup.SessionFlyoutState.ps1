function Test-ElementText($element, [string] $text) {
    if ($null -eq $element) { return $false }
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    return $null -ne $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-OutcomeText([string] $Key) { Get-ExpectedUiText (Get-ResourceValue $Key) }

# WinUI names the severity icon of an InfoBar for people who can't see it, for example "Warning icon".
function Test-OutcomeSeverity($Bar, [string] $Severity) { Test-ElementText $Bar "$Severity icon" }

# A result says what the operation did, then whether the list was read again. The text and the refresh button must be
# on screen together without scrolling.
function Assert-OperationOutcome(
    [string] $Id, [string] $Severity, [string] $Title, [string] $Message, [string] $Label, [switch] $OffersRefresh) {
    $refreshId = "${Id}Refresh"
    $null = Wait-ForUi {
        $bar = By-Id $Id
        (Test-ElementText $bar $Title) -and (Test-ElementText $bar $Message) -and (Test-OutcomeSeverity $bar $Severity)
    } "the $Label result: $Severity, '$Title', '$Message'"
    $scale = Get-NativeScale
    $lineHeight = 14 * [Math]::Max(1, $scale.Text) * $scale.Rasterization
    $null = Wait-ForUi {
        $bar = By-Id $Id
        $view = if ($bar) { (Get-ViewportChain $bar { By-Id $Id } "$Label result").Rect }
        $parts = @(
            @{ Element = Find-DescendantByExactName $bar $Title; Height = $lineHeight }
            @{ Element = Find-DescendantByExactName $bar $Message; Height = $lineHeight }
            if ($OffersRefresh) { @{ Element = By-Id $refreshId; Height = 30 * $scale.Rasterization } })
        @($parts | Where-Object {
            -not (Test-VisibleBounds $_.Element $view) -or
                $_.Element.Current.BoundingRectangle.Height -lt $_.Height
        }).Count -eq 0
    } "the $Label result text and its refresh button on screen together"
    if (-not $OffersRefresh -and (By-Id $refreshId)) { throw "The $Label result still offers to refresh the inventory." }
    Write-Host "PASS: the $Label result shows $Severity, '$Title' and '$Message'; refresh offered=$OffersRefresh."
}

# InfoBar leaves 18 DIP between its action button and its bottom edge. UI Automation reports only the visible part of the
# bar, so a bar that is cut off at the bottom ends closer to its button than that. Use it for a result that fits the page.
function Assert-OutcomeBottomEdgeOnScreen([string] $Id, [string] $Label) {
    $scale = Get-NativeScale
    $null = Wait-ForUi {
        $bar = By-Id $Id
        $refresh = By-Id "${Id}Refresh"
        $bar -and $refresh -and
            $bar.Current.BoundingRectangle.Bottom - $refresh.Current.BoundingRectangle.Bottom -ge 12 * $scale.Rasterization
    } "the bottom edge of the $Label result on screen below its refresh button"
    Write-Host "PASS: the $Label result shows its bottom edge below its refresh button."
}

# The operation worked, but the list could not be read. The result says both, and its button reads the list once.
function Assert-FailedRefreshRecovery(
    [string] $Id, [string] $TitleKey, [string] $Detail, [string] $Label, [string] $Screenshot,
    [string] $FailedTrace, [string] $RecoveredTrace, [int] $FailedReads, [int] $RecoveredReads, [scriptblock] $Confirm,
    [switch] $AtMinimumSize) {
    $title = Get-OutcomeText $TitleKey
    $prefix = if ($Detail) { "$Detail " } else { '' }
    $warningTitle = (Get-OutcomeText 'OutcomeRefreshFailedTitle') -f $title
    $warningMessage = $prefix + (Get-OutcomeText 'OutcomeRefreshNeeded')
    Assert-OperationOutcome $Id 'Warning' $warningTitle $warningMessage "$Label with a failed refresh" -OffersRefresh
    Assert-Calls $FailedReads $FailedTrace
    Save-DetailsScreenshot $Screenshot
    if ($AtMinimumSize) {
        Assert-OperationOutcomeAtMinimumSize $Id 'Warning' $warningTitle $warningMessage "$Label with a failed refresh"
    }
    Invoke-Button "${Id}Refresh"
    if ($Confirm) { & $Confirm }
    Assert-OperationOutcome $Id 'Success' $title ($prefix + (Get-OutcomeText 'OutcomeRefreshed')) "$Label after Refresh inventory"
    Assert-Calls $RecoveredReads $RecoveredTrace
}

# The smallest window leaves the page the least room. The result must still show its text and its refresh button on
# screen together there, and the window must return to its size, because the scenario goes on from it. A scenario
# that already runs at the smallest size has nothing left to shrink, and a maximized window is not resized at all.
function Assert-OperationOutcomeAtMinimumSize(
    [string] $Id, [string] $Severity, [string] $Title, [string] $Message, [string] $Label) {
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
        $null = Wait-InViewport { By-Id $Id } "the $Label result at 900 x 640" -PreserveFocus
        Assert-OperationOutcome $Id $Severity $Title $Message "$Label at 900 x 640" -OffersRefresh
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
