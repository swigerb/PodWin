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

function Wait-ImageLoadOutcome([string] $Message, [string] $Description) {
    $null = Wait-InViewport { By-Id 'ImageLoadOutcome' } "the $Description result notice"
    $null = Wait-ForUi {
        Test-ElementText (By-Id 'ImageLoadOutcome') $Message
    } "the exact $Description message inside ImageLoadOutcome"
}

function Open-ImageLoadConsent([string] $FileName) {
    $open = Wait-ForUi {
        $candidate = By-Id 'ImagesLoadOpenButton'
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    } 'the enabled Load archive button'
    Invoke-Button 'ImagesLoadOpenButton'
    $title = Get-ExpectedUiText (Get-ResourceValue 'ImageLoadConfirmTitle')
    $null = Wait-ForUi { Visible-Name $title } 'image load consent title'
    # The fake archive is exactly 1 MiB, which the shared size formatter renders as "1 MB".
    $message = (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadConfirmMessage')) -f $FileName, '1 MB', 'PodWin'
    $null = Wait-ForUi { Visible-Name $message } 'image load consent exact file name, size, and session'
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
    $null = Wait-InViewport { By-Id 'ImagesLoadOpenButton' } 'Load archive button'

    # Decline: the first fake pick is the OK archive, but Close must dispatch nothing.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    Open-ImageLoadConsent 'smoke-load-ok.tar'
    Invoke-Button 'CloseButton'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 0 'declined load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 0 'declined load'
    if (By-Id 'ImageLoadOutcome') { throw 'A declined load must not show a result notice.' }

    # Failure: the staged copy is cleaned up and the exact failure text appears.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    Open-ImageLoadConsent 'smoke-load-fail.tar'
    Invoke-Button 'PrimaryButton'
    Wait-ImageLoadOutcome ((Get-ExpectedUiText (Get-ResourceValue 'ImageLoadFailed')) -f '0x80004005') 'failed load'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'failed load'
    Assert-ImageLoadTraceDelta 'owned:image-load-fail' 0 1 'failed load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'failed load'

    # Cancel: the native load waits until Cancel load is invoked.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    Open-ImageLoadConsent 'smoke-load-cancel.tar'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ImageLoadProgress' } 'the non-blocking image load progress'
    Invoke-Button 'ImageLoadCancel'
    Wait-ImageLoadOutcome (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadCanceled')) 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cancel' 0 1 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'canceled load'

    # Success.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    Open-ImageLoadConsent 'smoke-load-ok.tar'
    Invoke-Button 'PrimaryButton'
    Wait-ImageLoadOutcome (Get-ExpectedUiText (Get-ResourceValue 'ImageLoadSucceeded')) 'successful load'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'successful load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'successful load'
    $stale = (Get-ExpectedUiText (Get-ResourceValue 'ShellSnapshotStaleAfterLoad')) -split '\{0:g\}', 2
    $null = Wait-ForUi {
        $snapshot = By-Id 'SnapshotText'
        $snapshot -and $snapshot.Current.Name.Contains($stale[0]) -and
            $snapshot.Current.Name.Contains($stale[1]) -and -not $snapshot.Current.Name.Contains('failed operation')
    } 'the shell snapshot marked stale after the successful load without claiming failure'

    # The fake owner shares its synthetic image with the Pull fixture.
    $repository = 'example.invalid/podwin/pulled'
    if (By-Name $repository) { throw 'The loaded image appeared before inventory was refreshed.' }
    Invoke-Button 'ImagesRefreshButton'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $row = Wait-ForUi {
        $element = By-Name $repository
        if ($element -and (Test-VisibleBounds $element $imageList.Current.BoundingRectangle)) { $element }
    } 'loaded image row inside the refreshed inventory'
    Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'loaded image row'
    Write-Host 'PASS: image load decline, failure, cancellation, and success with one cleanup per dispatch, truthful stale status, and a new image after refresh.'
}
