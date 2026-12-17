[CmdletBinding()]
param(
    [string]$PackageDirectory,
    [string]$EvidenceDirectory,
    [string]$ExpectedVersion,
    [switch]$AllowOutsideCi
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function ConvertFrom-WackReport {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$ExpectedVersion
    )

    try {
        [xml]$report = Get-Content -LiteralPath $Path -Raw
    }
    catch {
        throw "WACK report XML is malformed: $($_.Exception.Message)"
    }
    if (-not $report.DocumentElement) {
        throw 'WACK report XML is malformed: no document element.'
    }

    $reportElement = $report.DocumentElement
    if ($reportElement.LocalName -ine 'REPORT') {
        $reportElement = $reportElement.SelectNodes('.//*') |
            Where-Object { $_.LocalName -ieq 'REPORT' } |
            Select-Object -First 1
    }
    if (-not $reportElement) {
        throw 'WACK report XML is malformed: REPORT is missing.'
    }

    function Get-ReportValue {
        param([Parameter(Mandatory)][xml.XmlNode]$Node, [Parameter(Mandatory)][string]$Name)
        foreach ($attribute in @($Node.Attributes)) {
            if ($attribute.LocalName -ieq $Name) {
                return [string]$attribute.Value
            }
        }
        foreach ($child in @($Node.ChildNodes)) {
            if ($child.NodeType -eq [System.Xml.XmlNodeType]::Element -and $child.LocalName -ieq $Name) {
                return [string]$child.InnerText
            }
        }
        return ''
    }

    $overallResult = Get-ReportValue -Node $reportElement -Name 'OVERALL_RESULT'
    if ([string]::IsNullOrWhiteSpace($overallResult)) {
        throw 'WACK report XML is malformed: OVERALL_RESULT is missing.'
    }
    $overallResult = $overallResult.Trim()
    $partialRun = Get-ReportValue -Node $reportElement -Name 'PARTIAL_RUN'
    if ([string]::IsNullOrWhiteSpace($partialRun)) {
        throw 'WACK report XML is malformed: PARTIAL_RUN is missing.'
    }
    if ($partialRun.Trim() -ine 'FALSE') {
        throw "WACK report is a partial run: PARTIAL_RUN='$partialRun'."
    }
    $appName = Get-ReportValue -Node $reportElement -Name 'APP_NAME'
    if ([string]::IsNullOrWhiteSpace($appName)) {
        throw 'WACK report XML is malformed: APP_NAME is missing.'
    }
    if ($appName.Trim() -cne 'MightyB.PodWin') {
        throw "WACK report is for unexpected APP_NAME '$appName'."
    }
    $appVersion = Get-ReportValue -Node $reportElement -Name 'APP_VERSION'
    if ([string]::IsNullOrWhiteSpace($appVersion)) {
        throw 'WACK report XML is malformed: APP_VERSION is missing.'
    }
    if ($appVersion.Trim() -cne $ExpectedVersion) {
        throw "WACK report is for unexpected APP_VERSION '$appVersion'; expected '$ExpectedVersion'."
    }

    $informationalNames = @('General metadata correctness', 'Blocked executables')
    $failedTestNames = @()
    $informationalTestNames = @()
    $tests = @()
    $testElements = @(
        $reportElement.SelectNodes('.//*') |
            Where-Object { $_.LocalName -ieq 'TEST' }
    )
    foreach ($test in $testElements) {
        $id = (Get-ReportValue -Node $test -Name 'INDEX').Trim()
        $name = (Get-ReportValue -Node $test -Name 'NAME').Trim()
        if ([string]::IsNullOrWhiteSpace($name)) {
            $name = (Get-ReportValue -Node $test -Name 'DESCRIPTION').Trim()
        }
        $testResult = (Get-ReportValue -Node $test -Name 'RESULT').Trim()
        $optional = Get-ReportValue -Node $test -Name 'OPTIONAL'
        $executionTime = Get-ReportValue -Node $test -Name 'EXECUTIONTIME'
        if ([string]::IsNullOrWhiteSpace($name) -or [string]::IsNullOrWhiteSpace($testResult)) {
            throw "WACK report XML is malformed: TEST '$id' is missing NAME/DESCRIPTION or RESULT."
        }
        $isOptional = $optional -ieq 'TRUE'
        if ($testResult -cne 'PASS') {
            if ($testResult -ceq 'FAIL' -and
                $isOptional -and
                $informationalNames -ccontains $name) {
                $informationalTestNames += $name
            }
            else {
                $failedTestNames += $name
            }
        }
        $tests += [ordered]@{
            index = $id
            name = $name
            result = $testResult
            optional = $isOptional
            executionTime = $executionTime
        }
    }
    if ($tests.Count -eq 0) {
        throw 'WACK report XML is malformed: no TEST entries were found.'
    }

    return [pscustomobject][ordered]@{
        OverallResult = $overallResult
        Verdict = if ($overallResult -ieq 'PASS' -and $failedTestNames.Count -eq 0) { 'PASS' } else { 'FAIL' }
        FailedTestNames = @($failedTestNames)
        InformationalTestNames = @($informationalTestNames)
        Tests = @($tests)
    }
}

