function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {
    $sdkOwnerNotQualified = $wslc305OnlySdkHostBuilds -contains $HostBuild
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_DiscoveryInventory', 'Discovery and inventory. Supported on this PC.'))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_Logs', 'Container logs. Supported on this PC.'))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_OwnedImagePull', $(if ($sdkOwnerNotQualified) { 'Image pull in the PodWin session. Not qualified.' } else { 'Image pull in the PodWin session. Needs a confirmed running owner.' })))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_OrdinaryContainerActions', $(if ($sdkOwnerNotQualified) { 'Ordinary container actions. Not qualified.' } else { 'Ordinary container actions. Supported on this PC.' })))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_AgentSandboxCreation', $(if ($sdkOwnerNotQualified) { 'Agent sandbox creation. Not qualified.' } else { 'Agent sandbox creation. Supported on this PC.' })))
}

function Write-UiOwnershipLookupFailure([string] $Stage, [System.Exception] $Exception) {
    $innermost = $Exception
    while ($innermost.InnerException) { $innermost = $innermost.InnerException }
    $type = [string] $Exception.GetType().FullName
    $innerType = [string] $innermost.GetType().FullName
    if ($type.Length -gt 160) { $type = $type.Substring(0, 160) }
    if ($innerType.Length -gt 160) { $innerType = $innerType.Substring(0, 160) }
    $hResult = $Exception.HResult.ToString(
        'X8', [System.Globalization.CultureInfo]::InvariantCulture)
    [Console]::Error.WriteLine(
        "OwnershipLookupFailed; Stage=$Stage; Type=$type; InnerType=$innerType; HResult=0x$hResult")
}

function Restore-PodWinForegroundForUiCheck([string] $Description) {
    $safeDescription = ([string] $Description) -replace '[\x00-\x1F\x7F;]', ' '
    $restored = $false
    $failure = ''
    try {
        $foregroundHelper = Get-Command Assert-ForegroundWindow -CommandType Function -ErrorAction SilentlyContinue
        if (-not $foregroundHelper) { throw 'Assert-ForegroundWindow is unavailable.' }
        Assert-ForegroundWindow
        $restored = $true
    }
    catch {
        $failure = ([string] $_.Exception.Message) -replace '[\x00-\x1F\x7F;]', ' '
    }
    $failureDetail = if ($failure) { "; Failure=$failure" } else { '' }
    [Console]::Error.WriteLine(
        "ForegroundRestore; Description=$safeDescription; Restored=$restored$failureDetail")
    $restored
}

