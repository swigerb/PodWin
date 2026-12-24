# The -StorageInsights scenario opens the Environment page on fake storage: a session disk of 5 GB that can grow to 1 TB and
# five retained sandboxes (two that can be removed, one that was partly removed, one in use and one with a link). The
# third measurement waits until it is canceled (NativeSmokeSandboxServices.MeasureSession), so the buttons can be seen
# while a measurement runs. Every measurement is traced as storage:measure, and the first part of the journey requires that
# nothing else is dispatched. The second part compacts fake disks (Assert-StorageCompaction): the build counts as proven, the
# fake compactor opens nothing, and every compaction is traced with its target.

function Stop-StorageInsights([string] $Name, [string] $Detail) {
    [Console]::Error.WriteLine("$Name $Detail")
    throw $Detail
}

function Get-StorageVisibleText($Element) {
    $pattern = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $pattern)) {
        return [string] $pattern.DocumentRange.GetText(-1)
    }
    return $null
}

# The sandbox IDs of the fake retained data, in the order that the card lists them after the PodWin session.
function Get-StorageSandboxIds {
    [ordered]@{
        C = '9a2b3c4d111142228333944455556666'
        A = '0f8fad5bd9cb469fa16570867728950e'
        B = '7c9e6679742540de944be07fc1f90ae7'
        D = 'b3d4e5f6222243339444a55566667777'
        E = 'c4d5e6f733334444a555b66677778888'
    }
}

function Get-StorageExpectedRows {
    $ids = Get-StorageSandboxIds
    $sessionTitle = Get-ExpectedUiText (Get-ResourceValue 'StorageSessionTitle')
    $sandboxTitle = Get-ExpectedUiText (Get-ResourceValue 'StorageSandboxTitle')
    $sizeName = Get-ExpectedUiText (Get-ResourceValue 'StorageSizeName')
    $unknownName = Get-ExpectedUiText (Get-ResourceValue 'StorageSizeNameUnknown')
    $unknownSize = Get-ExpectedUiText (Get-ResourceValue 'StorageSizeUnknown')
    $lastUsed = ((Get-ExpectedUiText (Get-ResourceValue 'RetainedSandboxCaptionLastUsed')) -split '\{0\}')[0]
    $largest = (Get-ExpectedUiText (Get-ResourceValue 'StorageCaptionMaximum')) -f '1.00 TB'
    $row = {
        param([string] $Suffix, [string] $Title, [string] $Size, [string] $Detail, [string[]] $Caption)
        $name = if ($Size -ceq $unknownSize) { $unknownName -f $Title } else { $sizeName -f $Title, $Size }
        [pscustomobject]@{
            Suffix = $Suffix; Title = $Title; Size = $Size; SizeName = $name; Detail = $Detail; Caption = $Caption
        }
    }
    $noDetail = ''
    @(
        (& $row 'Session' $sessionTitle '5.00 GB' $noDetail @($lastUsed, $largest))
        (& $row $ids.C ($sandboxTitle -f $ids.C.Substring(0, 8)) '1.00 GB' $noDetail @($lastUsed))
        (& $row $ids.A ($sandboxTitle -f $ids.A.Substring(0, 8)) '3.00 GB' $noDetail @($lastUsed))
        (& $row $ids.B ($sandboxTitle -f $ids.B.Substring(0, 8)) '516 KB' (
            Get-ExpectedUiText (Get-ResourceValue 'StoragePartial')) @($lastUsed))
        (& $row $ids.D ($sandboxTitle -f $ids.D.Substring(0, 8)) $unknownSize (
            Get-ExpectedUiText (Get-ResourceValue 'StorageReasonInUse')) @())
        (& $row $ids.E ($sandboxTitle -f $ids.E.Substring(0, 8)) $unknownSize (
            Get-ExpectedUiText (Get-ResourceValue 'StorageReasonLink')) @())
    )
}

# The total counts what was measured: 5 + 1 + 3 GB and 516 KB. The two items that could not be read are said, not added.
function Get-StorageExpectedTotal {
    ((Get-ExpectedUiText (Get-ResourceValue 'StorageTotalAtLeast')) -f '9.00 GB') + ' ' +
        ((Get-ExpectedUiText (Get-ResourceValue 'StorageNotMeasuredMany')) -f 2)
}

