function Get-ImageLoadTraceCount([string] $Entry) {
    $title = Wait-ForUi {
        $candidate = By-Id 'PageTitle'
        if ($candidate -and $candidate.Current.ItemStatus.StartsWith(
                'NativeSmoke;Reads=', [StringComparison]::Ordinal)) { $candidate }
    } 'native image-load trace'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=\d+;Trace=(?<Trace>.*);Theme=')
    if (-not $match.Success) {
        throw 'The native smoke state did not expose the image-load trace.'
    }
    return @($match.Groups['Trace'].Value.Split(',') | Where-Object { $_ -ceq $Entry }).Count
}

function Assert-ImageLoadTraceDelta([string] $Entry, [int] $Before, [int] $ExpectedDelta, [string] $Description) {
    $expected = $Before + $ExpectedDelta
    $null = Wait-ForUi {
        if ((Get-ImageLoadTraceCount $Entry) -eq $expected) { By-Id 'PageTitle' }
    } "$Description $Entry count"
    Start-Sleep -Milliseconds 1000
    $settled = Get-ImageLoadTraceCount $Entry
    if ($settled -ne $expected) {
        throw "$Description recorded an unexpected $Entry count: $settled (expected $expected)."
    }
}

# What the dialog of Load archive asks of the fake, in the order of a journey: the file is read, the space is measured, the copy is
# written, WSLc is asked, the copy is cleaned up, and the open file is let go of. A file that is let go of twice is a fault.
function Get-ImageLoadTraceEntries {
    @('owned:image-check', 'owned:image-space', 'owned:image-stage', 'owned:image-load', 'owned:image-load-cleanup',
        'owned:image-check-release', 'owned:image-check-stop', 'owned:image-check-released-twice')
}

function Get-ImageLoadTraceCounts {
    $title = Wait-ForUi {
        $candidate = By-Id 'PageTitle'
        if ($candidate -and $candidate.Current.ItemStatus.StartsWith(
                'NativeSmoke;Reads=', [StringComparison]::Ordinal)) { $candidate }
    } 'native image-load trace'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=\d+;Trace=(?<Trace>.*);Theme=')
    if (-not $match.Success) {
        throw 'The native smoke state did not expose the image-load trace.'
    }
    $recorded = $match.Groups['Trace'].Value.Split(',')
    $counts = @{}
    foreach ($entry in (Get-ImageLoadTraceEntries)) {
        $counts[$entry] = @($recorded | Where-Object { $_ -ceq $entry }).Count
    }
    $counts
}

# Each entry of $Expected is how many times it was recorded since $Before. An entry that is not named did not change at all.
function Assert-ImageLoadTraceChanges([hashtable] $Before, [hashtable] $Expected, [string] $Description) {
    $isExpected = {
        $now = Get-ImageLoadTraceCounts
        foreach ($entry in (Get-ImageLoadTraceEntries)) {
            $delta = if ($Expected.ContainsKey($entry)) { $Expected[$entry] } else { 0 }
            if ($now[$entry] -ne $Before[$entry] + $delta) { return $false }
        }
        $true
    }
    $null = Wait-ForUi { if (& $isExpected) { By-Id 'PageTitle' } } "$Description fake calls"
    Start-Sleep -Milliseconds 1000
    if (-not (& $isExpected)) {
        $now = Get-ImageLoadTraceCounts
        $actual = ((Get-ImageLoadTraceEntries) | ForEach-Object { '{0}={1}' -f $_, ($now[$_] - $Before[$_]) }) -join ', '
        throw "$Description recorded unexpected fake calls since it began: $actual."
    }
}

function Wait-ImageLoadDialogClosed([string] $Description) {
    $null = Wait-ForUi { -not (By-Id 'ContentScrollViewer') } "$Description to close"
}

