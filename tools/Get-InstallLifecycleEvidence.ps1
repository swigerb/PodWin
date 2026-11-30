<#
.SYNOPSIS
Read-only collector of sanitized installer-lifecycle evidence for one step (#74).
.DESCRIPTION
Observes only. It never installs, updates, launches, deletes, starts a sandbox or VM,
or writes to the registry or %LOCALAPPDATA%. It writes lifecycle-<Step>.json to -OutputDirectory.
-RunValueProbe is a scriptblock returning the PodWin Run value data, or $null when absent.
-StorePackageProbe is a scriptblock returning Get-AppxPackage results for MightyB.PodWin.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('BeforeInstall', 'AfterInstall', 'AfterFirstRun', 'AfterUpdate', 'AfterReinstall', 'AfterUninstall', 'AfterReset')][string]$Step,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Direct', 'Store')][string]$Channel = 'Direct',
    [string]$LocalAppDataRoot = $env:LOCALAPPDATA,
    [string]$UserProfileRoot = $env:USERPROFILE,
    [string]$StartMenuRoot = [Environment]::GetFolderPath('Programs'),
    [string]$DesktopRoot = [Environment]::GetFolderPath('DesktopDirectory'),
    [string]$StorePackagePrefix = 'PodWin',
    [string]$StorePackageFamilyName = 'MightyB.PodWin_d0y5j9g26c5nc',
    [scriptblock]$StorePackageProbe = {
        @(Get-AppxPackage -Name MightyB.PodWin -ErrorAction SilentlyContinue)
    },
    [scriptblock]$RunValueProbe = {
        $item = Get-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'PodWin' -ErrorAction SilentlyContinue
        if ($item) { $item.PodWin }
    }
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([string]::IsNullOrWhiteSpace($LocalAppDataRoot)) { throw 'LocalAppDataRoot is required.' }
$LocalAppDataRoot = [IO.Path]::GetFullPath($LocalAppDataRoot).TrimEnd('\')
$profileRoot = if ($env:USERPROFILE) { [IO.Path]::GetFullPath($env:USERPROFILE).TrimEnd('\') } else { $null }
if ($Channel -eq 'Store') {
    if ([string]::IsNullOrWhiteSpace($UserProfileRoot)) { throw 'UserProfileRoot is required for Store collection.' }
    $UserProfileRoot = [IO.Path]::GetFullPath($UserProfileRoot).TrimEnd('\')
    $profileRoot = $UserProfileRoot
}
$outputFull = [IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\')
if ($outputFull -like "$LocalAppDataRoot\PodWin*") { throw 'OutputDirectory must not be inside a PodWin directory under LOCALAPPDATA.' }
if ($Channel -eq 'Store') {
    $storePrivateRoot = Join-Path $UserProfileRoot '.podwin'
    if ($outputFull -eq $storePrivateRoot -or $outputFull.StartsWith($storePrivateRoot + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $outputFull -like "$LocalAppDataRoot\Packages\MightyB.PodWin_*") {
        throw 'OutputDirectory must not be inside Store package or retained PodWin storage.'
    }
}

function Protect-Text([string]$Text) {
    if ($null -eq $Text) { return $null }
    $Text = $Text.Replace($LocalAppDataRoot, '%LOCALAPPDATA%')
    if ($profileRoot) { $Text = $Text.Replace($profileRoot, '%USERPROFILE%') }
    $Text
}
function Test-Dir([string]$Path) { [ordered]@{ Exists = (Test-Path -LiteralPath $Path -PathType Container) } }
function Get-ShortcutNames([string]$Root) {
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { return @() }
    @(Get-ChildItem -LiteralPath $Root -Filter 'PodWin*.lnk' -File | ForEach-Object { Protect-Text $_.Name })
}
function Assert-NoReparsePath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $root = [IO.Path]::GetPathRoot($full)
    $relative = $full.Substring($root.Length)
    $current = $root
    foreach ($part in @($relative.Split([char[]]'\/', [StringSplitOptions]::RemoveEmptyEntries))) {
        $current = Join-Path $current $part
        try { $item = Get-Item -LiteralPath $current -Force -ErrorAction Stop }
        catch [System.Management.Automation.ItemNotFoundException] { return }
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to inspect reparse point: $(Protect-Text $current)"
        }
    }
}
function Get-NoReparseItem([string]$Path) {
    Assert-NoReparsePath $Path
    try { Get-Item -LiteralPath $Path -Force -ErrorAction Stop }
    catch [System.Management.Automation.ItemNotFoundException] { $null }
}
function Test-NoReparseDirectory([string]$Path) {
    $item = Get-NoReparseItem $Path
    if ($null -eq $item) { return $false }
    if (($item.Attributes -band [IO.FileAttributes]::Directory) -eq 0) {
        throw "Expected a directory while collecting evidence: $(Protect-Text $Path)"
    }
    $true
}
function Test-NoReparseFile([string]$Path) {
    $item = Get-NoReparseItem $Path
    if ($null -eq $item) { return $false }
    if (($item.Attributes -band [IO.FileAttributes]::Directory) -ne 0) {
        throw "Expected a file while collecting evidence: $(Protect-Text $Path)"
    }
    $true
}
function Initialize-IdentityReader {
    if ('PodWinLifecycleEvidence.NativeFileReader' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace PodWinLifecycleEvidence
{
    public sealed class FileIdentity
    {
        public string VolumeSerialNumber { get; internal set; }
        public string FileId { get; internal set; }
        public long Length { get; internal set; }
        public string Sha256 { get; internal set; }
    }

    public static class NativeFileReader
    {
        private const uint GenericRead = 0x80000000;
        private const uint ShareRead = 0x00000001;
        private const uint ShareWrite = 0x00000002;
        private const uint ShareDelete = 0x00000004;
        private const uint OpenExisting = 3;
        private const uint OpenReparsePoint = 0x00200000;
        private const uint ReparsePoint = 0x00000400;
        private const uint Directory = 0x00000010;

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            public uint FileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
            uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle file, out FileInformation information);

        public static FileIdentity Read(string path)
        {
            var raw = CreateFileW(
                path, GenericRead, ShareRead | ShareWrite | ShareDelete, IntPtr.Zero,
                OpenExisting, OpenReparsePoint, IntPtr.Zero);
            if (raw == new IntPtr(-1))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open evidence file for reading.");

            var handle = new SafeFileHandle(raw, true);
            try
            {
                FileInformation information;
                if (!GetFileInformationByHandle(handle, out information))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read evidence file identity.");
                if ((information.FileAttributes & ReparsePoint) != 0)
                    throw new IOException("Refusing to inspect a reparse point changed while opening it.");
                if ((information.FileAttributes & Directory) != 0)
                    throw new IOException("Expected a file while collecting evidence.");

                var identity = new FileIdentity
                {
                    VolumeSerialNumber = information.VolumeSerialNumber.ToString("X8", CultureInfo.InvariantCulture),
                    FileId = (((ulong)information.FileIndexHigh << 32) | information.FileIndexLow)
                        .ToString("X16", CultureInfo.InvariantCulture),
                    Length = (long)(((ulong)information.FileSizeHigh << 32) | information.FileSizeLow)
                };
                using (var borrowed = new SafeFileHandle(handle.DangerousGetHandle(), false))
                using (var stream = new FileStream(borrowed, FileAccess.Read, 81920, false))
                using (var hash = SHA256.Create())
                    identity.Sha256 = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
                return identity;
            }
            finally
            {
                handle.Dispose();
            }
        }
    }
}
'@
}
function Get-FileIdentity([string]$Path) {
    $result = [ordered]@{
        Exists = $false
        VolumeSerialNumber = $null
        FileId = $null
        Length = $null
        Sha256 = $null
    }
    if (-not (Test-NoReparseFile $Path)) { return $result }
    Initialize-IdentityReader
    $identity = [PodWinLifecycleEvidence.NativeFileReader]::Read($Path)
    $result.Exists = $true
    $result.VolumeSerialNumber = $identity.VolumeSerialNumber
    $result.FileId = $identity.FileId
    $result.Length = $identity.Length
    $result.Sha256 = $identity.Sha256
    $result
}
function Get-Sha256([string]$Path) { (Get-FileIdentity $Path).Sha256 }
function Get-OptionalProperty($Value, [string]$Name) {
    if ($null -eq $Value) { return $null }
    $property = $Value.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    $property.Value
}
function Get-DirectChildrenNoReparse([string]$Path) {
    if (-not (Test-NoReparseDirectory $Path)) { return @() }
    $children = @(Get-ChildItem -LiteralPath $Path -Force -ErrorAction Stop)
    foreach ($child in $children) {
        if (($child.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to inspect reparse point: $(Protect-Text $child.FullName)"
        }
    }
    @($children)
}

if ($Channel -eq 'Store') {
    $packageResults = @(& $StorePackageProbe | Where-Object { $null -ne $_ })
    $package = if ($packageResults.Count -gt 0) {
        @($packageResults | Sort-Object { [string](Get-OptionalProperty $_ 'PackageFullName') }) | Select-Object -First 1
    } else { $null }
    $actualFamily = if ($package) { [string](Get-OptionalProperty $package 'PackageFamilyName') } else { $null }
    if ([string]::IsNullOrWhiteSpace($actualFamily)) { $actualFamily = $StorePackageFamilyName }
    if ($actualFamily -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$') {
        throw 'StorePackageFamilyName must be a single package-family path component.'
    }

    $packageRoot = Join-Path (Join-Path $LocalAppDataRoot 'Packages') $actualFamily
    $localFolder = Join-Path $packageRoot 'LocalState'
    $localFolderExists = Test-NoReparseDirectory $localFolder
    $settingsExists = $false
    if ($localFolderExists) { $settingsExists = Test-NoReparseFile (Join-Path $localFolder 'settings.json') }

    $sessionRoot = Join-Path (Join-Path $UserProfileRoot '.podwin') 'PodWin.Sessions.Store'
    $sessionExists = Test-NoReparseDirectory $sessionRoot
    $sessionRecord = Get-FileIdentity (Join-Path $sessionRoot 'owner-v2.json')
    $sessionVhdx = Get-FileIdentity (Join-Path (Join-Path $sessionRoot 'storage') 'storage.vhdx')

    $sandboxRoot = Join-Path (Join-Path $UserProfileRoot '.podwin') 'PodWin.Sandboxes.Store'
    $sandboxRootExists = Test-NoReparseDirectory $sandboxRoot
    $sandboxFolders = @()
    $unexpectedSandboxEntries = $false
    if ($sandboxRootExists) {
        $children = @(Get-DirectChildrenNoReparse $sandboxRoot)
        $unexpectedSandboxEntries = @($children | Where-Object {
            ($_.Attributes -band [IO.FileAttributes]::Directory) -eq 0
        }).Count -gt 0
        foreach ($folder in @($children | Where-Object {
            ($_.Attributes -band [IO.FileAttributes]::Directory) -ne 0
        } | Sort-Object Name)) {
            $null = Get-DirectChildrenNoReparse $folder.FullName
            $storagePath = Join-Path $folder.FullName 'storage'
            $null = Get-DirectChildrenNoReparse $storagePath
            $sandboxFolders += [ordered]@{
                Name = Protect-Text $folder.Name
                OwnershipRecord = Get-FileIdentity (Join-Path $folder.FullName 'owner-v2.json')
                Vhdx = Get-FileIdentity (Join-Path $storagePath 'storage.vhdx')
            }
        }
    }

    $evidence = [ordered]@{
        SchemaVersion = 2
        Channel = $Channel
        Step = $Step
        TimestampUtc = [DateTime]::UtcNow.ToString('o')
        OsBuild = [Environment]::OSVersion.Version.ToString()
        Package = [ordered]@{
            Present = ($null -ne $package)
            Count = $packageResults.Count
            Version = if ($package) { Protect-Text ([string](Get-OptionalProperty $package 'Version')) } else { $null }
            Architecture = if ($package) { Protect-Text ([string](Get-OptionalProperty $package 'Architecture')) } else { $null }
            PackageFullName = if ($package) { Protect-Text ([string](Get-OptionalProperty $package 'PackageFullName')) } else { $null }
            PackageFamilyName = if ($package) { Protect-Text $actualFamily } else { $null }
        }
        LocalFolder = [ordered]@{
            Exists = $localFolderExists
            SettingsFileExists = $settingsExists
        }
        OwnedSession = [ordered]@{
            Exists = $sessionExists
            OwnershipRecord = $sessionRecord
            Vhdx = $sessionVhdx
        }
        RetainedSandboxes = [ordered]@{
            RootExists = $sandboxRootExists
            Folders = @($sandboxFolders)
            HasUnexpectedEntries = $unexpectedSandboxEntries
        }
    }
}
else {

$installRoot = Join-Path $LocalAppDataRoot 'PodWin'
$exe = Join-Path (Join-Path $installRoot 'current') 'PodWin.exe'
$exeExists = Test-Path -LiteralPath $exe -PathType Leaf
$version = $null
if ($exeExists) { $version = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion }

$signature = [ordered]@{ Status = 'NotPresent'; SignerCommonName = $null; Thumbprint = $null }
if ($exeExists) {
    $sig = Get-AuthenticodeSignature -LiteralPath $exe
    $signature.Status = [string]$sig.Status
    if ($sig.SignerCertificate) {
        if ($sig.SignerCertificate.Subject -match 'CN=("(?:[^"]|"")+"|[^,]+)') { $signature.SignerCommonName = Protect-Text $Matches[1].Trim('"') }
        $signature.Thumbprint = $sig.SignerCertificate.Thumbprint
    }
}

$settingsFile = Join-Path (Join-Path $LocalAppDataRoot 'PodWin.Settings.Direct') 'settings.json'
$settings = [ordered]@{ Exists = (Test-Path -LiteralPath $settingsFile -PathType Leaf); Sha256 = $null; SizeBytes = $null; SchemaVersion = $null }
if ($settings.Exists) {
    $settings.Sha256 = Get-Sha256 $settingsFile
    $settings.SizeBytes = (Get-Item -LiteralPath $settingsFile).Length
    try {
        $schema = (Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json).SchemaVersion
        if ($schema -is [int] -or $schema -is [long]) { $settings.SchemaVersion = [int]$schema }
    }
    catch { $settings.SchemaVersion = $null }
}

$legacyFile = Join-Path $installRoot 'settings.json'
$legacy = [ordered]@{ Exists = (Test-Path -LiteralPath $legacyFile -PathType Leaf); Sha256 = $null }
if ($legacy.Exists) { $legacy.Sha256 = Get-Sha256 $legacyFile }

$sessionDir = Join-Path $LocalAppDataRoot 'PodWin.Sessions.Direct'
$session = [ordered]@{ Exists = (Test-Path -LiteralPath $sessionDir -PathType Container); FileCount = 0; TotalBytes = 0 }
if ($session.Exists) {
    $files = @(Get-ChildItem -LiteralPath $sessionDir -Recurse -File -Force -ErrorAction SilentlyContinue)
    $session.FileCount = $files.Count
    $session.TotalBytes = [long](($files | Measure-Object -Property Length -Sum).Sum)
}

$runData = & $RunValueProbe
$run = [ordered]@{
    Exists = ($null -ne $runData)
    PointsIntoInstallRoot = ($null -ne $runData -and ([string]$runData).IndexOf($installRoot, [StringComparison]::OrdinalIgnoreCase) -ge 0)
}

$packages = Join-Path $LocalAppDataRoot 'Packages'
$store = [ordered]@{
    Exists = ((Test-Path -LiteralPath $packages -PathType Container) -and
        @(Get-ChildItem -LiteralPath $packages -Directory -Filter "$StorePackagePrefix*" -ErrorAction SilentlyContinue).Count -gt 0)
    Scope = 'Store-only; not applicable to Direct'
}

$evidence = [ordered]@{
    SchemaVersion = 1
    Channel = $Channel
    Step = $Step
    TimestampUtc = [DateTime]::UtcNow.ToString('o')
    OsBuild = [Environment]::OSVersion.Version.ToString()
    InstallRoot = [ordered]@{
        Exists = (Test-Path -LiteralPath $installRoot -PathType Container)
        PodWinExe = (Test-Path -LiteralPath (Join-Path $installRoot 'PodWin.exe') -PathType Leaf)
        UpdateExe = (Test-Path -LiteralPath (Join-Path $installRoot 'Update.exe') -PathType Leaf)
        CurrentDirectory = (Test-Path -LiteralPath (Join-Path $installRoot 'current') -PathType Container)
        FileVersion = $version
    }
    Authenticode = $signature
    Settings = $settings
    LegacySettings = $legacy
    SessionSibling = $session
    Logs = Test-Dir (Join-Path $installRoot 'logs')
    Cache = Test-Dir (Join-Path $installRoot 'cache')
    Exports = Test-Dir (Join-Path $installRoot 'exports')
    Shortcuts = [ordered]@{ StartMenu = @(Get-ShortcutNames $StartMenuRoot); Desktop = @(Get-ShortcutNames $DesktopRoot) }
    RunValue = $run
    StoreLocalFolder = $store
}
}

New-Item -ItemType Directory -Force -Path $outputFull | Out-Null
$target = Join-Path $outputFull "lifecycle-$Step.json"
$evidence | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $target -Encoding utf8
Write-Output "Wrote lifecycle-$Step.json"
