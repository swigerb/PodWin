# The calculation behind Measure-Performance.ps1, without Windows, so that Test-PerformanceMeasurement.ps1 can check it.
$PerformanceMetrics = [ordered]@{
    startMilliseconds = 'Start to first usable window'
    pageChangeMilliseconds = 'Containers to Images, first visit'
    refreshMilliseconds = 'Refresh of 1,000 containers and 1,000 images'
}

# One launch: its times, or the reason why it has none. A run without every time is a failed run and gives no time at all.
function Read-PerformanceRun([string] $Path, [string] $Problem) {
    $run = [ordered]@{ error = $Problem }
    foreach ($metric in $PerformanceMetrics.Keys) { $run[$metric] = $null }
    if ($Problem) { return [pscustomobject] $run }
    try { $result = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop }
    catch {
        $run.error = "The result can't be read: $($_.Exception.Message)"
        return [pscustomobject] $run
    }
    if ($null -eq $result) {
        $run.error = 'The result is empty.'
        return [pscustomobject] $run
    }
    if ($result.PSObject.Properties['error']) {
        $run.error = "PodWin reported: $($result.error)"
        return [pscustomobject] $run
    }
    $times = @{}
    foreach ($metric in $PerformanceMetrics.Keys) {
        $value = $result.PSObject.Properties[$metric]
        $number = 0.0
        if (-not $value -or $value.Value -isnot [ValueType] -or $value.Value -is [bool] -or
            -not [double]::TryParse([string] $value.Value, [Globalization.NumberStyles]::Float,
                [cultureinfo]::InvariantCulture, [ref] $number) -or -not [double]::IsFinite($number) -or $number -le 0) {
            $run.error = "The time '$metric' is missing or not a positive number."
            return [pscustomobject] $run
        }
        $times[$metric] = $number
    }
    foreach ($metric in $PerformanceMetrics.Keys) { $run[$metric] = $times[$metric] }
    [pscustomobject] $run
}

function Get-Median([double[]] $Values) {
    $sorted = @($Values | Sort-Object)
    $middle = [Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

# The median and the slowest value of the runs that succeeded. When fewer than half did, there is no number to compare with.
function Get-PerformanceSummary([object[]] $Runs) {
    $good = @($Runs | Where-Object { -not $_.error })
    $measured = $good.Count -gt 0 -and $good.Count * 2 -ge $Runs.Count
    $metrics = [ordered]@{}
    foreach ($metric in $PerformanceMetrics.Keys) {
        $values = @($good | ForEach-Object { [double] $_.$metric })
        $metrics[$metric] = [ordered]@{
            median = if ($measured) { [Math]::Round((Get-Median $values), 1) } else { $null }
            fastest = if ($measured) { [Math]::Round(($values | Measure-Object -Minimum).Minimum, 1) } else { $null }
            slowest = if ($measured) { [Math]::Round(($values | Measure-Object -Maximum).Maximum, 1) } else { $null }
        }
    }
    [pscustomobject]@{ measured = $measured; runs = $Runs.Count; failed = $Runs.Count - $good.Count; metrics = $metrics }
}

function Format-PerformanceSummary($Summary, [string] $Title) {
    $text = { param($Value) if ($null -eq $Value) { 'not measured' } else { $Value.ToString('0.0', [cultureinfo]::InvariantCulture) + ' ms' } }
    "### $Title"
    ''
    "$($Summary.runs - $Summary.failed) of $($Summary.runs) runs succeeded."
    ''
    '| Measurement | Median | Fastest | Slowest |'
    '|---|---|---|---|'
    foreach ($metric in $PerformanceMetrics.Keys) {
        $value = $Summary.metrics[$metric]
        "| $($PerformanceMetrics[$metric]) | $(& $text $value.median) | $(& $text $value.fastest) | $(& $text $value.slowest) |"
    }
}
