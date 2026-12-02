[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$scratch = Join-Path (Split-Path $PSScriptRoot -Parent) "artifacts\store-staging-test-$([guid]::NewGuid())"
New-Item $scratch -ItemType Directory | Out-Null
try {
    function Assert([bool]$Condition, [string]$Message) {
        if (-not $Condition) { throw $Message }
    }
    function Expect-Failure([scriptblock]$Action, [string]$Expected) {
        $failure = $null
        try { & $Action }
        catch { $failure = $_.Exception.Message }
        Assert ($failure -and $failure -match $Expected) "Expected rejection '$Expected'; got '$failure'."
    }
    function New-Staging([string]$Attempt = '1', [string]$Scope = 'bundle') {
        & "$PSScriptRoot\New-StoreStaging.ps1" -Parent $scratch -RunId 123 -RunAttempt $Attempt -Scope $Scope
    }
    function New-Package([string]$Path, [string]$Architecture, [int]$StartupTaskCount = 1) {
        $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
        try {
            $startupExtension = @'
        <uap5:Extension Category="windows.startupTask" Executable="PodWin.exe" EntryPoint="Windows.FullTrustApplication">
          <uap5:StartupTask TaskId="PodWinStartup" Enabled="false" DisplayName="PodWin" />
        </uap5:Extension>
'@
            $aliasExtension = @'
        <uap3:Extension Category="windows.appExecutionAlias" Executable="PodWin.McpServer.exe" EntryPoint="Windows.FullTrustApplication">
          <uap3:AppExecutionAlias>
            <desktop:ExecutionAlias Alias="podwin-mcp.exe" />
          </uap3:AppExecutionAlias>
        </uap3:Extension>
'@
            $manifest = @'
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
         xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
         xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10"
         xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
         IgnorableNamespaces="uap3 uap5 desktop rescap">
  <Identity Name="MightyB.PodWin" Publisher="CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166" Version="1.2.2.0" ProcessorArchitecture="{0}" />
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.26100.0" MaxVersionTested="10.0.26300.0" />
  </Dependencies>
  <Properties>
    <DisplayName>PodWin</DisplayName>
    <PublisherDisplayName>MightyB</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Applications>
    <Application Id="App" Executable="PodWin.exe" EntryPoint="Windows.FullTrustApplication">
      <Extensions>
{1}
{2}
      </Extensions>
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
'@ -f $Architecture, ($startupExtension * $StartupTaskCount), $aliasExtension
            $appRuntimeConfig = @'
{
  "runtimeOptions": {
    "includedFrameworks": [
      {
        "name": "Microsoft.NETCore.App",
        "version": "11.0.0"
      }
    ]
  }
}
'@
            $sidecarRuntimeConfig = @'
{
  "runtimeOptions": {
    "includedFrameworks": [
      {
        "name": "Microsoft.NETCore.App",
        "version": "11.0.0"
      }
    ]
  }
}
'@
            $sidecarDeps = @'
{
  "runtimeTarget": {
    "name": ".NETCoreApp,Version=v11.0/win"
  },
  "targets": {
    ".NETCoreApp,Version=v11.0/win": {
      "ModelContextProtocol/1.0.0": {
        "runtime": {
          "lib/net11.0/ModelContextProtocol.dll": {}
        }
      },
      "PodWin.McpServer/1.0.0": {}
    }
  },
  "libraries": {
    "ModelContextProtocol/1.0.0": {
      "type": "package",
      "serviceable": true,
      "sha512": "Synthetic"
    },
    "PodWin.McpServer/1.0.0": {
      "type": "project",
      "serviceable": false,
      "sha512": ""
    }
  }
}
'@
            $entries = @{
                'AppxManifest.xml' = [Text.Encoding]::UTF8.GetBytes($manifest)
                'resources.pri' = [byte[]]@(1)
                'PodWin.dll' = [Text.Encoding]::UTF8.GetBytes('Synthetic Store payload: LaunchAtSignInViewModel')
                'PodWin.deps.json' = [Text.Encoding]::UTF8.GetBytes('{ "targets": {}, "libraries": {} }')
                'PodWin.runtimeconfig.json' = [Text.Encoding]::UTF8.GetBytes($appRuntimeConfig)
                'PodWin.McpServer.dll' = [Text.Encoding]::UTF8.GetBytes('Synthetic MCP sidecar')
                'PodWin.McpServer.deps.json' = [Text.Encoding]::UTF8.GetBytes($sidecarDeps)
                'PodWin.McpServer.runtimeconfig.json' = [Text.Encoding]::UTF8.GetBytes($sidecarRuntimeConfig)
                'ModelContextProtocol.dll' = [Text.Encoding]::UTF8.GetBytes('Synthetic MCP dependency')
                'LICENSE' = [byte[]]@(1)
                'LICENSE.txt' = [byte[]]@(1)
                'NOTICE' = [byte[]]@(1)
                'NOTICE.txt' = [byte[]]@(1)
                'docs/user-guide.rst' = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..\docs\user-guide.rst'))
                'Assets/THIRD_PARTY_NOTICES.txt' = [byte[]]@(1)
            }
            $pe = [byte[]]::new(72)
            $pe[0] = 0x4D; $pe[1] = 0x5A; $pe[0x3C] = 64
            $pe[64] = 0x50; $pe[65] = 0x45
            $machine = if ($Architecture -eq 'x64') { [byte[]]@(0x64, 0x86) } else { [byte[]]@(0x64, 0xAA) }
            $pe[68] = $machine[0]; $pe[69] = $machine[1]
            foreach ($name in 'PodWin.exe', 'PodWin.McpServer.exe', 'Microsoft.ui.xaml.dll', 'coreclr.dll') { $entries[$name] = $pe }
            foreach ($entry in $entries.GetEnumerator()) {
                $stream = $zip.CreateEntry($entry.Key).Open()
                try { $stream.Write($entry.Value, 0, $entry.Value.Length) }
                finally { $stream.Dispose() }
            }
        }
        finally { $zip.Dispose() }
    }
    function Add-Artifacts([string]$Root) {
        foreach ($architecture in 'x64', 'arm64') {
            $directory = Join-Path $Root "downloads\$architecture"
            New-Item $directory -ItemType Directory | Out-Null
            New-Package (Join-Path $directory 'same-name.msix') $architecture
        }
    }
    function New-Bundle([string]$Path, [string[]]$Architectures, [switch]$IncludeResourcePackage) {
        $packageElements = @($Architectures | ForEach-Object {
            '      <Package Type="application" Architecture="{0}" Version="1.2.2.0" ResourceId="" FileName="{0}.msix" Offset="0" Size="1" />' -f $_
        })
        if ($IncludeResourcePackage) {
            $packageElements += '      <Package Type="resource" Architecture="neutral" Version="1.2.2.0" ResourceId="en-US" FileName="resources.msix" Offset="0" Size="1" />'
        }
        $packages = $packageElements -join "`n"
        $manifest = @"
<Bundle xmlns="http://schemas.microsoft.com/appx/2013/bundle">
  <Identity Name="MightyB.PodWin" Publisher="CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166" Version="1.2.2.0" />
  <Packages>
$packages
  </Packages>
</Bundle>
"@
        $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
        try {
            $writer = [IO.StreamWriter]::new(
                $zip.CreateEntry('AppxMetadata/AppxBundleManifest.xml').Open(), [Text.Encoding]::UTF8)
            try { $writer.Write($manifest) }
            finally { $writer.Dispose() }
        }
        finally { $zip.Dispose() }
    }

    # Persistent-runner leftovers are preserved, never cleaned or reused.
    foreach ($directory in 'artifacts\store-input', 'artifacts\store-bundle', 'PodWin-Store-123-1-bundle-old') {
        $path = Join-Path $scratch $directory
        New-Item $path -ItemType Directory | Out-Null
        Set-Content (Join-Path $path 'stale.msix') 'stale'
    }
    $roots = @(New-Staging; New-Staging; New-Staging '2'; New-Staging '1' 'x64'; New-Staging '1' 'arm64')
    Assert (@($roots | Select-Object -Unique).Count -eq 5) 'Repeated job/attempt/architecture staging collided.'
    foreach ($root in $roots) {
        Assert (@(Get-ChildItem "$root\packages", "$root\input", "$root\output" -Force).Count -eq 0) 'Fresh staging contains stale files.'
        Add-Artifacts $root
        & "$PSScriptRoot\Prepare-StoreBundle.ps1" -Root $root
        $actual = @(Get-ChildItem "$root\input" -Force | Sort-Object Name)
        Assert (($actual.Name -join ',') -ceq 'arm64.msix,x64.msix') 'Bundle input is not the exact architecture pair.'
        foreach ($architecture in 'x64', 'arm64') {
            Assert ((Get-FileHash "$root\input\$architecture.msix").Hash -eq
                (Get-FileHash "$root\downloads\$architecture\same-name.msix").Hash) 'Staged bytes differ from gated input.'
        }
        Expect-Failure { & "$PSScriptRoot\Prepare-StoreBundle.ps1" -Root $root } 'staging must be empty'
    }
    foreach ($directory in 'artifacts\store-input', 'artifacts\store-bundle', 'PodWin-Store-123-1-bundle-old') {
        Assert ((Get-Content (Join-Path $scratch "$directory\stale.msix")) -eq 'stale') 'Unrelated runner files were modified.'
    }
    foreach ($architecture in 'x64', 'arm64') {
        & "$PSScriptRoot\Test-StorePayloadGate.ps1" -Package "$($roots[0])\input\$architecture.msix" -Architecture $architecture
    }

    $cases = @(
        @{ Name = 'extra file'; Mutate = { param($r) Set-Content "$r\downloads\x64\stale.txt" 'stale' }; Expected = 'exactly one package' }
        @{ Name = 'duplicate package'; Mutate = { param($r) Copy-Item "$r\downloads\x64\same-name.msix" "$r\downloads\x64\old.msix" }; Expected = 'exactly one package' }
        @{ Name = 'nested input'; Mutate = { param($r) New-Item "$r\downloads\x64\nested" -ItemType Directory | Out-Null }; Expected = 'exactly one package' }
        @{ Name = 'unexpected artifact'; Mutate = { param($r) New-Item "$r\downloads\other" -ItemType Directory | Out-Null }; Expected = 'artifact directories' }
        @{ Name = 'missing architecture'; Mutate = { param($r) Move-Item "$r\downloads\arm64" "$r\missing" }; Expected = 'artifact directories' }
        @{ Name = 'swapped architecture'; Mutate = { param($r) Copy-Item "$r\downloads\x64\same-name.msix" "$r\downloads\arm64\same-name.msix" -Force }; Expected = 'architecture mismatch' }
        @{ Name = 'invalid package'; Mutate = { param($r) Set-Content "$r\downloads\x64\same-name.msix" 'invalid' }; Expected = 'Central Directory|archive' }
        @{ Name = 'missing startup extension'; Mutate = {
            param($r)
            Remove-Item -LiteralPath "$r\downloads\x64\same-name.msix"
            New-Package "$r\downloads\x64\same-name.msix" 'x64' 0
        }; Expected = 'exactly one startup task extension; found 0' }
        @{ Name = 'duplicate startup extension'; Mutate = {
            param($r)
            Remove-Item -LiteralPath "$r\downloads\x64\same-name.msix"
            New-Package "$r\downloads\x64\same-name.msix" 'x64' 2
        }; Expected = 'exactly one startup task extension; found 2' }
        @{ Name = 'stale output'; Mutate = { param($r) Set-Content "$r\output\old.msixbundle" 'stale' }; Expected = 'staging must be empty' }
    )
    foreach ($case in $cases) {
        $root = New-Staging
        Add-Artifacts $root
        & $case.Mutate $root
        Expect-Failure { & "$PSScriptRoot\Prepare-StoreBundle.ps1" -Root $root } $case.Expected
        Assert (@(Get-ChildItem "$root\input" -Force).Count -eq 0) "Rejected $($case.Name) left partial bundle inputs."
        Write-Output "Rejected: $($case.Name)"
    }

    $uploadRoot = New-Staging
    $bundle = Join-Path $uploadRoot 'output\PodWin-unsigned.msixbundle'
    $upload = Join-Path $uploadRoot 'output\PodWin.msixupload'
    New-Bundle $bundle @('x64', 'arm64')
    & "$PSScriptRoot\New-StoreUpload.ps1" -Bundle $bundle -Destination $upload
    $archive = [IO.Compression.ZipFile]::OpenRead($upload)
    try {
        $entries = @($archive.Entries)
        Assert ($entries.Count -eq 1 -and $entries[0].FullName -ceq 'PodWin-unsigned.msixbundle') (
            'The Store upload did not contain exactly the gated bundle.')
    }
    finally { $archive.Dispose() }

    $invalidBundles = @(
        @{ Name = 'missing ARM64'; Architectures = @('x64'); Expected = 'exactly two application packages' }
        @{ Name = 'duplicate x64'; Architectures = @('x64', 'x64'); Expected = 'only arm64 and x64 applications' }
        @{ Name = 'extra application'; Architectures = @('x64', 'arm64', 'arm64'); Expected = 'exactly two application packages' }
        @{ Name = 'extra resource package'; Architectures = @('x64', 'arm64'); IncludeResourcePackage = $true; Expected = 'found 3 total packages and 2 applications' }
        @{ Name = 'resource instead of ARM64'; Architectures = @('x64'); IncludeResourcePackage = $true; Expected = 'found 2 total packages and 1 applications' }
    )
    foreach ($invalid in $invalidBundles) {
        $invalidBundle = Join-Path $uploadRoot "output\$($invalid.Name).msixbundle"
        $invalidUpload = Join-Path $uploadRoot "output\$($invalid.Name).msixupload"
        $includeResourcePackage = $invalid.ContainsKey('IncludeResourcePackage') -and $invalid.IncludeResourcePackage
        New-Bundle $invalidBundle $invalid.Architectures -IncludeResourcePackage:$includeResourcePackage
        Expect-Failure {
            & "$PSScriptRoot\New-StoreUpload.ps1" -Bundle $invalidBundle -Destination $invalidUpload
        } $invalid.Expected
        Assert (-not (Test-Path -LiteralPath $invalidUpload)) (
            "Rejected $($invalid.Name) bundle left an upload.")
    }

    # Guard the production callers, not just the helpers.
    $workflow = Get-Content "$PSScriptRoot\..\.github\workflows\build-and-test.yml" -Raw
    Assert (@([regex]::Matches($workflow, 'id: store_staging')).Count -eq 2) 'Each Store job must expose its own staging output.'
    Assert (@([regex]::Matches($workflow, '"root=\$root" >> \$env:GITHUB_OUTPUT')).Count -eq 2) 'Staging roots are not exported as step outputs.'
    Assert ($workflow -notmatch '\$\{\{\s*env\.STORE_ROOT\s*\}\}') 'An action input uses the job environment instead of a step output.'
    Assert ($workflow -match 'name: store-package-\$\{\{ matrix\.architecture \}\}\s+path: \$\{\{ steps\.store_staging\.outputs\.root \}\}\\input\\\*') 'Producer upload does not use its staging step output.'
    Assert ($workflow -match 'name: store-package-x64\s+path: \$\{\{ steps\.store_staging\.outputs\.root \}\}\\downloads\\x64') 'x64 download is not exact and isolated.'
    Assert ($workflow -match 'name: store-package-arm64\s+path: \$\{\{ steps\.store_staging\.outputs\.root \}\}\\downloads\\arm64') 'ARM64 download is not exact and isolated.'
    Assert ($workflow -match 'name: store-msixbundle\s+path: \$\{\{ steps\.store_staging\.outputs\.root \}\}\\output\\PodWin\.msixupload\s+if-no-files-found: error') 'Store artifact must contain exactly the upload from its staging step output.'
    Assert ($workflow -match 'New-StoreUpload\.ps1 -Bundle "\$env:STORE_ROOT\\output\\PodWin-unsigned\.msixbundle" -Destination "\$env:STORE_ROOT\\output\\PodWin\.msixupload"') 'Store upload wrapping is missing.'
    Assert ($workflow -notmatch 'pattern: store-package-|merge-multiple:|artifacts\\store-input|artifacts\\store-bundle') 'Shared or wildcard bundle staging returned.'
    Assert ($workflow -match '-p:AppxPackageDir=\$env:STORE_ROOT\\packages\\') 'Producer package output is not isolated.'
    Assert ($workflow -match 'Prepare-StoreBundle.ps1 -Root \$env:STORE_ROOT') 'Production bundle preparation is missing.'
    Assert ($workflow -match "if \(\`$LASTEXITCODE -ne 0\) \{ throw 'Unsigned Store bundle creation failed.' \}") 'MakeAppx failure handling changed.'

    $publish = Get-Content "$PSScriptRoot\..\.github\workflows\store-publish.yml" -Raw
    Assert ($publish -match '\$uploaded = Join-Path \$env:RUNNER_TEMP ''store\\PodWin\.msixupload''') 'Publishing does not consume the single uploaded Store artifact.'
    Assert ($publish -match '\$entries\.Count -ne 1 -or \$entries\[0\]\.FullName -cne ''PodWin-unsigned\.msixbundle''') 'Publishing does not enforce the exact upload entry.'
    Assert ($publish -match '\[IO\.Compression\.ZipFileExtensions\]::ExtractToFile\(\$entries\[0\], \$bundle\)') 'Publishing does not extract the bundle before re-gating it.'
    Assert ($publish -match '\\tools\\New-StoreUpload\.ps1 -Bundle \$bundle -Destination \$regated') 'Publishing does not re-gate the extracted bundle.'
    Assert ($publish -match 'confirm_no_staged_draft_edits:\s+description:.*\s+required: true\s+type: boolean\s+default: false') 'Publishing does not require an explicit no-staged-draft confirmation.'
    Assert ($publish -match 'CONFIRM_NO_STAGED_DRAFT_EDITS: \$\{\{ inputs\.confirm_no_staged_draft_edits \}\}[\s\S]*?if \(\$env:CONFIRM_NO_STAGED_DRAFT_EDITS -ne ''true''\)') 'Publishing does not reject a missing no-staged-draft confirmation before submission.'

    function Assert-StoreCliVersion([string]$Source) {
        $step = [regex]::Match($Source, '(?ms)^      - uses: microsoft/microsoft-store-apppublisher@[^\r\n]+\s+with:\s+version: (?<version>[^\s\r\n]+)')
        Assert ($step.Success) 'Microsoft Store Developer CLI setup must declare an exact version.'
        Assert ($step.Groups['version'].Value -cne 'latest') 'Microsoft Store Developer CLI version cannot float to latest.'
        Assert ($step.Groups['version'].Value -cmatch '^v\d+\.\d+\.\d+$') 'Microsoft Store Developer CLI version must be an exact release tag.'
    }
    Assert-StoreCliVersion $publish
    $cliMutations = @(
        { param($s) [regex]::Replace($s, '(?m)^        with:\r?\n          version: [^\r\n]+\r?\n', '') }
        { param($s) [regex]::Replace($s, 'version: v\d+\.\d+\.\d+', 'version: latest') }
    )
    foreach ($mutation in $cliMutations) {
        $mutated = & $mutation $publish
        Expect-Failure { Assert-StoreCliVersion $mutated } 'exact version|cannot float'
    }
    Write-Output 'Store staging isolation passed: repeat execution, preserved leftovers, exact package bytes, contamination rejection, workflow wiring.'
}
finally { Remove-Item -LiteralPath $scratch -Recurse -Force }
