function Assert-LateTermination {
    $viewport = $window.Current.BoundingRectangle
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $terminateTrace = "$observeTrace,owner:terminate"
    $noticeTitle = Get-ResourceValue 'OwnedSessionStateNotice'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $observeTitle = (Get-ResourceValue 'OwnedSessionObserveTitle') -f 'PodWin', 70
    $terminateTitle = (Get-ResourceValue 'SessionLaunchTerminateTitle') -f 'PodWin', 70
    $createConfirm = Get-ResourceValue 'SessionLaunchCreateConnectConfirm'
    $observeConfirm = Get-ResourceValue 'OwnedSessionObserveConfirm'
    $terminateConfirm = Get-ResourceValue 'SessionLaunchTerminateConfirm'
    $unknownText = Get-ResourceValue 'SessionLaunchOutcomeUnknown'
    $recoveryText = Get-ResourceValue 'SessionLaunchOutcomeUnknownRecovery'
    $runningText = Get-ResourceValue 'OwnedSessionStateRunning'
    $stoppedText = Get-ResourceValue 'OwnedSessionStateStopped'
    $observedLateTerminationText = $stoppedText
    $stoppedGuidance = Get-ResourceValue 'OwnedSessionStoppedGuidance'
    $unknownStatus = (Get-ResourceValue 'SessionStatusConnectedUnknown') -f 'PodWin session'
    $stoppedStatus = Get-ResourceValue 'SessionStatusStoppedStale'
    $stoppedBadge = Get-ResourceValue 'SessionStatusStoppedStale'
    $stoppedBadgeName = (Get-ResourceValue 'SessionCapabilityBadgeName') -f $stoppedBadge, (Get-ResourceValue 'SessionCapabilityOwned')

    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Late-termination create'
    $null = Wait-ForUi { Visible-Name $createTitle } 'late-termination create consent title'
    Invoke-NamedButton $createConfirm
    Assert-RunningOwnedSessionFlyout 'late-termination connected session' 'Connected · PodWin session'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 0 $observeTrace

    Open-SessionFlyout
    Invoke-Button 'TerminateOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name $terminateTitle } 'late-termination terminate consent title'
    $unknownPhaseDeadline = [DateTime]::UtcNow.AddSeconds(20)
    Invoke-NamedButton $terminateConfirm

    try {
        $null = Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown-outcome notice' {
            Wait-ForUi { Test-ShellNotice $noticeTitle $unknownText } `
                'late-termination unknown-outcome notice after the confirmation wait'
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown session status' {
            Assert-SessionStatusName $unknownStatus
        }
        $unknown = Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown owned-session status' {
            Read-OwnedStatus $unknownText 'late-termination unknown-outcome status'
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown owned-session status bounds' {
            Assert-StatusText $unknown $viewport 'late-termination unknown-outcome status'
        }
        $recovery = Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'Check-state recovery hint' {
            Wait-ForUi { Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText' } `
                'late-termination Check-state recovery hint'
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'Check-state recovery text' {
            if ($recovery.Current.Name -cne $recoveryText) {
                throw 'The late-termination recovery hint did not match its resource text.'
            }
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'Check-state recovery hint bounds' {
            Assert-StatusText $recovery $viewport 'late-termination Check-state recovery hint'
        }
    }
    catch {
        $noticePresent = [bool](Test-ShellNotice $noticeTitle $unknownText)
        $statusElement = Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText'
        $statusPresent = $statusElement -and $statusElement.Current.Name -ceq $unknownText
        $recoveryPresent = [bool](Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')
        [Console]::Error.WriteLine(
            "LateTerminationUnknownFailed; Notice=$noticePresent; Status=$statusPresent; Recovery=$recoveryPresent")
        throw
    }

    try {
        $lateStopped = Wait-ForUi {
            $status = Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText'
            $notice = By-Id 'Notice'
            $noticeOpen = [bool]($notice -and -not $notice.Current.IsOffscreen)
            $noticeClosed = -not $noticeOpen
            if ($status -and $status.Current.Name -ceq $stoppedGuidance -and
                $noticeClosed -and
                -not (Test-ShellNotice $noticeTitle $unknownText) -and
                -not (Test-ShellNotice $noticeTitle $stoppedText) -and
                -not (Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')) {
                $status
            }
        } 'late-termination closed warning, Stopped state, and cleared recovery hint'
        $badge = Wait-ForUi {
            $element = Find-VisibleSessionFlyoutElement 'SessionFlyoutStatusBadge'
            if ($element -and $element.Current.Name -ceq $stoppedBadgeName) { $element }
        } 'late-termination connected-stale Stopped flyout badge'
        Assert-StatusText $lateStopped $viewport 'late-termination Stopped status'
        Assert-SessionStatusName $stoppedStatus
        Assert-StatusText $badge $viewport 'late-termination connected-stale Stopped badge'
        if (By-Id 'TerminateOwnedSessionButton') {
            throw 'Terminate remained in the flyout after the late stop.'
        }
    }
    catch {
        $notice = By-Id 'Notice'
        $noticeOpen = [bool]($notice -and -not $notice.Current.IsOffscreen)
        $noticeSeverity = if (Test-ShellNotice $noticeTitle $unknownText) { 'Warning' }
            elseif (Test-ShellNotice $noticeTitle $stoppedText) { 'Informational' }
            else { 'None' }
        $statusElement = Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText'
        $statusStopped = $statusElement -and $statusElement.Current.Name -ceq $stoppedGuidance
        $terminateVisible = [bool](Find-VisibleSessionFlyoutElement 'TerminateOwnedSessionButton')
        $recoveryPresent = [bool](Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')
        [Console]::Error.WriteLine(
            "LateTerminationStoppedFailed; NoticeOpen=$noticeOpen; NoticeSeverity=$noticeSeverity; Status=$statusStopped; TerminateVisible=$terminateVisible; Recovery=$recoveryPresent")
        throw
    }

    Close-SessionFlyout
    $longStaleName = 'smoke-web-0000-with-a-deliberately-long-name-for-stale-inspector-wrapping'
    Select-Navigation 'NavigateContainers' 'Containers after late owned-session termination'
    $staleWarning = Wait-ForUi {
        $warning = By-Id 'ContainersStaleSnapshotWarning'
        if ($warning -and -not $warning.Current.IsOffscreen -and
            $warning.Current.Name.StartsWith(
                'Session stopped — showing last-known snapshot from ',
                [StringComparison]::Ordinal) -and
            $warning.Current.Name.EndsWith(
                'Container states may no longer be active.',
                [StringComparison]::Ordinal)) {
            $warning
        }
    } 'stale Containers snapshot warning after late owned-session termination'
    Save-DetailsScreenshot 'containers-stale-banner'
    $staleList = Wait-ForUi { By-Id 'ContainerInventory' } 'populated stale container inventory'
    $staleScroll = $staleList.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $staleScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForStableOffset 'ContainerInventory'
    $longStaleRow = Wait-ForUi { Find-RowByText $staleList $longStaleName } 'long stale container row'
    if ($longStaleRow.Current.Name -notlike '*last-known snapshot; stale*') {
        throw "The stale container row accessible name omitted its snapshot context: '$($longStaleRow.Current.Name)'."
    }
    $longStaleRow.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $inspectorName = Wait-ForUi {
        $name = By-Id 'ContainerInspectorName'
        if ($name -and $name.Current.Name -ceq $longStaleName) { $name }
    } 'long stale inspector name'
    if ($inspectorName.Current.Name -cne $longStaleName) {
        throw "The stale inspector name was '$($inspectorName.Current.Name)' instead of '$longStaleName'."
    }
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "stale Containers in $theme"
        $null = Wait-ForUi { By-Id 'ContainersStaleSnapshotWarning' } "stale warning in $theme"
        $staleList = Wait-ForUi { By-Id 'ContainerInventory' } "stale inventory in $theme"
        $staleScroll = $staleList.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
        $staleScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        $null = Wait-ForStableOffset 'ContainerInventory'
        $longStaleRow = Wait-ForUi { Find-RowByText $staleList $longStaleName } "long stale row in $theme"
        if ($longStaleRow.Current.Name -notlike '*last-known snapshot; stale*') {
            throw "The $theme stale row accessible name omitted its snapshot context."
        }
        $longStaleRow.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $inspectorName = Wait-ForUi {
            $name = By-Id 'ContainerInspectorName'
            if ($name -and $name.Current.Name -ceq $longStaleName) { $name }
        } "long stale inspector in $theme"
        if ($inspectorName.Current.Name -cne $longStaleName) {
            throw "The $theme stale inspector name did not retain the long container name."
        }
        Start-Sleep -Milliseconds 500
        Save-DetailsScreenshot "containers-stale-selected-$($theme.ToLowerInvariant())"
        $staleScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
        $null = Wait-ForStableOffset 'ContainerInventory'
        Save-DetailsScreenshot "containers-stale-recycled-$($theme.ToLowerInvariant())"
    }
    Set-DialogAppearance 'Light'
    Assert-Calls 0 $terminateTrace
    Write-Host 'PASS: late termination showed the stale Containers warning without a runtime read.'

    Open-SessionFlyout
    Invoke-Button 'ObserveOwnedSessionButton'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'
    $null = Wait-ForUi { Visible-Name $observeTitle } 'late-termination Check-state confirmation after Stopped'
    Invoke-NamedButton $observeConfirm
    Assert-StoppedOwnedSessionFlyout 'late-termination checked stopped session' $true
    Assert-SessionStatusName $stoppedStatus
    $null = Wait-ForUi {
        $notice = By-Id 'Notice'
        $noticeOpen = [bool]($notice -and -not $notice.Current.IsOffscreen)
        $noticeOpen -and
            (Test-ShellNotice $noticeTitle $observedLateTerminationText) -and
            -not (Test-ShellNotice $noticeTitle $unknownText) -and
            -not (Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')
    } 'late-termination open result notice and cleared hint after Check state'
    try {
        Assert-Calls 0 $terminateTrace
    }
    catch {
        $actual = Get-UiDiagnosticItemStatus
        [Console]::Error.WriteLine("LateTerminationCheckStateFailed; ExpectedTrace=$terminateTrace; Actual=$actual")
        throw
    }
    Write-Host "PASS: late Terminated changed the unknown outcome to Stopped without input; Check state made no runtime dispatch; $terminateTrace"
}

function Get-EventRowNames {
    $list = By-Id 'SessionEventsList'
    if (-not $list) { throw 'The session event list was not available.' }
    @(Get-ListItems $list | ForEach-Object { $_.Current.Name })
}

# The rows that the list holds as containers, on screen or not. With a viewport of a row or two the realized rows at the two
# ends of the list are still its first and its last events.
function Get-RealizedEventRowNames {
    $list = By-Id 'SessionEventsList'
    if (-not $list) { throw 'The session event list was not available.' }
    @(Get-RealizedListItems $list | ForEach-Object { $_.Current.Name } | Where-Object { $_ })
}

# Takes the list to its first or its last event with the key that a person uses, Home or End, which moves the focus and the view
# together. A scroll through UI Automation gives the focus to the first row, and WinUI brings that row back into view a moment
# later: the check at the end of the list then read its start (hosted run 51539311766, and in the VM). A list that still takes in
# events moves its view once more after the key, so whoever waits for a row at an end presses it again with each look.
# The list has the focus for a moment before the key, as with a person. When both came in the same instant, WinUI gave the focus to
# the last event and then showed the first ones again, and more keys did not change that (hosted ARM64 run 51757901961; in the VM
# 4 of 20 tries under load, and none of 80 with the focus first).
function Move-EventsList([ValidateSet('Start', 'End')] [string] $To) {
    Initialize-KeyboardInput
    $list = Wait-ForUi { By-Id 'SessionEventsList' } 'the session event list'
    if (-not (Test-ContainerRunFocusWithin 'SessionEventsList')) {
        $list.SetFocus()
        Assert-FocusWithin 'SessionEventsList' "the session event list before it goes to its $To"
        Start-Sleep -Milliseconds 500
    }
    Send-Chord ([uint16[]] @()) ([uint16] $(if ($To -eq 'End') { 0x23 } else { 0x24 }))
}

function Wait-EventsPauseButton([string] $Name, [string] $Description) {
    Wait-ForUi {
        $button = By-Id 'SessionEventsPause'
        if ($button -and $button.Current.Name -ceq $Name) { $button }
    } $Description
}

function Wait-EventsStatus([string] $Expected, [string] $Description) {
    Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status) -ceq $Expected) { $status }
    } $Description
}

# The names of the rows that the list holds at one of its ends once they meet the test, or the last rows seen when they do not
# within a short bound.
function Wait-EventRows([string] $At, [scriptblock] $Meets) {
    $deadline = [DateTime]::UtcNow.AddSeconds([Math]::Min($TimeoutSeconds, 5))
    $names = @()
    do {
        Assert-Running
        Move-EventsList $At
        $names = @(Get-RealizedEventRowNames)
        if ($names.Count -gt 0 -and (& $Meets $names)) { return [pscustomobject]@{ Met = $true; Names = $names } }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    [pscustomobject]@{ Met = $false; Names = $names }
}

# Which rows are on screen depends on the layout, and the paused status line and the count on Resume change the layout of the
# dialog, at large text sizes by a whole row. So the list is compared at its two ends: the oldest event is still the first row,
# the newest is still the last, and no held event is in sight. The list goes back to its start for the next step.
function Assert-EventsListKept([string] $Oldest, [string] $Newest) {
    $atStart = Wait-EventRows Start { param($names) $names[0] -clike "*$Oldest" }
    $atEnd = Wait-EventRows End { param($names) $names[$names.Count - 1] -clike "*$Newest" }
    Move-EventsList Start
    $held = @(@($atStart.Names) + @($atEnd.Names) | Where-Object { $_ -clike '*native-smoke-held-*' })
    if (-not $atStart.Met -or -not $atEnd.Met -or $held.Count -gt 0) {
        [Console]::Error.WriteLine(
            "EventsListChanged; Oldest=$Oldest; Newest=$Newest; AtStart=$($atStart.Names -join ' | '); AtEnd=$($atEnd.Names -join ' | ')")
        throw 'Events were shown while paused.'
    }
}

# The fake delivers 12 events after the first Pause and 130 after the second, so the list must stay as it was while
# paused, the button must count them, and the overflow must say how many events were dropped.
function Assert-EventsPauseJourney {
    $pauseName = Get-ResourceValue 'SessionEventsPause'
    $resumeName = Get-ResourceValue 'SessionEventsResume'
    $pausedStatus = Get-ResourceValue 'SessionEventsPausedStatus'
    $watchingStatus = Get-ResourceValue 'SessionEventsWatchingStatus'
    $resumeNew = Get-ResourceValue 'SessionEventsResumeNew'
    $droppedShort = Get-ResourceValue 'SessionEventsPausedDroppedShort'
    $droppedNote = Get-ResourceValue 'SessionEventsPausedDropped'

    # The cap notice appears with the 101st event, so the list is full and quiet before the first Pause.
    $null = Wait-ForUi { By-Id 'SessionEventsCapNotice' } 'event cap notice before Pause'
    $pause = Wait-EventsPauseButton $pauseName 'Pause offered while the watch runs'
    if (-not $pause.Current.IsKeyboardFocusable) { throw 'The Pause button was not keyboard reachable.' }
    # At large text sizes the dialog scrolls, and the list can start below what it shows, so the list gets the focus first.
    Move-EventsList Start
    $before = @(Wait-ForUi { $names = @(Get-EventRowNames); if ($names.Count -gt 0) { $names } } 'event rows before Pause')
    if ($before.Count -eq 0 -or $before[0] -cnotlike '*native-smoke-event-2') {
        throw "The list did not start with the oldest event that fits: '$($before -join ' | ')'."
    }

    Invoke-Button 'SessionEventsPause'
    $null = Wait-EventsPauseButton $resumeName 'Resume offered while paused'
    $null = Wait-EventsStatus $pausedStatus 'paused status line'
    $null = Wait-ForUi { Visible-Name ($resumeNew -f 12) } 'Resume counts the 12 events read while paused'
    if ((Read-ElementText (By-Id 'SessionEventsStatus')) -cne $pausedStatus) {
        throw 'The status line changed when events arrived while paused.'
    }
    if (By-Id 'SessionEventsPausedDropped') { throw 'A dropped-event note appeared although the 12 events fit.' }
    Assert-EventsListKept 'native-smoke-event-2' 'native-smoke-event-101'
    Save-DetailsScreenshot 'session-events-paused'

    Invoke-Button 'SessionEventsPause'
    $null = Wait-EventsPauseButton $pauseName 'Pause offered again after Resume'
    $null = Wait-EventsStatus $watchingStatus 'watching status line after Resume'
    $null = Wait-ForUi {
        Move-EventsList Start
        $names = @(Get-EventRowNames)
        if ($names.Count -gt 0 -and $names[0] -clike '*native-smoke-event-14') { $true }
    } 'the 12 held events shown after Resume, the 12 oldest dropped by the list limit'
    $null = Wait-ForUi {
        Move-EventsList End
        Find-RowByText (By-Id 'SessionEventsList') 'native-smoke-held-12'
    } 'newest held event after Resume'

    Invoke-Button 'SessionEventsPause'
    $null = Wait-EventsPauseButton $resumeName 'Resume offered during the second pause'
    $null = Wait-ForUi { Visible-Name ($resumeNew -f 130) } 'Resume counts the 130 events of the second pause'
    $note = Wait-ForUi { By-Id 'SessionEventsPausedDropped' } 'dropped-event note'
    $expectedNote = $droppedShort -f 30
    if ($note.Current.Name -cne $expectedNote) {
        throw "Unexpected dropped-event note: '$($note.Current.Name)'; expected '$expectedNote'."
    }
    if ((Read-ElementText (By-Id 'SessionEventsStatus')) -cne $pausedStatus) {
        throw 'The status line changed when the held events overflowed.'
    }
    Save-DetailsScreenshot 'session-events-paused-dropped'
    Assert-DetailsByKeyboard 'SessionEventsDetails' {
        Assert-DetailsText 'SessionEventsPauseExplanation' (Get-ResourceValue 'SessionEventsPauseHelp')
        Assert-DetailsText 'SessionEventsPausedDroppedDetails' ($droppedNote -f 30, 100)
        Assert-DetailsText 'SessionEventsCapDetails' (Get-ResourceValue 'SessionEventsCapNote')
        Save-DetailsScreenshot 'session-events-paused-dropped-details'
    } 'Details of the paused events'
    Move-EventsList End
    Assert-WholeRowAtMinimumWindow 'SessionEventsList' 'native-smoke-held-12' `
        'session-events-paused-dropped-minimum' 'the event list with dropped events'
    # The last event has the focus here, and a scroll through UI Automation did not take the list away from it: the list was at its
    # end again for 30 seconds on hosted x64 and ARM64 (run 52601442200). Home moves the focus and the view together.
    $null = Wait-ForUi {
        Move-EventsList Start
        Start-Sleep -Milliseconds 200
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and $focused.Current.Name -clike '*native-smoke-event-14') { $true }
    } 'the focus on the oldest event before the check of the first row'
    Assert-FirstRowWithoutScrolling 'SessionEventsScroll' 'SessionEventsList' `
        'session-events-paused-dropped-minimum-first' 'the event list with dropped events'

    Invoke-Button 'SessionEventsPause'
    $null = Wait-EventsPauseButton $pauseName 'Pause offered after the second Resume'
    $null = Wait-ForUi { -not (By-Id 'SessionEventsPausedDropped') } 'dropped-event note cleared by Resume'
    $null = Wait-ForUi {
        Move-EventsList End
        Find-RowByText (By-Id 'SessionEventsList') 'native-smoke-held-142'
    } 'newest event after the second Resume'
    $null = Wait-ForUi {
        Move-EventsList Start
        $names = @(Get-EventRowNames)
        if ($names.Count -gt 0 -and $names[0] -clike '*native-smoke-held-43') { $true }
    } 'only the 100 newest events kept after the overflow'

    # The journey ends paused, so Stop is proven to end the pause.
    Invoke-Button 'SessionEventsPause'
    $null = Wait-EventsPauseButton $resumeName 'Resume offered before Stop'
    $null = Wait-EventsStatus $pausedStatus 'paused status line before Stop'
    Write-Host 'PASS: event pause kept reading, held 12 then 130 events out of the list, counted them on Resume, named the 30 dropped events, and resumed in order.'
}

function Assert-EventsJourney {
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Events create'
    $null = Wait-ForUi { Visible-Name "Create & connect 'PodWin'?" } 'events create consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 0 $observeTrace
    Assert-SessionStatusName 'Connected · PodWin session'

    Open-SessionFlyout
    Invoke-Button 'WatchSessionEventsButton'
    $dialog = Wait-ForUi { By-Id 'SessionEventsDialog' } 'session events dialog'
    Assert-FocusedId 'SessionEventsList' 'event watch starts with deterministic list focus'
    $idle = Wait-ForUi { By-Id 'SessionEventsStatus' } 'idle event status'
    if ((Read-ElementText $idle) -ne 'Not watching. Choose Start watching to consent.') {
        throw "Unexpected idle event status: '$(Read-ElementText $idle)'."
    }
    if (-not (Visible-Name 'No events are available yet. Events before Start are not shown.')) {
        throw 'The idle event view did not disclose that pre-Start events are unavailable.'
    }
    Invoke-Button 'PrimaryButton'
    $notice = Wait-ForUi { By-Id 'SessionEventsCapNotice' } 'bounded event cap notice'
    if ((Read-ElementText $notice) -ne 'Newest 100 events shown.') {
        throw "Unexpected event cap notice: '$(Read-ElementText $notice)'."
    }
    $list = Wait-ForUi { By-Id 'SessionEventsList' } 'session events list'
    if (-not $list.Current.IsKeyboardFocusable -or
        $list.Current.Name -ne 'Session lifecycle event timeline') {
        throw "The event list was not named or keyboard reachable: '$($list.Current.Name)'."
    }
    $list.SetFocus()
    Assert-FocusWithin 'SessionEventsList' 'keyboard focus can enter the event timeline'
    Save-DetailsScreenshot 'session-events-watch'
    $ended = Wait-ForUi {
        $warning = By-Id 'SessionEventsStreamWarning'
        if ($warning -and $warning.Current.Name.StartsWith('Event watch disconnected: the stream ended.')) { $warning }
    } 'honest stream-ended status'
    if ($ended.Current.Name -notlike '*incomplete*') {
        throw 'EOF was presented as a complete or empty event result.'
    }
    Invoke-Button 'PrimaryButton'
    $stopped = Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status).StartsWith('Watching this exact session.')) { $status }
    } 'fresh Start after the disconnected watch'
    if (-not $stopped) { throw 'A fresh watch did not Start explicitly.' }
    Assert-EventsPauseJourney
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status).StartsWith('Watch stopped.')) { $status }
    } 'explicitly stopped event watch'
    $null = Wait-ForUi { -not (By-Id 'SessionEventsPause') } 'Pause removed once Stop ended the paused watch'
    Invoke-Button 'CloseButton'
    Open-SessionFlyout
    Invoke-Button 'WatchSessionEventsButton'
    $null = Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status).StartsWith('Not watching.')) { $status }
    } 'fresh idle event dialog'
    if (By-Id 'SessionEventsCapNotice') {
        throw 'A reopened event dialog retained rows or the discarded-row notice.'
    }
    Invoke-Button 'PrimaryButton'
    $ownerLost = Wait-ForUi {
        $warning = By-Id 'SessionEventsStreamWarning'
        if ($warning -and $warning.Current.Name.StartsWith(
                'Event watch disconnected: the session or owner changed.')) { $warning }
    } 'owner-loss event status'
    if ($ownerLost.Current.Name -notlike '*incomplete*') {
        throw 'Owner loss was not presented as a disconnected, incomplete event watch.'
    }
    Save-DetailsScreenshot 'session-events-owner-loss'
    Invoke-Button 'CloseButton'
    Write-Host 'PASS: event watch required exact-owner Start, bounded the burst, supported keyboard focus, reported EOF and owner loss incomplete, and reopened idle after Stop.'
}

