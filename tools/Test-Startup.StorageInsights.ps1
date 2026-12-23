# The -StorageInsights scenario opens the Environment page on fake storage: a session disk of 5 GB that can grow to 1 TB and
# five retained sandboxes (two that can be removed, one that was partly removed, one in use and one with a link). The
# third measurement waits until it is canceled (NativeSmokeSandboxServices.MeasureSession), so the buttons can be seen
# while a measurement runs. Every measurement is traced as storage:measure, and nothing else may be dispatched.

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
    $measured = Wait-ForUi { By-Id 'EnvironmentStorageMeasured' } "$Theme time of the measurement"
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
}
