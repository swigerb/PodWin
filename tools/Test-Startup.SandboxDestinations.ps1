function Get-SandboxDestinationsTrace {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'PageTitle for the destinations trace'
    $status = [string] $title.Current.ItemStatus
    $match = [regex]::Match($status, ';Trace=(?<trace>[^;]*);')
    if (-not $match.Success) { throw "The destinations trace was missing from: $status" }
    @($match.Groups['trace'].Value -split ',' | Where-Object {
        $_.StartsWith('destinations:', [StringComparison]::Ordinal)
    })
}

function Expand-SandboxDestinationsSection {
    $section = Wait-InViewport { By-Id 'SettingsSandboxDetails' } 'the sandbox settings section'
    $expander = $section.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($expander.Current.ExpandCollapseState -ne
        [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $expander.Expand()
    }
}

function Save-SandboxDestinationsCardEvidence([string] $RemoveId) {
    if (-not $EvidenceDirectory) { return }
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        Expand-SandboxDestinationsSection
        $null = Wait-InViewport { By-Id 'SettingsSandboxDestinationsList' } "the $theme sandbox destinations list"
        $null = Wait-InViewport { By-Id $RemoveId } "the $theme populated sandbox destination row"
        Save-DetailsScreenshot ('sandbox-destinations-card-{0}' -f $theme.ToLowerInvariant())
    }
}

function Assert-SandboxDestinationsJourney {
    Initialize-KeyboardInput
    $entry = 'registry.npmjs.org'
    $removeId = 'SettingsSandboxDestinationRemove_registry_npmjs_org'
    Select-Navigation 'NavigateSettings' 'Settings for the sandbox destinations journey'

    Expand-SandboxDestinationsSection
    $destinationInput = Wait-InViewport {
        By-Id 'SettingsSandboxDestinationInput'
    } 'the sandbox destination input'
    if (-not $destinationInput.Current.IsEnabled) {
        throw 'The NativeSmoke sandbox destination input was not enabled.'
    }
    Set-UiValue 'SettingsSandboxDestinationInput' $entry 'the sandbox destination preset'
    Invoke-Button 'SettingsSandboxDestinationAdd'

    $titleFormat = Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationAddTitle')
    $title = $titleFormat -f $entry
    $null = Wait-ForUi { Visible-Name $title } 'the sandbox destination confirmation'
    Assert-FocusedId 'CloseButton' 'sandbox destination confirmation default focus'
    $null = Wait-ForUi {
        $primary = By-Id 'PrimaryButton'
        $close = By-Id 'CloseButton'
        if ($primary -and $primary.Current.IsEnabled -and $close -and $close.Current.IsEnabled) {
            return $primary
        }
    } 'the sandbox destination confirmation buttons'
    Invoke-Button 'PrimaryButton'

    $item = Wait-InViewport { By-Id $removeId } 'the confirmed sandbox destination row' -PreserveFocus
    $list = Wait-ForUi { By-Id 'SettingsSandboxDestinationsList' } 'the sandbox destinations list'
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $entryText = @($list.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
        Where-Object { $_.Current.Name -ceq $entry })
    if ($entryText.Count -ne 1 -or $item.Current.IsOffscreen) {
        throw "The confirmed sandbox destination '$entry' was not visible exactly once."
    }

    $confirmed = "destinations:confirmed:$entry"
    $null = Wait-ForUi {
        $trace = @(Get-SandboxDestinationsTrace)
        if ($trace -contains $confirmed) { return $trace }
    } 'the confirmed sandbox destination trace'

    Save-SandboxDestinationsCardEvidence $removeId
    Invoke-Button $removeId
    $null = Wait-ForUi {
        -not (By-Id $removeId)
    } 'the removed sandbox destination row'
    $removed = "destinations:removed:$entry"
    $null = Wait-ForUi {
        $trace = @(Get-SandboxDestinationsTrace)
        if ($trace -contains $confirmed -and $trace -contains $removed) { return $trace }
    } 'the sandbox destination removal trace'
    Write-Host "PASS: added, confirmed, observed, and removed $entry; the smoke trace records the confirmation and removal."
}