# The buttons of a step by their names. The first one is named by $PrimaryKey, the last one by $CloseKey.
function Assert-ImageLoadButtons([string] $PrimaryId, [string] $PrimaryKey, [string] $CloseKey, [string] $Description) {
    $expectedPrimary = Get-ExpectedUiText (Get-ResourceValue $PrimaryKey)
    $primary = Wait-ForUi {
        $candidate = By-Id $PrimaryId
        if ($candidate -and $candidate.Current.Name -ceq $expectedPrimary) { $candidate }
    } "$Description first button named '$expectedPrimary'"
    $expectedClose = Get-ExpectedUiText (Get-ResourceValue $CloseKey)
    $close = Wait-ForUi {
        $candidate = By-Id 'CloseButton'
        if ($candidate -and $candidate.Current.Name -ceq $expectedClose) { $candidate }
    } "$Description closing button named '$expectedClose'"
    Assert-VisibleBounds $primary $window.Current.BoundingRectangle "$Description first button"
    Assert-VisibleBounds $close $window.Current.BoundingRectangle "$Description closing button"
}

# The first step: the file, its size and the session, with nothing read yet, and Cancel in focus.
function Assert-ImageLoadFirstStep([string] $FileName) {
    $title = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadDialogTitle')
    $null = Wait-ForUi { Visible-Name $title } "the Load archive dialog title for $FileName"
    $null = Wait-ForUi {
        $candidate = By-Id 'ImageLoadFileValue_File'
        if ($candidate -and $candidate.Current.Name -ceq $FileName) { $candidate }
    } "the exact file name $FileName in the first step"
    # The fake archive is exactly 1 MiB, which the shared size formatter renders as "1 MB".
    $size = Wait-ForUi { By-Id 'ImageLoadFileValue_Size' } 'the size in the first step'
    if ($size.Current.Name -cne '1 MB') { throw "The first step showed the size '$($size.Current.Name)' and not '1 MB'." }
    $session = Wait-ForUi { By-Id 'ImageLoadFileValue_Session' } 'the session in the first step'
    if ($session.Current.Name -cne 'PodWin') {
        throw "The first step showed the session '$($session.Current.Name)' and not 'PodWin'."
    }
    $note = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadDialogChooseNote')
    $null = Wait-ForUi { Visible-Name $note } 'the note that nothing is read yet'
    Assert-ImageLoadButtons 'ImageLoadCheck' 'ImageLoadCheckButton' 'ImageLoadCancelButton' "first step of $FileName"
    Assert-ConsentFocusedId 'CloseButton' "first step of ${FileName}: Cancel has the focus"
}

function Open-ImageLoadDialog([string] $FileName) {
    $null = Wait-ForUi {
        $candidate = By-Id 'ImagesLoadOpenButton'
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    } 'the enabled Load archive button'
    Invoke-Button 'ImagesLoadOpenButton'
    Assert-ImageLoadFirstStep $FileName
}

# The second step: what the file holds and the consent, which names the exact file, its size and the session. The rows that carry
# the facts are read by their AutomationIds. The consent is a plain line of the scrolling area, so it is read wherever it is.
function Assert-ImageLoadFacts(
    [string] $FileName, [string] $Tag, [string] $System, [string] $Layers, [string] $Description, [string] $Format = $null) {
    $title = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadConfirmTitle')
    $null = Wait-ForUi { Visible-Name $title } "$Description facts step"
    if (-not $Format) { $Format = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadFormatFlat') }
    foreach ($row in @(@('Format', $Format), @('Tags', $Tag), @('System', $System), @('Layers', $Layers), @('Unpacked', '1 MB'))) {
        $key = $row[0]
        $expected = $row[1]
        $null = Wait-ForUi {
            $candidate = By-Id "ImageLoadFactValue_$key"
            if ($candidate -and $candidate.Current.Name -ceq $expected) { $candidate }
        } "$Description $key row"
    }
    $consent = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadConfirmMessage')) -f $FileName, '1 MB', 'PodWin'
    $null = Wait-ForUi {
        $candidate = By-Id 'ImageLoadConsent'
        if ($candidate -and $candidate.Current.Name -ceq $consent) { $candidate }
    } "$Description consent with the exact file name, size, and session"
    Assert-ImageLoadButtons 'ImageLoadConfirm' 'ImageLoadConfirmButton' 'ImageLoadCancelButton' "$Description facts step"
    Assert-ConsentFocusedId 'CloseButton' "$Description facts step: Cancel has the focus"
}

# At 900 by 640 with large text the facts scroll. The consent is the last line of what scrolls, so its end must come into view when
# the area is scrolled to the end, and when the area does not scroll, the whole consent must be in it. The line above the buttons
# is outside the scrolling area, so it stays where it is.
function Assert-ImageLoadBodyReachable([string] $Description) {
    $scroll = Wait-ForUi { By-Id 'ImageLoadScroll' } "$Description scrolling area"
    $pattern = $null
    $scrolls = $scroll.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern) -and
        $pattern.Current.VerticallyScrollable
    if ($scrolls) {
        $pattern.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
        Start-Sleep -Milliseconds 300
    }
    $consent = Wait-ForUi { By-Id 'ImageLoadConsent' } "$Description consent"
    $area = $scroll.Current.BoundingRectangle
    $text = $consent.Current.BoundingRectangle
    if ($scrolls) {
        if ($text.Bottom -gt $area.Bottom + 2 -or $text.Bottom -le $area.Top) {
            [Console]::Error.WriteLine("ConsentNotReachable; Area=$area; Consent=$text")
            throw "$Description consent did not come into view at the end of the scrolling area."
        }
        $pattern.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        Start-Sleep -Milliseconds 300
    }
    else {
        Assert-VisibleBounds $consent $area "$Description consent in the scrolling area that does not scroll" -UseRoundingTolerance
    }
}

