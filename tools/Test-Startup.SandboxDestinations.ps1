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

function Get-SandboxDestinationEntryTexts([string] $Entry) {
    $list = By-Id 'SettingsSandboxDestinationsList'
    if (-not $list) { return @() }
    $expectedName = (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationName')) -f $Entry
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
        Where-Object { $_.Current.Name -ceq $expectedName })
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

# The destination that a person has just confirmed is the last row of the list. At 100% text a person sees the new row at
# once, so this check does not scroll to it, and a row below the visible part fails. At larger text the list lies below the
# visible part of Settings and the page does not scroll to the new row yet, which is a fault of the app that #344 fixes. Until
# then a person scrolls to it. This check does the same, with the primitive that the other journeys use, and leaves the focus
# where it is: it does not move to the Remove button of the row. Then it asks for the row: it is there exactly once, and
# its name and its Remove button are whole inside the visible part of the window. A name that is cut off is smaller than one
# line of its caption text (12 DIP, at the text scale), also where UI Automation reports the part that is left.
function Assert-SandboxDestinationShown([string] $Entry, [string] $RemoveId) {
    $null = Wait-ForUi { By-Id $RemoveId } 'the confirmed sandbox destination row'
    $scale = Get-NativeScale
    if ($scale.Text -gt 1) {
        $null = Wait-InViewport { By-Id $RemoveId } "the confirmed sandbox destination '$Entry' scrolled into view" -PreserveFocus
    }
    $oneLine = 12 * [Math]::Max(1.0, [double] $scale.Text) * [double] $scale.Rasterization
    $seen = @{ Detail = 'the row was not read' }
    $shown = Wait-ForUiOptional {
        try {
            $remove = By-Id $RemoveId
            if (-not $remove) { $seen.Detail = 'no Remove button'; return }
            $view = (Get-ViewportChain $remove { By-Id $RemoveId } "the confirmed sandbox destination '$Entry'").Rect
            $texts = @(Get-SandboxDestinationEntryTexts $Entry)
            $wholeTexts = @($texts | Where-Object {
                $bounds = $_.Current.BoundingRectangle
                -not $_.Current.IsOffscreen -and $bounds.Height -ge $oneLine -and (Test-RectInside $bounds $view)
            })
            $removeBounds = $remove.Current.BoundingRectangle
            $removeWhole = -not $remove.Current.IsOffscreen -and (Test-RectInside $removeBounds $view)
            $seen.Detail = 'Texts={0}; WholeTexts={1}; TextBounds=[{2}]; OneLine={3}; RemoveWhole={4}; RemoveBounds={5}; Viewport={6}' -f
                $texts.Count, $wholeTexts.Count, (($texts | ForEach-Object { $_.Current.BoundingRectangle }) -join ' | '), $oneLine,
                $removeWhole, $removeBounds, $view
            $texts.Count -eq 1 -and $wholeTexts.Count -eq 1 -and $removeWhole
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 1500
    if (-not $shown) {
        [Console]::Error.WriteLine("SandboxDestinationShownFailed; Entry=$Entry; $($seen.Detail)")
        throw "The confirmed sandbox destination '$Entry' was not visible exactly once."
    }
}

function Assert-SandboxDestinationsIdle([string] $ExpectedTrace, [string] $Description) {
    Start-Sleep -Milliseconds 500
    if ((By-Id 'CloseButton') -or (By-Id 'PrimaryButton')) {
        throw "A dialog was open after $Description."
    }
    Wait-SandboxDestinationCount 2
    $trace = (@(Get-SandboxDestinationsTrace)) -join ','
    if ($trace -cne $ExpectedTrace) {
        throw "$Description changed the destinations trace to '$trace'."
    }
}

function Assert-SandboxDestinationRejected([string] $Entry, [string] $ErrorKey) {
    Set-UiValue 'SettingsSandboxDestinationInput' $Entry 'the invalid sandbox destination'
    Invoke-Button 'SettingsSandboxDestinationAdd'
    $expectedError = Get-ExpectedUiText (Get-ResourceValue $ErrorKey)
    $null = Wait-ForUi {
        $element = By-Id 'SettingsSandboxDestinationInputError'
        if ($element -and $element.Current.Name -ceq $expectedError) { return $element }
    } "the $ErrorKey message"
    Assert-SandboxDestinationsIdle '' "the invalid entry $Entry"
}

function Assert-SandboxDestinationCanceled([string] $Entry, [string] $TitleKey, [string] $TitleEntry, [uint16] $Key) {
    Set-UiValue 'SettingsSandboxDestinationInput' $Entry 'the cancelable sandbox destination'
    Invoke-Button 'SettingsSandboxDestinationAdd'
    $title = (Get-ExpectedUiText (Get-ResourceValue $TitleKey)) -f $TitleEntry
    $null = Wait-ForUi { Visible-Name $title } "the $TitleKey confirmation"
    Assert-FocusedId 'CloseButton' "the $TitleKey default focus"
    Send-Chord @() $Key
    $null = Wait-ForUi { -not (Visible-Name $title) } "the $TitleKey confirmation to close"
    Assert-SandboxDestinationsIdle '' "canceling $Entry"
}

function Assert-SandboxDestinationsTabOrder {
    Set-UiValue 'SettingsSandboxDestinationInput' '' 'the cleared sandbox destination input'
    $editCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $null = Wait-ForUi {
        try {
            $root = By-Id 'SettingsSandboxDestinationInput'
            $edit = if ($root) {
                $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
            }
            if ($edit) { $edit.SetFocus() }
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($edit -and $focused -and [System.Windows.Automation.Automation]::Compare($focused, $edit)) {
                return $focused
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 'keyboard focus inside the sandbox destination input'
    Send-Chord @() ([uint16] 0x09)
    Assert-FocusedId 'SettingsSandboxDestinationAdd' 'Tab from the destination input'
    Send-Chord @() ([uint16] 0x09)
    Assert-FocusedId 'SettingsSandboxDestinationRemove_pypi_org' 'Tab from Add to the first row Remove'
    Assert-SandboxDestinationsIdle '' 'Tab-only focus movement'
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

    Assert-SandboxDestinationRejected 'https://pypi.org/simple' 'SandboxDestinationErrorUrl'
    Assert-SandboxDestinationRejected '192.0.2.1' 'SandboxDestinationErrorIpAddress'
    Assert-SandboxDestinationRejected '2001:db8::1' 'SandboxDestinationErrorIpAddress'
    Assert-SandboxDestinationCanceled '*.example.test' 'SandboxDestinationAddWildcardTitle' 'example.test' ([uint16] 0x1B)
    Assert-SandboxDestinationCanceled 'crates.io' 'SandboxDestinationAddTitle' 'crates.io' ([uint16] 0x0D)
    Assert-SandboxDestinationsTabOrder

    # The valid entries before this cleared the error, so the same message is new again and is read once.
    Start-LiveRegionListener
    try {
        Assert-SandboxDestinationRejected 'https://pypi.org/simple' 'SandboxDestinationErrorUrl'
        Assert-LiveRegionAnnouncedOnce 'SettingsSandboxDestinationInputError' `
            (Get-ExpectedUiText (Get-ResourceValue 'SandboxDestinationErrorUrl')) 'the rejected sandbox destination' -Final
    }
    finally {
        Stop-LiveRegionListener
    }

    Add-SandboxDestinationViaUi $entry

    Assert-SandboxDestinationShown $entry $removeId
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

    Assert-SandboxDestinationsIdle 'settings:destinations:3,settings:destinations:2' 'the completed add and remove journey'
    Write-Host "PASS: seeded two destinations; invalid input, wildcard Escape and default Enter saved nothing; Tab order held; added and removed $entry; the smoke trace records only the counts 3 then 2."
}
