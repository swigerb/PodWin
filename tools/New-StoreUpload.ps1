[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Bundle,
    [Parameter(Mandatory)][string]$Destination
)

# Wraps the gated, unsigned .msixbundle in the .msixupload container that Partner Center
# and the Microsoft Store Developer CLI accept. Microsoft signs the package after certification.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$bundleFile = Get-Item -LiteralPath $Bundle
if ($bundleFile.Extension -ne '.msixbundle') { throw 'Expected an .msixbundle input.' }
if ([IO.Path]::GetExtension($Destination) -ne '.msixupload') { throw 'Destination must end in .msixupload.' }
if (Test-Path -LiteralPath $Destination) { throw 'Destination already exists.' }

$zip = [IO.Compression.ZipFile]::OpenRead($bundleFile.FullName)
try {
    if ($zip.GetEntry('AppxSignature.p7x')) { throw 'Expected an unsigned Store bundle.' }
    $entry = $zip.GetEntry('AppxMetadata/AppxBundleManifest.xml')
    if (-not $entry) { throw 'Bundle manifest is missing.' }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { [xml]$manifest = $reader.ReadToEnd() }
    finally { $reader.Dispose() }
}
finally { $zip.Dispose() }

$identity = $manifest.Bundle.Identity
if ($identity.Name -cne 'MightyB.PodWin' -or $identity.Publisher -cne 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166' -or
    $identity.Version -cne '1.1.0.0') {
    throw 'Bundle identity and version must match the reserved Partner Center identity at 1.1.0.0.'
}
$packages = @($manifest.Bundle.Packages.Package)
$applications = @($packages | Where-Object Type -eq 'application')
if ($packages.Count -ne 2 -or $applications.Count -ne 2) {
    throw "Store bundle must contain exactly two application packages; found $($packages.Count) total packages and $($applications.Count) applications."
}
$architectures = @($applications | ForEach-Object Architecture | Sort-Object)
if (($architectures -join ',') -cne 'arm64,x64') { throw "Bundle must contain only arm64 and x64 applications; found '$($architectures -join ',')'." }

$upload = [IO.Compression.ZipFile]::Open($Destination, [IO.Compression.ZipArchiveMode]::Create)
try {
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $upload, $bundleFile.FullName, $bundleFile.Name, [IO.Compression.CompressionLevel]::NoCompression)
}
finally { $upload.Dispose() }
Write-Output "Created $Destination (bundle $($identity.Version))."
