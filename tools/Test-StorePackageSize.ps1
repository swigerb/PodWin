# Fails when a Store package is larger than the limit in store-package-limits.json. Raise a limit only in a
# change that says what the extra bytes are for.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture,
    [string]$LimitFile = (Join-Path $PSScriptRoot 'store-package-limits.json')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not (Test-Path -LiteralPath $Package -PathType Leaf)) { throw "Store package not found: $Package" }
$limit = (Get-Content -LiteralPath $LimitFile -Raw | ConvertFrom-Json).$Architecture
if ($limit -isnot [long] -or $limit -le 0) { throw "No valid $Architecture limit in $LimitFile." }
$size = (Get-Item -LiteralPath $Package).Length
$text = '{0} Store package: {1:N0} bytes, limit {2:N0} bytes' -f $Architecture, $size, $limit
if ($size -gt $limit) { throw "$text. It is $('{0:N0}' -f ($size - $limit)) bytes too large." }
Write-Output "$text."