function Assert-OwnedStartFailure {
    $viewport = $window.Current.BoundingRectangle
    $startFailureTrace = "$startupTrace,info,storage:create,owner:create,owner:start-fail"
    # The start failed after PodWin took its storage, so PodWin holds the attempt until it closes. Every place that speaks
    # says so and says what to do. The fake storage behaves like real storage here: while the lease is held, the folder
    # can't answer, so no check lifts the hold.
    $unknownHeldText = (Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchOutcomeUnknown')) + ' ' +
        (Get-ExpectedUiText (Get-ResourceValue 'SessionAttemptHeldHint'))
    $recoveryHeldText = Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchOutcomeUnknownRecoveryHeld')

    Set-DialogAppearance 'Light'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Owned-start failure'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'create and connect consent title'
    Invoke-Button 'PrimaryButton'
    $failed = Wait-ForUi { By-Name $unknownHeldText } 'start failure status'
    Assert-StatusText $failed $viewport 'start failure status'
    Assert-SessionStatusName 'Session state unknown'
    Save-ShellStatusScreenshots 'shell-status-unknown' 'Session state unknown'
    # The recovery text is inside the session flyout popup, which is outside $window's subtree.
    Open-SessionFlyout
    $recovery = Wait-ForUi { Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText' } 'recovery text'
    Assert-StatusText $recovery $viewport 'recovery text'
    if ($recovery.Current.Name -cne $recoveryHeldText) {
        throw "The recovery text says '$($recovery.Current.Name)' while PodWin holds the attempt, expected '$recoveryHeldText'."
    }
    Assert-Calls 0 $startFailureTrace
    Open-SessionFlyout
    Assert-ButtonAbsentOrDisabled 'ObserveOwnedSessionButton' 'Observe enabled after an unknown start outcome.'
    Assert-ButtonAbsentOrDisabled 'TerminateOwnedSessionButton' 'Terminate enabled after an unknown start outcome.'
    Write-Host "PASS: owned-session start failure shows unknown state, recovery text, and disabled follow-up; $startFailureTrace"

    # An unknown result never leads to Create. While PodWin holds the attempt, the flyout and the card say so, say to
    # close and reopen PodWin, and offer only Check again.
    $script:phase = 'unknown create result holds Create session back'
    Assert-SessionFlyoutActions -Present 'CheckAgainButton' -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' `
        'unknown create result'
    Close-SessionFlyout
    Select-Navigation 'NavigateContainers' 'Containers navigation for the unknown create result card'
    $cardStatus = Wait-ForUi { By-Id 'FirstRunSessionStatus' } 'the setup card status after an unknown create result'
    $unknownCardText = Get-ExpectedUiText (Get-ResourceValue 'FirstRunSessionResultUnknownHeld')
    if ($cardStatus.Current.Name -cne $unknownCardText) {
        throw "The setup card says '$($cardStatus.Current.Name)' after an unknown create result, expected '$unknownCardText'."
    }
    $checkAgainName = Get-ExpectedUiText (Get-ResourceValue 'FirstRunActionCheckAgain')
    $cardAction = Wait-ForUi { By-Id 'FirstRunSessionAction' } 'the setup card action after an unknown create result'
    if ($cardAction.Current.Name -cne $checkAgainName) {
        throw "The setup card offers '$($cardAction.Current.Name)' after an unknown create result, expected '$checkAgainName'."
    }
    Save-DetailsScreenshot 'owned-start-failure-card-check-again'
    Write-Host 'PASS: after an unknown create result the card says that PodWin still holds the attempt, says to close and reopen PodWin, and offers only Check again.'

    # Check again reads the folders and runs discovery. It starts no VM. PodWin still holds the attempt, so the folder
    # can't answer, nothing lifts the hold, and Create session never comes back. Every press reports what it found, also
    # when nothing changed. The text is the same each time, so the harness counts the discoveries.
    $script:phase = 'Check again reports and cannot lift the hold while PodWin holds the attempt'
    $afterCheckTrace = "$startFailureTrace,gate:Discover,info"
    Invoke-Button 'FirstRunSessionAction'
    Assert-Calls 0 $afterCheckTrace
    $reportedText = (Get-ExpectedUiText (Get-ResourceValue 'SessionCheckNothingChanged')) + ' ' + $unknownCardText
    $null = Wait-ForUi {
        $status = By-Id 'FirstRunSessionStatus'
        if ($status -and $status.Current.Name -ceq $reportedText) { $status }
    } 'the setup card to report what the first check found'
    $heldAction = Wait-ForUi { By-Id 'FirstRunSessionAction' } 'the setup card action after the first check'
    if ($heldAction.Current.Name -cne $checkAgainName) {
        throw "The setup card offers '$($heldAction.Current.Name)' after a check that could not lift the hold, expected '$checkAgainName'."
    }
    Save-DetailsScreenshot 'owned-start-failure-card-reported'
    $afterSecondCheckTrace = "$afterCheckTrace,gate:Discover,info"
    Invoke-Button 'FirstRunSessionAction'
    Assert-Calls 0 $afterSecondCheckTrace
    $null = Wait-ForUi {
        $status = By-Id 'FirstRunSessionStatus'
        if ($status -and $status.Current.Name -ceq $reportedText) { $status }
    } 'the setup card to keep reporting after the second check'
    Assert-SessionFlyoutActions -Present 'CheckAgainButton' -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' `
        'after checks while PodWin holds the attempt'
    Close-SessionFlyout
    Write-Host "PASS: Check again ran discovery only, reported each time, and never offered Create session while PodWin holds the attempt; $afterSecondCheckTrace"

    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request close after the unknown start outcome.' }
    $null = Wait-ForUi { Visible-Name 'Close PodWin and release its session after an unknown outcome?' } 'unknown-outcome close title'
    $null = Wait-ForUi { By-NamePrefix 'PodWin could not confirm the runtime identity or state of its requested session' } 'unknown-outcome close warning'
    Assert-ConsentLayout 'Unknown exit consent' 'PodWin'
    $null = Wait-ForUi {
        $value = By-Id 'ConsentFieldValue1'
        if ($value -and $value.Current.Name -eq 'Not confirmed') { $value }
    } "the unconfirmed Session ID value in the unknown-outcome close dialog"
    Assert-DialogGeometry 'Unknown exit consent' 'Light' -Ids @('ConsentFieldValue1', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    Assert-Running
    Assert-Calls 0 $afterSecondCheckTrace
    Write-Host "PASS: declining the unknown-outcome close keeps PodWin running with no owner release; $afterSecondCheckTrace"
}
