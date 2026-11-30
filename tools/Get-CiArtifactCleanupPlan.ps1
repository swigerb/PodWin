[CmdletBinding()]
param(
    [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Artifacts,
    [Parameter(Mandatory)][hashtable]$Runs,
    [Parameter(Mandatory)][long]$WorkflowId,
    [Parameter(Mandatory)][string]$Repository,
    [Parameter(Mandatory)][string]$DefaultBranch
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$transports = @('store-package-x64', 'store-package-arm64')
$completed = @(
    foreach ($artifact in $Artifacts) {
        if ($artifact.expired -or $artifact.name -cnotin ($transports + 'store-msixbundle')) { continue }
        $key = [string]$artifact.workflow_run.id
        if (-not $Runs.ContainsKey($key)) { throw "Missing run metadata for artifact $($artifact.id)." }
        $run = $Runs[$key]
        if ($run.id -ne $artifact.workflow_run.id) { throw 'Artifact and run identities differ.' }
        if ($run.repository.full_name -ine $Repository -or $run.workflow_id -ne $WorkflowId) { continue }
        if ($run.status -eq 'completed') { $artifact }
    }
)
$protected = $completed | Where-Object {
    $run = $Runs[[string]$_.workflow_run.id]
    $_.name -ceq 'store-msixbundle' -and $run.head_branch -ceq $DefaultBranch -and
        $run.event -eq 'push' -and $run.conclusion -eq 'success'
} | Sort-Object @{ Expression = { [long]$Runs[[string]$_.workflow_run.id].run_number }; Descending = $true },
    @{ Expression = { [datetimeoffset]$_.created_at }; Descending = $true } | Select-Object -First 1

if (-not $protected -and @($completed | Where-Object name -CEQ 'store-msixbundle').Count) {
    Write-Warning 'No successful default-branch bundle is available; preserving all bundles.'
}
foreach ($artifact in $completed) {
    $run = $Runs[[string]$artifact.workflow_run.id]
    $reason = if ($artifact.name -cin $transports -and $run.conclusion -eq 'success') {
        'Completed successful run transport'
    } elseif ($artifact.name -ceq 'store-msixbundle' -and $protected -and $artifact.id -ne $protected.id) {
        'Superseded bundle; latest successful default-branch bundle preserved'
    } else { continue }
    [pscustomobject]@{
        Id = [long]$artifact.id
        Name = $artifact.name
        SizeInBytes = [long]$artifact.size_in_bytes
        RunId = [long]$run.id
        Reason = $reason
    }
}
