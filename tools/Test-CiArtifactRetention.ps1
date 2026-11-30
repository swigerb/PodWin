[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Assert([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
$runs = @{}
function New-Run([int]$Id, [string]$Branch = 'main', [string]$Status = 'completed',
    [string]$Conclusion = 'success', [int]$Workflow = 10, [string]$Event = 'push') {
    $runs[[string]$Id] = [pscustomobject]@{
        id = $Id; workflow_id = $Workflow; repository = @{ full_name = 'owner/repo' }
        head_branch = $Branch; status = $Status; conclusion = $Conclusion; event = $Event; run_number = $Id
        run_attempt = 1; head_sha = "commit-$Id"
    }
}
function New-Artifact([int]$Id, [int]$Run, [string]$Name, [long]$Bytes = 100MB,
    [string]$Created = '2026-11-06T12:00:00Z', [bool]$Expired = $false) {
    [pscustomobject]@{
        id = $Id; name = $Name; size_in_bytes = $Bytes; expired = $Expired
        workflow_run = @{ id = $Run }; created_at = $Created
    }
}
function Get-Plan([object[]]$Artifacts) {
    @(& "$PSScriptRoot\Get-CiArtifactCleanupPlan.ps1" -Artifacts $Artifacts -Runs $runs `
        -WorkflowId 10 -Repository owner/repo -DefaultBranch main)
}
New-Run 1
New-Run 2
New-Run 3 -Status in_progress -Conclusion ''
New-Run 4 -Status queued -Conclusion ''
New-Run 5 -Conclusion failure
New-Run 6 -Branch feature -Event pull_request
New-Run 7 -Workflow 99
New-Run 8 -Conclusion cancelled
New-Run 9 -Branch main -Event pull_request
New-Run 10
$runs['10'].repository.full_name = 'other/repo'
$artifacts = @(
    New-Artifact 1 1 store-msixbundle
    New-Artifact 2 2 store-msixbundle -Bytes 192MB
    New-Artifact 3 2 store-package-x64
    New-Artifact 4 2 store-package-arm64
    New-Artifact 5 3 store-package-x64
    New-Artifact 6 4 store-package-arm64
    New-Artifact 7 5 store-package-x64
    New-Artifact 8 6 store-msixbundle
    New-Artifact 9 7 store-package-x64
    New-Artifact 10 2 core-test-results-x64 -Bytes 26MB
    New-Artifact 11 2 direct-win-x64
    New-Artifact 12 8 store-package-x64
    New-Artifact 13 9 store-msixbundle
    New-Artifact 14 2 store-msixbundle -Expired $true
    New-Artifact 15 10 store-package-x64
)
$plan = @(Get-Plan $artifacts)
Assert (($plan.Id -join ',') -ceq '1,3,4,8,13') 'Cleanup did not select the exact safe artifact IDs.'
Assert (($plan | Measure-Object SizeInBytes -Sum).Sum -eq 500MB) 'Cleanup byte accounting changed.'
$retained = @($artifacts | Where-Object { $_.id -notin $plan.Id })
Assert (2 -in $retained.id -and 10 -in $retained.id) 'Latest successful main bundle or test evidence was deleted.'
$settled = @($artifacts | Where-Object { $_.id -in @(1,2,3,4,10) })
$settledPlan = @(Get-Plan $settled)
$settledBytes = ($settled | Where-Object { $_.id -notin $settledPlan.Id } | Measure-Object size_in_bytes -Sum).Sum
Assert ($settledBytes -eq 218MB -and $settledBytes -lt 500MB) 'Settled managed storage exceeds the measured allowance.'
Assert (@(Get-Plan @()).Count -eq 0) 'Empty artifact inventories must remain valid.'
Assert (@(Get-Plan @($artifacts[7])).Count -eq 0) 'Without a successful main bundle, existing bundles must be preserved.'
$rerun = New-Artifact 16 1 store-msixbundle -Created '2026-11-07T12:00:00Z'
$rerunPlan = @(Get-Plan @($artifacts[0], $artifacts[1], $rerun))
Assert (($rerunPlan.Id -join ',') -ceq '1,16') 'A late rerun of an older main commit displaced the newer successful main bundle.'
New-Run 11 -Branch feature
$branchPlan = @(Get-Plan @($artifacts[1], (New-Artifact 20 11 store-msixbundle)))
Assert (($branchPlan.Id -join ',') -ceq '20') 'A successful non-default-branch push displaced the main bundle.'
Assert (@(Get-Plan @($artifacts[1], (New-Artifact 18 3 store-msixbundle),
    (New-Artifact 19 4 store-msixbundle))).Count -eq 0) 'Queued or running bundles were selected.'
$missingFailed = $false
try { Get-Plan @((New-Artifact 17 999 store-package-x64)) | Out-Null }
catch { $missingFailed = $_.Exception.Message -like '*Missing run metadata*' }
Assert $missingFailed 'Missing run metadata did not fail closed.'

$apiState = @{
    Mode = 'preview'; Deleted = [Collections.Generic.List[long]]::new(); DeleteRequests = 0; Reads = @{}
    Paginated = $false; Pages = @(@{ artifacts = $artifacts[0..6] }, @{ artifacts = $artifacts[7..14] })
}
Set-Item Function:\gh -Value ({
    $request = @($args)
    $method = $request[2]; $path = $request[3]
    $global:LASTEXITCODE = 0
    if ($method -eq 'DELETE') {
        $apiState.DeleteRequests++
        if ($apiState.Mode -eq 'delete-failure') { $global:LASTEXITCODE = 1; return }
        $apiState.Deleted.Add([long]($path.Split('/')[-1]))
        return
    }
    if ($path -eq 'repos/owner/repo') { return '{"full_name":"owner/repo","default_branch":"main"}' }
    if ($path -like '*/actions/workflows/build-and-test.yml') { return '{"id":10,"path":".github/workflows/build-and-test.yml"}' }
    if ($path -like '*/actions/artifacts?*') {
        if ($apiState.Mode -eq 'read-failure') { $global:LASTEXITCODE = 1; return }
        $apiState.Paginated = '--paginate' -in $request -and '--slurp' -in $request
        return (ConvertTo-Json -InputObject @($apiState.Pages) -Depth 8)
    }
    if ($path -match '/actions/runs/([0-9]+)$') {
        $id = $Matches[1]
        if (-not $apiState.Reads.ContainsKey($id)) { $apiState.Reads[$id] = 0 }
        $apiState.Reads[$id]++
        $run = $runs[$id] | Select-Object *
        if ($apiState.Mode -eq 'rerun' -and $id -eq '1' -and $apiState.Reads[$id] -gt 1) {
            $run.run_attempt = 2
        }
        return ($run | ConvertTo-Json -Depth 8)
    }
    throw "Unexpected GitHub request in fixture: $($request -join ' ')"
}.GetNewClosure())
function Get-EmptyPlanCleanupProblem([string]$Case, [object[]]$Pages) {
    $defaultPages = $apiState.Pages
    foreach ($apply in $false, $true) {
        $label = "$Case ($(if ($apply) { 'apply' } else { 'preview' }))"
        $apiState.Mode = if ($apply) { 'apply' } else { 'preview' }
        $apiState.Pages = $Pages; $apiState.Paginated = $false; $apiState.DeleteRequests = 0
        $apiState.Deleted.Clear()
        $global:LASTEXITCODE = 99
        $output = @()
        try {
            $output = @(if ($apply) { & "$PSScriptRoot\Remove-CiArtifacts.ps1" -Repository owner/repo -Apply }
                else { & "$PSScriptRoot\Remove-CiArtifacts.ps1" -Repository owner/repo })
        }
        catch { "$label failed: $($_.Exception.Message)"; continue }
        if ($LASTEXITCODE -ne 0) { "$label left exit code $LASTEXITCODE." }
        if (-not $apiState.Paginated) { "$label did not read the paginated inventory." }
        if ($output.Count -ne 1 -or $output[0] -cne 'Planned cleanup: 0 artifacts, 0 bytes.') {
            "$label printed '$($output -join ' | ')' instead of a zero-artifact, zero-byte summary."
        }
        if ($apiState.DeleteRequests -ne 0 -or $apiState.Deleted.Count -ne 0) {
            "$label sent $($apiState.DeleteRequests) DELETE requests."
        }
    }
    $apiState.Pages = $defaultPages
}
try {
    & "$PSScriptRoot\Remove-CiArtifacts.ps1" -Repository owner/repo | Out-Null
    Assert ($apiState.Paginated -and $apiState.Deleted.Count -eq 0) 'Preview must paginate without deleting.'
    $apiState.Mode = 'apply'
    & "$PSScriptRoot\Remove-CiArtifacts.ps1" -Repository owner/repo -Apply | Out-Null
    Assert ((($apiState.Deleted | Sort-Object) -join ',') -ceq '1,3,4,8,13') 'Production API caller deleted unexpected IDs.'
    $apiState.Mode = 'rerun'; $apiState.Deleted.Clear(); $apiState.Reads.Clear()
    & "$PSScriptRoot\Remove-CiArtifacts.ps1" -Repository owner/repo -Apply | Out-Null
    Assert ((($apiState.Deleted | Sort-Object) -join ',') -ceq '3,4,8,13') 'A rerun started after discovery was not preserved.'
    # Latest main bundle, transports of active runs, test evidence, and an expired bundle.
    $noEligible = @($artifacts | Where-Object { $_.id -in @(2,5,6,10,11,14) })
    Assert ($noEligible.Count -eq 6 -and @(Get-Plan $noEligible).Count -eq 0) 'The no-eligible inventory fixture must be nonempty and select nothing.'
    $emptyPlanProblems = @(
        Get-EmptyPlanCleanupProblem 'empty inventory' @(@{ total_count = 0; artifacts = @() })
        Get-EmptyPlanCleanupProblem 'inventory without eligible deletions' @(@{ total_count = 6; artifacts = $noEligible })
    )
    Assert ($emptyPlanProblems.Count -eq 0) "A valid empty cleanup plan must be a successful no-op: $($emptyPlanProblems -join ' ')"
    foreach ($mode in 'read-failure', 'delete-failure') {
        $apiState.Mode = $mode; $apiState.Deleted.Clear()
        $failed = $false
        try { & "$PSScriptRoot\Remove-CiArtifacts.ps1" -Repository owner/repo -Apply | Out-Null }
        catch { $failed = $_.Exception.Message -like 'GitHub API * failed:*' }
        Assert ($failed -and $apiState.Deleted.Count -eq 0) "API $mode did not stop safely."
    }
}
finally { Remove-Item Function:\gh; $global:LASTEXITCODE = 0 }

$workflow = Get-Content "$PSScriptRoot\..\.github\workflows\build-and-test.yml" -Raw
Assert ($workflow -match 'name: store-package-\$\{\{ matrix\.architecture \}\}[\s\S]*?retention-days: 1\b') 'Transport artifacts need one-day fallback retention.'
Assert ($workflow -match "if: github.event_name == 'push' && github.ref == 'refs/heads/main'\s+with:\s+name: store-msixbundle") 'PR bundles must be validated without being retained.'
Assert ($workflow -match 'name: core-test-results-\$\{\{ matrix\.architecture \}\}[\s\S]*?retention-days: 14\b') 'Test evidence retention changed.'
Assert ($workflow -match 'run: \.\\tools\\Test-CiArtifactRetention.ps1') 'Policy regression checks are not wired into CI.'
$maintenance = Get-Content "$PSScriptRoot\..\.github\workflows\artifact-retention.yml" -Raw
function Assert-CleanupRunner([string]$Workflow) {
    $runners = [regex]::Matches($Workflow, '(?m)^[ \t]*(?:runs-on|''runs-on''|"runs-on")[ \t]*:([^\r\n]*)')
    Assert ($runners.Count -eq 1 -and
        $runners[0].Value -ceq '    runs-on: windows-latest') `
        'Cleanup must use GitHub-hosted windows-latest without runner variables or self-hosted labels.'
}
Assert-CleanupRunner $maintenance
$runnerMutations = @(
    '    runs-on: ${{ fromJSON(vars.PODWIN_CI_RUNNER || ''"ubuntu-latest"'') }}'
    '    runs-on: ${{ fromJSON(vars.PODWIN_CI_RUNNER || ''["self-hosted","Windows","X64","podwin-ci"]'') }}'
    '    runs-on: ${{ vars.PODWIN_CI_RUNNER }}'
    '    runs-on: ${{ matrix.runner }}'
    '    runs-on: [self-hosted, Windows, X64]'
    '    runs-on: [self-hosted, Windows, ARM64, podwin-ci]'
    '    runs-on: [self-hosted, Windows, X64, podwin-ci, ubuntu-latest]'
    '    runs-on: [self-hosted, windows, X64, podwin-ci]'
    "    runs-on:`n      - self-hosted`n      - Windows`n      - X64"
    "    runs-on: windows-latest`n    runs-on: ubuntu-latest"
    "    runs-on: windows-latest`n    'runs-on': ubuntu-latest"
    "    runs-on: windows-latest`n    `"runs-on`": ubuntu-latest"
    "    runs-on: windows-latest`n  fallback:`n    runs-on: ubuntu-latest"
    ''
)
foreach ($replacement in $runnerMutations) {
    $mutated = $maintenance.Replace('    runs-on: windows-latest', $replacement)
    Assert ($mutated -cne $maintenance) 'Runner mutation did not change the actual workflow.'
    $refused = $false
    try { Assert-CleanupRunner $mutated }
    catch { $refused = $_.Exception.Message -like 'Cleanup must use GitHub-hosted*' }
    Assert $refused "Unsafe cleanup runner mutation was accepted: $replacement"
}
Assert ($maintenance -match 'workflow_run:' -and $maintenance -match 'types: \[completed\]') 'Cleanup must follow completed validation runs.'
Assert ($maintenance -match 'schedule:' -and $maintenance -match 'workflow_dispatch:') 'Cleanup recovery triggers are missing.'
Assert ($maintenance -match 'ref: \$\{\{ github\.workflow_sha \}\}' -and $maintenance -notmatch 'head_sha|pull_request_target:') 'Privileged cleanup must never check out PR code.'
Assert ($maintenance -match 'actions: write' -and $maintenance -match 'Remove-CiArtifacts.ps1 -Repository \$env:GITHUB_REPOSITORY -Apply') 'Maintenance permissions or application wiring are missing.'
Write-Output "CI artifact retention passed: exact deletions, protected evidence, active/failing runs, reruns, empty cleanup plans, byte totals, workflow wiring, and $($runnerMutations.Count) VM-only runner mutation rejections."
