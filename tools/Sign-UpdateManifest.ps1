[CmdletBinding(DefaultParameterSetName = 'Sign')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Sign')]
    [Parameter(Mandatory, ParameterSetName = 'Verify')]
    [string]$Package,
    [Parameter(Mandatory, ParameterSetName = 'Sign')]
    [Parameter(Mandatory, ParameterSetName = 'Verify')]
    [string]$Version,
    [Parameter(Mandatory, ParameterSetName = 'Sign')]
    [Parameter(Mandatory, ParameterSetName = 'Verify')]
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Channel,
    [Parameter(Mandatory, ParameterSetName = 'Sign')]
    [string]$OutFile,
    [Parameter(ParameterSetName = 'Sign')]
    [ValidateRange(1, 400)]
    [int]$ValidityDays = 365,
    [Parameter(Mandatory, ParameterSetName = 'Verify')]
    [string]$Manifest,
    [Parameter(ParameterSetName = 'Sign')]
    [Parameter(ParameterSetName = 'Verify')]
    [string]$PublicKeysFrom = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Directory.Build.props'),
    [Parameter(Mandatory, ParameterSetName = 'Verify')]
    [switch]$Verify
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$semVerPattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(\.(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$'
$messagePrefix = [Text.Encoding]::ASCII.GetBytes("PodWin update manifest v1`n")
$utf8 = [Text.UTF8Encoding]::new($false)
$privateKeyText = $null
$privateKeyBytes = $null
$signer = $null

function Get-PinnedKeys([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Pinned public key properties file not found: $Path"
    }
    [xml]$properties = Get-Content -LiteralPath $Path -Raw
    $nodes = @(
        $properties.Project.PropertyGroup |
            ForEach-Object { $_.SelectSingleNode('PodWinUpdatePublicKeys') } |
            Where-Object { $_ }
    )
    if ($nodes.Count -ne 1) {
        throw 'The update trust root must be declared exactly once in the public key properties file.'
    }
    $text = [string]$nodes[0].InnerText
    if ([string]::IsNullOrWhiteSpace($text)) {
        throw 'The update trust root is not configured in the public key properties file.'
    }
    $keys = @($text.Split(',') | ForEach-Object { $_.Trim() })
    if ($keys.Count -lt 1 -or $keys.Count -gt 4 -or @($keys | Where-Object { -not $_ }).Count) {
        throw 'The update trust root properties are invalid.'
    }
    $ids = @{}
    foreach ($encoded in $keys) {
        $spki = $null
        $publicKey = $null
        try {
            $spki = [Convert]::FromBase64String($encoded)
            $publicKey = [Security.Cryptography.ECDsa]::Create()
            $consumed = 0
            $publicKey.ImportSubjectPublicKeyInfo($spki, [ref]$consumed)
            if ($consumed -ne $spki.Length -or
                $publicKey.ExportParameters($false).Curve.Oid.Value -cne '1.2.840.10045.3.1.7') {
                throw 'The pinned update key must be a P-256 SubjectPublicKeyInfo key.'
            }
            $id = Get-KeyId $spki
            if ($ids.ContainsKey($id)) { throw 'The update trust root contains a duplicate key.' }
            $ids[$id] = $true
        }
        finally {
            if ($publicKey) { $publicKey.Dispose() }
            if ($spki) { [Array]::Clear($spki, 0, $spki.Length) }
        }
    }
    return $keys
}

function Get-KeyId([byte[]]$SubjectPublicKeyInfo) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($SubjectPublicKeyInfo)).ToLowerInvariant()
}

function Assert-ExactMembers([byte[]]$Json, [string[]]$Names) {
    $document = [Text.Json.JsonDocument]::Parse([ReadOnlyMemory[byte]]::new($Json))
    try {
        $properties = @($document.RootElement.EnumerateObject())
        if ($properties.Count -ne $Names.Count -or
            @($properties | ForEach-Object Name | Sort-Object -Unique).Count -ne $Names.Count) {
            throw 'The signed update JSON has duplicate or missing members.'
        }
        foreach ($name in $Names) {
            if (@($properties | Where-Object Name -ceq $name).Count -ne 1) {
                throw "The signed update JSON has an unexpected member."
            }
        }
    }
    finally {
        $document.Dispose()
    }
}

function Assert-PackageBindings(
    [object]$Payload,
    [IO.FileInfo]$PackageFile,
    [string]$ExpectedVersion,
    [string]$ExpectedChannel
) {
    if ($Payload.type -cne 'podwin-direct-update-manifest' -or $Payload.schema -ne 1 -or
        $Payload.appId -cne 'PodWin' -or $Payload.channel -cne $ExpectedChannel) {
        throw 'The signed update manifest identity is invalid.'
    }
    if ($Payload.version -cne $ExpectedVersion) {
        throw 'The signed update manifest version is invalid.'
    }
    $expectedName = "PodWin-$ExpectedVersion-$ExpectedChannel-full.nupkg"
    if ($PackageFile.Name -cne $expectedName -or $Payload.fileName -cne $expectedName) {
        throw 'The signed update manifest file name is invalid.'
    }
    if ([long]$Payload.size -ne $PackageFile.Length -or $PackageFile.Length -le 0 -or
        $PackageFile.Length -gt 1GB) {
        throw 'The signed update manifest package size is invalid.'
    }
    if ([string]$Payload.sha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw 'The signed update manifest SHA-256 is invalid.'
    }
    $actualHash = (Get-FileHash -LiteralPath $PackageFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -cne $Payload.sha256) {
        throw 'The signed update manifest package hash is invalid.'
    }
    $issuedAt = [DateTimeOffset]::Parse(
        [string]$Payload.issuedAt,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal)
    $expiresAt = [DateTimeOffset]::Parse(
        [string]$Payload.expiresAt,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal)
    $now = [DateTimeOffset]::UtcNow
    if ($issuedAt -gt $now.AddMinutes(5)) { throw 'The signed update manifest issue time is in the future.' }
    if ($expiresAt -le $now) { throw 'The signed update manifest has expired.' }
    $span = $expiresAt - $issuedAt
    if ($span -le [TimeSpan]::Zero -or $span -gt [TimeSpan]::FromDays(400)) {
        throw 'The signed update manifest validity interval is invalid.'
    }
}

function Verify-Manifest(
    [string]$ManifestPath,
    [IO.FileInfo]$PackageFile,
    [string]$ExpectedVersion,
    [string]$ExpectedChannel,
    [string[]]$PinnedKeys
) {
    $envelopeBytes = [IO.File]::ReadAllBytes($ManifestPath)
    if ($envelopeBytes.Length -gt 64KB) { throw 'The update manifest envelope exceeds the size limit.' }
    Assert-ExactMembers $envelopeBytes @('keyId', 'payload', 'signature')
    $envelope = $utf8.GetString($envelopeBytes) | ConvertFrom-Json
    if (-not $envelope.keyId -or $envelope.keyId -cnotmatch '^[0-9a-f]{64}$') {
        throw 'The signed update manifest key ID is invalid.'
    }

    $trusted = $null
    foreach ($encoded in $PinnedKeys) {
        try {
            $spki = [Convert]::FromBase64String($encoded)
            if ((Get-KeyId $spki) -ceq $envelope.keyId) {
                $trusted = $spki
                break
            }
        }
        catch [FormatException] { throw 'The pinned update trust root contains invalid base64.' }
    }
    if (-not $trusted) { throw 'The signer key is not pinned in PodWinUpdatePublicKeys.' }

    $payload = [Convert]::FromBase64String([string]$envelope.payload)
    $signature = [Convert]::FromBase64String([string]$envelope.signature)
    if ($signature.Length -ne 64) { throw 'The signed update manifest signature length is invalid.' }
    $message = [byte[]]::new($messagePrefix.Length + $payload.Length)
    [Array]::Copy($messagePrefix, 0, $message, 0, $messagePrefix.Length)
    [Array]::Copy($payload, 0, $message, $messagePrefix.Length, $payload.Length)
    $verifier = [Security.Cryptography.ECDsa]::Create()
    try {
        $consumed = 0
        $verifier.ImportSubjectPublicKeyInfo($trusted, [ref]$consumed)
        if ($consumed -ne $trusted.Length) { throw 'The pinned update key is invalid.' }
        if ($verifier.ExportParameters($false).Curve.Oid.Value -cne '1.2.840.10045.3.1.7') {
            throw 'The pinned update key must use P-256.'
        }
        if (-not $verifier.VerifyData(
                $message,
                $signature,
                [Security.Cryptography.HashAlgorithmName]::SHA256,
                [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)) {
            throw 'The signed update manifest signature is invalid.'
        }
    }
    finally {
        $verifier.Dispose()
        [Array]::Clear($message, 0, $message.Length)
    }

    Assert-ExactMembers $payload @(
        'type', 'schema', 'appId', 'channel', 'version', 'fileName', 'size', 'sha256', 'issuedAt', 'expiresAt')
    $decoded = $utf8.GetString($payload) | ConvertFrom-Json
    Assert-PackageBindings $decoded $PackageFile $ExpectedVersion $ExpectedChannel
}

try {
    if ($Version -cnotmatch $semVerPattern) {
        throw 'Version must be strict SemVer 2.0 without a leading v.'
    }
    $packageFile = Get-Item -LiteralPath $Package -ErrorAction Stop
    if ($packageFile.PSIsContainer) { throw 'Package must identify a file.' }
    $expectedName = "PodWin-$Version-$Channel-full.nupkg"
    if ($packageFile.Name -cne $expectedName) { throw "Package name must be exactly $expectedName." }
    $pinnedKeys = @(Get-PinnedKeys $PublicKeysFrom)

    if ($Verify) {
        Verify-Manifest $Manifest $packageFile $Version $Channel $pinnedKeys
        Write-Output "Verified signed update manifest: $Manifest"
        return
    }

    $privateKeyText = [Environment]::GetEnvironmentVariable('PODWIN_UPDATE_SIGNING_KEY')
    if ([string]::IsNullOrWhiteSpace($privateKeyText)) {
        throw 'PODWIN_UPDATE_SIGNING_KEY is not configured. The update manifest was not signed.'
    }
    $privateKeyBytes = [Convert]::FromBase64String($privateKeyText)
    $signer = [Security.Cryptography.ECDsa]::Create()
    $consumed = 0
    $signer.ImportPkcs8PrivateKey($privateKeyBytes, [ref]$consumed)
    if ($consumed -ne $privateKeyBytes.Length) { throw 'The update signing key is invalid.' }
    [Array]::Clear($privateKeyBytes, 0, $privateKeyBytes.Length)
    $privateKeyBytes = $null
    $curveOid = $signer.ExportParameters($false).Curve.Oid.Value
    if ($curveOid -cne '1.2.840.10045.3.1.7') { throw 'The update signing key must use P-256.' }

    $spkiBytes = $signer.ExportSubjectPublicKeyInfo()
    $keyId = Get-KeyId $spkiBytes
    $isPinned = $false
    foreach ($encoded in $pinnedKeys) {
        if ((Get-KeyId ([Convert]::FromBase64String($encoded))) -ceq $keyId) {
            $isPinned = $true
            break
        }
    }
    if (-not $isPinned) { throw 'The signer key is not pinned in PodWinUpdatePublicKeys.' }

    $issued = [DateTimeOffset]::UtcNow
    $payloadObject = [ordered]@{
        type = 'podwin-direct-update-manifest'
        schema = 1
        appId = 'PodWin'
        channel = $Channel
        version = $Version
        fileName = $packageFile.Name
        size = [long]$packageFile.Length
        sha256 = (Get-FileHash -LiteralPath $packageFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        issuedAt = $issued.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'", [Globalization.CultureInfo]::InvariantCulture)
        expiresAt = $issued.AddDays($ValidityDays).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'", [Globalization.CultureInfo]::InvariantCulture)
    }
    $payloadBytes = $utf8.GetBytes(($payloadObject | ConvertTo-Json -Compress))
    $message = [byte[]]::new($messagePrefix.Length + $payloadBytes.Length)
    [Array]::Copy($messagePrefix, 0, $message, 0, $messagePrefix.Length)
    [Array]::Copy($payloadBytes, 0, $message, $messagePrefix.Length, $payloadBytes.Length)
    try {
        $signature = $signer.SignData(
            $message,
            [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    }
    finally { [Array]::Clear($message, 0, $message.Length) }
    if ($signature.Length -ne 64) { throw 'The update signing operation returned an invalid signature length.' }

    $envelope = [ordered]@{
        keyId = $keyId
        payload = [Convert]::ToBase64String($payloadBytes)
        signature = [Convert]::ToBase64String($signature)
    } | ConvertTo-Json -Compress
    $parent = Split-Path -Parent ([IO.Path]::GetFullPath($OutFile))
    if ($parent) { [IO.Directory]::CreateDirectory($parent) | Out-Null }
    [IO.File]::WriteAllText([IO.Path]::GetFullPath($OutFile), $envelope, $utf8)
    Verify-Manifest ([IO.Path]::GetFullPath($OutFile)) $packageFile $Version $Channel $pinnedKeys
    Write-Output "Signed update manifest: $OutFile"
}
finally {
    if ($signer) { $signer.Dispose() }
    if ($privateKeyBytes) { [Array]::Clear($privateKeyBytes, 0, $privateKeyBytes.Length) }
    $privateKeyText = $null
    $privateKeyBytes = $null
}
