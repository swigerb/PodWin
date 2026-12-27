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
    # The dialog took the focus and the Add button was off while it was open, so the page gives the focus back to the button that
    # was pressed. The text is still in the box.
    Assert-FocusedId 'SettingsSandboxDestinationAdd' "the keyboard focus after $Entry was canceled: the Add button that was pressed"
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

# After a host was added the keyboard focus is in the box for the next one, and the box is empty. The focused element is the
# edit inside the box, so this asks whether the focus is within it.
function Assert-SandboxDestinationBoxReady([string] $Description) {
    # UI Automation reports the focus of the foreground window only, and the native status cannot name the edit inside the box.
    $null = Restore-PodWinForegroundForUiCheck $Description
    Assert-FocusWithin 'SettingsSandboxDestinationInput' $Description
    $editCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $script:sandboxBoxText = '<not read>'
    $empty = Wait-ForUiOptional {
        try {
            $root = By-Id 'SettingsSandboxDestinationInput'
            $edit = if ($root) { $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition) }
            $pattern = $null
            if ($edit -and $edit.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref] $pattern)) {
                $script:sandboxBoxText = [string] $pattern.Current.Value
                if ($script:sandboxBoxText.Length -eq 0) { return $true }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 5000
    if (-not $empty) {
        [Console]::Error.WriteLine("SandboxDestinationBoxNotEmpty; Text=$($script:sandboxBoxText); $Description")
        throw "The box for a new destination was not empty after a host was added: $Description"
    }
}

