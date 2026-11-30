[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Parent,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+$')][string]$RunId,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+$')][string]$RunAttempt,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64', 'bundle')][string]$Scope
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# A nonce also isolates repeat execution within the same job attempt.
$root = Join-Path $Parent "PodWin-Store-$RunId-$RunAttempt-$Scope-$([guid]::NewGuid())"
New-Item $root -ItemType Directory | Out-Null
foreach ($directory in 'packages', 'downloads', 'input', 'output') {
    New-Item (Join-Path $root $directory) -ItemType Directory | Out-Null
}
return $root
