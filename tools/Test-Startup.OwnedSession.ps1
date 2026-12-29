function Restart-CloseWithDialogProcess {
    if ($script:stderr) { $null = $script:stderr.GetAwaiter().GetResult() }
    if ($script:process) { $script:process.Dispose() }
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $path
    $startInfo.WorkingDirectory = Split-Path -Parent $path
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardError = $true
    $startInfo.Arguments = $script:closeWithDialogArguments
    $script:process = Invoke-StartupProcess $startInfo
    if ($script:closeWithDialogWatchdog) {
        $script:closeWithDialogWatchdog.SetTarget($script:process)
    }
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'close-with-dialog native window'
    $null = Wait-ForInitialShellReadiness
}

function Request-CloseWithDialog([string] $ClosePath) {
    switch ($ClosePath) {
        'WmClose' {
            if (-not $process.CloseMainWindow()) {
                throw 'Native smoke could not send WM_CLOSE while a dialog was open.'
            }
        }
        'AltF4' { Send-Chord @([uint16] 0x12) ([uint16] 0x73) }
        'TitleBar' {
            $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        }
        default { throw "Unknown close-with-dialog path '$ClosePath'." }
    }
}

function Get-CloseConsentOwnerTrace {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'native fake trace for pending consent close'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=(?<Reads>\d+);Trace=(?<Trace>.*);Theme=',
        [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) {
        throw "Native smoke did not expose the owned-session trace: $($title.Current.ItemStatus)"
    }
    return [pscustomobject]@{
        Reads = [int] $match.Groups['Reads'].Value
        Trace = $match.Groups['Trace'].Value
    }
}

function Assert-CloseConsentOwnerExists([string] $Trace) {
    foreach ($token in @('storage:create', 'owner:create', 'owner:start')) {
        if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            throw "The pending-consent close fixture has no synthetic owned-session $token call: $Trace"
        }
    }
    foreach ($token in @('owner:terminate', 'owner:release', 'storage:release')) {
        if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -ge 0) {
            throw "The pending-consent close fixture was already mutated by ${token}: $Trace"
        }
    }
}

function Assert-CloseConsentWhileVisible([string] $ClosePath) {
    $consentTitle = 'Terminate PodWin (ID 70)?'
    $consent = Wait-ForUi { Visible-Name $consentTitle } 'ConsentDialog still visible at close time'
    if ($consent.Current.IsOffscreen) {
        throw 'ConsentDialog was not visible immediately before the main-window close request.'
    }
    $ownerSnapshot = Get-CloseConsentOwnerTrace
    Assert-CloseConsentOwnerExists $ownerSnapshot.Trace
    Write-Host "PASS: ConsentDialog is VISIBLE immediately before the $ClosePath close request; owner exists; Trace=$($ownerSnapshot.Trace)"
    Request-CloseWithDialog $ClosePath

    $exitConsent = 'Close PodWin and release its session?'
    $null = Wait-ForUi { Visible-Name $exitConsent } 'exit consent after closing the pending ConsentDialog'
    Assert-Running
    Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace
    if (Visible-Name $consentTitle) {
        throw 'The action consent remained open after the main-window close request.'
    }
    Write-Host "PASS: closing the visible ConsentDialog performed no consent dispatch; owner trace unchanged: $($ownerSnapshot.Trace)"
    Invoke-NamedButton 'Release and close'
}

function Assert-CloseWithDialogJourney {
    $connectDependentDialogs = @('ContainerDetailsDialog', 'ImageDetailsDialog')
    if ($UnknownArchitecture -and $CloseDialog -ne 'All' -and $CloseDialog -in $connectDependentDialogs) {
        throw "CloseDialog '$CloseDialog' requires session connection and is not supported with -UnknownArchitecture."
    }
    $dialogs = if ($CloseDialog -eq 'All' -and $UnknownArchitecture) {
        @('UserGuideDialog', 'CommandPaletteDialog')
    } elseif ($CloseDialog -eq 'All' -and $CloseDialogOwnedSession) {
        @('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog', 'ConsentDialog')
    } elseif ($CloseDialog -eq 'All') {
        @('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog')
    } else { @($CloseDialog) }
    $closePaths = if ($CloseDialogPath -eq 'All') {
        @('WmClose', 'AltF4', 'TitleBar')
    } else { @($CloseDialogPath) }
    $first = $true
    foreach ($dialogKind in $dialogs) {
        foreach ($closePath in $closePaths) {
            for ($run = 1; $run -le $CloseDialogRepeatCount; $run++) {
                if (-not $first) { Restart-CloseWithDialogProcess }
                $first = $false
                if ($CloseDialogOwnedSession) {
                    if ($dialogKind -eq 'ConsentDialog') {
                        Prepare-CloseWithDialogConsentOwner
                    }
                    else {
                        Prepare-CloseWithDialogOwnedSession
                    }
                }
                $script:phase = "$dialogKind $closePath close-with-dialog run $run"
                Open-CloseWithDialog $dialogKind -Fast:$CloseDialogFast -OwnedSession:$CloseDialogOwnedSession
                if ($CloseDialogFast) {
                    Start-Sleep -Milliseconds 10
                }
                elseif ($run -eq 1 -and $closePath -ceq $closePaths[0]) {
                    # The dialog that the close meets. Every way to close meets the same one, so one picture is enough.
                    Save-DetailsScreenshot "close-with-dialog-$($dialogKind.ToLowerInvariant())"
                }
                if ($dialogKind -eq 'ConsentDialog') {
                    Assert-CloseConsentWhileVisible $closePath
                }
                else {
                    Request-CloseWithDialog $closePath
                }
                if ($CloseDialogOwnedSession -and $dialogKind -ne 'ConsentDialog') {
                    $exitConsent = 'Close PodWin and release its session?'
                    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session close-with-dialog exit consent'
                    Assert-Running
                    Invoke-NamedButton 'Cancel'
                    $null = Wait-ForUi { -not (Visible-Name $exitConsent) } 'owned-session close-with-dialog after Cancel'
                    Request-CloseWithDialog $closePath
                    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session close-with-dialog release consent'
                    Invoke-NamedButton 'Release and close'
                }
                $null = $process.WaitForExit($TimeoutSeconds * 1000)
                $hasExited = $process.HasExited
                $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
                $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
                Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
                Write-Host "PASS: $dialogKind closed by $closePath with exit code 0 (run $run/$CloseDialogRepeatCount)."
            }
        }
    }
}

