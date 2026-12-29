[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).Path)
try {
    function Read-EntryBytes([string]$Name) {
        $entry = $zip.GetEntry($Name)
        if (-not $entry -or $entry.Length -eq 0) { throw "Missing or empty Store payload entry: $Name" }
        $stream = $entry.Open()
        $buffer = [IO.MemoryStream]::new()
        try {
            $stream.CopyTo($buffer)
            return ,$buffer.ToArray()
        }
        finally { $stream.Dispose(); $buffer.Dispose() }
    }

    function Get-BundledDotNetRuntimeVersion([byte[]]$Bytes, [string]$Label) {
        $runtimeConfig = $null
        try {
            $runtimeConfig = [Text.Encoding]::UTF8.GetString($Bytes).TrimStart([char]0xFEFF) | ConvertFrom-Json
        }
        catch {
            throw "$Label runtimeconfig.json is invalid: $($_.Exception.Message)"
        }
        $runtimeOptionsProperty = $runtimeConfig.PSObject.Properties['runtimeOptions']
        if (-not $runtimeOptionsProperty -or -not $runtimeOptionsProperty.Value) {
            throw "$Label runtimeconfig.json is missing runtimeOptions."
        }
        $runtimeOptions = $runtimeOptionsProperty.Value
        foreach ($property in 'framework', 'frameworks') {
            if ($runtimeOptions.PSObject.Properties[$property]) {
                throw "$Label runtimeconfig.json must be self-contained: runtimeOptions.$property is not allowed; use includedFrameworks."
            }
        }
        $includedFrameworksProperty = $runtimeOptions.PSObject.Properties['includedFrameworks']
        if (-not $includedFrameworksProperty -or -not $includedFrameworksProperty.Value) {
            throw "$Label runtimeconfig.json must be self-contained and declare runtimeOptions.includedFrameworks."
        }
        $frameworks = @($includedFrameworksProperty.Value | Where-Object {
            $_.PSObject.Properties['name'] -and $_.PSObject.Properties['version'] -and
            $_.PSObject.Properties['name'].Value -ceq 'Microsoft.NETCore.App'
        })
        if ($frameworks.Count -ne 1) {
            throw "$Label runtimeconfig.json must declare exactly one included Microsoft.NETCore.App framework."
        }
        $version = [string]$frameworks[0].PSObject.Properties['version'].Value
        if ($version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?$') {
            throw "$Label runtimeconfig.json has an invalid bundled Microsoft.NETCore.App version."
        }
        return $version
    }

    # PodWin references only the Foundation and WinUI packages of the Windows App SDK (#400). These files belong
    # to its AI, machine learning, search, widget and DWriteCore packages, which the metapackage would bring back.
    $unusedSdkFile = '(?i)^(?:(?:DirectML|DWriteCore|NPUDetect|onnxruntime\w*|PerceptiveStreaming|SessionHandleIPCProxyStub)\.dll|workloads(?:\..+)?\.json|Microsoft\.(?:Asg|ML|Graphics\.(?:Internal\.)?Imaging(?:Internal)?)\..+|Microsoft\.Windows\.(?:(?:Private\.|Internal\.)?(?:AI|ImageCreation|Search|SemanticSearch|Vision|Widgets|Workloads)(?:Internal)?|PrivateCommon)\..+)$'
    foreach ($entry in $zip.Entries) {
        if ($entry.Name -match $unusedSdkFile) { throw "Unused Windows App SDK file in Store payload: $($entry.FullName)" }
    }

    # Files that the Store package leaves out on purpose (#401).
    foreach ($entry in $zip.Entries) {
        if ($entry.Name -match '(?i)^(createdump\.exe|mscordbi\.dll|mscordaccore.*\.dll|Microsoft\.DiaSymReader\.Native\..+\.dll)$') {
            throw ".NET debugger file in Store payload: $($entry.FullName)"
        }
        if ($entry.Name -ieq 'THIRD_PARTY_NOTICES.txt' -and $entry.FullName -cne 'Assets/THIRD_PARTY_NOTICES.txt') {
            throw "Second copy of the third-party notices in Store payload: $($entry.FullName)"
        }
        if ($entry.Name -match '(?i)\.mui$' -and $entry.FullName -notmatch '(?i)^(de|en|es|fr|ja)-[^\\/]+[\\/][^\\/]+$') {
            throw "WinUI texts of a language that PodWin does not offer in Store payload: $($entry.FullName)"
        }
    }
    foreach ($language in 'de-DE', 'en-US', 'es-ES', 'fr-FR', 'ja-JP') {
        if (-not @($zip.Entries | Where-Object { $_.FullName -ieq "$language/Microsoft.ui.xaml.dll.mui" -and $_.Length -gt 0 })) {
            throw "Missing or empty WinUI texts in Store payload: $language"
        }
    }

    $forbidden = '(?i)velopack|(^|[\\/])(?:update\.exe|sq\.version|releases)$'
    foreach ($entry in $zip.Entries) {
        if ($entry.FullName -match $forbidden) { throw "Direct updater file in Store payload: $($entry.FullName)" }
    }
    if ($zip.GetEntry('AppxSignature.p7x')) { throw 'Expected an unsigned Store upload package; Microsoft signs it after certification.' }
    [xml]$manifest = [Text.Encoding]::UTF8.GetString((Read-EntryBytes 'AppxManifest.xml')).TrimStart([char]0xFEFF)
    $identity = $manifest.Package.Identity
    if ($identity.ProcessorArchitecture -ne $Architecture) { throw 'Store manifest architecture mismatch.' }
    # Exact Partner Center reservation for Store ID 9P48Q1CXZ8KH (PFN MightyB.PodWin_d0y5j9g26c5nc).
    if ($identity.Name -cne 'MightyB.PodWin' -or $identity.Publisher -cne 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166' -or
        $manifest.Package.Properties.PublisherDisplayName -cne 'MightyB') {
        throw 'Store package identity must match the reserved Partner Center identity.'
    }
    if ($identity.Version -notmatch '^\d+\.\d+\.\d+\.0$') { throw 'Store package version must be Major.Minor.Build.0.' }
    if ($identity.Version -cne '2.1.0.0') { throw 'Store package version must match the 2.1.0 product version as 2.1.0.0.' }
    $families = @($manifest.SelectNodes("/*[local-name()='Package']/*[local-name()='Dependencies']/*[local-name()='TargetDeviceFamily']"))
    if ($families.Count -ne 1 -or $families[0].GetAttribute('Name') -cne 'Windows.Desktop' -or
        $families[0].GetAttribute('MinVersion') -cne '10.0.26100.0' -or
        $families[0].GetAttribute('MaxVersionTested') -cne '10.0.26300.0') {
        throw 'Store package must target Windows.Desktop with MinVersion=10.0.26100.0 and MaxVersionTested=10.0.26300.0.'
    }

    $applications = @($manifest.SelectNodes("/*[local-name()='Package']/*[local-name()='Applications']/*[local-name()='Application']"))
    if ($applications.Count -ne 1 -or $applications[0].GetAttribute('Id') -cne 'App') {
        throw "Store manifest must declare exactly one PodWin Application with Id 'App'; found $($applications.Count)."
    }
    $application = $applications[0]

    # Store offers launch at sign-in only through this one manifest startup task, and it must stay opt-in.
    $startup = @($manifest.SelectNodes("//*[local-name()='Application']/*[local-name()='Extensions']/*[local-name()='Extension'][@Category='windows.startupTask']"))
    if ($startup.Count -ne 1) { throw "Store manifest must declare exactly one startup task extension; found $($startup.Count)." }
    $startupTasks = @($startup[0].SelectNodes("*[local-name()='StartupTask']"))
    if ($startupTasks.Count -ne 1 -or $startupTasks[0].GetAttribute('TaskId') -cne 'PodWinStartup') {
        throw "Store startup task must declare the single TaskId 'PodWinStartup' that the app opens."
    }
    if ($startupTasks[0].GetAttribute('Enabled') -cnotin 'false', '0') {
        throw 'Store startup task must be opt-in (Enabled="false"): PodWin may not start at sign-in until the user agrees in Settings.'
    }
    foreach ($attribute in 'Executable', 'EntryPoint') {
        if ($startup[0].GetAttribute($attribute) -ne $application.GetAttribute($attribute)) {
            throw "Store startup task must launch the packaged app executable and entry point ($attribute differs from the Application)."
        }
    }
    $aliasExtensions = @($application.SelectNodes(
        "*[local-name()='Extensions']/*[local-name()='Extension'][@Category='windows.appExecutionAlias']"))
    if ($aliasExtensions.Count -ne 1) {
        throw "Store manifest must declare exactly one MCP app execution alias; found $($aliasExtensions.Count). MakeAppx accepts one windows.appExecutionAlias extension per application, so the shell broker is a mode of the MCP program and has no alias of its own."
    }
    $aliasExtension = $aliasExtensions[0]
    if ($aliasExtension.GetAttribute('Executable') -cne 'PodWin.McpServer.exe' -or
        $aliasExtension.GetAttribute('EntryPoint') -cne 'Windows.FullTrustApplication') {
        throw 'Store MCP execution alias must target PodWin.McpServer.exe as a full-trust application.'
    }
    $aliases = @($aliasExtension.SelectNodes(
        "*[local-name()='AppExecutionAlias']/*[local-name()='ExecutionAlias']"))
    if ($aliases.Count -ne 2 -or $aliases[0].GetAttribute('Alias') -cne 'podwin-mcp.exe' -or
        $aliases[1].GetAttribute('Alias') -cne 'podwin.exe') {
        throw "Store execution aliases must be 'podwin-mcp.exe' and 'podwin.exe'."
    }
    $null = Read-EntryBytes 'resources.pri'
    $appBytes = Read-EntryBytes 'PodWin.dll'
    $appText = [Text.Encoding]::UTF8.GetString($appBytes)
    if ($appText.Contains('NativeSmokeRuntime')) {
        throw 'Test-only runtime found in Store payload.'
    }
    foreach ($type in 'NativeSmokeSandboxServices', 'NativeSmokeStartup', 'NativeSmokeShellLauncher') {
        if ($appText.Contains($type)) { throw "Test-only smoke type found in Store payload: $type" }
    }
    # User strings are UTF-16 and may start on an odd byte, so decode the assembly at both alignments.
    foreach ($skip in 0, 1) {
        $count = $appBytes.Length - $skip
        $count -= $count % 2
        if ([Text.Encoding]::Unicode.GetString($appBytes, $skip, $count).Contains('--native-smoke')) {
            throw 'Test-only launch argument found in Store payload: --native-smoke'
        }
    }
    $null = Read-EntryBytes 'PodWin.deps.json'
    $appRuntimeVersion = Get-BundledDotNetRuntimeVersion `
        -Bytes (Read-EntryBytes 'PodWin.runtimeconfig.json') -Label 'Store App'
    $null = Read-EntryBytes 'PodWin.McpServer.exe'
    # The shell broker is a mode of this program, started by Windows Terminal through the one alias. Without it
    # the packaged Open shell action could not work.
    $sidecarBytes = Read-EntryBytes 'PodWin.McpServer.dll'
    if (-not [Text.Encoding]::UTF8.GetString($sidecarBytes).Contains('ShellBrokerHost')) {
        throw 'Store MCP sidecar lacks the shell broker mode that Windows Terminal starts through its alias.'
    }
    $sidecarDepsBytes = Read-EntryBytes 'PodWin.McpServer.deps.json'
    $sidecarRuntimeVersion = Get-BundledDotNetRuntimeVersion `
        -Bytes (Read-EntryBytes 'PodWin.McpServer.runtimeconfig.json') -Label 'Store MCP sidecar'
    if ($sidecarRuntimeVersion -cne $appRuntimeVersion) {
        throw "Store payload MCP sidecar .NET runtime version $sidecarRuntimeVersion differs from the App runtime version $appRuntimeVersion."
    }
    $sidecarDeps = [Text.Encoding]::UTF8.GetString($sidecarDepsBytes).TrimStart([char]0xFEFF) | ConvertFrom-Json
    $dependencyFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($target in $sidecarDeps.targets.PSObject.Properties) {
        foreach ($library in $target.Value.PSObject.Properties) {
            foreach ($assetGroup in 'runtime', 'native', 'runtimeTargets') {
                $assetGroupProperty = $library.Value.PSObject.Properties[$assetGroup]
                if (-not $assetGroupProperty) { continue }
                $assets = $assetGroupProperty.Value
                if (-not $assets) { continue }
                foreach ($asset in $assets.PSObject.Properties) {
                    if ($assetGroup -eq 'runtimeTargets' -and $asset.Value.assetType -notin 'runtime', 'native') { continue }
                    $leaf = [IO.Path]::GetFileName($asset.Name.Replace('/', [IO.Path]::DirectorySeparatorChar))
                    if ($leaf -match '(?i)\.(dll|exe)$') { $null = $dependencyFiles.Add($leaf) }
                }
            }
        }
    }
    $packageRootFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $zip.Entries) {
        $name = $entry.FullName.Replace('/', '\')
        if ($name -notmatch '[\\]') { $null = $packageRootFiles.Add($name) }
    }
    # The package carries exactly two PodWin programs: the App and the MCP sidecar. A separate shell broker
    # program could not be started, because it would need a second alias.
    foreach ($program in @($packageRootFiles | Where-Object { $_ -match '^PodWin(\..+)?\.exe$' })) {
        if ($program -cnotin 'PodWin.exe', 'PodWin.McpServer.exe') {
            throw "Unexpected PodWin program in Store payload: $program"
        }
    }
    foreach ($dependencyFile in $dependencyFiles) {
        if (-not $packageRootFiles.Contains($dependencyFile)) {
            throw "Store payload is missing MCP sidecar dependency: $dependencyFile"
        }
    }
    foreach ($name in 'LICENSE', 'LICENSE.txt', 'NOTICE', 'NOTICE.txt', 'Assets/THIRD_PARTY_NOTICES.txt') {
        $null = Read-EntryBytes $name
    }
    $guide = Read-EntryBytes 'docs/user-guide.rst'
    $sourceGuide = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..\docs\user-guide.rst'))
    if ([Convert]::ToBase64String($guide) -cne [Convert]::ToBase64String($sourceGuide)) {
        throw 'Store user guide differs from docs\user-guide.rst.'
    }

    # Check actual PE machines, not just the manifest or cross-build RID.
    $machine = if ($Architecture -eq 'x64') { 0x8664 } else { 0xAA64 }
    foreach ($name in 'PodWin.exe', 'PodWin.McpServer.exe', 'Microsoft.ui.xaml.dll', 'coreclr.dll') {
        $bytes = Read-EntryBytes $name
        if ($bytes.Length -lt 64 -or [BitConverter]::ToUInt16($bytes, 0) -ne 0x5A4D) { throw "Invalid PE: $name" }
        $offset = [BitConverter]::ToInt32($bytes, 0x3C)
        if ($offset -lt 0 -or $offset -gt $bytes.Length - 6 -or
            [BitConverter]::ToUInt32($bytes, $offset) -ne 0x4550 -or
            [BitConverter]::ToUInt16($bytes, $offset + 4) -ne $machine) {
            throw "Store native architecture mismatch: $name"
        }
    }

    # Scan compiled references, user strings, and dependency closure without executing code.
    foreach ($entry in $zip.Entries | Where-Object { $_.FullName -match '(?i)\.(dll|exe|json)$' }) {
        $bytes = Read-EntryBytes $entry.FullName
        foreach ($encoding in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode) {
            if ($encoding.GetString($bytes) -match '(?i)Velopack|velopack_updater|Update\.exe|SetAutoApplyOnStartup|PodWin\.App\.DirectUpdates|https://github\.com/swigerb/PodWin(?![/\w.-])') {
                throw "Direct updater reference in Store payload: $($entry.FullName)"
            }
        }
    }

    # The manifest task is only manageable from Settings when the feature that owns it shipped in the same package.
    if ([Text.Encoding]::UTF8.GetString((Read-EntryBytes 'PodWin.dll')) -notmatch 'LaunchAtSignInViewModel') {
        throw 'Store payload lacks the launch-at-sign-in feature that manages the manifest startup task.'
    }

    # The files that run at every start must carry native code for this package's processor (#403).
    foreach ($name in 'PodWin.dll', 'PodWin.Core.dll', 'PodWin.Presentation.dll', 'Microsoft.WinUI.dll') {
        $image = [Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new((Read-EntryBytes $name)))
        try {
            $native = $image.PEHeaders.CorHeader.ManagedNativeHeaderDirectory
            $signature = if ($native.Size -ge 4) {
                [Text.Encoding]::ASCII.GetString($image.GetSectionData($native.RelativeVirtualAddress).GetContent(0, 4))
            }
            if ($signature -cne "RTR`0") { throw "Startup file without ReadyToRun code in Store payload: $name" }
            if ([int]$image.PEHeaders.CoffHeader.Machine -ne $machine) { throw "ReadyToRun code for another processor in Store payload: $name" }
        }
        finally { $image.Dispose() }
    }
    Write-Output "Unsigned Store payload passed: $Architecture ($Package)"
}
finally { $zip.Dispose() }
