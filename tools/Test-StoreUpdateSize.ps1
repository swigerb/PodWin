# Checks Measure-StoreUpdate.ps1 with small made-up packages. Nothing is downloaded.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
$scratch = Join-Path ([IO.Path]::GetTempPath()) "podwin-update-$([guid]::NewGuid())"
New-Item $scratch -ItemType Directory | Out-Null
function New-Package([string] $Name, [string] $Files, [string] $Entry = 'AppxBlockMap.xml') {
    $path = Join-Path $scratch $Name
    $archive = [IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        $writer = [IO.StreamWriter]::new($archive.CreateEntry($Entry).Open())
        try { $writer.Write("<BlockMap xmlns=`"http://schemas.microsoft.com/appx/2010/blockmap`">$Files</BlockMap>") } finally { $writer.Dispose() }
    }
    finally { $archive.Dispose() }
    $path
}
function Get-Failure([string] $Previous, [string] $Package) {
    try { $null = & (Join-Path $PSScriptRoot 'Measure-StoreUpdate.ps1') -Previous $Previous -Package $Package; 'none' }
    catch { $_.Exception.Message }
}
try {
    $same = '<File Name="same.dll" Size="70000"><Block Hash="a" Size="100"/><Block Hash="b" Size="50"/></File>'
    # The last block of stored.png holds 70000 - 65536 = 4464 bytes; a block without a size isn't compressed.
    $old = New-Package 'old.msix' ($same + '<File Name="part.dll" Size="70000"><Block Hash="c" Size="300"/><Block Hash="d" Size="20"/></File>' +
        '<File Name="stored.png" Size="70000"><Block Hash="e"/><Block Hash="f"/></File><File Name="gone.dll" Size="9"><Block Hash="g" Size="9"/></File>')
    $new = New-Package 'new.msix' ($same + '<File Name="part.dll" Size="70000"><Block Hash="c" Size="300"/><Block Hash="D" Size="25"/></File>' +
        '<File Name="stored.png" Size="70000"><Block Hash="e"/><Block Hash="h"/></File><File Name="empty.txt" Size="0"/>' +
        '<File Name="new.dll" Size="9"><Block Hash="g" Size="7"/></File>')
    $measure = Join-Path $PSScriptRoot 'Measure-StoreUpdate.ps1'

    $result = & $measure -Previous $old -Package $new
    Assert ($result.DownloadBytes -eq 25 + 4464 + 7) "Only changed blocks and new files count; got $($result.DownloadBytes)."
    Assert ($result.ChangedFiles -eq 2 -and $result.NewFiles -eq 1 -and $result.RemovedFiles -eq 1) "Wrong file counts: $result"
    Assert ((@($result.Largest).Name -join ',') -ceq 'stored.png,part.dll,new.dll') "Wrong order: $(@($result.Largest).Name -join ',')"
    Assert ($result.PackageBytes -eq (Get-Item -LiteralPath $new).Length) 'The package size must be the size of the new file.'
    $nothing = & $measure -Previous $old -Package $old
    Assert ($nothing.DownloadBytes -eq 0 -and @($nothing.Largest).Count -eq 0) 'The same package downloads nothing.'
    $text = (& $measure -Previous $old -Package $new -AsText) -join "`n"
    Assert ($text -cmatch '^An update from old\.msix to new\.msix downloads about 0\.0 MB of 0\.0 MB\.\nChanged files: 2, new: 1, removed: 1\.') "Wrong text: $text"

    # An unreadable package must never look like a small update.
    $damaged = New-Package 'damaged.msix' '<File Name="a"'
    $noHash = New-Package 'nohash.msix' '<File Name="a" Size="9"><Block Size="9"/></File>'
    $bad = @($damaged, $noHash, (New-Package 'empty.msix' ''), (New-Package 'nomap.msix' $same 'other.xml'))
    foreach ($package in $bad) {
        foreach ($failure in (Get-Failure $old $package), (Get-Failure $package $new)) {
            Assert ($failure -cmatch "can't be read, so the update size is unknown") "$(Split-Path -Leaf $package) must fail; got '$failure'."
        }
    }
    Assert ((Get-Failure (Join-Path $scratch 'missing.msix') $new) -cmatch '^Store package not found: ') 'A missing package must fail.'
    Write-Output 'PASS: the update size counts changed blocks and new files, and refuses packages that it can''t read.'
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
