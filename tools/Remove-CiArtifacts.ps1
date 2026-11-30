[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')][string]$Repository,
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Invoke-GhApi([string]$Path, [switch]$Paginate, [string]$Method = 'GET') {
    $arguments = @('api', '--method', $Method, $Path)
    if ($Paginate) { $arguments += @('--paginate', '--slurp') }
    $json = & gh @arguments
    if ($LASTEXITCODE -ne 0) { throw "GitHub API $Method failed: $Path" }
    if ($Method -ne 'DELETE') { $json | ConvertFrom-Json }
}

$repositoryInfo = Invoke-GhApi "repos/$Repository"
$workflow = Invoke-GhApi "repos/$Repository/actions/workflows/build-and-test.yml"
if ($repositoryInfo.full_name -ine $Repository -or $workflow.path -cne '.github/workflows/build-and-test.yml') {
    throw 'Unexpected repository or workflow identity.'
}
$artifacts = @(Invoke-GhApi "repos/$Repository/actions/artifacts?per_page=100" -Paginate |
    ForEach-Object { $_.artifacts })
$runs = @{}
$names = @('store-package-x64', 'store-package-arm64', 'store-msixbundle')
foreach ($id in @($artifacts | Where-Object { -not $_.expired -and $_.name -cin $names } |
    ForEach-Object { $_.workflow_run.id } | Sort-Object -Unique)) {
    $runs[[string]$id] = Invoke-GhApi "repos/$Repository/actions/runs/$id"
}
$plan = @(& "$PSScriptRoot\Get-CiArtifactCleanupPlan.ps1" -Artifacts $artifacts -Runs $runs `
    -WorkflowId $workflow.id -Repository $Repository -DefaultBranch $repositoryInfo.default_branch)
$plannedBytes = if ($plan.Count -eq 0) { 0 } else { ($plan | Measure-Object SizeInBytes -Sum).Sum }
Write-Output "Planned cleanup: $($plan.Count) artifacts, $plannedBytes bytes."
if (-not $Apply) {
    $plan
    return
}
foreach ($group in @($plan | Group-Object RunId)) {
    $original = $runs[$group.Name]
    $current = Invoke-GhApi "repos/$Repository/actions/runs/$($group.Name)"
    if ($current.status -ne 'completed' -or $current.run_attempt -ne $original.run_attempt -or
        $current.conclusion -ne $original.conclusion -or $current.workflow_id -ne $workflow.id -or
        $current.repository.full_name -ine $Repository -or $current.head_sha -cne $original.head_sha) {
        Write-Warning "Run $($group.Name) changed; preserving its artifacts."
        continue
    }
    foreach ($artifact in $group.Group) {
        Invoke-GhApi "repos/$Repository/actions/artifacts/$($artifact.Id)" -Method DELETE
        Write-Output "Deleted $($artifact.Id) ($($artifact.Name)): $($artifact.Reason)."
    }
}
