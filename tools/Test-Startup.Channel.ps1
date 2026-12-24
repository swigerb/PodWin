# A NativeSmoke build compiles one distribution channel. The compiled payload names it before launch, the running app
# confirms it ($script:NativeSmokeChannel, set in the harness entry), and every channel-specific check follows what the
# app reports, never the folder or file name.

function Get-NativeSmokeStatusToken([string] $Status, [string] $Name) {
    $match = [regex]::Match($Status, "(?:^|;)$([regex]::Escape($Name))=(?<Value>[^;]*)",
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if ($match.Success) { return $match.Groups['Value'].Value }
    return $null
}

# Test-UiSmokePayload.ps1 prints one NativeSmokeChannel=<name> line for the assembly it inspected.
function Get-PayloadChannel([object[]] $Report) {
    $channels = @($Report | ForEach-Object { [string] $_ } |
        Where-Object { $_ -cmatch '^NativeSmokeChannel=(Direct|Store)$' } |
        ForEach-Object { $_.Substring('NativeSmokeChannel='.Length) })
    if ($channels.Count -ne 1) {
        throw 'The compiled payload preflight did not report exactly one NativeSmokeChannel.'
    }
    return $channels[0]
}

# Runs before launch. The update restart checks drive code the Store build does not have.
function Assert-ScenarioSupportsChannel([string] $Channel) {
    if ($ExpectChannel -and $ExpectChannel -ne $Channel) {
        throw "-ExpectChannel $ExpectChannel does not match this NativeSmoke build, which compiles the $Channel channel."
    }
    if ($Channel -eq 'Store' -and ($UpdateRestart -or $UpdateRestartFailure)) {
        throw ('-UpdateRestart and -UpdateRestartFailure are legacy checks of the Direct updater, which is not distributed. ' +
            'This NativeSmoke build compiles the Store channel; run them against a Direct NativeSmoke build.')
    }
}

# Runs once the shell is ready: the app's own status line decides the channel for every later check.
function Confirm-NativeSmokeChannel([string] $PayloadChannel) {
    $status = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title) {
            $text = [string] $title.Current.ItemStatus
            if ($null -ne (Get-NativeSmokeStatusToken $text 'Channel')) { $text }
        }
    } 'the smoke status line to report the distribution channel'
    $reported = Get-NativeSmokeStatusToken $status 'Channel'
    if ($reported -cne $PayloadChannel) {
        throw "The compiled payload is the $PayloadChannel build, but the running app reports the $reported channel."
    }
    if ($ExpectChannel -and $ExpectChannel -ne $reported) {
        throw "-ExpectChannel $ExpectChannel does not match the running app, which reports the $reported channel."
    }
    $script:NativeSmokeChannel = $reported
    Write-Host "PASS: the running app reports the $reported channel."
}

# The pane footer ends with the channel label and never shows the other channel's label.
function Assert-PaneFooterChannel {
    $resourceLanguage = if ($Language -and $Language -ine 'qps-ploc') { $Language } else { 'en-US' }
    $other = if ($script:NativeSmokeChannel -eq 'Store') { 'Direct' } else { 'Store' }
    $label = Get-ExpectedUiText (Get-ResourceValue "ShellPaneFooterChannel$($script:NativeSmokeChannel)" $resourceLanguage)
    $otherLabel = Get-ExpectedUiText (Get-ResourceValue "ShellPaneFooterChannel$other" $resourceLanguage)
    $text = Wait-ForUi {
        $footer = By-Id 'PaneFooterContext'
        if ($footer -and -not $footer.Current.IsOffscreen) { [string] $footer.Current.Name }
    } 'the navigation pane footer'
    if (-not $text.EndsWith($label, [StringComparison]::Ordinal) -or $text.Contains($otherLabel)) {
        throw "The pane footer reads '$text'; the $($script:NativeSmokeChannel) channel requires it to end with '$label' and not mention '$otherLabel'."
    }
    Write-Host "PASS: the pane footer '$text' shows the $($script:NativeSmokeChannel) channel."
}

# The retained-data folder is display text, so it follows the channel and never the machine running the harness.
function Get-RetainedStorageFolderText([string] $MachineId) {
    $root = if ($script:NativeSmokeChannel -eq 'Store') {
        '%USERPROFILE%\.podwin\PodWin.Sandboxes.Store'
    }
    else {
        '%LOCALAPPDATA%\PodWin.Sandboxes.Direct'
    }
    return "$root\$MachineId"
}

# The synthetic client configuration starts the sidecar the way the channel's client does: by the bare sidecar name in a
# Direct build, and through the execution alias that comes with the package in a Store build. This is the JSON text of
# that command, so the backslashes are doubled. NativeSmokeRuntime.SyntheticAgentCommandFor shows the same two values.
function Get-ExpectedAgentCommandJson {
    if ($script:NativeSmokeChannel -eq 'Store') { return 'NativeSmoke:\\Synthetic\\podwin-mcp.exe' }
    return 'PodWin.McpServer.exe'
}

# The Settings distribution section holds the update and start-at-sign-in controls of one channel only.
function Get-DistributionControlIds([string] $Channel) {
    if ($Channel -eq 'Store') {
        return @('StoreUpdatesHeader', 'StoreUpdatesDescription', 'LaunchAtSignInToggle', 'LaunchAtSignInStatus')
    }
    return @('DirectStartupToggle')
}

function Assert-DistributionChannelControls {
    $channel = $script:NativeSmokeChannel
    $absent = if ($channel -eq 'Store') {
        @('CheckUpdates', 'DownloadUpdate', 'ApplyUpdate', 'UpdatesCancelCheck', 'UpdatesCancelDownload',
            'DirectStartupToggle', 'DirectStartupStatus', 'DirectStartupNotice')
    }
    else {
        @('StoreUpdatesHeader', 'StoreUpdatesDescription', 'LaunchAtSignInToggle', 'LaunchAtSignInStatus')
    }
    foreach ($id in $absent) {
        if (By-Id $id) { throw "The $channel build shows $id, which belongs to the other channel." }
    }
    if ($channel -eq 'Store') {
        $element = Wait-ForUi { By-Id 'StoreUpdatesHeader' } 'the Store updates header'
        if (-not $PseudoLocale -and -not $Language) {
            $header = Get-ResourceValue 'StoreUpdatesHeader.Text'
            if ($element.Current.Name -cne $header) {
                throw "The Store updates header reads '$($element.Current.Name)', not '$header'."
            }
        }
    }
    Write-Host "PASS: the Settings distribution section shows only $channel controls."
}