function Assert-AltF4CloseJourney {
    Initialize-KeyboardInput
    $vkMenu = [uint16] 0x12
    $vkF4 = [uint16] 0x73
    $exitConsent = 'Close PodWin and release its session?'

    $script:phase = 'Alt+F4 close without an owned session'
    $initialAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'initial Alt+F4 focus anchor'
    Show-Element $initialAnchor
    Assert-ForegroundWindow
    Open-SessionFlyout
    $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'Alt+F4 session flyout before Escape'
    try { $flyout.SetFocus() } catch { }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi {
        -not (Find-VisibleSessionFlyoutElement 'SessionFlyout')
    } 'Alt+F4 session flyout dismissed by Escape'
    Assert-FocusedId 'SessionStatusButton' 'focus restored inside PodWin after closing the session flyout'
    Assert-ForegroundWindow
    Send-Chord @($vkMenu) $vkF4
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
    Write-Host 'PASS: Alt+F4 closed PodWin with no owned session, exit code zero, and no remaining windows.'

    $script:phase = 'Alt+F4 owned-session relaunch'
    $null = $script:stderr.GetAwaiter().GetResult()
    $script:process.Dispose()
    $script:process = $null
    $script:stderr = $null
    $ownedStart = [System.Diagnostics.ProcessStartInfo]::new()
    $ownedStart.FileName = $path
    $ownedStart.WorkingDirectory = Split-Path -Parent $path
    $ownedStart.UseShellExecute = $false
    $ownedStart.RedirectStandardError = $true
    $ownedStart.Arguments = '--native-smoke-owned-session'
    $script:process = Invoke-StartupProcess $ownedStart
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the owned-session Alt+F4 native window'
    $ownedAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'owned-session Alt+F4 focus anchor'
    Show-Element $ownedAnchor
    Assert-ForegroundWindow
    Assert-Calls 0 $startupTrace

    $script:phase = 'Alt+F4 owned-session create and observe'
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $terminateTrace = "$observeTrace,owner:terminate"
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Alt+F4 create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'Alt+F4 create and connect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'Alt+F4 connected owned session' 'Connected · PodWin session'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 0 $observeTrace

    $script:phase = 'Alt+F4 owned-session terminate'
    Open-SessionFlyout
    Invoke-Button 'TerminateOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'Alt+F4 terminate consent title'
    Invoke-Button 'PrimaryButton'
    Assert-StoppedOwnedSessionFlyout 'Alt+F4 stopped owned session' $true
    Assert-SessionStatusName 'Session stopped (connection stale)'
    Assert-Calls 0 $terminateTrace
    Open-SessionFlyout
    $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'Alt+F4 owned-session flyout before exit'
    Assert-ForegroundWindow

    $script:phase = 'Alt+F4 owned-session cancel'
    Send-Chord @($vkMenu) $vkF4
    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session Alt+F4 exit consent'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Alt+F4 owned-session exit consent (cancel)'
    Assert-StoppedOwnedSessionExitConsent 'Alt+F4 owned-session exit consent (cancel)'
    Assert-Running
    Invoke-NamedButton 'Cancel'
    $null = Wait-ForUi { -not (Visible-Name $exitConsent) } 'owned-session Alt+F4 exit consent after Cancel'
    Assert-Running
    Assert-SessionStatusName 'Session stopped (connection stale)'
    Assert-FocusedId 'SessionStatusButton' 'focus restored inside PodWin after canceling Alt+F4'
    Assert-ForegroundWindow

    $script:phase = 'Alt+F4 owned-session accept'
    Open-SessionFlyout
    Send-Chord @($vkMenu) $vkF4
    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session Alt+F4 exit consent (accept)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Alt+F4 owned-session exit consent (accept)'
    Assert-StoppedOwnedSessionExitConsent 'Alt+F4 owned-session exit consent (accept)'
    Assert-Running
    Invoke-NamedButton 'Release and close'
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
    Write-Host 'PASS: Alt+F4 reached owned-session release consent; Cancel kept PodWin running and Release and close exited cleanly.'
}

function Get-LiveUsageStatsReads {
    $trace = (Get-CloseConsentOwnerTrace).Trace
    @([regex]::Matches($trace, '(?<=^|,)owned:stats(?=,|$)')).Count
}

function Set-LiveUsageToggle([bool] $On) {
    $toggle = Wait-ForUi { By-Id 'ContainerResourceUsageLiveToggle' } 'live usage switch'
    $pattern = $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $wanted = if ($On) { [System.Windows.Automation.ToggleState]::On } else { [System.Windows.Automation.ToggleState]::Off }
    if ($pattern.Current.ToggleState -ne $wanted) { $pattern.Toggle() }
}

function Wait-LiveUsageStatus([string] $Expected, [string] $Description) {
    Wait-ForUi {
        $status = By-Id 'ContainerResourceUsageStatus'
        if ($status -and (Read-ElementText $status) -ceq $Expected) { $status }
    } $Description
}

function Confirm-LiveUsageStart([string] $ConsentTitle, [string] $Description) {
    Set-LiveUsageToggle $true
    $null = Wait-ForUi { Visible-Name $ConsentTitle } "live usage consent title for $Description"
    Invoke-Button 'PrimaryButton'
}

# Nothing may read while the run is paused, stopped or its dialog closed. Waits are bounded and real.
function Assert-NoLiveUsageReads([string] $Description) {
    Start-Sleep -Milliseconds 1000
    $before = (Get-CloseConsentOwnerTrace).Trace
    Start-Sleep -Seconds 5
    if ((Get-CloseConsentOwnerTrace).Trace -cne $before) { throw "Live usage kept reading $Description." }
}

# What the status line said to a screen reader since the mark, in order. The line changes only when the run changes, so a
# reading adds nothing to the list. Every text is required, so a listener that hears nothing cannot pass the check.
function Assert-LiveUsageSaid([string[]] $Texts, [string] $Description, [int] $Since) {
    Wait-LiveRegionQuiet 1500
    $events = @(Get-LiveRegionEvents $Since)
    $heard = (@($events | Where-Object { $_.AutomationId -ceq 'ContainerResourceUsageStatus' } |
        ForEach-Object { $_.Name }) -join ' | ')
    $wanted = $Texts -join ' | '
    if ($heard -cne $wanted) {
        Throw-LiveRegionFailure $Description "ContainerResourceUsageStatus said [$heard] instead of [$wanted]" $events
    }
    Write-Host "PASS: $Description was announced once each, in order, by ContainerResourceUsageStatus."
}

# A person hears the status line before they press the next button. The line is read once it has been still for 400 ms, so a
# text that the next change follows sooner is never read. That is how the line works, and the journey must not outrun it: it
# waits for each text that its next step would replace, and fails if the listener never hears it.
function Wait-LiveUsageHeard([string] $Text, [string] $Description, [int] $Since) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        $heard = @(Get-LiveRegionEvents $Since | Where-Object {
            $_.AutomationId -ceq 'ContainerResourceUsageStatus' -and $_.Name -ceq $Text })
        if ($heard.Count -gt 0) { return }
        Start-Sleep -Milliseconds 100
    }
    Throw-LiveRegionFailure $Description "ContainerResourceUsageStatus never said [$Text]" @(Get-LiveRegionEvents $Since)
}

# The dialog is open on a snapshot. One listener serves the runs and is stopped whatever happens.
function Assert-LiveUsageJourney([string] $BaseTrace) {
    Start-LiveRegionListener
    try {
        return Assert-LiveUsageRuns $BaseTrace
    }
    finally {
        Stop-LiveRegionListener
    }
}

