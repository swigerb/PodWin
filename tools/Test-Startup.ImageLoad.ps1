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
    $loadButton = Wait-InViewport { By-Id 'ImagesLoadOpenButton' } 'Load archive button'
    # Every load result is short enough for the smallest window.
    $loadFraming = New-OutcomeFraming @('ImagesLoadOpenButton') $loadButton.Current.BoundingRectangle.Height -Short

    # Decline: the first fake pick is the OK archive, but Close must dispatch nothing.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    Open-ImageLoadConsent 'smoke-load-ok.tar'
    Invoke-Button 'CloseButton'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 0 'declined load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 0 'declined load'
    if (By-Id 'ImagesOutcome') { throw 'A declined load must not show a result notice.' }

    # Failure: the staged copy is cleaned up and the exact failure text appears.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Open-ImageLoadConsent 'smoke-load-fail.tar'
    Invoke-Button 'PrimaryButton'
    Assert-OperationOutcome 'ImagesOutcome' 'Error' (Get-OutcomeText 'ImageLoadFailedTitle') (
        ((Get-OutcomeText 'ImageLoadFailed') -f '0x80004005') + ' ' +
        (Get-OutcomeText 'ImageLoadRefreshedNoChange')) 'failed load with automatic refresh' -Framing $loadFraming
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'failed load'
    Assert-ImageLoadTraceDelta 'owned:image-load-fail' 0 1 'failed load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'failed load'
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'failed load refresh'

    # Cancel: the native load waits until Cancel load is invoked.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Open-ImageLoadConsent 'smoke-load-cancel.tar'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ImageLoadProgress' } 'the non-blocking image load progress'
    Invoke-Button 'ImageLoadCancel'
    Assert-OperationOutcome 'ImagesOutcome' 'Warning' (Get-OutcomeText 'ImageLoadCanceledTitle') (
        (Get-OutcomeText 'ImageLoadCanceled') + ' ' +
        (Get-OutcomeText 'ImageLoadRefreshedNoChange')) 'canceled load with automatic refresh' -Framing $loadFraming
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cancel' 0 1 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'canceled load'
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'canceled load refresh'

    # Success: the automatic read shows the new tag without a manual Refresh.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Open-ImageLoadConsent 'smoke-load-ok.tar'
    Invoke-Button 'PrimaryButton'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageLoadSucceeded') (
        (Get-OutcomeText 'ImageLoadRefreshedChanged') -f 1) 'successful load with automatic refresh' -Framing $loadFraming
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'successful load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'successful load'
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'successful load refresh'

    # The fake owner shares its synthetic image with the Pull fixture.
    $repository = 'example.invalid/podwin/pulled'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $row = Wait-ForUi {
        $element = By-Name $repository
        if ($element -and (Test-VisibleBounds $element $imageList.Current.BoundingRectangle)) { $element }
    } 'loaded image row inside the automatically refreshed inventory'
    Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'loaded image row'

    # A successful load whose follow-up read fails names both results, and Refresh inventory never loads again.
    $loads = Get-ImageLoadTraceCount 'owned:image-load'
    $cleanups = Get-ImageLoadTraceCount 'owned:image-load-cleanup'
    Open-ImageLoadConsent 'smoke-load-readfail.tar'
    Invoke-Button 'PrimaryButton'
    Assert-OperationOutcome 'ImagesOutcome' 'Warning' (
        (Get-OutcomeText 'OutcomeRefreshFailedTitle') -f (Get-OutcomeText 'ImageLoadSucceeded')) `
        (Get-OutcomeText 'OutcomeRefreshNeeded') 'successful load with failed refresh' -OffersRefresh -Framing $loadFraming
    Assert-FooterReportsFailedRefresh 'load'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'read-failure load'
    Assert-ImageLoadTraceDelta 'owned:image-load-cleanup' $cleanups 1 'read-failure load'
    Assert-ImageLoadTraceDelta 'owned:images-fail' 0 1 'read-failure load'
    Save-DetailsScreenshot 'image-load-refresh-failed'
    $imageReads = Get-ImageLoadTraceCount 'owned:images'
    Invoke-Button 'ImagesOutcomeRefresh'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageLoadSucceeded') `
        (Get-OutcomeText 'OutcomeRefreshed') 'load after Refresh inventory' -Framing $loadFraming
    Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'Refresh inventory after the load'
    Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'Refresh inventory after the load'
    Write-Host 'PASS: image load decline, failure, cancellation, success, and failed refresh with one cleanup per dispatch, one automatic inventory read per settled dispatch, and honest separate refresh status.'
}