function Test-IsElevated {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-WackTool {
    $path = "${env:ProgramFiles(x86)}\Windows Kits\10\App Certification Kit\appcert.exe"
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Windows App Certification Kit was not found at '$path'."
    }
    return (Get-Item -LiteralPath $path)
}

function Get-Signtool {
    $tool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -File |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending |
        Select-Object -First 1
    if (-not $tool) { throw 'Windows SDK signtool.exe was not found.' }
    return $tool
}

function Invoke-WackValidationMain {
    if ($env:GITHUB_ACTIONS -ne 'true' -and -not $AllowOutsideCi) {
        throw "WACK validation is allowed only in GitHub Actions or with -AllowOutsideCi on an elevated shell."
    }
    if ($AllowOutsideCi -and -not (Test-IsElevated)) {
        throw '-AllowOutsideCi requires an elevated shell.'
    }
    if ([string]::IsNullOrWhiteSpace($ExpectedVersion) -and -not $AllowOutsideCi) {
        throw 'ExpectedVersion is required in CI.'
    }
    if ([string]::IsNullOrWhiteSpace($PackageDirectory) -or
        [string]::IsNullOrWhiteSpace($EvidenceDirectory)) {
        throw 'PackageDirectory and EvidenceDirectory are required.'
    }
    if (-not (Test-Path -LiteralPath $PackageDirectory -PathType Container)) {
        throw "PackageDirectory was not found at '$PackageDirectory'."
    }
    $PackageDirectory = (Resolve-Path -LiteralPath $PackageDirectory).Path
    New-Item -ItemType Directory -Path $EvidenceDirectory -Force | Out-Null
    $EvidenceDirectory = (Resolve-Path -LiteralPath $EvidenceDirectory).Path

    $existing = @(Get-AppxPackage -AllUsers -Name 'MightyB.PodWin')
    if ($existing.Count -ne 0) {
        throw 'Refusing WACK validation because MightyB.PodWin is already installed.'
    }

    $verificationPath = Join-Path $PackageDirectory 'upload-verification.json'
    if (-not (Test-Path -LiteralPath $verificationPath -PathType Leaf)) {
        throw 'upload-verification.json was not found in PackageDirectory.'
    }
    $verification = Get-Content -LiteralPath $verificationPath -Raw | ConvertFrom-Json
    if ($verification.verdict -cne 'PASS') {
        throw 'Store upload verification did not pass.'
    }
    if ([string]::IsNullOrWhiteSpace($ExpectedVersion)) {
        $ExpectedVersion = [string]$verification.version
    }
    if ($ExpectedVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') {
        throw 'ExpectedVersion must be a four-part Store version.'
    }

    $summaryPath = Join-Path $EvidenceDirectory 'wack-summary.json'
    $signedDirectory = Join-Path ([IO.Path]::GetTempPath()) "podwin-wack-$([guid]::NewGuid().ToString('N'))"
    $certificate = $null
    $trustedStore = $null
    $cleanupErrors = @()
    $failure = $null
    $summary = [ordered]@{
        schemaVersion = 1
        upload = [ordered]@{
            sha256 = [string]$verification.upload.sha256
        }
        kit = [ordered]@{}
        os = [ordered]@{}
        packages = @()
        result = 'FAIL'
    }

    try {
        $appcert = Get-WackTool
        $signtool = Get-Signtool
        $kitVersion = $appcert.VersionInfo.ProductVersion
        $os = Get-CimInstance Win32_OperatingSystem
        $summary.kit = [ordered]@{
            path = $appcert.FullName
            version = $kitVersion
        }
        $summary.os = [ordered]@{
            caption = [string]$os.Caption
            version = [string]$os.Version
            build = [string]$os.BuildNumber
            architecture = [string]$os.OSArchitecture
        }

        $subject = 'CN=6B570D4D-EF69-4FE4-A790-CF092F7A9166'
        $certificate = New-SelfSignedCertificate -Type CodeSigningCert `
            -Subject $subject -CertStoreLocation 'Cert:\LocalMachine\My' `
            -HashAlgorithm SHA256 -KeyExportPolicy NonExportable `
            -NotAfter (Get-Date).AddHours(2)
        $trustedStore = [System.Security.Cryptography.X509Certificates.X509Store]::new(
            'TrustedPeople', 'LocalMachine')
        $trustedStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $trustedStore.Add($certificate)
        $trustedStore.Close()
        New-Item -ItemType Directory -Path $signedDirectory -Force | Out-Null

        foreach ($package in @($verification.packages | Sort-Object architecture)) {
            $architecture = [string]$package.architecture
            if ($architecture -notin @('x64', 'arm64')) {
                throw "Unexpected package architecture '$architecture'."
            }
            $unsigned = Join-Path $PackageDirectory "$architecture.msix"
            if (-not (Test-Path -LiteralPath $unsigned -PathType Leaf)) {
                throw "Extracted $architecture package was not found."
            }
            $actualHash = (Get-FileHash -LiteralPath $unsigned -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actualHash -cne [string]$package.sha256) {
                throw "$architecture package SHA-256 differs from upload-verification.json."
            }

            $signed = Join-Path $signedDirectory "$architecture-signed.msix"
            $signed = [IO.Path]::GetFullPath($signed)
            Copy-Item -LiteralPath $unsigned -Destination $signed
            & $signtool.FullName sign /fd SHA256 /s My /sm /sha1 $certificate.Thumbprint $signed
            if ($LASTEXITCODE -ne 0) { throw "Signing the $architecture WACK copy failed." }

            $reportPath = Join-Path $EvidenceDirectory "$architecture-wack.xml"
            $appcertLogPath = Join-Path $EvidenceDirectory "$architecture-appcert.log"
            & $appcert.FullName reset
            if ($LASTEXITCODE -ne 0) { throw "WACK reset failed before the $architecture run." }
            & $appcert.FullName test -appxpackagepath $signed -reportoutputpath $reportPath 2>&1 |
                Tee-Object -FilePath $appcertLogPath
            $appcertExit = $LASTEXITCODE
            if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
                if (Test-Path -LiteralPath $appcertLogPath -PathType Leaf) {
                    Get-Content -LiteralPath $appcertLogPath -Tail 40 | Write-Output
                }
                throw "WACK exited $appcertExit without producing the $architecture report."
            }
            if ($appcertExit -ne 0) {
                Get-Content -LiteralPath $appcertLogPath -Tail 40 | Write-Output
                throw "WACK exited $appcertExit despite producing the $architecture report."
            }
            $parsed = ConvertFrom-WackReport `
                -Path $reportPath `
                -ExpectedVersion $ExpectedVersion
            $execution = if ($architecture -eq 'x64') {
                'WACK x64 package on x64 host; only tests present in the XML are claimed.'
            }
            else {
                'WACK ARM64 package on x64 host; static tests present in the XML only; no native ARM64 install or launch claim.'
            }
            $summary.packages += [ordered]@{
                architecture = $architecture
                sha256 = [string]$package.sha256
                signedCopySha256 = (Get-FileHash -LiteralPath $signed -Algorithm SHA256).Hash.ToLowerInvariant()
                report = $reportPath
                appcertExitCode = $appcertExit
                overallResult = $parsed.OverallResult
                result = $parsed.Verdict
                failedTestNames = @($parsed.FailedTestNames)
                informationalTestNames = @($parsed.InformationalTestNames)
                checksRan = @($parsed.Tests | Where-Object result -In 'PASS', 'FAIL')
                checksNotRun = @($parsed.Tests | Where-Object result -NotIn 'PASS', 'FAIL')
                execution = $execution
            }
            foreach ($installed in @(Get-AppxPackage -AllUsers -Name 'MightyB.PodWin')) {
                Remove-AppxPackage -AllUsers -Package $installed.PackageFullName
            }
        }
        if (@($summary.packages | Where-Object result -ne 'PASS').Count -eq 0 -and
            $summary.packages.Count -eq 2) {
            $summary.result = 'PASS'
        }
    }
    catch {
        $failure = $_
    }
    finally {
        try {
            foreach ($installed in @(Get-AppxPackage -AllUsers -Name 'MightyB.PodWin')) {
                Remove-AppxPackage -AllUsers -Package $installed.PackageFullName
            }
        }
        catch { $cleanupErrors += "Package cleanup failed: $($_.Exception.Message)" }
        try {
            if ($certificate) {
                $thumbprint = $certificate.Thumbprint
                Get-ChildItem 'Cert:\LocalMachine\TrustedPeople' |
                    Where-Object Thumbprint -eq $thumbprint |
                    Remove-Item -Force
                Get-ChildItem 'Cert:\LocalMachine\My' |
                    Where-Object Thumbprint -eq $thumbprint |
                    Remove-Item -Force
            }
        }
        catch { $cleanupErrors += "Certificate cleanup failed: $($_.Exception.Message)" }
        try {
            if ($trustedStore) { $trustedStore.Dispose() }
            if (Test-Path -LiteralPath $signedDirectory) {
                Remove-Item -LiteralPath $signedDirectory -Recurse -Force
            }
        }
        catch { $cleanupErrors += "Signed-copy cleanup failed: $($_.Exception.Message)" }
        $summary.cleanupErrors = @($cleanupErrors)
        $summary | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath $summaryPath -Encoding utf8
    }

    if ($cleanupErrors.Count -ne 0) {
        throw "WACK cleanup failed. $($cleanupErrors -join ' ')"
    }
    if ($failure) {
        throw $failure.Exception
    }
    if ($summary.result -cne 'PASS') {
        throw 'One or more WACK architecture results failed.'
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    Invoke-WackValidationMain
}
