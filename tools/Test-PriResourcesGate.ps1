[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Pri,
    [string]$LocalizedPri
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$checker = Join-Path $PSScriptRoot 'Test-PriResources.ps1'
$resw = Join-Path $PSScriptRoot '..\src\PodWin.App\Strings\en-US\Resources.resw'
& $checker -Pri $Pri
$scratch = Join-Path $PSScriptRoot "..\artifacts\pri-gate-$(([guid]::NewGuid()).ToString('N'))"
New-Item $scratch -ItemType Directory | Out-Null
try {
    [xml]$reswXml = Get-Content -LiteralPath (Resolve-Path -LiteralPath $resw).Path -Raw
    $data = @($reswXml.SelectNodes('root/data'))
    $firstKey = $data[0].GetAttribute('name')
    $cases = @(
        @{ Name = 'ChangedValue'; Expected = "PRI value differs for en-US resource: $([regex]::Escape($firstKey))$" }
        @{ Name = 'ExtraKey'; Expected = 'PRI is missing resource: PodWinGateMissingKey$' }
        @{ Name = 'RemovedKey'; Expected = 'PRI has \d+ app resources; en-US Resources\.resw has \d+\.$' }
        @{ Name = 'CorruptPri'; Expected = 'makepri dump failed with exit code' }
    )
    if ($LocalizedPri) {
        $cases += @{ Name = 'LocalizedCandidate'; Expected = 'PRI has unapproved candidate for resource: \S+$' }
    }
    foreach ($case in $cases) {
        $reswCopy = Join-Path $scratch "$($case.Name).resw"
        $copy = [xml]$reswXml.Clone()
        switch ($case.Name) {
            'ChangedValue' {
                $value = $copy.SelectNodes('root/data')[0].SelectSingleNode('value')
                $value.InnerText = "$($value.InnerText) (changed)"
            }
            'ExtraKey' {
                $newData = $copy.CreateElement('data')
                $null = $newData.SetAttribute('name', 'PodWinGateMissingKey')
                $null = $newData.SetAttribute('xml:space', 'preserve')
                $newValue = $copy.CreateElement('value')
                $newValue.InnerText = 'Gate'
                $null = $newData.AppendChild($newValue)
                $null = $copy.DocumentElement.AppendChild($newData)
            }
            'RemovedKey' {
                $last = @($copy.SelectNodes('root/data')) | Select-Object -Last 1
                $null = $copy.DocumentElement.RemoveChild($last)
            }
        }
        $copy.Save($reswCopy)
        $failure = $null
        if ($case.Name -eq 'CorruptPri') {
            $corrupt = Join-Path $scratch 'corrupt.pri'
            [IO.File]::WriteAllBytes($corrupt, [Text.Encoding]::Unicode.GetBytes('not a resource index'))
            try { & $checker -Pri $corrupt -Resw $resw }
            catch { $failure = $_.Exception.Message }
        }
        elseif ($case.Name -eq 'LocalizedCandidate') {
            try { & $checker -Pri $LocalizedPri -Resw $resw }
            catch { $failure = $_.Exception.Message }
        }
        else {
            try { & $checker -Pri $Pri -Resw $reswCopy }
            catch { $failure = $_.Exception.Message }
        }
        if (-not $failure -or $failure -notmatch $case.Expected) {
            throw "Gate failed mutation $($case.Name): $failure"
        }
        Write-Output "Rejected mutation: $($case.Name)"
    }
    # The CorruptPri case leaves makepri's failure code behind; the GitHub Actions pwsh wrapper exits with it.
    $global:LASTEXITCODE = 0
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
