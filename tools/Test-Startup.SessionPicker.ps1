function By-Id([string] $Id) {
    if ($SessionFlyoutControlIds -contains $Id) {
        $flyoutElement = Find-VisibleSessionFlyoutElement $Id
        if ($flyoutElement) { return $flyoutElement }
    }
    Find-Element ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $Id
}

function InfoBar-Message([string] $Id, [string] $ExpectedName, [switch] $Prefix) {
    $bar = By-Id $Id
    if (-not $bar) { return $null }
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    @($bar.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)) |
        Where-Object {
            -not $_.Current.IsOffscreen -and $(
                if ($Prefix) { $_.Current.Name.StartsWith($ExpectedName, [StringComparison]::Ordinal) }
                else { $_.Current.Name -ceq $ExpectedName })
        } |
        Select-Object -First 1
}

function By-Name([string] $Name) {
    Find-Element ([System.Windows.Automation.AutomationElement]::NameProperty) $Name
}

# Per-row Containers ids are "<prefix>_<full container id>" for valid hex ids, or "<prefix>_id-<hash>" otherwise (see ContainersViewModel.RowAutomationId), so rows match by prefix.
function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
    try {
        $all = @($Root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition))
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        return
    }
    foreach ($element in $all) {
        try {
            $id = $element.Current.AutomationId
            if ($id -and $id.StartsWith($Prefix, [System.StringComparison]::Ordinal) -and
                ($IncludeOffscreen -or -not $element.Current.IsOffscreen)) { return $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $null
}

function By-IdPrefix([string] $Prefix) {
    Find-DescendantByIdPrefix $window $Prefix
}

function Visible-Name([string] $Name) {
    $element = By-Name $Name
    if ($element -and -not $element.Current.IsOffscreen) { $element }
}

# The session flyout is a separate top-level popup owned by the PodWin process, so it is outside $window's subtree.
function Find-SessionFlyoutCondition([System.Windows.Automation.Condition] $Condition,
        [object[]] $TopLevel = $null) {
    try {
        $element = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $Condition)
        if ($element) { return $element }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
    if ($null -eq $TopLevel) {
        try {
            $TopLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            return
        }
    }
    foreach ($popup in $topLevel) {
        try {
            if (-not (Test-PodWinOwnedElement $popup)) { continue }
            $element = $popup.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $Condition)
            if ($element) { return $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    return $null
}

function Find-SessionFlyoutElement([string] $Id) {
    Find-SessionFlyoutCondition ([System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id))
}

function Find-SessionFlyoutByName([string] $Name) {
    Find-SessionFlyoutCondition ([System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name))
}

function Find-VisibleSessionFlyoutElement([string] $Id) {
    $element = Find-SessionFlyoutElement $Id
    if ($element -and -not $element.Current.IsOffscreen) { $element }
}

function Wait-ConsentPrimaryWithoutSessionFlyout([string] $Description) {
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } "$Description PrimaryButton"
    if (Find-VisibleSessionFlyoutElement 'SessionFlyout') {
        throw "$Description exposed SessionFlyout when its PrimaryButton first became available."
    }
    $primary
}

function Assert-StoppedOwnedSessionExitConsent([string] $Description) {
    $expected = Get-ResourceValue 'OwnedSessionExitStoppedExplanation'
    $explanation = Wait-ForUi {
        $element = By-Id 'ConsentExplanation'
        if ($element -and $element.Current.Name -ceq $expected) { $element }
    } "$Description stopped-session explanation"
    if ($explanation.Current.Name -clike '*may interrupt its workloads*') {
        throw "$Description claimed that releasing a stopped session may interrupt workloads."
    }
}

function Open-SessionFlyout {
    if (Find-VisibleSessionFlyoutElement 'SessionFlyout') { return }
    $button = Wait-ForUi {
        $element = By-Id 'SessionStatusButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled SessionStatusButton'
    Show-Element $button
    $invoke = $null
    $expand = $null
    $hasExpand = $button.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $expand)
    $hasInvoke = -not $hasExpand -and $button.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $invoke)
    if (-not $hasExpand -and -not $hasInvoke) {
        throw 'SessionStatusButton exposes neither ExpandCollapsePattern nor InvokePattern.'
    }
    # Expand can be dropped when the title bar has not yet taken focus, so retry while the button still reads Collapsed.
    $opened = $false
    for ($attempt = 1; $attempt -le 3 -and -not $opened; $attempt++) {
        try { $button.SetFocus() } catch { }
        if ($hasExpand) {
            if ($expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) { $expand.Expand() }
        } elseif ($attempt -eq 1) {
            $invoke.Invoke()
        }
        $opened = [bool] (Wait-ForUiOptional { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 2000)
    }
    try {
        $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'SessionFlyout after opening SessionStatusButton'
    } catch {
        $state = $button.Current.IsEnabled
        [Console]::Error.WriteLine("SessionStatusButton IsEnabled=$state; ExpandCollapseState=$(if ($expand) { $expand.Current.ExpandCollapseState } else { 'n/a' })")
        throw
    }
}

# The expanded session picker list is a popup outside $window's subtree, so search the window and PodWin's top-level popups.
function Find-PodWinPickerItem([object[]] $TopLevel = $null) {
    $roots = @($window)
    if ($null -eq $TopLevel) {
        try {
            $TopLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            return
        }
    }
    foreach ($popup in $topLevel) {
        try {
            if (Test-PodWinOwnedElement $popup) { $roots += $popup }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $listItems = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    foreach ($root in $roots) {
        try {
            $items = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listItems))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            continue
        }
        foreach ($item in $items) {
            try {
                if ($item.Current.Name.StartsWith('PodWin', [StringComparison]::Ordinal)) { return $item }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        }
    }
    $null
}

function Open-SessionPickerReady {
    Open-SessionFlyout
    $picker = By-Id 'SessionPicker'
    if (-not $picker) { throw 'The session picker is not present in the open flyout.' }
    if (-not $picker.Current.IsEnabled) {
        throw "The session picker is disabled: $($picker.Current.Name)."
    }
    $picker
}

function Assert-EmptySessionPicker(
    [string] $Description,
    [string] $TextResourceKey = 'SessionPickerNoExternalSessions',
    [switch] $CaptureDarkTheme
) {
    Open-SessionFlyout
    $resourceLanguage = if ($Language -and $Language -ine 'qps-ploc') { $Language } else { 'en-US' }
    $expected = Get-ExpectedUiText (Get-ResourceValue $TextResourceKey -Language $resourceLanguage)
    $expectedHeader = Get-ExpectedUiText (
        Get-ResourceValue 'SessionPickerHeaderText' -Language $resourceLanguage)
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Description SessionPicker"
    if ($picker.Current.IsEnabled) { throw "$Description SessionPicker must be disabled." }
    if ($picker.Current.Name -cne $expected) {
        throw "$Description SessionPicker name was '$($picker.Current.Name)', expected '$expected'."
    }
    if ($picker.Current.HelpText -cne $expected) {
        throw "$Description SessionPicker help was '$($picker.Current.HelpText)', expected '$expected'."
    }
    $pickerRect = $picker.Current.BoundingRectangle
    if ($pickerRect.IsEmpty) {
        throw "$Description SessionPicker is not visibly rendered."
    }
    $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Description SessionFlyout"
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $expected)
    $pickerIdentity = $picker.GetRuntimeId() -join ','
    $visibleText = @($picker)
    $visibleText += @($flyout.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $textCondition) | Where-Object {
            -not $_.Current.IsOffscreen -and
            -not $_.Current.BoundingRectangle.IsEmpty -and
            (($_.GetRuntimeId() -join ',') -ne $pickerIdentity)
        })
    if ($visibleText.Count -ne 1) {
        throw "$Description SessionPicker renders $($visibleText.Count) visible copies of '$expected', expected exactly one."
    }
    $header = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPickerHeader' } `
        "$Description SessionPicker header"
    if ($header.Current.Name -cne $expectedHeader -or
        $header.Current.BoundingRectangle.IsEmpty) {
        throw "$Description SessionPicker header is not visibly rendered."
    }
    $headerRect = $header.Current.BoundingRectangle
    if ($pickerRect.IntersectsWith($headerRect) -or $pickerRect.Top -lt $headerRect.Bottom) {
        throw "$Description SessionPicker box intersects its header."
    }
    $items = $picker.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem))
    if ($items -and $items.Count -gt 0) {
        throw "$Description SessionPicker unexpectedly lists $($items.Count) sessions."
    }
    $appearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    } else {
        'Light'
    }
    $slug = ($Description -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant()
    if ($EvidenceDirectory) {
        Save-DetailsScreenshot "session-picker-$slug-$($appearance.ToLowerInvariant())"
    }
    Write-Host "PASS: $Description SessionPicker shows one visible disabled placeholder inside the box and lists no owned session."

    if ($CaptureDarkTheme -and $EvidenceDirectory) {
        Close-SessionFlyout
        Set-DialogAppearance 'Dark'
        Assert-EmptySessionPicker "$Description Dark" -TextResourceKey $TextResourceKey
        Close-SessionFlyout
        Set-DialogAppearance $appearance
        Assert-EmptySessionPicker "$Description $appearance restored" -TextResourceKey $TextResourceKey
    }
}