function Assert-ImageLoadJourney {
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image load create'
    $createTitle = (Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchCreateConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'image load create consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image-load owned session' 'Connected · PodWin session'
    Close-SessionFlyout
    Select-Navigation 'NavigateImages' 'Images for image load journey'
    $null = Wait-ForUi { By-Id 'ImagesEmptyStateTitle' } 'initially empty owned image inventory'
    $loadButton = Wait-InViewport { By-Id 'ImagesLoadOpenButton' } 'Load archive button'
    # Every load result is short enough for the smallest window.
    $loadFraming = New-OutcomeFraming @('ImagesLoadOpenButton') $loadButton.Current.BoundingRectangle.Height -Short

    # Declined at the first step: nothing was read, so nothing was checked, measured, copied or loaded, and no file is held.
    $before = Get-ImageLoadTraceCounts
    Open-ImageLoadDialog 'smoke-load-ok.tar'
    Invoke-Button 'CloseButton'
    Wait-ImageLoadDialogClosed 'the declined dialog'
    Assert-ImageLoadTraceChanges $before @{} 'declined at the first step'
    if (By-Id 'ImagesOutcome') { throw 'A declined load must not show a result notice.' }

    # Check file, then Cancel at the facts: the file was read once and the space measured once, and the file is let go of. Nothing
    # was copied or loaded, and the dialog leaves no result.
    $before = Get-ImageLoadTraceCounts
    Open-ImageLoadDialog 'smoke-load-ok.tar'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-ok.tar' 'smoke/example:latest' 'linux/amd64' '1' 'checked archive'
    $checked = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadDialogChecked')
    $null = Wait-ForUi {
        $candidate = By-Id 'ImageLoadDialogStatus'
        if ($candidate -and $candidate.Current.Name -ceq $checked) { $candidate }
    } 'the one line that says that the archive is checked'
    if (By-Id 'ImageLoadDialogProblem') { throw 'An archive that fits showed a reason beside the status.' }
    Assert-ImageLoadBodyReachable 'checked archive'
    Invoke-Button 'CloseButton'
    Wait-ImageLoadDialogClosed 'the dialog canceled at the facts'
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-check-release' = 1
    } 'canceled at the facts'
    if (By-Id 'ImagesOutcome') { throw 'Cancel at the facts must not show a result notice.' }

    # An archive that PodWin does not load: its reason is the one line above the buttons, nothing is measured, and Choose another
    # file asks for the next file in the same dialog flow.
    $before = Get-ImageLoadTraceCounts
    Open-ImageLoadDialog 'smoke-load-refused.tar'
    Invoke-Button 'ImageLoadCheck'
    $failedTitle = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadFailedTitle')
    $null = Wait-ForUi { Visible-Name $failedTitle } 'the title of the refused step'
    $reason = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadRefusalSeveralImages')
    $problem = Wait-ForUi {
        $candidate = By-Id 'ImageLoadDialogProblem'
        if ($candidate -and $candidate.Current.Name -ceq $reason) { $candidate }
    } 'the reason that PodWin does not load this archive'
    Assert-VisibleBounds $problem $window.Current.BoundingRectangle 'the reason above the buttons of the refused step'
    Assert-ImageLoadButtons 'ImageLoadChooseAnother' 'ImageLoadChooseAnotherButton' 'ImageLoadCancelButton' 'refused step'
    Assert-ConsentFocusedId 'CloseButton' 'refused step: Cancel has the focus'
    Assert-ImageLoadTraceChanges $before @{ 'owned:image-check' = 1 } 'refused archive'
    Invoke-Button 'ImageLoadChooseAnother'
    Assert-ImageLoadFirstStep 'smoke-load-arm64.tar'

    # An archive for another architecture can be stored but not run: the facts say so, and Load stays on.
    $before = Get-ImageLoadTraceCounts
    Invoke-Button 'ImageLoadCheck'
    $blobsFormat = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadFormatDockerBlobs')) + ' · ' +
        (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadCompressionArchive')) + ' · ' +
        (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadCompressionLayers'))
    Assert-ImageLoadFacts 'smoke-load-arm64.tar' 'smoke/other:latest' 'linux/arm64/v8' '3' 'archive for another architecture' `
        -Format $blobsFormat
    $otherArchitecture = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadArchitectureOther')) -f 'linux/arm64/v8'
    $null = Wait-ForUi { By-Name $otherArchitecture } 'the note that this image cannot run on this PC'
    # Load is off for the double-click time of Windows after the step changed, and then it comes on, so the check waits for it.
    $null = Wait-ForUi {
        $candidate = By-Id 'ImageLoadConfirm'
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    } 'Load on in the facts of the archive for another architecture: an image for another architecture can be stored, so Load must stay on'
    Invoke-Button 'CloseButton'
    Wait-ImageLoadDialogClosed 'the dialog of the other architecture'
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-check-release' = 1
    } 'archive for another architecture'

    # An archive that does not fit on the drive: the reason is the one line above the buttons and names the drive, and Load is off.
    $before = Get-ImageLoadTraceCounts
    Open-ImageLoadDialog 'smoke-load-lowdisk.tar'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-lowdisk.tar' 'smoke/example:latest' 'linux/amd64' '1' 'archive that does not fit'
    $drive = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadNotEnoughSpaceDrive')) -f 'C:\', '2 GB', '1 GB'
    $reason = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadNotEnoughSpace')) + ' ' + $drive
    $problem = Wait-ForUi {
        $candidate = By-Id 'ImageLoadDialogProblem'
        if ($candidate -and $candidate.Current.Name -ceq $reason) { $candidate }
    } 'the reason that the drive is short, with what it needs and has'
    Assert-VisibleBounds $problem $window.Current.BoundingRectangle 'the reason above the buttons of the facts'
    $space = Wait-ForUi { By-Id 'ImageLoadFactValue_Space' } 'the disk space row of the facts'
    if ($space.Current.Name -cne $drive) { throw "The space row said '$($space.Current.Name)', not '$drive'." }
    # One voice: with a reason on screen, the status line is not.
    $status = By-Id 'ImageLoadDialogStatus'
    if ($status -and -not $status.Current.IsOffscreen) { throw 'A reason and a status were both on screen: two voices.' }
    $confirmButton = Wait-ForUi { By-Id 'ImageLoadConfirm' } 'Load in the facts of the archive that does not fit'
    # Load is off for the double-click time of Windows after any change of step, which is at most one second. The check that it stays
    # off for the drive waits that out, so that it does not see the hold.
    Start-Sleep -Milliseconds 1200
    $confirmButton = Wait-ForUi { By-Id 'ImageLoadConfirm' } 'Load in the facts of the archive that does not fit, after the hold'
    if ($confirmButton.Current.IsEnabled) { throw 'Load must be off while a drive does not have the room that it needs.' }
    Assert-ConsentFocusedId 'CloseButton' 'archive that does not fit: Cancel has the focus'
    Invoke-Button 'CloseButton'
    Wait-ImageLoadDialogClosed 'the dialog of the archive that does not fit'
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-check-release' = 1
    } 'archive that does not fit'

    # Stop answers at once: while the file is read the last button is Stop and the first one is gone. Stop puts the dialog back at
    # the first step, the read ends, and a second Check file works.
    $before = Get-ImageLoadTraceCounts
    Open-ImageLoadDialog 'smoke-load-slow.tar'
    Invoke-Button 'ImageLoadCheck'
    $stop = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadStopButton')
    $null = Wait-ForUi {
        $candidate = By-Id 'CloseButton'
        if ($candidate -and $candidate.Current.Name -ceq $stop) { $candidate }
    } 'Stop in the place of Cancel while the file is read'
    $null = Wait-ForUi { By-Id 'ImageLoadCheckProgress' } 'the progress of the read'
    $gone = By-Id 'ImageLoadCheck'
    if ($gone -and -not $gone.Current.IsOffscreen) { throw 'The first button must be gone while the file is read.' }
    Assert-ConsentFocusedId 'CloseButton' 'checking step: Stop has the focus'
    Invoke-Button 'CloseButton'
    $stopped = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadDialogStopped')
    $null = Wait-ForUi {
        $candidate = By-Id 'ImageLoadDialogStatus'
        if ($candidate -and $candidate.Current.Name -ceq $stopped) { $candidate }
    } 'the dialog back at the first step, saying that checking stopped'
    Assert-ImageLoadButtons 'ImageLoadCheck' 'ImageLoadCheckButton' 'ImageLoadCancelButton' 'first step after Stop'
    Assert-ImageLoadTraceChanges $before @{ 'owned:image-check' = 1; 'owned:image-check-stop' = 1 } 'Stop during the check'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-slow.tar' 'smoke/example:latest' 'linux/amd64' '1' 'archive checked again after Stop'
    Invoke-Button 'CloseButton'
    Wait-ImageLoadDialogClosed 'the dialog checked again after Stop'
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 2; 'owned:image-check-stop' = 1; 'owned:image-space' = 1; 'owned:image-check-release' = 1
    } 'second check after Stop'
    if (By-Id 'ImagesOutcome') { throw 'Stop and Cancel must not show a result notice.' }

    # Failure: only Load starts the copy, the staged copy is cleaned up, the file is let go of, and the exact failure text appears.
    $before = Get-ImageLoadTraceCounts
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Open-ImageLoadDialog 'smoke-load-fail.tar'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-fail.tar' 'smoke/example:latest' 'linux/amd64' '1' 'failing archive'
    Invoke-Button 'ImageLoadConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Error' (Get-OutcomeText 'ImageLoadFailedTitle') (
        ((Get-OutcomeText 'ImageLoadFailed') -f '0x80004005') + ' ' +
        (Get-OutcomeText 'ImageLoadRefreshedNoChange')) 'failed load with automatic refresh' -Framing $loadFraming
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-stage' = 1; 'owned:image-load' = 1
        'owned:image-load-cleanup' = 1; 'owned:image-check-release' = 1
    } 'failed load'
    Assert-ImageLoadTraceDelta 'owned:image-load-fail' 0 1 'failed load'
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'failed load refresh'

    # Cancel: the native load waits until Cancel load is invoked.
    $before = Get-ImageLoadTraceCounts
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Open-ImageLoadDialog 'smoke-load-cancel.tar'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-cancel.tar' 'smoke/example:latest' 'linux/amd64' '1' 'cancelable archive'
    Invoke-Button 'ImageLoadConfirm'
    $null = Wait-ForUi { By-Id 'ImageLoadProgress' } 'the non-blocking image load progress'
    Invoke-Button 'ImageLoadCancel'
    Assert-OperationOutcome 'ImagesOutcome' 'Warning' (Get-OutcomeText 'ImageLoadCanceledTitle') (
        (Get-OutcomeText 'ImageLoadCanceled') + ' ' +
        (Get-OutcomeText 'ImageLoadRefreshedNoChange')) 'canceled load with automatic refresh' -Framing $loadFraming
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-stage' = 1; 'owned:image-load' = 1
        'owned:image-load-cleanup' = 1; 'owned:image-check-release' = 1
    } 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cancel' 0 1 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'canceled load refresh'

    # Success: the automatic read shows the new tag without a manual Refresh.
    $before = Get-ImageLoadTraceCounts
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Open-ImageLoadDialog 'smoke-load-ok.tar'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-ok.tar' 'smoke/example:latest' 'linux/amd64' '1' 'archive that loads'
    Invoke-Button 'ImageLoadConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageLoadSucceeded') (
        (Get-OutcomeText 'ImageLoadRefreshedChanged') -f 1) 'successful load with automatic refresh' -Framing $loadFraming
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-stage' = 1; 'owned:image-load' = 1
        'owned:image-load-cleanup' = 1; 'owned:image-check-release' = 1
    } 'successful load'
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'successful load refresh'

    # The fake owner shares its synthetic image with the Pull fixture.
    $repository = 'example.invalid/podwin/pulled'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $row = Wait-ForUi {
        $element = By-Name $repository
        if ($element -and (Test-VisibleBounds $element $imageList.Current.BoundingRectangle)) { $element }
    } 'loaded image row inside the automatically refreshed inventory'
    Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'loaded image row'

    # An archive with a tag that the list shows on an image now: the facts say that the tag will point to the loaded image. The result
    # of the load is closed first, so that the one Close button is the dialog's.
    Close-ImagesOutcome 'successful load'
    $before = Get-ImageLoadTraceCounts
    Open-ImageLoadDialog 'smoke-load-tagged.tar'
    Invoke-Button 'ImageLoadCheck'
    $ociFormat = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadFormatOciLayout')
    Assert-ImageLoadFacts 'smoke-load-tagged.tar' 'example.invalid/podwin/pulled:fixture' 'linux/amd64' '2' 'archive with a tag that is listed' `
        -Format $ociFormat
    $moves = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadTagMoves')) -f 'example.invalid/podwin/pulled:fixture'
    $null = Wait-ForUi { By-Name $moves } 'the note that the listed tag will point to the loaded image'
    Invoke-Button 'CloseButton'
    Wait-ImageLoadDialogClosed 'the dialog of the archive with a listed tag'
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-check-release' = 1
    } 'archive with a tag that is listed'

    # A successful load whose follow-up read fails names both results, and Refresh inventory never loads again.
    $before = Get-ImageLoadTraceCounts
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    Open-ImageLoadDialog 'smoke-load-readfail.tar'
    Invoke-Button 'ImageLoadCheck'
    Assert-ImageLoadFacts 'smoke-load-readfail.tar' 'smoke/example:latest' 'linux/amd64' '1' 'archive whose refresh fails'
    Invoke-Button 'ImageLoadConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Warning' (
        (Get-OutcomeText 'OutcomeRefreshFailedTitle') -f (Get-OutcomeText 'ImageLoadSucceeded')) `
        (Get-OutcomeText 'OutcomeRefreshNeeded') 'successful load with failed refresh' -OffersRefresh -Framing $loadFraming
    Assert-FooterReportsFailedRefresh 'load'
    Assert-ImageLoadTraceChanges $before @{
        'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-stage' = 1; 'owned:image-load' = 1
        'owned:image-load-cleanup' = 1; 'owned:image-check-release' = 1
    } 'read-failure load'
    Assert-ImageLoadTraceDelta 'owned:images-fail' 0 1 'read-failure load'
    Save-DetailsScreenshot 'image-load-refresh-failed'
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Invoke-Button 'ImagesOutcomeRefresh'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageLoadSucceeded') `
        (Get-OutcomeText 'OutcomeRefreshed') 'load after Refresh inventory' -Framing $loadFraming
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'Refresh inventory after the load'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'Refresh inventory after the load'
    Write-Host 'PASS: image load dialog (decline, check, refusal, other architecture, short drive, Stop, listed tag) and decline, failure, cancellation, success, and failed refresh with the file read only after Check file, copied only after Load, let go of once on every way out, one cleanup per dispatch, one automatic inventory read per settled dispatch, and honest separate refresh status.'
}