# The fake gives run 1 three busy turns (readings 5 to 7) and run 2 a failed
# second reading; every other reading succeeds and the CPU of smoke-live-web is 10 plus the reading.
function Assert-LiveUsageRuns([string] $BaseTrace) {
    $started = (Get-ResourceValue 'ResourceUsageLiveStarted') -f 2
    $paused = Get-ResourceValue 'ResourceUsageLivePaused'
    $resumed = (Get-ResourceValue 'ResourceUsageLiveResumed') -f 2
    $off = Get-ResourceValue 'ResourceUsageLiveStoppedPerson'
    $failed = Get-ResourceValue 'ResourceUsageLiveStoppedFailed'
    $minimized = Get-ResourceValue 'ResourceUsageLiveStoppedMinimized'
    $consentTitle = (Get-ResourceValue 'ResourceUsageLiveConsentTitle') -f 'PodWin', 70
    $cpuLabel = Get-ResourceValue 'ResourceUsageChartCpuLabel'
    $memoryLabel = Get-ResourceValue 'ResourceUsageChartMemoryLabel'
    $chartText = Get-ResourceValue 'ResourceUsageChartText'

    # Off by default, and declining the confirmation reads nothing.
    $toggle = (Wait-ForUi { By-Id 'ContainerResourceUsageLiveToggle' } 'live usage switch').
        GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off) {
        throw 'Live usage was on before anyone confirmed it.'
    }
    if (By-Id 'ContainerResourceUsageLivePause') { throw 'Pause was offered while live usage was off.' }
    $intervalBox = Wait-ForUi { By-Id 'ContainerResourceUsageInterval' } 'the live usage interval'
    if (-not $intervalBox.Current.IsEnabled) { throw 'The interval was locked while live usage was off.' }
    $toggle.Toggle()
    $null = Wait-ForUi { Visible-Name $consentTitle } 'live usage consent title'
    Assert-FocusedId 'CloseButton' 'Cancel is the default live usage action'
    $null = Wait-ForUi { By-Name ((Get-ResourceValue 'ResourceUsageLiveIntervalOption') -f 2) } 'live usage consent interval'
    Invoke-Button 'CloseButton'
    $declinedToggle = Wait-ForUi { By-Id 'ContainerResourceUsageLiveToggle' } 'resource usage dialog after a declined live confirmation'
    Assert-Calls 0 $BaseTrace
    if ($declinedToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne
        [System.Windows.Automation.ToggleState]::Off) { throw 'Declining the confirmation turned live usage on.' }

    # Run 1: start, values, charts, locked controls, busy turns, pause, resume, stop.
    $run1Mark = Get-LiveRegionMark
    Confirm-LiveUsageStart $consentTitle 'run 1'
    $null = Wait-LiveUsageStatus $started 'live usage start status'
    Wait-LiveUsageHeard $started 'the start of live usage' $run1Mark
    $null = Wait-ForUi { By-Name 'smoke-live-web' } 'live container row'
    # The chart text says the newest, lowest and highest value and the scale. The first four readings have no gap.
    # At 200 percent text the second row of the list can lie below the fold, so the text is looked up, not measured.
    $cpuTexts = @(1..4 | ForEach-Object {
        $chartText -f $cpuLabel, ('{0}%' -f (10 + $_)), '11%', ('{0}%' -f (10 + $_)), '20%', $_ })
    $memoryTexts = @(1..4 | ForEach-Object {
        $chartText -f $memoryLabel, ('{0} MiB' -f (20 + $_)), '21 MiB', ('{0} MiB' -f (20 + $_)), '32 MiB', $_ })
    $null = Wait-ForUi {
        foreach ($text in $cpuTexts) { $element = By-Name $text; if ($element) { return $element } }
    } 'the CPU chart text with the newest, lowest and highest value and the scale'
    $null = Wait-ForUi {
        foreach ($text in $memoryTexts) { $element = By-Name $text; if ($element) { return $element } }
    } 'the memory chart text with the newest, lowest and highest value and the scale'
    $lockedInterval = Wait-ForUi { By-Id 'ContainerResourceUsageInterval' } 'the live usage interval while live usage is on'
    if ($lockedInterval.Current.IsEnabled) { throw 'The interval stayed open while live usage was on.' }
    $lockedRefresh = Wait-ForUi { By-Id 'ContainerResourceUsageRefresh' } 'Refresh while live usage is on'
    if ($lockedRefresh.Current.IsEnabled) { throw 'Refresh stayed on while live usage was on.' }
    Save-DetailsScreenshot 'resource-usage-live-light'

    # Three busy turns are skipped. They are not failures: no warning, no pause, no new status.
    $busy = Wait-ForUi { By-Id 'ContainerResourceUsageLiveBusyNote' } 'the note for a skipped turn'
    if ((Read-ElementText $busy) -cne (Get-ResourceValue 'ResourceUsageLiveBusyNote')) { throw 'The busy note had unexpected text.' }
    if (By-Id 'ContainerResourceUsageLiveOld') { throw 'A skipped turn was shown as a failed reading.' }
    if ((Read-ElementText (By-Id 'ContainerResourceUsageStatus')) -cne $started) { throw 'A skipped turn changed the status line.' }
    $null = Wait-ForUi { -not (By-Id 'ContainerResourceUsageLiveBusyNote') } 'the busy note to go when readings work again'
    if ((Read-ElementText (By-Id 'ContainerResourceUsageStatus')) -cne $started) { throw 'The status line changed after the busy turns.' }

    Invoke-Button 'ContainerResourceUsageLivePause'
    $null = Wait-LiveUsageStatus $paused 'live usage pause status'
    Wait-LiveUsageHeard $paused 'the pause of live usage' $run1Mark
    $null = Wait-ForUi {
        $pause = By-Id 'ContainerResourceUsageLivePause'
        if ($pause -and $pause.Current.Name -ceq (Get-ResourceValue 'ResourceUsageLiveResume')) { $pause }
    } 'Resume offered while paused'
    Assert-NoLiveUsageReads 'while paused'
    # A paused run changes nothing by itself, so the explanations are read here and not between two readings.
    Assert-DetailsByKeyboard 'ContainerResourceUsageDetails' {
        Assert-DetailsText 'ContainerResourceUsageLiveLockNote' (Get-ResourceValue 'ResourceUsageLiveLockNote')
        Assert-DetailsText 'ContainerResourceUsageLiveLimits' ((Get-ResourceValue 'ResourceUsageLiveLimits') -f 10)
    } 'Details of live usage that is on'
    $readsBeforeResume = Get-LiveUsageStatsReads
    Invoke-Button 'ContainerResourceUsageLivePause'
    $null = Wait-LiveUsageStatus $resumed 'live usage resume status'
    # The next step turns live usage off, which would replace this text before the line has been still for 400 ms.
    Wait-LiveUsageHeard $resumed 'the resume of live usage' $run1Mark
    $null = Wait-ForUi { (Get-LiveUsageStatsReads) -gt $readsBeforeResume } 'a reading after Resume'
    if ((Read-ElementText (By-Id 'ContainerResourceUsageStatus')) -cne $resumed) { throw 'A reading changed the status line.' }

    Set-LiveUsageToggle $false
    $null = Wait-LiveUsageStatus $off 'live usage off status'
    $null = Wait-ForUi {
        $refresh = By-Id 'ContainerResourceUsageRefresh'
        $interval = By-Id 'ContainerResourceUsageInterval'
        if ($refresh -and $interval -and $refresh.Current.IsEnabled -and $interval.Current.IsEnabled -and
            -not (By-Id 'ContainerResourceUsageLivePause')) { $refresh }
    } 'Refresh and the interval after live usage is off'
    $null = Wait-ForUi { By-Name 'smoke-live-web' } 'the last values after live usage is off'
    Assert-NoLiveUsageReads 'after it was turned off'
    # The start, the pause, the resume and the stop each reached a screen reader once, and the readings between them
    # reached it with nothing.
    Assert-LiveUsageSaid @($started, $paused, $resumed, $off) 'the start, pause, resume and stop of live usage' $run1Mark

    # Run 2: the second reading fails. A failed reading ends live usage, the last values stay marked old, nothing reads
    # again, and the status line says how to go on. The fake keeps the session confirmed, so run 3 can start.
    $run2Mark = Get-LiveRegionMark
    Confirm-LiveUsageStart $consentTitle 'run 2'
    $null = Wait-LiveUsageStatus $failed 'a failed reading ends live usage and the text says how to go on'
    $null = Wait-ForUi { By-Id 'ContainerResourceUsageLiveOld' } 'the old values label after a failed reading'
    $null = Wait-ForUi { By-Name 'smoke-live-web' } 'the old values after a failed reading'
    $failedToggle = (Wait-ForUi { By-Id 'ContainerResourceUsageLiveToggle' } 'live usage switch after a failed reading').
        GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($failedToggle.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off) {
        throw 'Live usage stayed on after a failed reading.'
    }
    if (By-Id 'ContainerResourceUsageLivePause') { throw 'Pause was offered after a failed reading ended live usage.' }
    Save-DetailsScreenshot 'resource-usage-live-failed'
    Assert-NoLiveUsageReads 'after a failed reading'
    Assert-DetailsByKeyboard 'ContainerResourceUsageDetails' {
        Assert-DetailsText 'ContainerResourceUsageLiveStatusDetails' (Get-ResourceValue 'ResourceUsageLiveStoppedFailedDetails')
        Assert-DetailsText 'ContainerResourceUsageLiveOldDetails' (Get-ResourceValue 'ContainerResourceUsageLiveOldDetails.Text')
        Save-DetailsScreenshot 'resource-usage-live-failed-details'
    } 'Details of live usage that a failed reading ended'
    Assert-WholeRowAtMinimumWindow 'ContainerResourceUsageLiveTable' 'smoke-live-web' `
        'resource-usage-live-failed-minimum' 'the live usage table after a failed reading'
    Assert-FirstRowWithoutScrolling 'ContainerResourceUsageScroll' 'ContainerResourceUsageLiveTable' `
        'resource-usage-live-failed-minimum-first' 'the live usage table after a failed reading'
    # The failure is said once, by the status line. The label that marks the old values and the explanations say nothing.
    Assert-LiveUsageSaid @($started, $failed) 'the start and the failed reading of live usage' $run2Mark

    # Run 3: minimizing the window ends the run, and the status line says why.
    Confirm-LiveUsageStart $consentTitle 'run 3'
    $null = Wait-LiveUsageStatus $started 'live usage start status of run 3'
    $visualState = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    $visualState.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)
    Start-Sleep -Seconds 3
    $visualState.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
    Assert-Running
    $null = Wait-LiveUsageStatus $minimized 'live usage stopped by a minimized window'
    Assert-NoLiveUsageReads 'after the window was minimized'

    # Run 4: closing the dialog ends the run. A new confirmed read shows a snapshot again.
    Confirm-LiveUsageStart $consentTitle 'run 4'
    $null = Wait-LiveUsageStatus $started 'live usage start status of run 4'
    Invoke-Button 'ContainerResourceUsageClose'
    $null = Wait-ForUi { -not (By-Id 'ContainerResourceUsageLiveToggle') } 'the resource usage dialog to close'
    Assert-NoLiveUsageReads 'after the dialog was closed'
    Invoke-Button 'ContainerReadResourceUsage'
    $null = Wait-ForUi { Visible-Name "Read resource usage for 'PodWin' (ID 70)?" } 'resource usage consent after live usage'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerResourceUsageCapture' } 'a snapshot after live usage'
    $null = Wait-ForUi { By-Name 'Not reported' } 'the snapshot rows after live usage'
    if (By-Id 'ContainerResourceUsageLiveTable') { throw 'The live table was still shown after a snapshot.' }
    $null = Wait-LiveUsageStatus (Get-ResourceValue 'ResourceUsageRead') 'the snapshot status after live usage'

    $trace = (Get-CloseConsentOwnerTrace).Trace
    if (-not [regex]::IsMatch($trace, '^' + [regex]::Escape($BaseTrace) + '(,owned:stats)+$')) {
        throw "Live usage added calls other than stats readings: $trace"
    }
    return $trace
}