# What was just saved is brought into view by the page itself, and nothing moves the focus. This looks and scrolls nothing, so
# it fails when the page does not: a helper that scrolls to an element (Wait-InViewport) would hide that.
function Assert-SandboxChangeInView([scriptblock] $Find, [string] $Description) {
    $script:sandboxChangeInView = 'the element was not found'
    $seen = Wait-ForUiOptional {
        try {
            $element = & $Find
            if (-not $element) { return }
            $chain = Get-ViewportChain $element $Find $Description
            $bounds = $chain.Element.Current.BoundingRectangle
            $offscreen = $chain.Element.Current.IsOffscreen
            # The NativeSmoke build says on the viewer how each reveal went: what each look saw, and why the looks ended.
            $reveal = @($chain.Viewers | ForEach-Object { [string] $_.Current.ItemStatus } |
                Where-Object { $_.StartsWith('NativeSmokeReveal;', [StringComparison]::Ordinal) })
            $script:sandboxChangeInView =
                "IsOffscreen=$offscreen; Bounds=$bounds; Viewport=$($chain.Rect); Reveal=$($reveal -join ' | ')"
            if (-not $offscreen -and (Test-RectInside $bounds $chain.Rect)) { return $chain.Element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 5000
    if (-not $seen) {
        [Console]::Error.WriteLine("SandboxChangeNotInView; Target=$Description; $($script:sandboxChangeInView)")
        throw "$Description was not in view after the change was saved: the page has to bring it into view by itself."
    }
}

# At the smallest window every row of the presets and the notice that a list changed are inside the window.
function Assert-SandboxPresetRowsContained([string] $Label) {
    $ids = [System.Collections.Generic.List[string]]::new()
    foreach ($key in 'DenyAll', 'PackageRegistries', 'Custom') {
        $ids.Add("SettingsSandboxPreset_$key")
        if (By-Id "SettingsSandboxPresetState_$key") { $ids.Add("SettingsSandboxPresetState_$key") }
        if (By-Id "SettingsSandboxPresetChoose_$key") { $ids.Add("SettingsSandboxPresetChoose_$key") }
    }
    if (By-Id 'SettingsSandboxPresetUpdate') {
        $ids.Add('SettingsSandboxPresetUpdate')
        $ids.Add('SettingsSandboxPresetUpdateReview')
    }
    foreach ($id in $ids) {
        $null = Wait-InViewport { By-Id $id } "$Label $id" -PreserveFocus
    }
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

    # The changed-list notice and its review dialog are checked in both themes. Canceling saves nothing, so the review can be
    # opened again in each of them.
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Assert-SandboxPresetUpdateNotice $theme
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
    # The page brings the new row into view by itself. It is looked for before anything below scrolls.
    Assert-SandboxChangeInView { By-Id $removeId } "the new sandbox destination row $entry"
    # The dialog took the focus, and the buttons were off while the host was saved. The page puts the focus in the empty box, so
    # that the next host can be typed.
    Assert-SandboxDestinationBoxReady "the keyboard focus after $entry was added: the empty box for the next host"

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
    # The host was the last one, so the focus goes to the Remove button of the host before it. The other rows kept their buttons.
    Assert-FocusedId 'SettingsSandboxDestinationRemove_wildcard_githubusercontent_com' 'the keyboard focus after the last host was removed: the Remove button of the host before it'
    Wait-SandboxDestinationCount 2
    $null = Wait-ForUi {
        $trace = @(Get-SandboxDestinationsTrace)
        if (($trace -join ',') -ceq 'settings:destinations:3,settings:destinations:2') { return $trace }
    } 'the sandbox destination removal count trace'

    Assert-SandboxDestinationsIdle 'settings:destinations:3,settings:destinations:2' 'the completed add and remove journey'
    Write-Host "PASS: seeded two destinations; invalid input, wildcard Escape and default Enter saved nothing and gave the focus back to Add; Tab order held; added $entry and found the focus in the empty box; removed it and found the focus on the Remove button of the host before it; the smoke trace records only the counts 3 then 2."

    Assert-SandboxPresetsJourney
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Assert-SandboxCardNetworkRow $theme
    }
}

# The hosts of Package Registries Only in the order that the dialog lists them. SandboxDestinationPresetsTests holds this list
# to the one in PodWin.Core.
function Get-SandboxRegistryHosts {
    @('registry.npmjs.org', 'pypi.org', 'files.pythonhosted.org', 'api.nuget.org', 'crates.io', 'index.crates.io',
        'static.crates.io')
}

function Assert-ConsentHostNames([string] $Label, [string[]] $Names) {
    for ($index = 0; $index -lt $Names.Count; $index++) {
        $row = Wait-ForUi { By-Id "ConsentHost$index" } "$Label destination $index"
        if ($row.Current.Name -cne $Names[$index]) {
            throw "$Label destination $index read '$($row.Current.Name)', not '$($Names[$index])'."
        }
    }
    if (By-Id "ConsentHost$($Names.Count)") { throw "$Label listed more destinations than the preset has." }
}

function Assert-ConsentFieldValues([string] $Label, [string[]] $Values) {
    for ($index = 0; $index -lt $Values.Count; $index++) {
        $field = Wait-ForUi { By-Id "ConsentFieldValue$index" } "$Label field $index"
        if ($field.Current.Name -cne $Values[$index]) {
            throw "$Label field $index read '$($field.Current.Name)', not '$($Values[$index])'."
        }
    }
}

# The explanation is the last text of a dialog. It is read by its name, whole, wherever the dialog is scrolled to.
function Assert-ConsentExplanationHas([string] $Label, [string] $Text, [bool] $Expected) {
    $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } "$Label explanation"
    if ($explanation.Current.Name.Contains($Text) -ne $Expected) {
        [Console]::Error.WriteLine("ConsentExplanationFailed; Title=$Label; Expected=$Expected; Text=$Text; Actual=$($explanation.Current.Name)")
        throw $(if ($Expected) { "$Label did not say '$Text'." } else { "$Label said '$Text', which does not belong to it." })
    }
}

# The dialog of the changed list is longer than the window at every size and always requires its gate. The dialogs of Package
# Registries Only (seven hosts) and of the saved list (nine hosts and a note about wildcards) are shorter: at the smallest window
# and 100% text each fits without scrolling (the hosted run of ec41c01e showed it for both), and then there is no text to read to
# its end and no gate to see. Their gate is required at 200% text only. A size in between does not require it, and the gate is
# read when it is there.
function Test-PresetConfirmationMustBeGated {
    [double] (Get-NativeScale).Text -ge 2
}

# Reads the whole list with the mouse wheel and turns the primary action on. Cancel keeps its default focus all the time. A
# dialog that is longer than the window shows its gate, and one wheel notch must not open it. The caller says that the text can
# fit (-RequireGated $false), and then the gate is read when it is there and not asked for. A theme name, or -Measure, has the
# dialog measured: everything that a person has to read or press is inside it.
function Read-SandboxPresetConfirmation([string] $Label, [string] $Primary, [string] $Theme = '', [switch] $Measure,
    [bool] $RequireGated = $true) {
    $phaseBefore = $script:phase
    $script:phase = "reading $Label"
    Assert-FocusedId 'CloseButton' "$Label default focus"
    $gate = Wait-ConsentReadGate $Label $Primary -RequireGated:$RequireGated
    Assert-ConsentGateHoldsAfterOneNotch $Label $Primary
    Scroll-ConsentTextWithWheel $Label
    Assert-FocusedId 'CloseButton' "$Label default focus after reading"
    Assert-ConsentReadGateOpen $Label $gate $Primary
    if ($Theme -or $Measure) { Assert-ConsentDialogContained $Label $Theme }
    $script:phase = $phaseBefore
}

# Settings opens on a saved Package Registries Only list from before an update: the saved hosts stay in force, and a
# notice offers the new list. Canceling the review saves nothing, and the focus goes back to the button that was pressed.
function Assert-SandboxPresetUpdateNotice([string] $Theme = '') {
    Initialize-PointerInput
    $registries = Get-SandboxRegistryHosts
    $name = Get-ResourceValue 'SandboxPresetNamePackageRegistries'
    foreach ($key in 'DenyAll', 'PackageRegistries', 'Custom') {
        $null = Wait-ForUi { By-Id "SettingsSandboxPreset_$key" } "the $key preset row"
    }
    if (By-Id 'SettingsSandboxPreset_GitHubDocs') { throw 'The GitHub + Docs preset was listed before the owner agreed to its hosts.' }
    $state = Wait-ForUi { By-Id 'SettingsSandboxPresetState_PackageRegistries' } 'the state of Package Registries Only'
    if ($state.Current.Name -cne (Get-ResourceValue 'SandboxPresetStateChanged')) {
        throw "Package Registries Only read '$($state.Current.Name)' instead of saying that a new list is available."
    }
    foreach ($key in 'DenyAll', 'Custom') {
        if (By-Id "SettingsSandboxPresetState_$key") { throw "The $key preset showed a state although the saved list belongs to Package Registries Only." }
    }
    $review = Wait-ForUi { By-Id 'SettingsSandboxPresetUpdateReview' } 'the Review new list action'
    $reviewName = (Get-ResourceValue 'SandboxPresetUpdateReviewName') -f $name
    if ($review.Current.Name -cne $reviewName) { throw "The Review new list action read '$($review.Current.Name)'." }
    Assert-SandboxPresetRowsContained "the preset rows $Theme"

    Invoke-Button 'SettingsSandboxPresetUpdateReview'
    $title = (Get-ResourceValue 'SandboxPresetUpdateTitle') -f $name
    $null = Wait-ForUi { Visible-Name $title } 'the changed-list confirmation'
    $primary = Get-ResourceValue 'SandboxPresetUpdatePrimary'
    $newMark = Get-ResourceValue 'SandboxPresetMarkNew'
    $names = @($registries | ForEach-Object {
        if ($_ -ceq 'pypi.org') { $_ } else { (Get-ResourceValue 'AgentSandboxHostRowName') -f $_, $newMark }
    })
    Assert-ConsentHostNames 'the changed-list confirmation' $names
    Assert-ConsentFieldValues 'the changed-list confirmation' @(
        $name,
        ((Get-ResourceValue 'SandboxPresetValueSaved') -f 2),
        '*.githubusercontent.com')
    Read-SandboxPresetConfirmation 'the changed-list confirmation' $primary $Theme
    Send-Chord @() ([uint16] 0x0D)
    $null = Wait-ForUi { -not (Visible-Name $title) } 'the changed-list confirmation to close'
    Assert-SandboxDestinationsIdle '' 'canceling the changed-list review'
    $null = Wait-ForUi { By-Id 'SettingsSandboxPresetUpdateReview' } 'the notice after canceling the review'
    Assert-FocusedId 'SettingsSandboxPresetUpdateReview' 'the keyboard focus after canceling the review of the changed list'
    Write-Host 'PASS: the changed Package Registries Only list kept the 2 saved hosts, showed its new hosts with words, and saved nothing when canceled; its rows and its dialog stayed inside the smallest window and the focus went back to the review button.'
}

function Assert-SandboxPresetsIdle([int] $Count, [string] $ExpectedTrace, [string] $Description) {
    Start-Sleep -Milliseconds 500
    if ((By-Id 'CloseButton') -or (By-Id 'PrimaryButton')) { throw "A dialog was open after $Description." }
    Wait-SandboxDestinationCount $Count
    $trace = (@(Get-SandboxDestinationsTrace)) -join ','
    if ($trace -cne $ExpectedTrace) { throw "$Description changed the destinations trace to '$trace'." }
}

function Open-SandboxRegistriesConfirmation([switch] $Measure) {
    # Asked before the dialog opens: the text size is the same for the whole journey.
    $mustBeGated = Test-PresetConfirmationMustBeGated
    Invoke-Button 'SettingsSandboxPresetChoose_PackageRegistries'
    $name = Get-ResourceValue 'SandboxPresetNamePackageRegistries'
    $title = (Get-ResourceValue 'SandboxPresetConsentTitle') -f $name
    $null = Wait-ForUi { Visible-Name $title } 'the Package Registries Only confirmation'
    Assert-ConsentHostNames 'the Package Registries Only confirmation' (Get-SandboxRegistryHosts)
    # The hosts of a preset are exact names, so the note about wildcards belongs only to a list that has one.
    Assert-ConsentExplanationHas 'the Package Registries Only confirmation' (Get-ResourceValue 'SandboxCustomWildcardNote') $false
    Read-SandboxPresetConfirmation 'the Package Registries Only confirmation' (Get-ResourceValue 'SandboxPresetConsentPrimary') `
        -Measure:$Measure -RequireGated $mustBeGated
    $title
}

# The presets after the add and remove journey, which cleared the saved choice: Custom Approved Hosts is current. Choosing a
# preset shows its whole list and asks once, Escape saves nothing, adding one host makes the choice Custom again, and Deny All
# needs no dialog. After each choice the keyboard focus is on a button that works (the one that was pressed if it is still
# there, else the first action that is left), and what was saved is in view without anything having scrolled to it.
function Assert-SandboxPresetsJourney {
    $name = Get-ResourceValue 'SandboxPresetNamePackageRegistries'
    $current = Get-ResourceValue 'SandboxPresetStateCurrent'
    $baseTrace = 'settings:destinations:3,settings:destinations:2'
    $custom = Wait-ForUi { By-Id 'SettingsSandboxPresetState_Custom' } 'the Custom Approved Hosts state'
    if ($custom.Current.Name -cne $current) { throw "Custom Approved Hosts read '$($custom.Current.Name)'." }
    $null = Wait-ForUi { -not (By-Id 'SettingsSandboxPresetUpdateReview') } 'the changed-list notice to go after the choice was cleared'

    $title = Open-SandboxRegistriesConfirmation -Measure
    Assert-ConsentFieldValues 'the Package Registries Only confirmation' @(
        $name, ((Get-ResourceValue 'SandboxPresetValueReplaces') -f 2))
    Send-Chord @() ([uint16] 0x1B)
    $null = Wait-ForUi { -not (Visible-Name $title) } 'the Package Registries Only confirmation to close'
    Assert-SandboxPresetsIdle 2 $baseTrace 'canceling Package Registries Only'
    Assert-FocusedId 'SettingsSandboxPresetChoose_PackageRegistries' 'the keyboard focus after canceling Package Registries Only'

    $title = Open-SandboxRegistriesConfirmation
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (Visible-Name $title) } 'the accepted Package Registries Only confirmation to close'
    Assert-SandboxChangeInView { By-Id 'SettingsSandboxPresetState_PackageRegistries' } 'the row of the preset that was chosen'
    Wait-SandboxDestinationCount 7
    $trace = "$baseTrace,settings:destinations:7"
    $null = Wait-ForUi { if ((@(Get-SandboxDestinationsTrace) -join ',') -ceq $trace) { $true } } 'the trace of the chosen preset'
    $state = Wait-ForUi { By-Id 'SettingsSandboxPresetState_PackageRegistries' } 'the chosen preset state'
    if ($state.Current.Name -cne $current) { throw "Package Registries Only read '$($state.Current.Name)' after it was chosen." }
    if (By-Id 'SettingsSandboxPresetChoose_PackageRegistries') { throw 'The current preset still offered a button to choose it.' }
    $expectedNames = @((Get-SandboxRegistryHosts) | ForEach-Object { (Get-ResourceValue 'SandboxDestinationName') -f $_ })
    $null = Wait-ForUi {
        $names = @(Get-SandboxDestinationEntryNames)
        if ($names.Count -eq 7 -and -not (Compare-Object $names $expectedNames -CaseSensitive)) { $true }
    } 'the seven hosts of the chosen preset in the destination list'
    Assert-SandboxPresetsIdle 7 $trace 'choosing Package Registries Only'
    Assert-FocusedId 'SettingsSandboxPresetChoose_DenyAll' 'the keyboard focus after Package Registries Only was allowed'

    Add-SandboxDestinationViaUi 'example.com'
    Assert-SandboxChangeInView { By-Id 'SettingsSandboxDestinationRemove_example_com' } 'the new sandbox destination row example.com'
    Wait-SandboxDestinationCount 8
    $trace = "$trace,settings:destinations:8"
    $null = Wait-ForUi { if ((@(Get-SandboxDestinationsTrace) -join ',') -ceq $trace) { $true } } 'the trace of the added host'
    $null = Wait-ForUi { By-Id 'SettingsSandboxPresetChoose_PackageRegistries' } 'the preset to be offered again after one host was added'
    $custom = Wait-ForUi { By-Id 'SettingsSandboxPresetState_Custom' } 'Custom Approved Hosts after one host was added'
    if ($custom.Current.Name -cne $current) { throw "Custom Approved Hosts read '$($custom.Current.Name)' after one host was added." }
    if (By-Id 'SettingsSandboxPresetState_PackageRegistries') { throw 'Package Registries Only stayed current after a host was added.' }

    Invoke-Button 'SettingsSandboxPresetChoose_DenyAll'
    Assert-SandboxChangeInView { By-Id 'SettingsSandboxPresetState_DenyAll' } 'the row of Deny All'
    Wait-SandboxDestinationCount 0
    $trace = "$trace,settings:destinations:0"
    $null = Wait-ForUi { if ((@(Get-SandboxDestinationsTrace) -join ',') -ceq $trace) { $true } } 'the trace of Deny All'
    $denyAll = Wait-ForUi { By-Id 'SettingsSandboxPresetState_DenyAll' } 'the Deny All state'
    if ($denyAll.Current.Name -cne $current) { throw "Deny All read '$($denyAll.Current.Name)'." }
    Assert-SandboxPresetsIdle 0 $trace 'choosing Deny All'
    Assert-FocusedId 'SettingsSandboxPresetChoose_PackageRegistries' 'the keyboard focus after Deny All'

    # The typed list was kept, not thrown away. Custom Approved Hosts offers to review it, and the list comes back only after the
    # whole text was read and the person agreed. Escape saves nothing.
    $customName = Get-ResourceValue 'SandboxPresetNameCustom'
    $keptAction = Wait-ForUi { By-Id 'SettingsSandboxPresetChoose_Custom' } 'the review of the kept list on the Custom Approved Hosts row'
    $keptActionName = (Get-ResourceValue 'SandboxPresetActionReviewName') -f $customName
    if ($keptAction.Current.Name -cne $keptActionName) {
        throw "The review of the kept list read '$($keptAction.Current.Name)' instead of '$keptActionName'."
    }
    # The review shows the nine hosts that the typed list now holds, in the order of its text: the eight that were in force when the
    # person chose Deny All (the seven of the preset, then example.com), then the wildcard that was saved before the preset. The
    # saved list from before the preset also held pypi.org, which is one of the seven, so it is listed once. The wildcard is why
    # the dialog says what a wildcard allows.
    $keptHosts = @((Get-SandboxRegistryHosts) + 'example.com' + '*.githubusercontent.com')
    $keptTitle = Get-ResourceValue 'SandboxCustomConsentTitle'
    $keptMustBeGated = Test-PresetConfirmationMustBeGated
    foreach ($round in 'cancel', 'allow') {
        Invoke-Button 'SettingsSandboxPresetChoose_Custom'
        $null = Wait-ForUi { Visible-Name $keptTitle } 'the confirmation of the kept list'
        Assert-ConsentHostNames 'the confirmation of the kept list' $keptHosts
        Assert-ConsentExplanationHas 'the confirmation of the kept list' (Get-ResourceValue 'SandboxCustomWildcardNote') $true
        Read-SandboxPresetConfirmation 'the confirmation of the kept list' (Get-ResourceValue 'SandboxPresetConsentPrimary') `
            -RequireGated $keptMustBeGated
        if ($round -ceq 'cancel') {
            Send-Chord @() ([uint16] 0x1B)
            $null = Wait-ForUi { -not (Visible-Name $keptTitle) } 'the confirmation of the kept list to close after Escape'
            Assert-SandboxPresetsIdle 0 $trace 'canceling the review of the kept list'
            Assert-FocusedId 'SettingsSandboxPresetChoose_Custom' 'the keyboard focus after canceling the review of the kept list'
        }
        else {
            Invoke-Button 'PrimaryButton'
            $null = Wait-ForUi { -not (Visible-Name $keptTitle) } 'the accepted confirmation of the kept list to close'
            Assert-SandboxChangeInView { By-Id 'SettingsSandboxPresetState_Custom' } 'the row of Custom Approved Hosts'
        }
    }
    Wait-SandboxDestinationCount 9
    $trace = "$trace,settings:destinations:9"
    $null = Wait-ForUi { if ((@(Get-SandboxDestinationsTrace) -join ',') -ceq $trace) { $true } } 'the trace of the kept list that came back'
    $custom = Wait-ForUi { By-Id 'SettingsSandboxPresetState_Custom' } 'Custom Approved Hosts after the kept list came back'
    if ($custom.Current.Name -cne $current) { throw "Custom Approved Hosts read '$($custom.Current.Name)' after the kept list came back." }
    if (By-Id 'SettingsSandboxPresetChoose_Custom') { throw 'The current Custom Approved Hosts row still offered to review a list.' }
    Assert-SandboxPresetsIdle 9 $trace 'allowing the kept list again'
    Assert-FocusedId 'SettingsSandboxPresetChoose_DenyAll' 'the keyboard focus after the kept list was allowed'
    Write-Host 'PASS: Package Registries Only showed its seven hosts and was saved only after the list was read to its end; Escape saved nothing; adding one host made the choice Custom; Deny All needed no dialog and kept the typed list, nine hosts, which came back, wildcard note included, only after its whole text was read and the person agreed; the trace records only the counts.'
}