function Write-LocalFailureRecord([System.Management.Automation.ErrorRecord] $ErrorRecord) {
    $redactions = @()
    # A profile name is redacted up to the next path separator, the next drive-letter path start (or an earlier match's placeholder) or the end of the line.
    # It may hold spaces, quotes, commas, semicolons and any other text, so no quote or word ever ends it early.
    $pathLeaf = '(?:(?!(?:[;,]\s*|\s+)?(?:[A-Za-z]:[\\/]|[\uE000\uE002]))[^\\/\r\n])+'
    foreach ($name in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP', 'USERNAME', 'COMPUTERNAME', 'USERDOMAIN', 'USERDNSDOMAIN', 'LOGONSERVER') {
        $value = ([string] [Environment]::GetEnvironmentVariable($name)).Trim().TrimEnd('\')
        if ($name -eq 'LOGONSERVER') { $value = $value.TrimStart('\') }
        if ($value.Length -lt 3) { continue }
        # A separator run also matches the JSON-escaped and forward-slash forms; the anchors keep a value from matching inside a longer word.
        # A profile-style path value ends at a separator or the end of the line; after a delimiter (space, quote, semicolon, comma, parenthesis) it redacts the rest of the name (alice smith, alice;Smith, alice'Smith), because that may be another user's folder that shares its prefix.
        $isPathValue = $name -in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP'
        $tail = if ($isPathValue) { '(?:(?=[\\/]|$|[\r\n])|(?=[^\w\\/\r\n])' + $pathLeaf + ')' } else { '(?!\w)' }
        # A user name that equals the Users folder must not consume that folder in other users' paths.
        $lead = if ($value -ieq 'Users') { '(?<![:$][\\/]+)' } else { '' }
        $pattern = '(?<!\w)' + $lead + (($value.Split('\') | ForEach-Object { [regex]::Escape($_) }) -join '[\\/]+') + $tail
        $redactions += [pscustomobject]@{ Token = "<$name>"; Value = $value; Pattern = $pattern; BeforePaths = $isPathValue }
    }
    $userProfilePath = ([string] [Environment]::GetEnvironmentVariable('USERPROFILE')).Trim().TrimEnd('\', '/')
    $profileParent = if ($userProfilePath.Length -ge 3) {
        [System.IO.Path]::GetDirectoryName($userProfilePath)
    } else { '' }
    $profileParentIsDriveRoot = $profileParent -match '^[A-Za-z]:[\\/]$'
    $profileParentIsStandardUsers = $profileParent -match '^[A-Za-z]:[\\/]Users$'
    $customProfileUsers = $null
    if ($profileParent.Length -ge 3 -and
        -not $profileParentIsDriveRoot -and
        -not $profileParentIsStandardUsers) {
        $escapedParent = (([regex]::Split($profileParent, '[\\/]+') |
                Where-Object { $_.Length -gt 0 } |
                ForEach-Object { [regex]::Escape($_) }) -join '[\\/]+')
        $customProfileUsers = '(?<!\w)' + $escapedParent + '[\\/]+' + $pathLeaf
    }
    $pathRedactions = @(
        [pscustomobject]@{
            Pattern = $customProfileUsers
            Token = '<PROFILE_ROOT>\<redacted>'
        }
        [pscustomobject]@{
            Pattern = '(?:[A-Za-z]:|[\\/]{2}[^\\/\r\n]+[\\/]+[A-Za-z]\$)[\\/]+Users[\\/]+' + $pathLeaf
            Token = '<USERS>\<redacted>'
        }
        [pscustomobject]@{
            Pattern = '[\\/]{2}[?.][\\/]+UNC[\\/]+[^\\/\r\n]+[\\/]+[^\\/\r\n]+[\\/]+Users[\\/]+' + $pathLeaf
            Token = '<UNC>\<redacted>'
        }
        [pscustomobject]@{
            Pattern = '[\\/]{2}[^\\/\r\n]+[\\/]+[^\\/\r\n]+[\\/]+Users[\\/]+' + $pathLeaf
            Token = '<UNC>\<redacted>'
        }
    )
    $pathRedactions = @($pathRedactions | Where-Object { -not [string]::IsNullOrEmpty($_.Pattern) })
    $redactions = @($redactions | Sort-Object -Property @{ Expression = { $_.Value.Length }; Descending = $true })
    # Placeholders keep a short value (for example a user name) from matching inside an earlier token.
    $redact = {
        param([string] $Text)
        if ([string]::IsNullOrEmpty($Text)) { return $Text }
        # Private-use characters are the placeholder alphabet; input text must not be able to forge one.
        $Text = [regex]::Replace($Text, '[\uE000-\uE003]', '?')
        # Name-like values (user, computer, domain) run after the path patterns so they cannot split a profile root or leaf; path-like values run first.
        $replaceValues = {
            param([string] $Value, [bool] $BeforePaths)
            for ($index = 0; $index -lt $redactions.Count; $index++) {
                if ($redactions[$index].BeforePaths -ne $BeforePaths) { continue }
                $Value = [regex]::Replace(
                    $Value, $redactions[$index].Pattern,
                    "$([char] 0xE000)$index$([char] 0xE001)",
                    [System.Text.RegularExpressions.RegexOptions]::IgnoreCase -bor
                    [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
            }
            return $Value
        }
        $Text = & $replaceValues $Text $true
        for ($index = 0; $index -lt $pathRedactions.Count; $index++) {
            $Text = [regex]::Replace(
                $Text, $pathRedactions[$index].Pattern,
                "$([char] 0xE002)$index$([char] 0xE003)",
                [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        }
        $Text = & $replaceValues $Text $false
        # Separators are collapsed only after every path was matched, so a separator run can never hide the start of a following path.
        $Text = [regex]::Replace(
            $Text, "$([char] 0xE002)(\d+)$([char] 0xE003)([\\/]*)",
            [System.Text.RegularExpressions.MatchEvaluator] {
                param($match)
                $pathRedactions[[int] $match.Groups[1].Value].Token + $(if ($match.Groups[2].Length -gt 0) { '\' } else { '' })
            })
        for ($index = 0; $index -lt $redactions.Count; $index++) {
            $Text = $Text.Replace("$([char] 0xE000)$index$([char] 0xE001)", $redactions[$index].Token)
        }
        return $Text
    }
    $state = @{ Truncated = $false }
    $fit = {
        param([string] $Text)
        # The input is bounded before redaction so a huge message cannot stall the failure path.
        if ($Text.Length -gt 16384) {
            $state.Truncated = $true
            $Text = $Text.Substring(0, $(if ([char]::IsHighSurrogate($Text[16383])) { 16383 } else { 16384 }))
            # A redaction value cut in half no longer matches its pattern, so a trailing partial value is dropped before redacting.
            $trimmed = $true
            while ($trimmed) {
                $trimmed = $false
                for ($length = [Math]::Min($Text.Length, 256); $length -ge 1 -and -not $trimmed; $length--) {
                    $suffix = [regex]::Replace($Text.Substring($Text.Length - $length), '[\\/]+', '\')
                    foreach ($candidate in $redactions) {
                        $whole = [regex]::Replace($candidate.Value, '[\\/]+', '\')
                        if ($whole.Length -gt $suffix.Length -and $whole.StartsWith($suffix, [StringComparison]::OrdinalIgnoreCase)) {
                            $Text = $Text.Substring(0, $Text.Length - $length)
                            $trimmed = $true
                            break
                        }
                    }
                }
            }
        }
        $Text = & $redact $Text
        if ($Text.Length -le 8192) { return $Text }
        $state.Truncated = $true
        $end = if ([char]::IsHighSurrogate($Text[8191])) { 8191 } else { 8192 }
        return $Text.Substring(0, $end)
    }

    $chain = @()
    for ($level = $ErrorRecord.Exception; $level -and $chain.Count -lt 16; $level = $level.InnerException) {
        $chain += [ordered]@{
            Type = & $redact ([string] $level.GetType().FullName)
            HResult = $level.HResult
            Message = & $fit ([string] $level.Message)
            StackTrace = & $fit ([string] $level.StackTrace)
        }
    }
    $invocation = $ErrorRecord.InvocationInfo
    $payloadExitCode = $null
    $payloadStandardError = $null
    $payloadStartupException = $null
    if ($null -ne $process) {
        try { if ($process.HasExited) { $payloadExitCode = $process.ExitCode } }
        catch { $payloadExitCode = $null }
    }
    if ($null -ne $payloadExitCode) {
        $stderrVariable = Get-Variable stderr -Scope Script -ErrorAction SilentlyContinue
        if ($stderrVariable -and $stderrVariable.Value -and $stderrVariable.Value.IsCompleted) {
            try {
                $payloadStandardErrorText = [string] $stderrVariable.Value.GetAwaiter().GetResult()
                $payloadStandardError = & $fit $payloadStandardErrorText
                $startupFailure = [regex]::Match(
                    $payloadStandardErrorText,
                    '(?m)^NativeSmokeStartupFailure; Type=[^;\r\n]+; HResult=0x[0-9A-Fa-f]{8}; Message=[^\r\n]*\r?$',
                    [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
                if ($startupFailure.Success) {
                    $payloadStartupException = & $fit $startupFailure.Value.TrimEnd([char] 13)
                }
            }
            catch {
                $payloadStandardError = $null
                $payloadStartupException = $null
            }
        }
    }
    $podWinCrash = $null
    if (Get-Command Get-PodWinCrashRecord -CommandType Function -ErrorAction SilentlyContinue) {
        try {
            $crashRecordText = Get-PodWinCrashRecord
            if ($crashRecordText) {
                $podWinCrash = & $fit $crashRecordText
                $crashSummary = if (Get-Command Get-PodWinCrashSummary -CommandType Function -ErrorAction SilentlyContinue) {
                    Get-PodWinCrashSummary $podWinCrash
                } else { $podWinCrash }
                [Console]::Error.WriteLine("PodWinCrash=$crashSummary")
            }
        }
        catch { $podWinCrash = $null }
    }
    $lastWaitTimeout = $null
    $waitTimeoutVariable = Get-Variable lastWaitTimeoutDetails -Scope Script -ErrorAction SilentlyContinue
    if ($waitTimeoutVariable -and $waitTimeoutVariable.Value) {
        $details = $waitTimeoutVariable.Value
        $observedElements = @(
            foreach ($observed in @($details.ObservedElements)) {
                & $fit ([string] $observed)
            })
        $lastWaitTimeout = [ordered]@{
            TimestampUtc = & $fit ([string] $details.TimestampUtc)
            Description = & $fit ([string] $details.Description)
            ElapsedMilliseconds = [int] $details.ElapsedMilliseconds
            WindowAvailable = [bool] $details.WindowAvailable
            ObservedElements = $observedElements
            ObservedElementsTruncated = [bool] $details.ObservedElementsTruncated
            ObservedElementsTruncationReason = & $fit ([string] $details.ObservedElementsTruncationReason)
        }
    }
    $foregroundState = [ordered]@{
        WindowClass = '<unavailable>'
        ProcessName = '<unavailable>'
        IsPodWinMainWindow = $null
        PopupPresent = $null
        SessionFlyoutPresent = $null
        CloseButtonPresent = $false
        CloseButtonBounds = '<unavailable>'
        CloseButtonIsEnabled = $null
        CloseButtonHasKeyboardFocus = $null
    }
    if (Get-Command Get-FailureForegroundDetails -CommandType Function -ErrorAction SilentlyContinue) {
        try {
            $foregroundDetails = Get-FailureForegroundDetails
            if ($foregroundDetails) {
                $foregroundState.WindowClass = $foregroundDetails.WindowClass
                $foregroundState.ProcessName = $foregroundDetails.ProcessName
                $foregroundState.IsPodWinMainWindow = $foregroundDetails.IsPodWinMainWindow
                $foregroundState.PopupPresent = $foregroundDetails.PopupPresent
                $foregroundState.SessionFlyoutPresent = $foregroundDetails.SessionFlyoutPresent
                $foregroundState.CloseButtonPresent = $foregroundDetails.CloseButtonPresent
                $foregroundState.CloseButtonBounds = $foregroundDetails.CloseButtonBounds
                $foregroundState.CloseButtonIsEnabled = $foregroundDetails.CloseButtonIsEnabled
                $foregroundState.CloseButtonHasKeyboardFocus = $foregroundDetails.CloseButtonHasKeyboardFocus
            }
        }
        catch {
            [Console]::Error.WriteLine('Foreground diagnostics unavailable.')
        }
    }
    $ownedFocusDetails = '<unavailable>'
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and (Test-PodWinOwnedElement $focused)) {
            $formatter = Get-Command Format-FocusedElementFailureDetails -CommandType Function -ErrorAction SilentlyContinue
            if ($formatter) {
                $ownedFocusDetails = [string] (Format-FocusedElementFailureDetails $focused)
            }
        }
    }
    catch { }
    $foreground = [ordered]@{
        WindowClass = & $fit ([string] $foregroundState.WindowClass)
        ProcessName = & $fit ([string] $foregroundState.ProcessName)
        IsPodWinMainWindow = $foregroundState.IsPodWinMainWindow
        PopupPresent = $foregroundState.PopupPresent
        SessionFlyoutPresent = $foregroundState.SessionFlyoutPresent
        CloseButtonPresent = [bool] $foregroundState.CloseButtonPresent
        CloseButtonBounds = & $fit ([string] $foregroundState.CloseButtonBounds)
        CloseButtonIsEnabled = $foregroundState.CloseButtonIsEnabled
        CloseButtonHasKeyboardFocus = $foregroundState.CloseButtonHasKeyboardFocus
        'FocusedElement' = & $fit ([string] $ownedFocusDetails)
    }
    $focusFailureText = ([string] $ErrorRecord.Exception.Message) + ' ' + ([string] $ErrorRecord.ScriptStackTrace)
    if ($focusFailureText -match '(?i)\bfocus(?:ed)?\b') {
        [Console]::Error.WriteLine(
            "CloseFocusFailure; CloseButtonPresent=$($foreground.CloseButtonPresent); " +
            "CloseButtonBounds=$($foreground.CloseButtonBounds); " +
            "CloseButtonIsEnabled=$($foreground.CloseButtonIsEnabled); " +
            "CloseButtonHasKeyboardFocus=$($foreground.CloseButtonHasKeyboardFocus); " +
            "FocusedElement=$($foreground['FocusedElement'])")
    }
    $record = [ordered]@{
        Schema = 'podwin.native-smoke.failure/1'
        TimestampUtc = [DateTime]::UtcNow.ToString('o', [System.Globalization.CultureInfo]::InvariantCulture)
        Scenario = & $redact ([string] $resolvedScenario)
        Phase = & $redact ([string] $phase)
        ScriptName = if ($invocation) { & $redact ([System.IO.Path]::GetFileName([string] $invocation.ScriptName)) } else { '' }
        ScriptLineNumber = if ($invocation) { $invocation.ScriptLineNumber } else { 0 }
        OffsetInLine = if ($invocation) { $invocation.OffsetInLine } else { 0 }
        Exceptions = $chain
        ScriptStackTrace = & $fit ([string] $ErrorRecord.ScriptStackTrace)
        ExceptionStackTrace = & $fit ([string] $ErrorRecord.Exception.StackTrace)
        PayloadExitCode = $payloadExitCode
        PayloadStandardError = $payloadStandardError
        PayloadStartupException = $payloadStartupException
        PodWinCrash = $podWinCrash
        LastWaitTimeout = $lastWaitTimeout
        Foreground = $foreground
        Truncated = $state.Truncated
    }
    $bytes = (New-Object System.Text.UTF8Encoding $false).GetBytes(($record | ConvertTo-Json -Depth 4))

    $path = $FailureRecordPath
    $suppliedPath = -not [string]::IsNullOrWhiteSpace($path)
    if (-not $suppliedPath) {
        if ([string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { throw 'LOCALAPPDATA is unavailable.' }
        $stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff', [System.Globalization.CultureInfo]::InvariantCulture)
        $scenarioLeaf = [regex]::Replace([string] $resolvedScenario, '[^A-Za-z0-9._-]', '_')
        $path = Join-Path $env:LOCALAPPDATA "PodWin.NativeSmoke\failures\${stamp}Z-$scenarioLeaf.json"
    }
    $unsafePath = 'FailureRecordPath must name a new file on the FileSystem provider.'
    if ($path -match '[\\/]$') { throw $unsafePath }
    $provider = $null
    $drive = $null
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path, [ref] $provider, [ref] $drive)
    # Reject NTFS streams after the drive qualifier.
    # The 248-character total-path cap is conservative for .NET Framework directory creation.
    if ($provider.Name -ne 'FileSystem' -or [System.IO.Directory]::Exists($path) -or $path.LastIndexOf(':') -gt 1 -or $path.Length -ge 248) { throw $unsafePath }
    [void][System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($path))
    $stream = [System.IO.File]::Open(
        $path, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    try { $stream.Write($bytes, 0, $bytes.Length) }
    finally { $stream.Dispose() }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '') }
    finally { $sha.Dispose() }
    # The default leaf is built only from a timestamp and [A-Za-z0-9._-]; a supplied path stays redacted.
    $leaf = [System.IO.Path]::GetFileName($path)
    if ($suppliedPath) { $leaf = & $redact $leaf }
    [Console]::Error.WriteLine("FailureRecord=$leaf; Sha256=$hash")
}

# A journey that puts a value on screen that must not be saved holds the failure capture until the value is gone.
function Suspend-FailureCapture([string] $Reason) { $script:failureCaptureHold = $Reason }

function Resume-FailureCapture { $script:failureCaptureHold = $null }

# Where the window of a failed journey is saved: beside the failure record when the run has a path for it, else in the evidence
# directory. A local run that has neither was not asked for files, and leaves none.
function Get-FailureCapturePath {
    $record = Get-Variable FailureRecordPath -ErrorAction SilentlyContinue
    if ($record -and -not [string]::IsNullOrWhiteSpace([string] $record.Value)) {
        $provider = $null
        $drive = $null
        $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath([string] $record.Value, [ref] $provider, [ref] $drive)
        if ($provider.Name -ne 'FileSystem' -or $full.LastIndexOf(':') -gt 1 -or $full -match '[\\/]$') { return $null }
        return [System.IO.Path]::ChangeExtension($full, '.png')
    }
    $evidence = Get-Variable EvidenceDirectory -ErrorAction SilentlyContinue
    if ($evidence -and -not [string]::IsNullOrWhiteSpace([string] $evidence.Value)) {
        return Join-Path ([string] $evidence.Value) 'failure.png'
    }
}

# A failure that says that something was not in view is easier to read with the window as it was. It never raises, because a
# capture that fails must not hide the failure. It is left out while a value that must not be saved could be on screen
# (Suspend-FailureCapture), and says nothing when there is no window or no place for the file.
function Save-FailureCapture {
    try {
        if (-not $window -or -not $process -or $process.HasExited) { return }
        $path = Get-FailureCapturePath
        if (-not $path) { return }
        $hold = Get-Variable failureCaptureHold -Scope Script -ErrorAction SilentlyContinue
        if ($hold -and $hold.Value) {
            [Console]::Error.WriteLine("FailureCaptureSkipped; Reason=$($hold.Value)")
            return
        }
        if ([System.IO.File]::Exists($path)) { return }
        Save-WindowCapture $path
        [Console]::Error.WriteLine('FailureCapture=saved')
    }
    catch {
        [Console]::Error.WriteLine("FailureCaptureFailed; Type=$($_.Exception.GetType().Name)")
    }
}

function Test-PodWinOwnedElement($Element) {
    if ($null -eq $Element -or $null -eq $process) { return $false }
    try {
        if ($null -eq $Element.Current) { return $false }
        $processId = $Element.Current.ProcessId
        $windowHandle = $Element.Current.NativeWindowHandle
    }
    catch [System.Management.Automation.PipelineStoppedException] { throw }
    catch {
        if (Test-UiElementUnavailable $_.Exception) { return $false }
        Write-UiOwnershipLookupFailure 'element' $_.Exception
        return $false
    }
    if ($processId -ne 0) {
        return $processId -eq $process.Id
    }

    try {
        if ($windowHandle -ne 0) {
            $ownerProcessId = Get-UiWindowProcessId $windowHandle
            if ($ownerProcessId -ne 0) {
                return $ownerProcessId -eq $process.Id
            }
        }
        $ancestor = $Element
        $root = Get-UiRootElement
        for ($walk = 0; $walk -lt 32; $walk++) {
            $ancestor = Get-UiParentElement $ancestor
            if ($null -eq $ancestor -or $ancestor.Equals($root)) { return $false }
            $ancestorProcessId = $ancestor.Current.ProcessId
            if ($ancestorProcessId -ne 0) {
                return $ancestorProcessId -eq $process.Id
            }
            $ancestorHandle = $ancestor.Current.NativeWindowHandle
            if ($ancestorHandle -ne 0) {
                $ownerProcessId = Get-UiWindowProcessId $ancestorHandle
                if ($ownerProcessId -ne 0) {
                    return $ownerProcessId -eq $process.Id
                }
            }
        }
    }
    catch [System.Management.Automation.PipelineStoppedException] { throw }
    catch {
        if (Test-UiElementUnavailable $_.Exception) { return $false }
        Write-UiOwnershipLookupFailure 'ancestor' $_.Exception
        return $false
    }
    return $false
}

function Set-UiValue([string] $AutomationId, [string] $Value, [string] $Description) {
    # Composite controls such as AutoSuggestBox host their editable ValuePattern on a child.
    $null = Wait-ForUi {
        try {
            $root = By-Id $AutomationId
            if (-not $root) { return }
            $editCondition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Edit)
            $candidates = @($root) + @($root.FindAll(
                [System.Windows.Automation.TreeScope]::Descendants, $editCondition))
            foreach ($candidate in $candidates) {
                $pattern = $null
                if (-not $candidate.Current.IsEnabled -or
                    -not $candidate.TryGetCurrentPattern(
                        [System.Windows.Automation.ValuePattern]::Pattern, [ref] $pattern) -or
                    $pattern.Current.IsReadOnly) { continue }
                $pattern.SetValue($Value)
                if ($pattern.Current.Value -ceq $Value) { return $candidate }
            }

        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "$Description editable value"
}

function Continue-DefaultSessionSetup([string] $Description) {
    $setupTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')
    $null = Wait-ForUi { Visible-Name $setupTitle } "$Description session setup"
    $name = Wait-ForUi { By-Id 'SessionSetupName' } "$Description session name"
    if (-not $name) { throw "$Description session setup did not expose its name control." }
    $null = Wait-ForUi { By-Id 'SessionSetupCpu' } "$Description CPU control"
    $null = Wait-ForUi { By-Id 'SessionSetupMemory' } "$Description memory control"
    Invoke-Button 'PrimaryButton'
}

function Get-WaitTimeoutElementPriority($Element) {
    try {
        $id = [string] $Element.Current.AutomationId
        $class = [string] $Element.Current.ClassName
        $name = [string] $Element.Current.Name
        if ($id -eq 'SessionFlyout' -or
            $class -in 'Popup', 'ContentDialog' -or
            $class -like '*Dialog*' -or $class -like '*Popup*') { return 0 }
        if ($id -in @(
                'ShellTitleBar', 'ShellNavigation', 'PaneRoot', 'MenuItemsScrollViewer',
                'MenuItemsHost', 'FooterItemsScrollViewer', 'FooterMenuItemsHost') -or
            $id -like 'PART_*' -or $id -like 'Navigate*' -or
            $id -in 'Minimize', 'Maximize', 'Restore', 'Close' -or
            $class -in @(
                'InputNonClientPointerSource', 'ReunionWindowingCaptionControls',
                'Microsoft.UI.Content.DesktopChildSiteBridge', 'InputSiteWindowClass')) {
            return 2
        }
        if ($name -in 'Non Client Input Sink Window', 'AppWindow Custom Title Bar') {
            return 2
        }
    }
    catch { }
    return 1
}

function Get-WaitTimeoutElements($Root) {
    $result = [ordered]@{
        ObservedElements = @()
        Truncated = $false
        TruncationReason = ''
        PopupPresent = $null
        SessionFlyoutPresent = $null
    }
    if ($null -eq $Root) { return [pscustomobject] $result }

    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    $nodeLimit = 96
    $reasons = [System.Collections.Generic.HashSet[string]]::new(
        [System.StringComparer]::Ordinal)
    $additionalRoots = @()
    try {
        $desktop = Get-UiRootElement
        $topLevelCount = 0
        $topLevel = Get-UiFirstChildElement $desktop
        while ($null -ne $topLevel) {
            if ([DateTime]::UtcNow -ge $deadline) {
                [void] $reasons.Add('time limit')
                break
            }
            if ($topLevelCount -ge 64) {
                [void] $reasons.Add('top-level limit')
                break
            }
            $topLevelCount++
            if (-not [object]::Equals($topLevel, $Root) -and
                (Test-PodWinOwnedElement $topLevel)) {
                $additionalRoots += $topLevel
            }
            $topLevel = Get-UiNextSiblingElement $topLevel
        }
    }
    catch {
        if (Test-UiElementUnavailable $_.Exception) {
            [void] $reasons.Add('element unavailable')
        }
        else {
            throw
        }
    }

    $roots = @($additionalRoots) + @($Root)
    $queue = [System.Collections.Generic.Queue[object]]::new()
    $state = @{ Discovered = 0 }
    $enqueue = {
        param($Element)
        if ($state.Discovered -ge $nodeLimit) {
            [void] $reasons.Add('node limit')
            return
        }
        $queue.Enqueue($Element)
        $state.Discovered++
    }
    foreach ($rootElement in $roots) {
        if ([DateTime]::UtcNow -ge $deadline) {
            [void] $reasons.Add('time limit')
            break
        }
        if (-not [object]::Equals($rootElement, $Root)) {
            & $enqueue $rootElement
            continue
        }
        try {
            $child = Get-UiFirstChildElement $rootElement
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            [void] $reasons.Add('element unavailable')
            continue
        }
        while ($null -ne $child -and $state.Discovered -lt $nodeLimit) {
            if ([DateTime]::UtcNow -ge $deadline) {
                [void] $reasons.Add('time limit')
                break
            }
            & $enqueue $child
            try {
                $child = Get-UiNextSiblingElement $child
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                [void] $reasons.Add('element unavailable')
                $child = $null
            }
        }
        if ($null -ne $child -and $state.Discovered -ge $nodeLimit) {
            [void] $reasons.Add('node limit')
        }
    }

    $observed = @()
    $sequence = 0
    $popupPresent = $false
    $sessionFlyoutPresent = $false
    while ($queue.Count -gt 0) {
        if ([DateTime]::UtcNow -ge $deadline) {
            [void] $reasons.Add('time limit')
            break
        }
        $element = $queue.Dequeue()
        if (-not (Test-PodWinOwnedElement $element)) { continue }
        try {
            $id = [string] $element.Current.AutomationId
            $class = [string] $element.Current.ClassName
            if ($id -eq 'SessionFlyout') { $sessionFlyoutPresent = $true }
            if ($class -eq 'Popup' -or $id -eq 'SessionFlyout') { $popupPresent = $true }
            $observed += [pscustomobject]@{
                Priority = Get-WaitTimeoutElementPriority $element
                Sequence = $sequence
                Details = Format-FocusedElementFailureDetails $element -IncludeControlType
            }
            $sequence++
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            [void] $reasons.Add('element unavailable')
            continue
        }
        try {
            $child = Get-UiFirstChildElement $element
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            [void] $reasons.Add('element unavailable')
            continue
        }
        while ($null -ne $child -and $state.Discovered -lt $nodeLimit) {
            if ([DateTime]::UtcNow -ge $deadline) {
                [void] $reasons.Add('time limit')
                break
            }
            & $enqueue $child
            try {
                $child = Get-UiNextSiblingElement $child
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                [void] $reasons.Add('element unavailable')
                $child = $null
            }
        }
        if ($null -ne $child -and $state.Discovered -ge $nodeLimit) {
            [void] $reasons.Add('node limit')
        }
    }

    $result.ObservedElements = @(
        $observed |
            Sort-Object Priority, Sequence |
            ForEach-Object Details)
    $result.Truncated = $reasons.Count -gt 0
    $result.TruncationReason = @($reasons | Sort-Object) -join ', '
    $result.PopupPresent = $popupPresent
    $result.SessionFlyoutPresent = $sessionFlyoutPresent
    [pscustomobject] $result
}

function Get-FailureForegroundDetails {
    $windowHandle = [System.IntPtr]::Zero
    $className = '<unavailable>'
    $processName = '<unavailable>'
    $isPodWinMainWindow = $null
    $popupPresent = $null
    $sessionFlyoutPresent = $null
    $closeButtonPresent = $false
    $closeButtonBounds = '<unavailable>'
    $closeButtonIsEnabled = $null
    $closeButtonHasKeyboardFocus = $null
    try {
        $windowHandle = Get-UiForegroundWindowHandle
        $className = [string] (Get-UiWindowClassName $windowHandle)
        if ([string]::IsNullOrWhiteSpace($className)) { $className = '<unavailable>' }
        $foregroundProcessId = Get-UiWindowProcessId $windowHandle
        if ($foregroundProcessId -ne 0) {
            $foregroundProcess = Get-Process -Id $foregroundProcessId -ErrorAction SilentlyContinue
            if ($foregroundProcess -and $foregroundProcess.ProcessName) {
                $processName = [string] $foregroundProcess.ProcessName
            }
        }
        if ($windowHandle -ne [System.IntPtr]::Zero -and
            $null -ne $process -and -not $process.HasExited) {
            $isPodWinMainWindow = $windowHandle -eq $process.MainWindowHandle
        }
        $windowVariable = Get-Variable window -Scope Script -ErrorAction SilentlyContinue
        if ($windowVariable -and $windowVariable.Value) {
            try {
                $presence = Get-WaitTimeoutElements $windowVariable.Value
                $popupPresent = [bool] $presence.PopupPresent
                $sessionFlyoutPresent = [bool] $presence.SessionFlyoutPresent
            }
            catch [System.Management.Automation.PipelineStoppedException] { throw }
            catch { }
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
    try {
        if (Get-Command By-Id -CommandType Function -ErrorAction SilentlyContinue) {
            $closeButton = By-Id 'CloseButton'
            if ($closeButton) {
                $closeButtonPresent = $true
                $closeButtonBounds = [string] $closeButton.Current.BoundingRectangle
                $closeButtonIsEnabled = [bool] $closeButton.Current.IsEnabled
                $closeButtonHasKeyboardFocus = [bool] $closeButton.Current.HasKeyboardFocus
            }
        }
    }
    catch { }
    [pscustomobject][ordered]@{
        WindowClass = $className
        ProcessName = $processName
        IsPodWinMainWindow = $isPodWinMainWindow
        PopupPresent = $popupPresent
        SessionFlyoutPresent = $sessionFlyoutPresent
        CloseButtonPresent = $closeButtonPresent
        CloseButtonBounds = $closeButtonBounds
        CloseButtonIsEnabled = $closeButtonIsEnabled
        CloseButtonHasKeyboardFocus = $closeButtonHasKeyboardFocus
    }
}

function Get-UiDiagnosticItemStatus([string] $Id = 'PageTitle') {
    try {
        $element = By-Id $Id
        if ($element) {
            $status = [string] $element.Current.ItemStatus
            if (-not [string]::IsNullOrWhiteSpace($status)) { return $status }
        }
    }
    catch { }
    '<unavailable>'
}

# Asks the UI thread of PodWin for an answer, before anything else looks at the window of a journey that failed. "no" is a thread
# that hangs, and its stacks are saved (NativeSmokeHangRecord). "yes" after UI Automation had timed out is a thread that slept
# although it had work: the question itself wakes it, as any key or movement of the mouse does.
function Write-UiThreadProbe {
    $path = $env:PODWIN_SMOKE_HANG_DUMP
    if (-not $path -or -not $process -or $process.HasExited) { return }
    $answer = 'none'
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        [System.IO.File]::WriteAllText("$path.ask", '')
        while ($clock.Elapsed.TotalSeconds -lt 90 -and -not $process.HasExited -and -not [System.IO.File]::Exists("$path.answer")) {
            Start-Sleep -Milliseconds 200
        }
        if ([System.IO.File]::Exists("$path.answer")) { $answer = [System.IO.File]::ReadAllText("$path.answer") }
    }
    catch { $answer = $_.Exception.GetType().Name }
    [Console]::Error.WriteLine("UiThreadProbe; Answered=$answer; Dump=$([System.IO.File]::Exists($path)); Milliseconds=$($clock.ElapsedMilliseconds)")
    foreach ($file in "$path.ask", "$path.answer") { try { [System.IO.File]::Delete($file) } catch { } }
}

function Write-WindowCloseDiagnostics([string] $Label) {
    $status = Get-UiDiagnosticItemStatus
    $match = [regex]::Match(
        $status, '(?:^|;)Close=(?<State>[^;]*)', [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    $state = if ($match.Success) { $match.Groups['State'].Value } else { '<unavailable>' }
    [Console]::Error.WriteLine("WindowCloseDiagnostic; Label=$Label; State=$state; ItemStatus=$status")
}

function Get-UiDiagnosticValue([scriptblock] $Read, [string] $Placeholder = '<unavailable>') {
    try {
        $value = & $Read
        if ($null -ne $value) {
            $text = ([string] $value) -replace '[\x00-\x1F\x7F;]', ' '
            if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
        }
    }
    catch { }
    $Placeholder
}

function Write-RowAuditFailure($Row, $Visible, $List, [string] $Reason, $RowHeightThreshold) {
    $details = $null
    try {
        if ($Row -and $Visible -eq $true) {
            $details = Find-DescendantByIdPrefix $Row 'ContainerDetails_'
        }
        elseif ($Row) {
            $details = Find-DescendantByIdPrefix $Row 'ContainerDetails_' -IncludeOffscreen
        }
    }
    catch { }
    $rowSafe = Get-UiDiagnosticValue { if ($Row) { [string]$Row.Current.AutomationId } } '<unavailable>'
    $visibleSafe = Get-UiDiagnosticValue { if ($null -ne $Visible) { [bool]$Visible } } '<unavailable>'
    $rowBoundsSafe = Get-UiDiagnosticValue { if ($Row) { $Row.Current.BoundingRectangle } } '<unavailable>'
    $rowHeightThresholdSafe = Get-UiDiagnosticValue {
        if ($null -ne $RowHeightThreshold) {
            ([double]$RowHeightThreshold).ToString([Globalization.CultureInfo]::InvariantCulture)
        }
    } '<unavailable>'
    $detailsBoundsSafe = Get-UiDiagnosticValue { if ($details) { $details.Current.BoundingRectangle } } '<unavailable>'
    $detailsOffscreenSafe = Get-UiDiagnosticValue { if ($details) { [bool]$details.Current.IsOffscreen } } '<unavailable>'
    $viewportSafe = Get-UiDiagnosticValue { if ($List) { $List.Current.BoundingRectangle } } '<unavailable>'
    $reasonSafe = Get-UiDiagnosticValue { $Reason } '<unavailable>'
    [Console]::Error.WriteLine(
        "RowAuditFailed; Row=$rowSafe; Visible=$visibleSafe; RowBounds=$rowBoundsSafe; DetailsBounds=$detailsBoundsSafe; DetailsOffscreen=$detailsOffscreenSafe; ListViewport=$viewportSafe; Reason=$reasonSafe; RowHeightThreshold=$rowHeightThresholdSafe")
}

function Select-Navigation([string] $Id, [string] $Label) {
    $state = [pscustomobject]@{
        ItemSeen = $false; Selects = 0; LastSelectAt = $null; RetryNoted = $false
    }
    try {
        $null = Wait-ForUi {
            try {
                $item = By-Id $Id
                if (-not $item) { return }
                $state.ItemSeen = $true
                $selection = $item.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern)
                if ($state.Selects -gt 0 -and $selection.Current.IsSelected) { return $item }
                if ($state.Selects -ge 2) { return }
                if ($state.LastSelectAt -and
                    ([DateTime]::UtcNow - $state.LastSelectAt).TotalMilliseconds -lt 1000) {
                    return
                }
                if ($state.LastSelectAt -and -not $state.RetryNoted) {
                    $diagnosticId = $Id -replace '[\r\n;]', ' '
                    $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
                    Write-Host "NOTE: NavigationRetry; Id=$diagnosticId; Phase=$diagnosticPhase"
                    $state.RetryNoted = $true
                }
                $state.LastSelectAt = [DateTime]::UtcNow
                $selection.Select()
                $state.Selects++
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "$Label selected"
    }
    catch {
        $diagnosticId = $Id -replace '[\r\n;]', ' '
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        if ($state.ItemSeen) {
            [Console]::Error.WriteLine("NavigationSelectionFailed; Id=$diagnosticId; Phase=$diagnosticPhase; Selects=$($state.Selects)")
        } else {
            [Console]::Error.WriteLine("NavigationItemMissingFailed; Id=$diagnosticId; Phase=$diagnosticPhase")
        }
        throw
    }
}

function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
    $optionalDeadline = [DateTime]::UtcNow.AddMilliseconds($Milliseconds)
    while ([DateTime]::UtcNow -lt $optionalDeadline) {
        Assert-Running
        $optionalResult = & $Condition
        if ($optionalResult) { return $optionalResult }
        Start-Sleep -Milliseconds 200
    }
    $null
}

function Find-Element([System.Windows.Automation.AutomationProperty] $Property, [string] $Value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}
