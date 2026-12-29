[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$gate = Join-Path $PSScriptRoot 'Test-StorePayload.ps1'
& $gate -Package $Package -Architecture $Architecture
$root = Split-Path $PSScriptRoot -Parent
[xml]$buildProps = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
$productVersions = @(
    $buildProps.SelectNodes('/Project/PropertyGroup/Version') |
        ForEach-Object { $_.InnerText } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Sort-Object -Unique
)
if ($productVersions.Count -ne 1 -or $productVersions[0] -cnotmatch '^\d+\.\d+\.\d+$') {
    throw "Directory.Build.props must declare one numeric Product Version."
}
$productVersion = $productVersions[0]
$storeVersion = "$productVersion.0"
$versionParts = $productVersion.Split('.')
$rejectedStoreVersion = "$($versionParts[0]).$($versionParts[1]).$([int]$versionParts[2] + 1).0"
$scratchRoot = Join-Path $root 'artifacts\store-payload-gate'
New-Item $scratchRoot -ItemType Directory -Force | Out-Null
$scratch = Join-Path $scratchRoot ([guid]::NewGuid())
New-Item $scratch -ItemType Directory | Out-Null
try {
    $cases = @(
        @{ Entry = 'PodWin.McpServer.exe'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: PodWin\.McpServer\.exe$' }
        @{ Entry = 'resources.pri'; Mode = 'Remove'; Expected = 'Missing or empty.*resources.pri' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Remove'; Expected = 'Missing or empty.*AppxManifest.xml' }
        @{ Entry = 'LICENSE'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: LICENSE$' }
        @{ Entry = 'LICENSE.txt'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: LICENSE\.txt$' }
        @{ Entry = 'NOTICE'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: NOTICE$' }
        @{ Entry = 'NOTICE.txt'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: NOTICE\.txt$' }
        @{ Entry = 'docs/user-guide.rst'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: docs/user-guide\.rst$' }
        @{ Entry = 'docs/user-guide.rst'; Mode = 'Empty'; Expected = 'Missing or empty Store payload entry: docs/user-guide\.rst$' }
        @{ Entry = 'docs/user-guide.rst'; Mode = 'Reference'; Expected = 'Store user guide differs from docs\\user-guide\.rst' }
        @{ Entry = 'Assets/THIRD_PARTY_NOTICES.txt'; Mode = 'Remove'; Expected = 'Missing or empty Store payload entry: Assets/THIRD_PARTY_NOTICES\.txt$' }
        @{ Entry = 'Update.exe'; Mode = 'Add'; Expected = 'Direct updater file.*Update.exe' }
        @{ Entry = 'Velopack.dll'; Mode = 'Add'; Expected = 'Direct updater file.*Velopack.dll' }
        @{ Entry = 'DirectML.dll'; Mode = 'Add'; Expected = 'Unused Windows App SDK file.*DirectML\.dll' }
        @{ Entry = 'onnxruntime.dll'; Mode = 'Add'; Expected = 'Unused Windows App SDK file.*onnxruntime\.dll' }
        @{ Entry = 'DWriteCore.dll'; Mode = 'Add'; Expected = 'Unused Windows App SDK file.*DWriteCore\.dll' }
        @{ Entry = 'Microsoft.Windows.AI.Text.dll'; Mode = 'Add'; Expected = 'Unused Windows App SDK file.*Microsoft\.Windows\.AI\.Text\.dll' }
        @{ Entry = 'Microsoft.Windows.Search.dll'; Mode = 'Add'; Expected = 'Unused Windows App SDK file.*Microsoft\.Windows\.Search\.dll' }
        @{ Entry = 'Microsoft.Windows.Widgets.dll'; Mode = 'Add'; Expected = 'Unused Windows App SDK file.*Microsoft\.Windows\.Widgets\.dll' }
        @{ Entry = 'createdump.exe'; Mode = 'Add'; Expected = '\.NET debugger file.*createdump\.exe' }
        @{ Entry = 'mscordbi.dll'; Mode = 'Add'; Expected = '\.NET debugger file.*mscordbi\.dll' }
        @{ Entry = 'mscordaccore.dll'; Mode = 'Add'; Expected = '\.NET debugger file.*mscordaccore\.dll' }
        @{ Entry = 'Microsoft.DiaSymReader.Native.amd64.dll'; Mode = 'Add'; Expected = '\.NET debugger file.*DiaSymReader' }
        @{ Entry = 'THIRD_PARTY_NOTICES.txt'; Mode = 'Add'; Expected = 'Second copy of the third-party notices.*THIRD_PARTY_NOTICES\.txt' }
        @{ Entry = 'nl-NL/Microsoft.ui.xaml.dll.mui'; Mode = 'Add'; Expected = 'language that PodWin does not offer.*nl-NL' }
        @{ Entry = 'ja-JP/Microsoft.ui.xaml.dll.mui'; Mode = 'Remove'; Expected = 'Missing or empty WinUI texts in Store payload: ja-JP' }
        @{ Entry = 'PodWin.deps.json'; Mode = 'Reference'; Expected = 'Direct updater reference.*PodWin.deps.json' }
        @{ Entry = 'PodWin.dll'; Mode = 'Reference'; Expected = 'Direct updater reference.*PodWin.dll' }
        @{ Entry = 'PodWin.dll'; Mode = 'UpdaterType'; Expected = 'Direct updater reference.*PodWin.dll' }
        @{ Entry = 'PodWin.dll'; Mode = 'UpdaterEndpoint'; Expected = 'Direct updater reference.*PodWin.dll' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeRuntime'; Expected = 'Test-only runtime found in Store payload' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeType'; Text = 'NativeSmokeSandboxServices'; Expected = 'Test-only smoke type found in Store payload: NativeSmokeSandboxServices' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeType'; Text = 'NativeSmokeStartup'; Expected = 'Test-only smoke type found in Store payload: NativeSmokeStartup' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeType'; Text = 'NativeSmokeStartupTaskSource'; Expected = 'Test-only smoke type found in Store payload: NativeSmokeStartup' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeType'; Text = 'NativeSmokeShellLauncher'; Expected = 'Test-only smoke type found in Store payload: NativeSmokeShellLauncher' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeArgument'; Expected = 'Test-only launch argument found in Store payload' }
        @{ Entry = 'PodWin.dll'; Mode = 'SmokeArgumentOdd'; Expected = 'Test-only launch argument found in Store payload' }
        @{ Entry = 'AppxSignature.p7x'; Mode = 'Add'; Expected = 'Expected an unsigned' }
        @{ Entry = 'PodWin.exe'; Mode = 'Machine'; Expected = 'architecture mismatch.*PodWin.exe' }
        @{ Entry = 'Microsoft.ui.xaml.dll'; Mode = 'Machine'; Expected = 'architecture mismatch.*Microsoft.ui.xaml.dll' }
        @{ Entry = 'coreclr.dll'; Mode = 'Machine'; Expected = 'architecture mismatch.*coreclr.dll' }
        @{ Entry = 'PodWin.McpServer.runtimeconfig.json'; Mode = 'Manifest'; Pattern = '(?s)"includedFrameworks"\s*:\s*\[\s*(\{\s*"name"\s*:\s*"Microsoft\.NETCore\.App".*?\})\s*\]'; Replacement = '"framework": $1'; Expected = 'MCP sidecar runtimeconfig\.json must be self-contained: runtimeOptions\.framework' }
        @{ Entry = 'PodWin.McpServer.runtimeconfig.json'; Mode = 'Manifest'; Pattern = '(?s)"includedFrameworks"\s*:\s*\[\s*(\{\s*"name"\s*:\s*"Microsoft\.NETCore\.App".*?\})\s*\]'; Replacement = '"frameworks": [$1]'; Expected = 'MCP sidecar runtimeconfig\.json must be self-contained: runtimeOptions\.frameworks' }
        @{ Entry = 'PodWin.McpServer.runtimeconfig.json'; Mode = 'Manifest'; Pattern = '("name"\s*:\s*"Microsoft\.NETCore\.App"\s*,\s*"version"\s*:\s*")[^"]+(")'; Replacement = '${1}0.0.0${2}'; Expected = 'MCP sidecar \.NET runtime version 0\.0\.0 differs from the App runtime version' }
        @{ Entry = 'ModelContextProtocol.dll'; Mode = 'Relocate'; Expected = 'missing MCP sidecar dependency: ModelContextProtocol\.dll' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(?s)\s*<Extensions>.*?</Extensions>'; Replacement = ''; Expected = 'exactly one startup task extension; found 0' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(?s)(<uap5:Extension Category="windows\.startupTask".*?</uap5:Extension>)'; Replacement = '$1$1'; Expected = 'exactly one startup task extension; found 2' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = 'TaskId="PodWinStartup"'; Replacement = 'TaskId="OtherStartup"'; Expected = "single TaskId 'PodWinStartup'" }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = 'Enabled="false"'; Replacement = 'Enabled="true"'; Expected = 'startup task must be opt-in' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = ' Enabled="false"'; Replacement = ''; Expected = 'startup task must be opt-in' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(Category="windows\.startupTask" Executable=")[^"]*"'; Replacement = '${1}Other.exe"'; Expected = 'executable and entry point \(Executable differs' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(Category="windows\.startupTask" Executable="[^"]*" EntryPoint=")[^"]*"'; Replacement = '${1}Other.Entry"'; Expected = 'executable and entry point \(EntryPoint differs' }
        @{ Entry = 'PodWin.dll'; Mode = 'Feature'; Expected = 'lacks the launch-at-sign-in feature' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(<Identity[^>]*\sName=")MightyB\.PodWin"'; Replacement = '${1}PodWin.Unreserved.Placeholder"'; Expected = 'reserved Partner Center identity' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = 'Publisher="CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166"'; Replacement = 'Publisher="CN=PodWin-Unsigned-Placeholder"'; Expected = 'reserved Partner Center identity' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '<PublisherDisplayName>MightyB<'; Replacement = '<PublisherDisplayName>Other<'; Expected = 'reserved Partner Center identity' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(<Identity[^>]*\sVersion="\d+\.\d+\.\d+\.)0"'; Replacement = '${1}1"'; Expected = 'Major\.Minor\.Build\.0' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = [regex]::Escape("Version=`"$storeVersion`""); Replacement = "Version=`"$rejectedStoreVersion`""; Expected = "must match the $([regex]::Escape($productVersion)) product version" }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = 'MinVersion="10\.0\.26100\.0"'; Replacement = 'MinVersion="10.0.22621.0"'; Expected = 'MinVersion=10\.0\.26100\.0' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = 'MaxVersionTested="10\.0\.26300\.0"'; Replacement = 'MaxVersionTested="10.0.26100.0"'; Expected = 'MaxVersionTested=10\.0\.26300\.0' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Name = 'SecondApplication'; Pattern = '(\s*</Applications>)'; Replacement = '    <Application Id="McpServer" Executable="PodWin.McpServer.exe" EntryPoint="Windows.FullTrustApplication" />$1'; Expected = "exactly one PodWin Application.*found 2" }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Pattern = '(?s)\s*<uap3:Extension Category="windows\.appExecutionAlias".*?</uap3:Extension>'; Replacement = ''; Expected = 'exactly one MCP app execution alias; found 0' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Name = 'AliasTargetsPodWin'; Pattern = '(<uap3:Extension Category="windows\.appExecutionAlias"[^>]*Executable=")PodWin\.McpServer\.exe(")'; Replacement = '${1}PodWin.exe${2}'; Expected = 'execution alias must target PodWin\.McpServer\.exe' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Name = 'AliasMissingExecutable'; Pattern = '\s+Executable="PodWin\.McpServer\.exe"(?=\s+EntryPoint="Windows\.FullTrustApplication")'; Replacement = ''; Expected = 'execution alias must target PodWin\.McpServer\.exe' }
        # MakeAppx refuses a second windows.appExecutionAlias extension on one application (error 80080204), so the
        # gate must never let one through. The shell broker is a mode of the MCP program and has no alias of its own.
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Name = 'SecondAliasExtension'; Pattern = '(?s)(<uap3:Extension Category="windows\.appExecutionAlias".*?</uap3:Extension>)'; Replacement = '$1<uap3:Extension Category="windows.appExecutionAlias" Executable="PodWin.ShellBroker.exe" EntryPoint="Windows.FullTrustApplication"><uap3:AppExecutionAlias><desktop:ExecutionAlias Alias="podwin-shell.exe" /></uap3:AppExecutionAlias></uap3:Extension>'; Expected = 'exactly one MCP app execution alias; found 2' }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Name = 'ThirdAliasInTheSameExtension'; Pattern = '(<desktop:ExecutionAlias Alias="podwin-mcp\.exe" />)'; Replacement = '$1<desktop:ExecutionAlias Alias="podwin-shell.exe" />'; Expected = "execution aliases must be 'podwin-mcp\.exe' and 'podwin\.exe'" }
        @{ Entry = 'AppxManifest.xml'; Mode = 'Manifest'; Name = 'CommandLineAliasMissing'; Pattern = '\s*<desktop:ExecutionAlias Alias="podwin\.exe" />'; Replacement = ''; Expected = "execution aliases must be 'podwin-mcp\.exe' and 'podwin\.exe'" }
        @{ Entry = 'PodWin.ShellBroker.exe'; Mode = 'Empty'; Name = 'SeparateShellBrokerProgram'; Expected = 'Unexpected PodWin program in Store payload: PodWin\.ShellBroker\.exe' }
        @{ Entry = 'PodWin.Extra.exe'; Mode = 'Empty'; Name = 'ExtraPodWinProgram'; Expected = 'Unexpected PodWin program in Store payload: PodWin\.Extra\.exe' }
        @{ Entry = 'PodWin.dll'; Mode = 'NoNativeCode'; Expected = 'without ReadyToRun code.*PodWin\.dll' }
        @{ Entry = 'PodWin.Core.dll'; Mode = 'NoNativeCode'; Expected = 'without ReadyToRun code.*PodWin\.Core\.dll' }
        @{ Entry = 'PodWin.Presentation.dll'; Mode = 'NoNativeCode'; Expected = 'without ReadyToRun code.*PodWin\.Presentation\.dll' }
        @{ Entry = 'Microsoft.WinUI.dll'; Mode = 'NoNativeCode'; Expected = 'without ReadyToRun code.*Microsoft\.WinUI\.dll' }
        @{ Entry = 'Microsoft.WinUI.dll'; Mode = 'Machine'; Expected = 'ReadyToRun code for another processor.*Microsoft\.WinUI\.dll' }
        @{ Entry = 'PodWin.McpServer.dll'; Mode = 'Feature'; Expected = 'lacks the shell broker mode' }
    )
    foreach ($case in $cases) {
        $name = if ($case.ContainsKey('Name')) { $case.Name } else { "$($case.Entry)/$($case.Mode)" }
        $copy = Join-Path $scratch "$([guid]::NewGuid()).msix"
        $archive = [IO.MemoryStream]::new()
        $original = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Package).Path)
        $archive.Write($original, 0, $original.Length)
        $archive.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($archive, [IO.Compression.ZipArchiveMode]::Update, $true)
        try {
            $entry = $zip.GetEntry($case.Entry)
            if ($case.Mode -in 'Machine', 'NoNativeCode') {
                $inputStream = $entry.Open()
                $buffer = [IO.MemoryStream]::new()
                try { $inputStream.CopyTo($buffer); $bytes = $buffer.ToArray() }
                finally { $inputStream.Dispose(); $buffer.Dispose() }
                if ($case.Mode -eq 'Machine') {
                    $offset = [BitConverter]::ToInt32($bytes, 0x3C)
                    $bytes[$offset + 4] = 0
                    $bytes[$offset + 5] = 0
                }
                else {
                    # An ordinary assembly has no native header: clear its address and size in the .NET header.
                    $image = [Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new($bytes))
                    try { [Array]::Clear($bytes, $image.PEHeaders.CorHeaderStartOffset + 64, 8) }
                    finally { $image.Dispose() }
                }
            }
            elseif ($case.Mode -eq 'Manifest') {
                $reader = [IO.StreamReader]::new($entry.Open(), [Text.Encoding]::UTF8)
                try { $text = $reader.ReadToEnd() }
                finally { $reader.Dispose() }
                $mutated = [regex]::Replace($text, $case.Pattern, $case.Replacement)
                if ($mutated -ceq $text) { throw "Gate mutation pattern did not match: $($case.Entry)" }
                $bytes = [Text.Encoding]::UTF8.GetBytes($mutated)
            }
            elseif ($case.Mode -eq 'Relocate') {
                $inputStream = $entry.Open()
                $buffer = [IO.MemoryStream]::new()
                try { $inputStream.CopyTo($buffer); $bytes = $buffer.ToArray() }
                finally { $inputStream.Dispose(); $buffer.Dispose() }
            }
            elseif ($case.Mode -eq 'Feature') { $bytes = [Text.Encoding]::UTF8.GetBytes('PodWin payload without the sign-in feature') }
            elseif ($case.Mode -eq 'UpdaterType') { $bytes = [Text.Encoding]::UTF8.GetBytes('PodWin.App.DirectUpdates.UpdateViewModel') }
            elseif ($case.Mode -eq 'UpdaterEndpoint') { $bytes = [Text.Encoding]::Unicode.GetBytes('https://github.com/swigerb/PodWin') }
            elseif ($case.Mode -eq 'SmokeRuntime') { $bytes = [Text.Encoding]::UTF8.GetBytes('NativeSmokeRuntime') }
            elseif ($case.Mode -eq 'SmokeType') { $bytes = [Text.Encoding]::UTF8.GetBytes($case.Text) }
            elseif ($case.Mode -eq 'SmokeArgument') { $bytes = [Text.Encoding]::Unicode.GetBytes('--native-smoke-consent-preview') }
            elseif ($case.Mode -eq 'SmokeArgumentOdd') {
                $bytes = [byte[]] (@([byte] 0) + [Text.Encoding]::Unicode.GetBytes('--native-smoke-consent-preview'))
            }
            elseif ($case.Mode -eq 'Empty') { $bytes = [byte[]]::new(0) }
            else { $bytes = [Text.Encoding]::Unicode.GetBytes('Velopack.VelopackApp SetAutoApplyOnStartup') }
            if ($entry) { $entry.Delete() }
            if ($case.Mode -ne 'Remove') {
                $outputName = if ($case.Mode -eq 'Relocate') { "PayloadDecoy\$($case.Entry)" } else { $case.Entry }
                $outputStream = $zip.CreateEntry($outputName).Open()
                try { $outputStream.Write($bytes, 0, $bytes.Length) }
                finally { $outputStream.Dispose() }
            }
        }
        finally {
            $zip.Dispose()
            try { [IO.File]::WriteAllBytes($copy, $archive.ToArray()) }
            finally { $archive.Dispose() }
        }
        $failure = $null
        try { & $gate -Package $copy -Architecture $Architecture }
        catch { $failure = $_.Exception.Message }
        if (-not $failure -or $failure -notmatch $case.Expected) {
            throw "Gate failed mutation ${name}: $failure"
        }
        Write-Output "Rejected mutation: $name"
    }
    Write-Output "Rejected $($cases.Count) Store payload mutations."
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force
    if (@(Get-ChildItem -LiteralPath $scratchRoot -Force).Count -eq 0) {
        Remove-Item -LiteralPath $scratchRoot -Force
    }
}