# The order of the rows, as the page lists them: the part of every title ID after its prefix, in tree order.
function Get-StorageRowOrder {
    $list = Wait-ForUi { By-Id 'EnvironmentStorageList' } 'the storage list'
    $prefix = 'EnvironmentStorageTitle_'
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
            ([string] $_.Current.AutomationId).StartsWith($prefix, [StringComparison]::Ordinal)
        } | ForEach-Object { ([string] $_.Current.AutomationId).Substring($prefix.Length) })
}

function Assert-StorageRow([string] $Theme, $Row) {
    $suffix = $Row.Suffix
    $label = "$Theme storage row $suffix"
    $title = Wait-InViewport { By-Id "EnvironmentStorageTitle_$suffix" } "$label title"
    $size = Wait-InViewport { By-Id "EnvironmentStorageSize_$suffix" } "$label size"
    $actualTitle = [string] $title.Current.Name
    $actualName = [string] $size.Current.Name
    $visibleSize = Get-StorageVisibleText $size
    # An item that could not be read has the size 'Not measured', never a number, and its name says so.
    if ($actualTitle -cne $Row.Title -or $actualName -cne $Row.SizeName -or
        ($null -ne $visibleSize -and $visibleSize -cne $Row.Size)) {
        Stop-StorageInsights 'StorageRowFailed;' (
            "$label showed title '$actualTitle', size '$visibleSize' and name '$actualName'; expected " +
            "'$($Row.Title)', '$($Row.Size)' and '$($Row.SizeName)'.")
    }

    $detail = By-Id "EnvironmentStorageDetail_$suffix"
    if ($Row.Detail) {
        $detail = Wait-InViewport { By-Id "EnvironmentStorageDetail_$suffix" } "$label detail"
        if ([string] $detail.Current.Name -cne $Row.Detail) {
            Stop-StorageInsights 'StorageRowDetailFailed;' (
                "$label detail was '$($detail.Current.Name)' instead of '$($Row.Detail)'.")
        }
    }
    elseif ($detail) {
        Stop-StorageInsights 'StorageRowDetailFailed;' "$label showed the detail '$($detail.Current.Name)'."
    }

    $caption = By-Id "EnvironmentStorageCaption_$suffix"
    if (@($Row.Caption).Count -gt 0) {
        $caption = Wait-InViewport { By-Id "EnvironmentStorageCaption_$suffix" } "$label caption"
        foreach ($part in @($Row.Caption)) {
            if (-not ([string] $caption.Current.Name).Contains($part)) {
                Stop-StorageInsights 'StorageRowCaptionFailed;' (
                    "$label caption was '$($caption.Current.Name)' without '$part'.")
            }
        }
    }
    elseif ($caption) {
        Stop-StorageInsights 'StorageRowCaptionFailed;' "$label showed the caption '$($caption.Current.Name)'."
    }
}