# The Agent Sandboxes page shows one network row per sandbox, with only words and counts, and opens the full list on request.
# At the smallest window each row and each closed list is inside the window. The list is closed again at the end, so that the
# page can be checked in the other theme.
function Assert-SandboxCardNetworkRow([string] $Theme = '') {
    Select-Navigation 'NavigateAgentSandboxes' "Agent Sandboxes for the network rows $Theme"
    $first = '12345678000000000000000000000001'
    $second = '12345678000000000000000000000002'
    $third = '9abcdef0000000000000000000000003'
    $separator = Get-ResourceValue 'AgentSandboxCaptionSeparator'
    $registries = (Get-ResourceValue 'AgentSandboxNetworkHostsPlural') -f (Get-ResourceValue 'SandboxPresetNamePackageRegistries'), 7
    $custom = (Get-ResourceValue 'AgentSandboxNetworkHostsPlural') -f (Get-ResourceValue 'SandboxPresetNameCustom'), 2
    $expectedFirst = $registries + $separator + ((Get-ResourceValue 'AgentSandboxNetworkRefusedPlural') -f 3)
    $expectedSecond = ((Get-ResourceValue 'AgentSandboxNetworkStopped') -f $custom) + $separator +
        (Get-ResourceValue 'AgentSandboxNetworkRefusedSingular')
    $expected = [ordered]@{
        $first = $expectedFirst
        $second = $expectedSecond
        $third = (Get-ResourceValue 'AgentSandboxNetworkUnknown')
    }
    foreach ($id in $expected.Keys) {
        $row = Wait-ForUi { By-Id "AgentSandboxNetwork_$id" } "the network row of sandbox $id"
        if ($row.Current.Name -cne $expected[$id]) {
            [Console]::Error.WriteLine("AgentSandboxNetworkRowFailed; Sandbox=$id; Expected=$($expected[$id]); Actual=$($row.Current.Name)")
            throw "The network row of sandbox $id did not read '$($expected[$id])'."
        }
        $null = Wait-InViewport { By-Id "AgentSandboxNetwork_$id" } "the network row of sandbox $id inside the window $Theme" -PreserveFocus
    }
    if (By-Id "AgentSandboxDestinations_$third") { throw 'A sandbox without a known configuration offered a list of destinations.' }
    $list = Wait-ForUi { By-Id "AgentSandboxDestinations_$first" } 'the destinations of the first sandbox'
    $pattern = $list.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
        throw 'The destinations of the first sandbox were open before anyone asked for them.'
    }
    $null = Wait-InViewport { By-Id "AgentSandboxDestinations_$first" } "the closed list of destinations of the first sandbox inside the window $Theme" -PreserveFocus
    $pattern.Expand()
    foreach ($hostName in Get-SandboxRegistryHosts) {
        $null = Wait-ForUi { By-Name $hostName } "the destination $hostName of the first sandbox"
    }
    $null = Wait-ForUi { By-Name (Get-ResourceValue 'AgentSandboxNetworkListNote') } 'the note that the list stays fixed while the sandbox runs'
    $pattern.Collapse()
    Write-Host 'PASS: the sandbox cards showed a network row with the preset or Custom Approved Hosts, the number of destinations, the state and the refused count, inside the smallest window; the full list opened on request.'
}
