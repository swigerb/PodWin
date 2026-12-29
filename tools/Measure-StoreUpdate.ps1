<#
.SYNOPSIS
Calculates how much an update from one Store package to another downloads.
.DESCRIPTION
Windows compares AppxBlockMap.xml of both packages and downloads only the 64 KB blocks that changed. This script adds up the
compressed size of those blocks. It reads the two packages and changes nothing. A real download is a little larger, because
it also contains the signature and the package metadata.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Previous,
    [Parameter(Mandatory)][string] $Package,
    [ValidateRange(0, 100)][int] $Largest = 8,
    # Gives lines for a release summary instead of an object.
    [switch] $AsText
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

# The blocks of each file: its hash and its compressed size, or its full size when it isn't compressed.
function Read-BlockMap([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Store package not found: $Path" }
    $files = [ordered]@{}
    try {
        $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).ProviderPath)
        try {
            $entry = $archive.GetEntry('AppxBlockMap.xml')
            if (-not $entry) { throw 'It has no AppxBlockMap.xml.' }
            $reader = [IO.StreamReader]::new($entry.Open())
            try { [xml] $map = $reader.ReadToEnd() } finally { $reader.Dispose() }
        }
        finally { $archive.Dispose() }
        foreach ($file in $map.DocumentElement.SelectNodes("*[local-name()='File']")) {
            $left = [long] $file.GetAttribute('Size')
            $files[$file.GetAttribute('Name')] = @(foreach ($block in $file.SelectNodes("*[local-name()='Block']")) {
                $hash = $block.GetAttribute('Hash')
                if (-not $hash) { throw 'A block has no hash.' }
                $size = $block.GetAttribute('Size')
                [pscustomobject]@{ Hash = $hash; Size = $(if ($size) { [long] $size } else { [Math]::Min(65536, $left) }) }
                $left -= 65536
            })
        }
        if ($files.Count -eq 0) { throw 'Its block map lists no files.' }
    }
    catch { throw "The block map of $(Split-Path -Leaf $Path) can't be read, so the update size is unknown. $($_.Exception.Message)" }
    $files
}

$old = Read-BlockMap $Previous
$new = Read-BlockMap $Package
$changes = @(foreach ($name in $new.Keys) {
    $known = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($old.Contains($name)) { foreach ($block in $old[$name]) { $null = $known.Add($block.Hash) } }
    $bytes = [long] 0
    foreach ($block in $new[$name]) { if (-not $known.Contains($block.Hash)) { $bytes += $block.Size } }
    if ($bytes -gt 0) { [pscustomobject]@{ Name = $name; Bytes = $bytes; IsNew = -not $old.Contains($name) } }
})
$total = [long] 0
foreach ($change in $changes) { $total += $change.Bytes }
$result = [pscustomobject]@{
    PackageBytes = (Get-Item -LiteralPath $Package).Length
    DownloadBytes = $total
    ChangedFiles = @($changes | Where-Object { -not $_.IsNew }).Count
    NewFiles = @($changes | Where-Object IsNew).Count
    RemovedFiles = @($old.Keys | Where-Object { -not $new.Contains($_) }).Count
    Largest = @($changes | Sort-Object Bytes -Descending | Select-Object -First $Largest)
}
if (-not $AsText) { return $result }
$culture = [cultureinfo]::InvariantCulture
function Format-Megabytes([long] $Bytes) { [string]::Format($culture, '{0:N1} MB', $Bytes / 1e6) }
"An update from $(Split-Path -Leaf $Previous) to $(Split-Path -Leaf $Package) downloads about $(Format-Megabytes $total) of $(Format-Megabytes $result.PackageBytes)."
"Changed files: $($result.ChangedFiles), new: $($result.NewFiles), removed: $($result.RemovedFiles). The largest downloads:"
''
foreach ($change in $result.Largest) { "- $($change.Name): $([string]::Format($culture, '{0:N2} MB', $change.Bytes / 1e6))" }