function Assert-StorageCard([string] $Theme) {
    $rows = @(Get-StorageExpectedRows)
    $expectedOrder = (@($rows | ForEach-Object { $_.Suffix })) -join ','
    $actualOrder = (@(Get-StorageRowOrder)) -join ','
    if ($actualOrder -cne $expectedOrder) {
        Stop-StorageInsights 'StorageOrderFailed;' "$Theme rows were '$actualOrder' instead of '$expectedOrder'."
    }
    foreach ($row in $rows) { Assert-StorageRow $Theme $row }

    $heading = Wait-InViewport { By-Id 'EnvironmentStorageHeading' } "$Theme storage heading"
    $expectedHeading = Get-ExpectedUiText (Get-ResourceValue 'EnvironmentStorageHeading.Text')
    if ([string] $heading.Current.Name -cne $expectedHeading) {
        Stop-StorageInsights 'StorageHeadingFailed;' "$Theme heading was '$($heading.Current.Name)'."
    }
    $null = Wait-InViewport {
        By-Name (Get-ExpectedUiText (Get-ResourceValue 'EnvironmentStorageCaption.Text'))
    } "$Theme storage caption that says nothing starts and no disk is opened"

    $expectedTotal = Get-StorageExpectedTotal
    $total = Wait-InViewport { By-Id 'EnvironmentStorageTotal' } "$Theme storage total"
    if ([string] $total.Current.Name -cne $expectedTotal) {
        Stop-StorageInsights 'StorageTotalFailed;' "$Theme total was '$($total.Current.Name)' instead of '$expectedTotal'."
    }
    $measuredPrefix = ((Get-ExpectedUiText (Get-ResourceValue 'StorageMeasured')) -split '\{0\}')[0]
    $measured = Wait-InViewport { By-Id 'EnvironmentStorageMeasured' } "$Theme time of the measurement" -PreserveFocus
    if (-not ([string] $measured.Current.Name).StartsWith($measuredPrefix, [StringComparison]::Ordinal)) {
        Stop-StorageInsights 'StorageMeasuredFailed;' "$Theme measured line was '$($measured.Current.Name)'."
    }
    foreach ($absent in @('EnvironmentStorageNotMeasured', 'EnvironmentStorageSandboxNote')) {
        if (By-Id $absent) { Stop-StorageInsights 'StorageStateFailed;' "$Theme showed $absent next to measured sizes." }
    }
}

function Select-StoragePage([string] $Theme) {
    Set-DialogAppearance $Theme
    Select-Navigation 'NavigateEnvironment' "Environment destination ($Theme)"
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $total = By-Id 'EnvironmentStorageTotal'
        if ($title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;") -and $total) { $total }
    } "$Theme Environment page with its measured storage"
}

