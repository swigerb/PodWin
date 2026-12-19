function Get-SandboxDestinationsTrace {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'PageTitle for the destinations trace'
    $status = [string] $title.Current.ItemStatus
    $match = [regex]::Match($status, ';Trace=(?<trace>[^;]*);')
    if (-not $match.Success) { throw "The destinations trace was missing from: $status" }
    @($match.Groups['trace'].Value -split ',' | Where-Object {
        $_.StartsWith('settings:destinations:', [StringComparison]::Ordinal)
    })
}

function Get-SandboxDestinationEntryNames {
    $list = By-Id 'SettingsSandboxDestinationsList'
    if (-not $list) { return @() }
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
        Where-Object { $_.Current.AutomationId.StartsWith('SettingsSandboxDestination_', [StringComparison]::Ordinal) } |
        ForEach-Object { $_.Current.Name })
}

function Wait-SandboxDestinationCount([int] $Count) {
    $expectedCount = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationCount')) -f $Count, 64
    $null = Wait-ForUi {
        $element = By-Id 'SettingsSandboxDestinationCount'
        if ($element -and $element.Current.Name -ceq $expectedCount) { return $element }
    } "the destination count $Count of 64"
}

function Add-SandboxDestinationViaUi([string] $Entry) {
    Set-UiValue 'SettingsSandboxDestinationInput' $Entry 'the sandbox destination preset'
    Invoke-Button 'SettingsSandboxDestinationAdd'

    $title = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationAddTitle')) -f $Entry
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
}

function Assert-SandboxDestinationsJourney {
    Initialize-KeyboardInput
    $entry = 'registry.npmjs.org'
    $removeId = 'SettingsSandboxDestinationRemove_registry_npmjs_org'
    Select-Navigation 'NavigateSettings' 'Settings for the sandbox destinations journey'

    $section = Wait-InViewport { By-Id 'SettingsSandboxDetails' } 'the sandbox settings section'
    $expander = $section.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($expander.Current.ExpandCollapseState -ne
        [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $expander.Expand()
    }
    $destinationInput = Wait-InViewport {
        By-Id 'SettingsSandboxDestinationInput'
    } 'the sandbox destination input'
    if (-not $destinationInput.Current.IsEnabled) {
        throw 'The NativeSmoke sandbox destination input was not enabled.'
    }
    $seedName = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationName')) -f 'pypi.org'
    $wildcardName = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationName')) -f '*.githubusercontent.com'
    $null = Wait-ForUi {
        $names = @(Get-SandboxDestinationEntryNames)
        if ($names.Count -eq 2 -and $names[0] -ceq $seedName -and $names[1] -ceq $wildcardName) { return $names }
    } 'the two seeded destinations in order'
    Wait-SandboxDestinationCount 2
    $null = Wait-ForUi {
        By-Id 'SettingsSandboxDestinationWildcard_wildcard_githubusercontent_com'
    } 'the wildcard destination pill'
    if (By-Id 'SettingsSandboxDestinationWildcard_pypi_org') {
        throw 'The exact destination pypi.org showed a wildcard pill.'
    }

    Add-SandboxDestinationViaUi $entry

    $item = Wait-ForUi { By-Id $removeId } 'the confirmed sandbox destination row'
    $list = Wait-ForUi { By-Id 'SettingsSandboxDestinationsList' } 'the sandbox destinations list'
    $expectedEntryName = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationName')) -f $entry
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $entryText = @($list.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
        Where-Object { $_.Current.Name -ceq $expectedEntryName })
    if ($entryText.Count -ne 1 -or $item.Current.IsOffscreen) {
        throw "The confirmed sandbox destination '$entry' was not visible exactly once."
    }
    if (By-Id 'SettingsSandboxDestinationWildcard_registry_npmjs_org') {
        throw "The exact destination '$entry' showed a wildcard pill."
    }
    Wait-SandboxDestinationCount 3

    $null = Wait-ForUi {
        $trace = @(Get-SandboxDestinationsTrace)
        if (($trace -join ',') -ceq 'settings:destinations:3') { return $trace }
    } 'the confirmed sandbox destination count trace'

    Invoke-Button $removeId
    $null = Wait-ForUi {
        -not (By-Id $removeId)
    } 'the removed sandbox destination row'
    Wait-SandboxDestinationCount 2
    $null = Wait-ForUi {
        $trace = @(Get-SandboxDestinationsTrace)
        if (($trace -join ',') -ceq 'settings:destinations:3,settings:destinations:2') { return $trace }
    } 'the sandbox destination removal count trace'
    Write-Host "PASS: seeded two destinations, added and removed $entry; the smoke trace records only the counts 3 then 2."
}