function Close-SessionFlyout {
    $flyout = Find-VisibleSessionFlyoutElement 'SessionFlyout'
    if (-not $flyout) { return }
    Initialize-KeyboardInput
    $button = By-Id 'SessionStatusButton'
    $expand = $null
    $canCollapse = $button -and $button.TryGetCurrentPattern(
            [System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $expand) -and
        $expand.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed
    if ($canCollapse) {
        try {
            $expand.Collapse()
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    for ($i = 0; $i -lt 15 -and (Find-VisibleSessionFlyoutElement 'SessionFlyout'); $i++) {
        Start-Sleep -Milliseconds 200
    }
    if (Find-VisibleSessionFlyoutElement 'SessionFlyout') {
        # A stale UIA expand state may require the user's normal light-dismiss input as a fallback.
        try { $flyout.SetFocus() } catch { }
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    }
    $null = Wait-ForUi {
        $trigger = By-Id 'SessionStatusButton'
        $triggerExpand = $null
        $collapsed = -not $trigger -or
            -not $trigger.TryGetCurrentPattern(
                [System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $triggerExpand) -or
            $triggerExpand.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        if (-not (Find-VisibleSessionFlyoutElement 'SessionFlyout') -and $collapsed) { $true }
    } 'SessionFlyout closed after Escape and its trigger collapsed'
    $null = Wait-ForUi {
        $button = By-Id 'SessionStatusButton'
        $button -and $button.Current.IsEnabled
    } 'SessionStatusButton focusable after closing the flyout'
}