# Measure again is off and Cancel is on while a measurement runs, Cancel keeps the earlier sizes and says so, and the next
# measurement that finishes closes that result. Enter on the focused button measures as well.
function Assert-StorageMeasureAgain {
    $measureName = Get-ExpectedUiText (Get-ResourceValue 'EnvironmentStorageMeasure.Content')
    $cancelName = Get-ExpectedUiText (Get-ResourceValue 'EnvironmentStorageCancel.AutomationProperties.Name')
    $measure = Wait-InViewport { By-Id 'EnvironmentStorageMeasure' } 'Measure again'
    $cancel = Wait-InViewport { By-Id 'EnvironmentStorageCancel' } 'Cancel measuring'
    if ([string] $measure.Current.Name -cne $measureName -or -not $measure.Current.IsEnabled) {
        Stop-StorageInsights 'StorageMeasureButtonFailed;' (
            "Measure again was '$($measure.Current.Name)', enabled=$($measure.Current.IsEnabled).")
    }
    if ([string] $cancel.Current.Name -cne $cancelName -or $cancel.Current.IsEnabled) {
        Stop-StorageInsights 'StorageCancelButtonFailed;' (
            "Cancel was '$($cancel.Current.Name)', enabled=$($cancel.Current.IsEnabled), although nothing runs.")
    }
    if (By-Id 'EnvironmentStorageProgress') {
        Stop-StorageInsights 'StorageProgressFailed;' 'The progress was shown while nothing ran.'
    }

    $before = Get-ImageLoadTraceCount 'storage:measure'
    Invoke-Button 'EnvironmentStorageMeasure'
    $progress = Wait-ForUi { By-Id 'EnvironmentStorageProgress' } 'the storage measurement in progress'
    $expectedProgress = Get-ExpectedUiText (Get-ResourceValue 'StorageMeasuring')
    if ([string] $progress.Current.Name -cne $expectedProgress) {
        Stop-StorageInsights 'StorageProgressFailed;' "The progress said '$($progress.Current.Name)'."
    }
    $null = Wait-ForUi {
        $measureNow = By-Id 'EnvironmentStorageMeasure'
        $cancelNow = By-Id 'EnvironmentStorageCancel'
        if ($measureNow -and $cancelNow -and -not $measureNow.Current.IsEnabled -and $cancelNow.Current.IsEnabled) { $true }
    } 'Measure again off and Cancel on while a measurement runs'
    Assert-ImageLoadTraceDelta 'storage:measure' $before 1 'Measure again'

    Invoke-Button 'EnvironmentStorageCancel'
    $null = Wait-ForUi { -not (By-Id 'EnvironmentStorageProgress') } 'the canceled measurement to end'
    $null = Wait-InViewport { By-Id 'EnvironmentStorageOutcome' } 'the canceled measurement result'
    Assert-OperationOutcome 'EnvironmentStorageOutcome' 'Warning' (Get-OutcomeText 'StorageMeasureCanceledTitle') `
        (Get-OutcomeText 'StorageMeasureCanceledStale') 'canceled storage measurement'
    Save-DetailsScreenshot 'environment-storage-canceled'
    # The earlier sizes stay, and Measure again is on again.
    Assert-StorageCard 'Canceled'
    $null = Wait-ForUi {
        $measureNow = By-Id 'EnvironmentStorageMeasure'
        $cancelNow = By-Id 'EnvironmentStorageCancel'
        if ($measureNow -and $cancelNow -and $measureNow.Current.IsEnabled -and -not $cancelNow.Current.IsEnabled) { $true }
    } 'Measure again on and Cancel off after the cancel'

    Invoke-Button 'EnvironmentStorageMeasure'
    $null = Wait-ForUi { -not (By-Id 'EnvironmentStorageOutcome') } 'the canceled result to close after a measurement that finished'
    Assert-ImageLoadTraceDelta 'storage:measure' $before 2 'Measure again after the cancel'
    Assert-StorageCard 'Measured again'

    $measure = Wait-InViewport { By-Id 'EnvironmentStorageMeasure' } 'Measure again for the keyboard'
    $measure.SetFocus()
    Assert-FocusedId 'EnvironmentStorageMeasure' 'Measure again before Enter'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-ImageLoadTraceDelta 'storage:measure' $before 3 'Enter on Measure again'
    Write-Host 'PASS: Measure again is off and Cancel is on while a measurement runs; Cancel keeps the earlier sizes and says so; the next measurement closes that result; Enter measures.'
}

function Assert-StorageInsightsJourney {
    Initialize-KeyboardInput
    foreach ($theme in 'Light', 'Dark') {
        $script:phase = "$theme storage card"
        Select-StoragePage $theme
        Assert-StorageCard $theme
        $null = Wait-InViewport { By-Id 'EnvironmentStorageHeading' } "$theme storage heading for the screenshot"
        Save-DetailsScreenshot "environment-storage-$($theme.ToLowerInvariant())"
    }
    # One measurement per visit of the page, and nothing else: no discovery, no inventory read, no mutation.
    Assert-ImageLoadTraceDelta 'storage:measure' 0 2 'the Light and Dark visits'
    Assert-Calls 0 "$startupTrace,storage:measure,storage:measure"

    $script:phase = 'storage measure again, cancel and keyboard'
    Assert-StorageMeasureAgain
    Assert-Calls 0 ("$startupTrace," + ((@('storage:measure') * 5) -join ','))
    Write-Host 'PASS: the Storage card showed the PodWin session and five retained sandboxes with sizes, reasons and an honest total in Light and Dark; every measurement was read-only.'

    $script:phase = 'storage compaction'
    Assert-StorageCompaction
}

# ----- compaction -----
# The fake disks are the session's, of 5.00 GB, and the disks of the sandboxes C (1,023 MB) and A (2.99 GB). The fake
# compactor opens nothing, and it runs four times in this order: the first one reports 35 percent and waits until it is
# canceled, the second gives back 1.5 GB of the session's disk, the third finds nothing to give back, and the fourth finds
# that another program has the disk open. Every check asks WSLc once, and every compaction is traced with its target.

function Get-StorageSessionDiskText {
    $root = if ($script:NativeSmokeChannel -eq 'Store') {
        '%USERPROFILE%\.podwin\PodWin.Sessions.Store'
    }
    else {
        '%LOCALAPPDATA%\PodWin.Sessions.Direct'
    }
    "$root\storage\storage.vhdx"
}

# The trace after $Steps of the compaction journey, which are: the declined review of the session's disk; the session's
# compaction that is canceled; the session's compaction that gives back space; the compaction of C that frees nothing; and
# the compaction of A that is refused. A compaction that was not refused measures again afterwards.
function Get-StorageCompactionTrace([string] $Prior, [int] $Steps) {
    $ids = Get-StorageSandboxIds
    $check = ',gate:Discover,info'
    $parts = @(
        $check,
        ($check + $check + ',compact:session,storage:measure'),
        ($check + $check + ',compact:session,storage:measure'),
        ($check + $check + ",compact:$($ids.C),storage:measure"),
        ($check + $check + ",compact:$($ids.A)")
    )
    $trace = $Prior
    for ($index = 0; $index -lt $Steps; $index++) { $trace += $parts[$index] }
    $trace
}

function Get-StorageCompactionExpected {
    $ids = Get-StorageSandboxIds
    $text = { param([string] $Key) Get-ExpectedUiText (Get-ResourceValue $Key) }
    $target = @{
        Session = & $text 'StorageCompactTargetSession'
        C = (& $text 'StorageCompactTargetSandbox') -f $ids.C.Substring(0, 8)
        A = (& $text 'StorageCompactTargetSandbox') -f $ids.A.Substring(0, 8)
    }
    $size = { param([string] $Formatted, [long] $Bytes) (& $text 'RetainedSandboxValueSize') -f $Formatted, $Bytes }
    $explanation = & $text 'StorageCompactExplanation'
    $review = {
        param($Target, $Disk, $Size)
        [pscustomobject]@{
            Title = (& $text 'StorageCompactTitle') -f $Target
            Fields = @(
                [pscustomobject]@{ Label = & $text 'StorageCompactFieldDisk'; Value = $Disk }
                [pscustomobject]@{ Label = & $text 'StorageCompactFieldSize'; Value = $Size }
                # The last use depends on the time zone and the culture of the PC, so it is only required to be there.
                [pscustomobject]@{ Label = & $text 'RetainedSandboxFieldLastUsed'; Value = $null }
            )
            Explanation = $explanation
        }
    }
    $sessionTitle = & $text 'StorageSessionTitle'
    $banner = {
        param([string] $Severity, [string] $Title, [string] $Message)
        [pscustomobject]@{ Severity = $Severity; Title = $Title; Message = $Message }
    }
    $offered = [ordered]@{}
    $offered['Session'] = (& $text 'StorageCompactName') -f $target.Session
    $offered[$ids.C] = (& $text 'StorageCompactName') -f $target.C
    $offered[$ids.A] = (& $text 'StorageCompactName') -f $target.A

    [pscustomobject]@{
        Offered = $offered
        NotOffered = @($ids.B, $ids.D, $ids.E)
        HelpText = & $text 'EnvironmentStorageCompact.AutomationProperties.HelpText'
        CancelName = & $text 'EnvironmentStorageCompactCancel.AutomationProperties.Name'
        Primary = & $text 'StorageCompactPrimary'
        Close = & $text 'AgentSandboxConsentCancel'
        SessionReview = & $review $target.Session (Get-StorageSessionDiskText) (& $size '5.00 GB' 5368709120)
        CReview = & $review $target.C ((Get-RetainedStorageFolderText $ids.C) + '\storage\storage.vhdx') (& $size '1,023 MB' 1073737728)
        AReview = & $review $target.A ((Get-RetainedStorageFolderText $ids.A) + '\storage\storage.vhdx') (& $size '2.99 GB' 3221221376)
        Running = (& $text 'StorageCompactRunningPercent') -f $target.Session, 35
        Declined = & $banner 'Informational' (& $text 'StorageCompactCanceledTitle') (& $text 'StorageCompactDeclinedDetail')
        Canceled = & $banner 'Warning' (& $text 'StorageCompactCanceledTitle') (
            (& $text 'StorageCompactCanceledUnchanged') -f $target.Session, '5.00 GB')
        Freed = & $banner 'Success' (& $text 'StorageCompactFreedTitle') (
            (& $text 'StorageCompactFreedDetail') -f $target.Session, '5.00 GB', '3.50 GB', '1.50 GB')
        Nothing = & $banner 'Warning' (& $text 'StorageCompactNothingTitle') (
            (& $text 'StorageCompactNothingDetail') -f $target.C, '1,023 MB')
        Refused = & $banner 'Warning' (& $text 'StorageCompactRefusedTitle') (
            (& $text 'StorageCompactRefusedInUse') -f $target.A, 0)
        SessionSizeAfter = [pscustomobject]@{
            Name = (& $text 'StorageSizeName') -f $sessionTitle, '3.50 GB'
            Total = ((& $text 'StorageTotalAtLeast') -f '7.50 GB') + ' ' + ((& $text 'StorageNotMeasuredMany') -f 2)
        }
    }
}

# The keyboard way: the control gets the focus, and the key is pressed on it.
function Send-StorageKey([string] $Id, [uint16] $Key, [string] $Description) {
    $element = Wait-InViewport { By-Id $Id } $Description
    Show-Element $element
    Assert-FocusedId $Id $Description
    Send-Chord ([uint16[]] @()) $Key
}

function Wait-StorageName([string] $Id, [string] $Expected, [string] $Description) {
    # Wait-InViewport runs the block below in a scope below its own, and it has variables named $state and $element, so the
    # block uses names that it does not have.
    $seen = [pscustomobject]@{ Actual = 'not found' }
    try {
        # The text has to be in view, not only in the UI Automation tree, which also returns text that is cut off. The focus
        # stays where it is: the journey checks it right after.
        $null = Wait-InViewport {
            try {
                $found = By-Id $Id
                if ($found) {
                    $seen.Actual = [string] $found.Current.Name
                    if ($seen.Actual -ceq $Expected) { $found }
                }
            }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        } $Description -PreserveFocus
    }
    catch {
        Stop-StorageInsights 'StorageCompactionTextFailed;' "$Description was '$($seen.Actual)' instead of '$Expected', or was not wholly in view."
    }
}

# Compact is offered for the session and for the sandboxes with a disk that was measured (C and A), and never for the
# sandbox that was partly removed or the two that could not be measured. Each button says which disk it compacts. The Cancel
# of a compaction is there but off, and nothing says that compaction is off.
function Assert-StorageCompactionOffered($Expected) {
    foreach ($suffix in $Expected.Offered.Keys) {
        $button = Wait-InViewport { By-Id "EnvironmentStorageCompact_$suffix" } "the Compact button of $suffix"
        if ([string] $button.Current.Name -cne $Expected.Offered[$suffix] -or -not $button.Current.IsEnabled -or
            [string] $button.Current.HelpText -cne $Expected.HelpText) {
            Stop-StorageInsights 'StorageCompactionButtonFailed;' (
                "The Compact button of $suffix was '$($button.Current.Name)' (enabled=$($button.Current.IsEnabled)) with the description " +
                "'$($button.Current.HelpText)'.")
        }
    }
    foreach ($suffix in $Expected.NotOffered) {
        if (By-Id "EnvironmentStorageCompact_$suffix") {
            Stop-StorageInsights 'StorageCompactionOfferedFailed;' "A Compact button was offered for $suffix, which has no disk to compact."
        }
    }
    $cancel = Wait-InViewport { By-Id 'EnvironmentStorageCompactCancel' } 'Cancel compaction'
    if ([string] $cancel.Current.Name -cne $Expected.CancelName -or $cancel.Current.IsEnabled) {
        Stop-StorageInsights 'StorageCompactionCancelFailed;' (
            "Cancel compaction was '$($cancel.Current.Name)', enabled=$($cancel.Current.IsEnabled), although nothing runs.")
    }
    foreach ($absent in @('EnvironmentStorageCompactionOff', 'EnvironmentStorageCompactStatus', 'EnvironmentStorageCompactProgress')) {
        if (By-Id $absent) { Stop-StorageInsights 'StorageCompactionStateFailed;' "$absent was shown while compaction is on and nothing runs." }
    }
}

# The one review: the disk (the path of its folder, never the user name), its size on disk now and its last use, the sentence
# that PodWin ends nothing for this, Compact, and Cancel as the default. Nothing says that something is deleted.
function Assert-StorageCompactionReview([string] $Theme, $Review, $Expected) {
    $script:phase = "storage compaction review ($Theme)"
    $null = Wait-ForUi { Visible-Name $Review.Title } "$Theme compaction review title"
    Assert-ConsentTone 'Compaction review'
    Assert-DialogGeometry 'Compaction review' $Theme -Ids @(
        'ConsentFieldValue0', 'ConsentFieldValue1', 'ConsentFieldValue2', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    for ($index = 0; $index -lt $Review.Fields.Count; $index++) {
        $field = $Review.Fields[$index]
        $label = Wait-ForUi { By-Id "ConsentFieldLabel$index" } "$Theme compaction review label $index"
        $value = Wait-ForUi { By-Id "ConsentFieldValue$index" } "$Theme compaction review value $index"
        $actual = [string] $value.Current.Name
        if ([string] $label.Current.Name -cne $field.Label -or
            ($null -ne $field.Value -and $actual -cne $field.Value) -or
            ($null -eq $field.Value -and [string]::IsNullOrWhiteSpace($actual))) {
            Stop-StorageInsights 'StorageCompactionReviewFieldFailed;' (
                "$Theme field $index was '$($label.Current.Name)': '$actual' instead of '$($field.Label)': '$($field.Value)'.")
        }
    }
    $explanation = By-Id 'ConsentExplanation'
    if (-not $explanation -or [string] $explanation.Current.Name -cne $Review.Explanation) {
        Stop-StorageInsights 'StorageCompactionReviewExplanationFailed;' "$Theme review did not give its explanation."
    }
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } "$Theme compaction review PrimaryButton"
    $close = Wait-ForUi { By-Id 'CloseButton' } "$Theme compaction review CloseButton"
    if ([string] $primary.Current.Name -cne $Expected.Primary -or [string] $close.Current.Name -cne $Expected.Close) {
        Stop-StorageInsights 'StorageCompactionReviewButtonsFailed;' (
            "$Theme review buttons were '$($primary.Current.Name)' and '$($close.Current.Name)'.")
    }
    # Compaction deletes nothing, so there is no tag of what the action does above the fields, and no description.
    if (By-Id 'ConsentConsequence') {
        Stop-StorageInsights 'StorageCompactionReviewTagFailed;' "$Theme review showed a consequence line for an action that deletes nothing."
    }
}

# While a compaction runs, Measure again and every Compact button are off, Cancel compaction is on and has the focus, the
# status says what runs with the percentage that the fake reports, and the progress bar shows it.
function Assert-StorageCompactionRunning($Expected) {
    Wait-StorageName 'EnvironmentStorageCompactStatus' $Expected.Running 'the status of the compaction at 35 percent'
    $bar = Wait-InViewport { By-Id 'EnvironmentStorageCompactProgress' } 'the progress bar of the compaction' -PreserveFocus
    $range = $bar.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
    if ($range.Current.Value -ne 35) {
        Stop-StorageInsights 'StorageCompactionProgressFailed;' "The progress bar showed $($range.Current.Value) instead of 35."
    }
    $null = Wait-ForUi {
        $measure = By-Id 'EnvironmentStorageMeasure'
        $cancel = By-Id 'EnvironmentStorageCompactCancel'
        if ($measure -and $cancel -and -not $measure.Current.IsEnabled -and $cancel.Current.IsEnabled) { $true }
    } 'Measure again off and Cancel compaction on while a compaction runs'
    foreach ($suffix in $Expected.Offered.Keys) {
        $button = By-Id "EnvironmentStorageCompact_$suffix"
        if (-not $button -or $button.Current.IsEnabled) {
            Stop-StorageInsights 'StorageCompactionBusyFailed;' "The Compact button of $suffix was not off while a compaction runs."
        }
    }
    Assert-FocusedId 'EnvironmentStorageCompactCancel' 'Cancel compaction focus while a compaction runs'
}

function Assert-StorageCompaction {
    $expected = Get-StorageCompactionExpected
    $ids = Get-StorageSandboxIds
    $prior = "$startupTrace," + ((@('storage:measure') * 5) -join ',')
    $step = 0

    $script:phase = 'storage compaction: what is offered'
    Assert-StorageCompactionOffered $expected
    Assert-Calls 0 (Get-StorageCompactionTrace $prior $step)

    # The review of the session's disk is declined by the default, and nothing is opened.
    $script:phase = 'storage compaction: the review, declined by default'
    Send-StorageKey 'EnvironmentStorageCompact_Session' 0x0D 'Compact the session'
    Assert-StorageCompactionReview 'Dark' $expected.SessionReview $expected
    Save-DetailsScreenshot 'environment-storage-compact-review'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-OperationOutcome 'EnvironmentStorageOutcome' $expected.Declined.Severity $expected.Declined.Title $expected.Declined.Message 'declined compaction review'
    $step++
    Assert-Calls 0 (Get-StorageCompactionTrace $prior $step)
    Assert-FocusedId 'EnvironmentStorageCompact_Session' 'the Compact button of the session after the declined review'

    # The first compaction reports 35 percent and waits. Cancel asks Windows to end it, and the disk keeps its data.
    $script:phase = 'storage compaction: canceled while it runs'
    Send-StorageKey 'EnvironmentStorageCompact_Session' 0x0D 'Compact the session'
    $null = Wait-ForUi { Visible-Name $expected.SessionReview.Title } 'the review of the session'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'the Compact button of the review'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-StorageCompactionRunning $expected
    Save-DetailsScreenshot 'environment-storage-compact-running'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-OperationOutcome 'EnvironmentStorageOutcome' $expected.Canceled.Severity $expected.Canceled.Title $expected.Canceled.Message 'canceled compaction'
    $step++
    Assert-Calls 0 (Get-StorageCompactionTrace $prior $step)
    Assert-FocusedId 'EnvironmentStorageCompact_Session' 'the Compact button of the session after the canceled compaction'

    # The second compaction gives back 1.5 GB. The card measures again, and the session is smaller.
    $script:phase = 'storage compaction: space given back'
    Send-StorageKey 'EnvironmentStorageCompact_Session' 0x0D 'Compact the session'
    $null = Wait-ForUi { Visible-Name $expected.SessionReview.Title } 'the review of the session'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'the Compact button of the review'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-OperationOutcome 'EnvironmentStorageOutcome' $expected.Freed.Severity $expected.Freed.Title $expected.Freed.Message 'compaction that freed space'
    $step++
    Assert-Calls 0 (Get-StorageCompactionTrace $prior $step)
    Wait-StorageName 'EnvironmentStorageSize_Session' $expected.SessionSizeAfter.Name 'the size of the session after the compaction'
    Wait-StorageName 'EnvironmentStorageTotal' $expected.SessionSizeAfter.Total 'the total after the compaction'
    Assert-FocusedId 'EnvironmentStorageCompact_Session' 'the Compact button of the session after the compaction'
    Save-DetailsScreenshot 'environment-storage-compact-done'

    # A compaction that finds nothing to give back says so.
    $script:phase = 'storage compaction: nothing could be freed'
    Send-StorageKey "EnvironmentStorageCompact_$($ids.C)" 0x0D 'Compact the sandbox C'
    Assert-StorageCompactionReview 'Dark' $expected.CReview $expected
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'the Compact button of the review'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-OperationOutcome 'EnvironmentStorageOutcome' $expected.Nothing.Severity $expected.Nothing.Title $expected.Nothing.Message 'compaction that freed nothing'
    $step++
    Assert-Calls 0 (Get-StorageCompactionTrace $prior $step)

    # A disk that another program has open is refused, and the refusal says why.
    $script:phase = 'storage compaction: a disk in use'
    Send-StorageKey "EnvironmentStorageCompact_$($ids.A)" 0x0D 'Compact the sandbox A'
    Assert-StorageCompactionReview 'Dark' $expected.AReview $expected
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'the Compact button of the review'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Assert-OperationOutcome 'EnvironmentStorageOutcome' $expected.Refused.Severity $expected.Refused.Title $expected.Refused.Message 'refused compaction'
    $step++
    Assert-Calls 0 (Get-StorageCompactionTrace $prior $step)
    Write-Host "PASS: compaction was offered for the session and the two sandboxes with a disk; the review defaulted to Cancel and opened nothing; Cancel ended a running compaction and kept the disk; space was given back and the card measured again; nothing to free and a disk in use said so; the fake recorded exactly: $(Get-StorageCompactionTrace $prior $step)"
}