function Assert-OwnedSessionJourney {
    Initialize-KeyboardInput
    $viewport = $window.Current.BoundingRectangle
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info"
    $ownedConnectTrace = "$observeTrace,gate:Inventory,info,owned:containers,owned:images"
    $rediscoveredTrace = "$ownedConnectTrace,gate:Discover,info"
    $detachedNetworkTrace = "$rediscoveredTrace,owned:networks,owned:network-inspect"
    $ownedReconnectTrace = "$detachedNetworkTrace,gate:Inventory,info,owned:containers,owned:images"
    $networkDeleteTrace = 'gate:NetworkRemove,info,owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect,owned:network-remove,gate:NetworkInspect,info,owned:networks-fail'
    $networkRereadTrace = 'gate:NetworkInspect,info,owned:networks,owned:network-inspect,owned:containers,owned:container-inspect'
    $networkTrace = "$ownedReconnectTrace,gate:NetworkInspect,info,owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect"
    $terminateTrace = "$networkTrace,owner:terminate"

    Open-SessionFlyout
    $create = Wait-ForUi {
        $element = By-Id 'CreateOwnedSessionButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled CreateOwnedSessionButton'
    Set-DialogAppearance 'Light'
    Open-SessionFlyout
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Show-Element $create
    $null = Wait-ForUi { Test-VisibleBounds $create $viewport } 'visible CreateOwnedSessionButton'
    Assert-VisibleBounds $create $viewport 'CreateOwnedSessionButton'

    Assert-SessionFlyoutActions -Present 'CreateOwnedSessionButton', 'DiscoverButton' -Absent 'ReconnectOwnedSessionButton' 'fresh owned-session flyout'
    $declinedMessage = 'Confirmation declined. PodWin did not start, read, or stop anything.'

    $null = Restore-PodWinForegroundForUiCheck 'open Create consent session flyout'
    Open-SessionFlyout
    $null = Restore-PodWinForegroundForUiCheck 'open Create consent dialog'
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Create consent (decline)'
    $null = Wait-ForUi { Visible-Name "Create & connect 'PodWin'?" } 'create and connect consent title'
    $null = Wait-ForUi {
        $text = By-Id 'ConsentExplanation'
        if ($text -and (Read-ElementText $text).IndexOf('1. create', [StringComparison]::Ordinal) -ge 0 -and
            (Read-ElementText $text).IndexOf('2. verify', [StringComparison]::Ordinal) -ge 0 -and
            (Read-ElementText $text).IndexOf('3. read', [StringComparison]::Ordinal) -ge 0) { $text }
    } 'create consent enumerates all authorized steps'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Create consent (decline)'
    Assert-ConsentFocusedId 'CloseButton' 'initial keyboard focus on the Create consent Close button'
    Assert-ConsentTone 'Create consent'
    # The modal hides the flyout, and a fresh owned session has no pre-consent status element.
    # SessionLaunchAwaitingConsent is covered by the flow's unit test without a timing-dependent UIA reference.
    Assert-ConsentLayout 'Create consent' 'PodWin'
    $createMemory = Wait-ForUi { By-Id 'ConsentFieldValue2' } 'create consent memory value'
    $createMemoryText = $createMemory.Current.Name
    if ($createMemoryText -ne '2048 MiB') { throw "Create consent memory value was '$createMemoryText', expected '2048 MiB'." }
    Assert-DialogGeometry 'Create consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    # Consent dialogs hide the flyout, so the status element must be resolved again after reopening it.
    $declined = Read-OwnedStatus $declinedMessage 'create declined status'
    Assert-StatusText $declined $viewport 'create declined status'
    Assert-Calls 0 $startupTrace

    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Create consent (confirm)'
    $null = Wait-ForUi { Visible-Name "Create & connect 'PodWin'?" } 'create and connect consent title (confirm)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Create consent (confirm)'
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · PodWin session'
    Open-SessionFlyout
    Assert-RunningOwnedSessionFlyout 'created, verified, and connected session' 'Connected · PodWin session'
    if ($EmptyPicker) {
        Assert-EmptyPickerKeepsOnlyThePodWinSession 'Connected owned session with no external sessions' -CaptureDarkTheme
        Assert-Calls 0 $ownedConnectTrace
        Invoke-Button 'TerminateOwnedSessionButton'
        $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'empty-picker owned termination title'
        Invoke-Button 'PrimaryButton'
        Assert-StoppedOwnedSessionFlyout 'empty-picker owned session stopped' $true
        Assert-Calls 0 "$ownedConnectTrace,owner:terminate"
        Write-Host 'PASS: connected owned session remained connected while its picker showed only the PodWin session, disabled.'
        return
    }
    Assert-SessionPickerShowsThePodWinSession
    Assert-FooterSnapshotText 'Owned'
    Close-SessionFlyout
    (Wait-ForUi { By-Id 'NavigateEnvironment' } 'Environment navigation while owned session is connected').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $connectedDiscover = Wait-InViewport { By-Id 'EnvironmentDiscoverButton' } 'connected Environment Retry discovery action'
    if ($connectedDiscover.Current.Name -cne 'Retry discovery' -or $connectedDiscover.Current.IsEnabled) {
        throw "Connected Environment Retry discovery action was '$($connectedDiscover.Current.Name)', enabled=$($connectedDiscover.Current.IsEnabled)."
    }
    if ($connectedDiscover.Current.HelpText -cne 'Disconnect before re-running discovery') {
        throw "Connected Environment Retry discovery HelpText was '$($connectedDiscover.Current.HelpText)'."
    }
    $connectedCaption = Wait-InViewport {
        By-Id 'EnvironmentDiscoverConnectedCaption'
    } 'connected Environment Retry explanation'
    if ((Read-ElementText $connectedCaption) -cne 'Disconnect before re-running discovery.') {
        throw "Connected Environment Retry explanation was '$(Read-ElementText $connectedCaption)'."
    }
    $null = Wait-InViewport { By-Name 'External WSLc sessions' } 'connected external sessions card title'
    $null = Wait-InViewport { By-Name 'UI smoke' } 'connected external session row'
    $externalSessions = Wait-ForUi { By-Id 'EnvironmentSessionsList' } 'external sessions list'
    $ownerName = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'PodWin')
    if ($externalSessions.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants, $ownerName)) {
        throw 'Environment listed the managed PodWin session in external sessions.'
    }
    if (Visible-Name 'No existing sessions were discovered.') {
        throw 'Connected Environment still says that no sessions exist.'
    }
    $connectedDiscoverBounds = $connectedDiscover.Current.BoundingRectangle
    Initialize-KeyboardInput
    Assert-ForegroundWindow
    $discoverCenterX = [int]($connectedDiscoverBounds.Left + $connectedDiscoverBounds.Width / 2)
    $discoverCenterY = [int]($connectedDiscoverBounds.Top + $connectedDiscoverBounds.Height / 2)
    Set-PointerPosition $discoverCenterX $discoverCenterY
    $discoverTooltip = Wait-ForUiOptional {
        Find-PodWinToolTip 'Disconnect before re-running discovery'
    } 5000
    if (-not $discoverTooltip) {
        $reset = Get-WindowPointerResetPoint $process.MainWindowHandle $window.Current.BoundingRectangle
        Set-PointerPosition $reset.X $reset.Y
        $null = Wait-ForUi { -not (Find-PodWinToolTip 'Disconnect before re-running discovery') } 'disabled Environment tooltip dismissed before retry'
        Set-PointerPosition $discoverCenterX $discoverCenterY
        $discoverTooltip = Wait-ForUiOptional {
            Find-PodWinToolTip 'Disconnect before re-running discovery'
        } 5000
    }
    if (-not $discoverTooltip) {
        throw 'The disabled Environment Retry discovery tooltip was not reachable.'
    }
    Write-Host 'PASS: connected Environment Retry discovery is present, disabled, and exposes its tooltip.'
    $tooltipReset = Get-WindowPointerResetPoint $process.MainWindowHandle $window.Current.BoundingRectangle
    Set-PointerPosition $tooltipReset.X $tooltipReset.Y
    $null = Wait-ForUi { -not (Find-PodWinToolTip 'Disconnect before re-running discovery') } 'disabled Environment tooltip dismissed'
    Assert-Calls 0 $ownedConnectTrace
    Assert-SessionFlyoutCapability `
        'Connected · PodWin session' `
        (Get-ResourceValue 'SessionCapabilityOwned') `
        '' `
        'owned connection from OwnedSession'
    Close-SessionFlyout
    Assert-SessionFlyoutCapabilityInLight `
        'Connected · PodWin session' `
        (Get-ResourceValue 'SessionCapabilityOwned') `
        '' `
        'owned connection from OwnedSession' `
        'session-flyout-capability-owned-light' `
        'NavigateEnvironment'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    $disconnectedDiscover = Wait-ForUi {
        $element = By-Id 'EnvironmentDiscoverButton'
        if ($element -and -not $element.Current.IsOffscreen) { $element }
    } 'disconnected Environment Retry discovery action without changing scroll'
    if ($disconnectedDiscover.Current.Name -cne 'Retry discovery' -or -not $disconnectedDiscover.Current.IsEnabled) {
        throw "Disconnected Environment Retry discovery action was '$($disconnectedDiscover.Current.Name)', enabled=$($disconnectedDiscover.Current.IsEnabled)."
    }
    $disconnectedDiscoverBounds = $disconnectedDiscover.Current.BoundingRectangle
    if ([Math]::Abs($connectedDiscoverBounds.X - $disconnectedDiscoverBounds.X) -gt 0.1 -or
        [Math]::Abs($connectedDiscoverBounds.Y - $disconnectedDiscoverBounds.Y) -gt 0.1 -or
        [Math]::Abs($connectedDiscoverBounds.Width - $disconnectedDiscoverBounds.Width) -gt 0.1 -or
        [Math]::Abs($connectedDiscoverBounds.Height - $disconnectedDiscoverBounds.Height) -gt 0.1) {
        throw "Environment Retry discovery moved after disconnect: connected=$connectedDiscoverBounds disconnected=$disconnectedDiscoverBounds."
    }
    foreach ($staleConnectedText in 'Connected to PodWin', '8 containers', '0 images') {
        $staleConnected = $window.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $staleConnectedText))
        if ($staleConnected) {
            throw "Disconnected Environment exposed stale hidden layout text '$staleConnectedText' to UIA."
        }
    }
    Write-Host 'PASS: Environment Retry discovery kept its bounds after disconnect and stale connected metrics stayed out of UIA.'
    Assert-Calls 0 $ownedConnectTrace

    Invoke-Button 'EnvironmentDiscoverButton'
    Assert-Calls 0 $rediscoveredTrace
    $null = Wait-ForUi {
        $element = By-Id 'EnvironmentDiscoverButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Environment Retry discovery completed'
    $externalSessions = Wait-ForUi { By-Id 'EnvironmentSessionsList' } 're-discovered external sessions list'
    if ($externalSessions.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants, $ownerName)) {
        throw 'Environment listed the managed PodWin session after disconnected re-discovery.'
    }

    if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq
        [System.Runtime.InteropServices.Architecture]::X64) {
    $script:phase = 'owned network read'
    $showNetworks = {
        param([string] $Theme)
        Set-DialogAppearance $Theme
        $script:phase = "owned network read ($Theme)"
        $item = Wait-ForUi { By-Id 'NavigateNetworks' } 'the Networks navigation item'
        $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { By-Id 'NetworksPageReady' } 'networks page'
        $null = Wait-ForUi { By-Id 'NetworksRead' } 'the owned Networks Read button'
        $null = Wait-ForUi { By-Id 'NetworksEmptyStateRead' } 'the owned Networks empty-state Read button'
        foreach ($filterId in 'NetworksSearch', 'NetworksSort') {
            $filter = Wait-ForUi { By-Id $filterId } "$filterId before a successful network read"
            if ($filter.Current.IsEnabled) { throw "$filterId is enabled before a successful network read." }
        }
        Assert-Calls 0 $rediscoveredTrace
    }
    # Light declines and Dark confirms, so each appearance's dialog is measured without changing the dispatch sequence.
    & $showNetworks 'Light'
    Invoke-Button 'NetworksEmptyStateRead'
    $null = Wait-ForUi { Visible-Name 'Read PodWin session networks?' } 'network read consent title'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Network read consent (Light)'
    Assert-ConsentLayout 'Network read consent' 'PodWin'
    Assert-DialogGeometry 'Network read consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { By-Name 'Network read canceled. No current network inventory is available.' } 'network read canceled status'
    Assert-Calls 0 $rediscoveredTrace
    & $showNetworks 'Dark'
    Invoke-NamedButton 'Read networks of the PodWin session'
    $null = Wait-ForUi { Visible-Name 'Read PodWin session networks?' } 'network read consent title (confirm)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Network read consent (Dark)'
    Assert-ConsentLayout 'Network read consent' 'PodWin'
    Assert-DialogGeometry 'Network read consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-AtMinimumWindowSize {
        Invoke-Button 'PrimaryButton'
        $null = Wait-ForUi { By-Id 'NetworkInventory' } 'the first list of Networks at 900 x 640'
        Assert-NetworksFirstOpenPlace
    } 'first open of Networks'
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name -match '^Snapshot · 2 of 2 networks · ') { $status }
    } 'the singular network snapshot caption with time'
    $networkRead = Wait-ForUi {
        $button = By-Id 'NetworksRead'
        if ($button -and $button.Current.Name -ceq 'Refresh networks of the PodWin session') { $button }
    } 'the populated Networks Refresh button'
    $networkFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'NetworksSearch.AutomationProperties.Name')
    $networkFilter = Wait-ForUi { Get-FilterEdit 'NetworksSearch' $networkFilterName } `
        'the Networks filter edit for Clear filters'
    $networkFilter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue(
        'no-network-matches-this')
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name -match '^Snapshot · 0 of 2 networks · ') { $status }
    } 'the network snapshot caption after filtering out the only row'
    $null = Wait-ForUi { By-Id 'NetworksClearFilters' } 'the Networks Clear filters action'
    Invoke-Button 'NetworksClearFilters'
    $null = Wait-ForUi { By-Id 'NetworkInventory' } 'network rows after Clear filters'
    Assert-FocusWithin 'NetworksSearch' 'focus returned to the Networks filter after Clear filters'
    Assert-Calls 0 $detachedNetworkTrace
    # NetworksList has no AutomationId, so the results viewport is the List-type ancestor of each result.
    $networkViewport = {
        param($Element)
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $ancestor = if ($Element) { $walker.GetParent($Element) }
        while ($ancestor -and $ancestor.Current.ControlType -ne [System.Windows.Automation.ControlType]::List) {
            $ancestor = $walker.GetParent($ancestor)
        }
        $ancestor
    }
    $firstNetworkList = Wait-ForUi { By-Id 'NetworkInventory' } 'the owned network list'
    if (Test-StackedRowsExpected 'NetworksColumnName' $firstNetworkList) {
        $smokeNetworkRow = Wait-ForUi { Find-RowByText $firstNetworkList 'podwin-smoke' } 'the stacked owned network row'
        Set-StackedRowExpanded $smokeNetworkRow 'NetworkMore_' $true 'Owned network'
    }
    $networkResults = foreach ($resultName in 'podwin-smoke', 'bridge / local') {
        $text = $resultName
        $result = Wait-ForUi {
            $element = By-Name $text
            $list = & $networkViewport $element
            if ($element -and $list -and (Test-VisibleBounds $list $window.Current.BoundingRectangle) -and
                (Test-VisibleBounds $element $window.Current.BoundingRectangle) -and
                (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
        } "on-screen network result '$text' inside the Networks results list"
        $list = & $networkViewport $result
        Assert-VisibleBounds $result $window.Current.BoundingRectangle "network result '$text'"
        Assert-VisibleBounds $result $list.Current.BoundingRectangle "network result '$text' in results list"
        $result
    }
    Assert-Calls 0 $detachedNetworkTrace
    $networkList = & $networkViewport $networkResults[0]
    $networkSearch = Wait-ForUi { By-Id 'NetworksSearch' } 'enabled Networks search after the read'
    $networkSort = Wait-ForUi { By-Id 'NetworksSort' } 'enabled Networks sort after the read'
    if (-not $networkSearch.Current.IsEnabled -or -not $networkSort.Current.IsEnabled) {
        throw 'Networks filter or sort stayed disabled after the successful read.'
    }
    Set-UiValue 'NetworksSearch' 'podwin-smoke' 'owned network search filter'
    $null = Wait-ForUi {
        $element = By-Name 'podwin-smoke'
        $list = & $networkViewport $element
        if ($element -and $list -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'filtered owned network row inside the results list'
    Assert-Calls 0 $detachedNetworkTrace
    Set-UiValue 'NetworksSearch' '' 'cleared owned network search filter'
    $null = Wait-ForUi {
        $element = By-Name 'podwin-smoke'
        $list = & $networkViewport $element
        if ($element -and $list -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'restored owned network row inside the results list after clearing the filter'
    $ownedNetworkAppearance = Get-Variable dialogAppearance -Scope Script -ErrorAction SilentlyContinue
    $ownedNetworkOriginalAppearance = if ($ownedNetworkAppearance -and $ownedNetworkAppearance.Value) {
        $ownedNetworkAppearance.Value
    } else {
        'Light'
    }
    try {
        Assert-NetworkColumnAlignment $networkList
        Save-DetailsScreenshot 'networks-inventory-dark'
        $ownedNetworkOriginalBounds = $window.Current.BoundingRectangle
        Set-MinimumWindow
        $networkList = & $networkViewport (Wait-ForUi {
            By-Name 'podwin-smoke'
        } 'Dark owned network row at 900 x 640')
        Assert-NetworkColumnAlignment $networkList
        Save-DetailsScreenshot 'networks-inventory-minimum-dark'
        $ownedNetworkTransform = $window.GetCurrentPattern(
            [System.Windows.Automation.TransformPattern]::Pattern)
        $ownedNetworkTransform.Resize(
            $ownedNetworkOriginalBounds.Width, $ownedNetworkOriginalBounds.Height)
        $null = Wait-ForUi {
            $bounds = $window.Current.BoundingRectangle
            if ([Math]::Abs($bounds.Width - $ownedNetworkOriginalBounds.Width) -le 2 -and
                [Math]::Abs($bounds.Height - $ownedNetworkOriginalBounds.Height) -le 2) {
                $bounds
            }
        } 'owned network window restored from 900 x 640'
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cNetworksDarkMinimumLayoutFailed; Error=$($_.Exception.Message)")
        throw
    }
    Set-DialogAppearance $ownedNetworkOriginalAppearance
    (Wait-ForUi { By-Id 'NavigateNetworks' } 'Networks navigation after Dark evidence').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $networkList = & $networkViewport (Wait-ForUi {
        By-Name 'podwin-smoke'
    } 'Light owned network row after restoring appearance')
    Assert-NetworkColumnAlignment $networkList
    Assert-RowAccessibleName $networkList 'podwin-smoke' 'podwin-smoke, bridge / local' 'NetworkListItem' 'owned network row'
    Write-Host "PASS: detached owned network read declined without dispatch, then confirmed and shown; $detachedNetworkTrace"

    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to PodWin?' } 'owned reconnect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 0 $ownedReconnectTrace
    Assert-SessionStatusName 'Connected · PodWin session'
    Invoke-NamedButton 'Refresh networks of the PodWin session'
    $null = Wait-ForUi { Visible-Name 'Read PodWin session networks?' } 'connected network re-read consent title'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Connected network re-read consent'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name -match '^Snapshot · 2 of 2 networks · ') { $status }
    } 'connected network re-read snapshot caption'
    Assert-Calls 0 $networkTrace

    foreach ($endpointTheme in 'Light', 'Dark') {
        Set-DialogAppearance $endpointTheme
        (Wait-ForUi { By-Id 'NavigateContainers' } "Containers navigation before $endpointTheme endpoint inventory binding").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { By-Id 'ContainersPageReady' } "Containers page before $endpointTheme endpoints"
        # One listener for this visit: it checks that reopening Networks is silent, and Assert-OwnedNetworkEndpoints then
        # proves that the same listener hears by the Copy ID it announces. It is stopped here whatever happens.
        Start-LiveRegionListener
        try {
            (Wait-ForUi { By-Id 'NavigateNetworks' } "Networks navigation for $endpointTheme endpoints").
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $revisitedRow = Wait-ForUi {
                $element = By-Name 'podwin-smoke'
                $list = & $networkViewport $element
                if ($element -and $list -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
            } "$endpointTheme connected owned network row"
            $revisitedList = & $networkViewport $revisitedRow
            Assert-NetworksReopenedSilently $endpointTheme
            Assert-OwnedNetworkEndpoints $revisitedList $endpointTheme $networkTrace
        }
        finally {
            Stop-LiveRegionListener
        }
    }

    $script:phase = 'endpoint-bearing network delete disabled'
    $networkActions = Wait-ForUi { By-Id 'NetworkActions_0123456789ab' } `
        'enabled endpoint-bearing owned network Actions button'
    $networkActions.GetCurrentPattern(
        [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deleteId = $networkActions.Current.AutomationId.Replace(
        'NetworkActions_', 'NetworkDelete_')
    $deleteAction = Wait-ForUi { By-Id $deleteId } 'owned network Delete action'
    if ($deleteAction.Current.IsEnabled -or [string]::IsNullOrWhiteSpace($deleteAction.Current.HelpText)) {
        throw 'Network Delete was not disabled with a reason for the endpoint-bearing synthetic network.'
    }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id $deleteId) } 'endpoint-bearing network action menu closed'
    Assert-Calls 0 $networkTrace
    Write-Host "PASS: endpoint-bearing owned network read used the mutation inventory path and kept Delete disabled with zero mutations; $networkTrace"

    $script:phase = 'endpoint-free network delete confirmation'
    $networkActions = Wait-ForUi { By-Id 'NetworkActions_cccccccccccc' } `
        'enabled endpoint-free owned network Actions button'
    $networkActions.GetCurrentPattern(
        [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deleteAction = Wait-ForUi { By-Id 'NetworkDelete_cccccccccccc' } `
        'endpoint-free owned network Delete action'
    if (-not $deleteAction.Current.IsEnabled) {
        throw 'Network Delete was disabled for the endpoint-free connected synthetic network.'
    }
    Invoke-Button 'NetworkDelete_cccccccccccc' -Popup
    $null = Wait-ForUi {
        Visible-Name 'Delete network podwin-empty?'
    } 'specific endpoint-free synthetic network Delete confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default endpoint-free network Delete action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'podwin-empty' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'cccccccccccc' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'bridge' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'PodWin') {
        throw 'The network Delete confirmation did not name the exact target, ID, driver, and session.'
    }
    Save-DetailsScreenshot 'network-delete-confirm-dark'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi {
        -not (Visible-Name 'Delete network podwin-empty?')
    } 'endpoint-free network Delete confirmation to close after Cancel'
    Assert-Calls 0 $networkTrace
    Write-Host "PASS: endpoint-free owned network Delete confirmation named podwin-empty, cccccccccccc, bridge, and PodWin; Cancel was default and recorded zero mutations; $networkTrace"

    $script:phase = 'endpoint-free network delete with a failed refresh'
    $networkActions = Wait-ForUi { By-Id 'NetworkActions_cccccccccccc' } `
        'the endpoint-free network Actions button before the confirmed Delete'
    $networkActions.GetCurrentPattern(
        [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Invoke-Button 'NetworkDelete_cccccccccccc' -Popup
    $null = Wait-ForUi { Visible-Name 'Delete network podwin-empty?' } 'the confirmed network Delete dialog'
    Invoke-Button 'PrimaryButton'
    $failedRefreshTrace = "$networkTrace,$networkDeleteTrace"
    $networkTrace = "$failedRefreshTrace,$networkRereadTrace"
    # The list closes with the focused row, and the search box above would scroll the result away.
    Assert-FocusedId 'NetworksOutcomeRefresh' 'keyboard focus on Refresh inventory after the network list closed'
    Assert-FailedRefreshRecovery 'NetworksOutcome' 'NetworksDeleteSucceeded' '' 'network Delete' `
        'network-delete-refresh-failed' $failedRefreshTrace $networkTrace 0 0 {
            # A network read always asks first, from the result as well as from the toolbar.
            $null = Wait-ForUi { Visible-Name (Get-OutcomeText 'NetworksConfirmTitle') } 'the network read consent from the result'
            Invoke-Button 'PrimaryButton'
        } -Framing (New-OutcomeFramingWithoutButtons)
    if (By-Name 'podwin-empty') { throw 'The deleted network is still listed after the refresh.' }

    $script:phase = 'network filter while the result is open'
    # The result is still open and reports that read. A filter is no read, so the status line says what it changed.
    Start-LiveRegionListener
    try {
        Assert-FilterCountAnnouncedOnce 'NetworksSearch' 'no-such-network' 'NetworksStatus' `
            'the Networks count that a filter changed while the result is open'
    }
    finally {
        Stop-LiveRegionListener
    }

    Assert-NetworkCreateJourney $networkTrace
    $networkTrace = $script:networkCreateFinalTrace
    Assert-NetworkAttachJourney $networkTrace
    $networkTrace = $script:networkAttachFinalTrace

    $script:phase = 'owned resource usage snapshot'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation for resource usage').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $resourceUsage = Wait-ForUi {
        $element = By-Id 'ContainerReadResourceUsage'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled resource usage action'
    Assert-Calls 0 $networkTrace
    Invoke-Button 'ContainerReadResourceUsage'
    $null = Wait-ForUi { Visible-Name "Read resource usage for 'PodWin' (ID 70)?" } 'resource usage consent title'
    Assert-FocusedId 'CloseButton' 'Cancel is the default resource usage action'
    Assert-ConsentLayout 'Resource usage consent' 'PodWin'
    Invoke-Button 'CloseButton'
    Assert-Calls 0 $networkTrace
    Invoke-Button 'ContainerReadResourceUsage'
    Invoke-Button 'PrimaryButton'
    $capture = Wait-ForUi { By-Id 'ContainerResourceUsageCapture' } 'completed resource usage capture time'
    $captureText = Read-ElementText $capture
    $capturedAt = [DateTime]::MinValue
    if ($captureText -notmatch '^Captured ' -or
        -not [DateTime]::TryParse($captureText.Substring('Captured '.Length),
            [Globalization.CultureInfo]::CurrentCulture,
            [Globalization.DateTimeStyles]::AllowWhiteSpaces,
            [ref]$capturedAt) -or
        [Math]::Abs(((Get-Date) - $capturedAt).TotalMinutes) -gt 5) {
        throw "The completed resource usage capture text did not show the current local time: '$captureText'."
    }
    $null = Wait-ForUi { Visible-Name 'Resource usage' } 'resource usage dialog title'
    $null = Wait-ForUi { By-Name 'Not reported' } 'not reported resource metric'
    $null = Wait-ForUi { By-Name '0.00%' } 'reported zero CPU metric'
    $null = Wait-ForUi { By-Name '0 B / 1 GiB' } 'reported zero memory metric'
    Save-DetailsScreenshot 'resource-usage-light'
    $statsTrace = "$networkTrace,owned:stats"
    Assert-Calls 0 $statsTrace
    Invoke-Button 'ContainerResourceUsageRefresh'
    $null = Wait-ForUi { Visible-Name "Read resource usage for 'PodWin' (ID 70)?" } 'resource usage refresh consent title'
    Assert-FocusedId 'CloseButton' 'Cancel is the default resource usage refresh action'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerResourceUsageCapture' } 'refreshed resource usage capture time'
    $statsTrace = "$statsTrace,owned:stats"
    Assert-Calls 0 $statsTrace
    $statsTrace = Assert-LiveUsageJourney $statsTrace
    Assert-Calls 0 $statsTrace
    Invoke-Button 'ContainerResourceUsageClose'
    $networkTrace = $statsTrace
    $terminateTrace = "$networkTrace,owner:terminate"
    Write-Host "PASS: resource usage opened without a sample; Cancel dispatched zero; each confirmed read dispatched exactly once; live usage was off until confirmed, paused, resumed and stopped, skipped busy turns, ended at a failed reading with the text that says how to go on, stopped for a minimized window and a closed dialog, and read nothing when it was off; the status line announced the start, pause, resume, stop and failure once each and nothing for a reading; $statsTrace"

    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    Assert-Calls 0 $networkTrace
    }
    else {
        Write-Host 'SKIP: owned network read and Delete dialog are x64-only on this host.'
        $networkTrace = $rediscoveredTrace
        $terminateTrace = "$rediscoveredTrace,owner:terminate"
    }
    $script:phase = 'owned-session terminate'
    $terminatePriorAppearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    }
    else {
        $status = (Wait-ForUi { By-Id 'PageTitle' } 'terminate consent current appearance').Current.ItemStatus
        $appearance = [regex]::Match($status, ';Theme=([^;]+);')
        if (-not $appearance.Success) {
            throw "Terminate consent current appearance could not be read from PageTitle ItemStatus '$status'."
        }
        $appearance.Groups[1].Value
    }
    try {
        Set-DialogAppearance 'Dark'
        $darkStatus = (Wait-ForUi { By-Id 'PageTitle' } 'terminate consent Dark appearance').Current.ItemStatus
        if ($darkStatus -notmatch ';Theme=Dark;' -or $script:dialogAppearance -cne 'Dark') {
            throw "Terminate consent did not apply the Dark appearance; PageTitle ItemStatus='$darkStatus'."
        }

        Open-SessionFlyout
        Invoke-Button 'TerminateOwnedSessionButton'
        $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'terminate consent title'
        $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Terminate consent (decline)'
        Assert-ConsentTone 'Terminate consent' -Caution
        Assert-ConsentLayout 'Terminate consent' 'PodWin'
        Assert-DialogGeometry 'Terminate consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Invoke-Button 'CloseButton'
        Assert-Calls 0 $networkTrace
    }
    finally {
        if ($terminatePriorAppearance -cne 'Dark') {
            Set-DialogAppearance $terminatePriorAppearance
        }
    }
    Open-SessionFlyout
    Invoke-Button 'TerminateOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'terminate consent title (confirm)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Terminate consent (confirm)'
    Invoke-Button 'PrimaryButton'
    Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session'
    Assert-Calls 0 $terminateTrace
    Write-Host "PASS: owned-session create/observe/terminate consent journeys with exact dispatch; $terminateTrace"
}
