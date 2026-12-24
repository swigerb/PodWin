# Switch to PodWin session. Each journey runs against its own fake-only fixture, in its own process:
#   accept and cancel   --native-smoke-session-switch
#   failure after close --native-smoke-session-switch-connect-failure
#   nothing to reopen   --native-smoke-retained-reusable
# Calls are the exact ordered gate and runtime calls of the fake. A Cancel adds none, and the connection to the other
# session stays open. Nothing in these journeys stops, ends, or changes the external session.

function Get-SmokeCallTrace {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'the native fake call trace'
    $parsed = [regex]::Match(
        $title.Current.ItemStatus, '^NativeSmoke;Reads=(?<Reads>[0-9]+);Trace=(?<Trace>[^;]*);Theme=')
    if (-not $parsed.Success) { throw 'The native fake call trace could not be read from the page title.' }
    [pscustomobject]@{
        Reads = [int] $parsed.Groups['Reads'].Value
        Entries = @($parsed.Groups['Trace'].Value -split ',' | Where-Object { $_ })
    }
}

function Get-SessionPickerSelectionText {
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } 'the session picker for its selection'
    # A WinUI ComboBox may report its value as empty, or as the record's ToString(). The selection names the item that
    # the person sees, so it comes first, like in the other scripts. The value is only the fallback.
    $selectionPattern = $null
    if ($picker.TryGetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern, [ref] $selectionPattern)) {
        $selected = (@($selectionPattern.Current.GetSelection() | ForEach-Object { $_.Current.Name }) -join '')
        if ($selected) { return $selected }
    }
    $valuePattern = $null
    if ($picker.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref] $valuePattern)) {
        $value = [string] $valuePattern.Current.Value
        if ($value) { return $value }
    }
    throw 'The session picker exposes neither a selection nor a value that names the item shown.'
}

# Finds a text inside the shell notice that ends with the fixed part of a message, whose first part says what failed.
function Find-NoticeTextEndingWith([string] $Suffix) {
    $notice = By-Id 'Notice'
    if (-not $notice) { return }
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    @($notice.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)) |
        Where-Object { $_.Current.Name.EndsWith($Suffix, [StringComparison]::Ordinal) } |
        Select-Object -First 1
}

function Connect-SwitchExternalSession(
    [string] $Description, [int] $Reads = 2, [string] $Trace = $connectedTrace) {
    $script:phase = "$Description connects to the external session"
    Open-SessionFlyout
    $picker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } "$Description session picker"
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $external = Wait-ForUi { By-Name 'UI smoke' } "$Description external session in the picker"
    $external.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $connectTitle = Get-ExpectedUiText ((Get-ResourceValue 'ShellConnectTitle') -f 'UI smoke')
    $null = Wait-ForUi { Visible-Name $connectTitle } "$Description connection consent title"
    Invoke-Button 'PrimaryButton'
    Assert-Calls $Reads $Trace
    Assert-SessionStatusName 'Connected · UI smoke'
}

function Wait-SwitchSettingsForm([string] $Description) {
    $setupTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')
    $null = Wait-ForUi { Visible-Name $setupTitle } "$Description settings form"
}

# The one review: Cancel is the default, it names the connection that closes and the PodWin session, and it says that
# the other session keeps running. A session that already runs adds its ID. A session that is created or reopened adds
# its settings.
function Wait-SwitchReview(
    [string] $Description, [string] $PodWinSessionName, [switch] $WithSettings, [switch] $RunningSession) {
    $script:phase = "$Description review"
    $reviewTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchTitle')
    $null = Wait-ForUi { Visible-Name $reviewTitle } "$Description review title"
    $null = Wait-ConsentPrimaryWithoutSessionFlyout "$Description review"
    Assert-ConsentFocusedId 'CloseButton' "$Description review opens on Cancel"
    Assert-ConsentTone "$Description review"
    Assert-ConsentLayout "$Description review" 'UI smoke'
    $expectedFields = [ordered]@{
        ConsentFieldValue0 = 'UI smoke'
        ConsentFieldValue1 = '69'
        ConsentFieldValue2 = $PodWinSessionName
    }
    if ($RunningSession) {
        $expectedFields['ConsentFieldValue3'] = '70'
    }
    if ($WithSettings) {
        $expectedFields['ConsentFieldValue4'] = Get-ExpectedUiText ((Get-ResourceValue 'ConsentValueMemory') -f 2048)
    }
    foreach ($fieldId in $expectedFields.Keys) {
        $field = Wait-ForUi { By-Id $fieldId } "$Description review $fieldId"
        $expectedValue = [string] $expectedFields[$fieldId]
        if ($field.Current.Name -cne $expectedValue) {
            throw "$Description review $fieldId was '$($field.Current.Name)', expected '$expectedValue'."
        }
    }
    $lead = Get-ExpectedUiText ((Get-ResourceValue 'SessionSwitchLead') -f 'UI smoke')
    $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } "$Description review explanation"
    if (-not $explanation.Current.Name.StartsWith($lead, [StringComparison]::Ordinal)) {
        throw "$Description review explanation does not start with the connection that keeps running: '$($explanation.Current.Name)'."
    }
    Write-Host "PASS: $Description review names UI smoke (ID 69) and $PodWinSessionName and opens on Cancel."
}

function Assert-SwitchLeftEverythingAlone([string] $Description) {
    Assert-Calls 2 $connectedTrace
    Assert-SessionStatusName 'Connected · UI smoke'
    Write-Host "PASS: $Description dispatched nothing and PodWin stayed connected to UI smoke; $connectedTrace"
}

# Opens the More menu of the first image row until its Run item shows. Returns $false when no row offers Run.
function Open-FirstImageRowRunMenu {
    $imageList = By-Id 'ImageInventory'
    if (-not $imageList) { return $false }
    $row = @(Get-RealizedListItems $imageList)[0]
    if (-not $row) { return $false }
    # At 200% text the row can sit below the list's viewport, and a menu that opens from an action out of view opens out of
    # place. Bring the row into view first, as the Run journey does.
    Scroll-ElementIntoView $row 'the first image row'
    $more = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
        $_.Current.AutomationId.StartsWith('ImagesRowActions_', [StringComparison]::Ordinal)
    })[0]
    if (-not $more) { return $false }
    $runItem = $null
    for ($attempt = 1; $attempt -le 3 -and -not $runItem; $attempt++) {
        $more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $menuDeadline = [DateTime]::UtcNow.AddSeconds(5)
        do {
            $runItem = By-IdPrefix 'ImageRunAction_'
            if (-not $runItem) { Start-Sleep -Milliseconds 200 }
        } while (-not $runItem -and [DateTime]::UtcNow -lt $menuDeadline)
    }
    [bool] $runItem
}

# Load and Run explain the same cause and offer the same action as Pull while another program's session is the
# connection. Cancel is the default and changes nothing. The action leads to the settings form, and Cancel there changes
# nothing either. No file is picked and no Run form opens.
function Assert-SessionNeedExplanation(
    [string] $Entry, [string] $OpenButtonId, [string] $TitleKey, [string] $SwitchName, [switch] $OpenRun) {
    $title = Get-ExpectedUiText (Get-ResourceValue $TitleKey)
    $reason = Get-ExpectedUiText (Get-ResourceValue 'SessionNeedAnotherProgram')
    foreach ($round in 'cancel', 'accept') {
        if ($OpenRun) {
            if (-not (Open-FirstImageRowRunMenu)) { throw "$Entry lost its menu item before the $round round." }
            Invoke-Button 'ImageRunAction_' -Prefix -Popup
        }
        else {
            Invoke-Button $OpenButtonId
        }
        $null = Wait-ForUi { Visible-Name $title } "the $Entry explanation ($round)"
        $null = Wait-ForUi { Visible-Name $reason } "the $Entry explanation of the real cause ($round)"
        Assert-ConsentFocusedId 'CloseButton' "the $Entry explanation opens on Cancel ($round)"
        $action = Wait-ForUi { By-Id 'PrimaryButton' } "the $Entry explanation action ($round)"
        if ($action.Current.Name -cne $SwitchName) {
            throw "The $Entry explanation action is named '$($action.Current.Name)', expected '$SwitchName'."
        }
        if ($round -eq 'cancel') {
            Invoke-Button 'CloseButton'
            Assert-SwitchLeftEverythingAlone "Cancel at the $Entry explanation"
        }
        else {
            Invoke-Button 'PrimaryButton'
            Wait-SwitchSettingsForm "$Entry entry"
            Invoke-Button 'CloseButton'
            Assert-SwitchLeftEverythingAlone "Cancel at the settings form from $Entry"
        }
    }
}

function Assert-SessionPickerShowsThePodWinSession {
    Open-SessionFlyout
    $selected = Get-SessionPickerSelectionText
    $expectedItem = Get-ExpectedUiText ((Get-ResourceValue 'SessionPickerPodWinItem') -f 'PodWin')
    if ($selected -cne $expectedItem) {
        throw "The picker shows '$selected' while PodWin is connected to its own session, expected '$expectedItem'."
    }
    $placeholder = Get-ExpectedUiText (Get-ResourceValue 'ShellSessionsChoose')
    $stale = Find-SessionFlyoutByName $placeholder
    if ($stale -and -not $stale.Current.IsOffscreen) {
        throw "The picker says '$placeholder' beside the connection to the PodWin session."
    }
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } 'the session picker to list the others'
    $expand = $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    try {
        $null = Wait-ForUi { By-Name 'UI smoke' } 'the external session after the PodWin session in the picker'
    }
    finally {
        $expand.Collapse()
    }
    Write-Host "PASS: the picker shows '$expectedItem' as the connection and lists UI smoke after it; the placeholder is gone."
}

# With no external session, the picker has nothing to choose, so it stays disabled. It still names the connection. It
# keeps every check of the empty picker: its name and help text, one visible copy of the text, the header above the box
# (which matters at 200% text), no other session in the list, and the Dark theme.
function Assert-EmptyPickerKeepsOnlyThePodWinSession([string] $Description, [switch] $CaptureDarkTheme) {
    Open-SessionFlyout
    $resourceLanguage = if ($Language -and $Language -ine 'qps-ploc') { $Language } else { 'en-US' }
    $expectedName = Get-ExpectedUiText (Get-ResourceValue 'SessionPickerNoExternalSessions' -Language $resourceLanguage)
    $expectedHeader = Get-ExpectedUiText (Get-ResourceValue 'SessionPickerHeaderText' -Language $resourceLanguage)
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Description SessionPicker"
    if ($picker.Current.IsEnabled) { throw "$Description SessionPicker must be disabled: nothing else can be chosen." }
    if ($picker.Current.Name -cne $expectedName) {
        throw "$Description SessionPicker name was '$($picker.Current.Name)', expected '$expectedName'."
    }
    if ($picker.Current.HelpText -cne $expectedName) {
        throw "$Description SessionPicker help was '$($picker.Current.HelpText)', expected '$expectedName'."
    }
    $pickerRect = $picker.Current.BoundingRectangle
    if ($pickerRect.IsEmpty) { throw "$Description SessionPicker is not visibly rendered." }
    $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Description SessionFlyout"
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $expectedName)
    $pickerIdentity = $picker.GetRuntimeId() -join ','
    $visibleText = @($picker)
    $visibleText += @($flyout.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $textCondition) | Where-Object {
            -not $_.Current.IsOffscreen -and
            -not $_.Current.BoundingRectangle.IsEmpty -and
            (($_.GetRuntimeId() -join ',') -ne $pickerIdentity)
        })
    if ($visibleText.Count -ne 1) {
        throw "$Description SessionPicker renders $($visibleText.Count) visible copies of '$expectedName', expected exactly one."
    }
    $header = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPickerHeader' } "$Description SessionPicker header"
    if ($header.Current.Name -cne $expectedHeader -or $header.Current.BoundingRectangle.IsEmpty) {
        throw "$Description SessionPicker header is not visibly rendered."
    }
    $headerRect = $header.Current.BoundingRectangle
    if ($pickerRect.IntersectsWith($headerRect) -or $pickerRect.Top -lt $headerRect.Bottom) {
        throw "$Description SessionPicker box intersects its header."
    }
    $selected = Get-SessionPickerSelectionText
    $expectedItem = Get-ExpectedUiText ((Get-ResourceValue 'SessionPickerPodWinItem') -f 'PodWin')
    if ($selected -cne $expectedItem) {
        throw "$Description SessionPicker shows '$selected', expected '$expectedItem'."
    }
    # The PodWin session may be the one item that the collapsed box exposes. Any other session would be wrong.
    $others = @($picker.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem)) |
        Where-Object { -not $_.Current.Name.StartsWith('PodWin', [StringComparison]::Ordinal) })
    if ($others.Count -gt 0) {
        throw "$Description SessionPicker unexpectedly lists $($others.Count) other sessions."
    }
    $appearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    } else {
        'Light'
    }
    if ($EvidenceDirectory) {
        $flyoutSettled = Wait-ForSessionFlyoutToSettle "$Description SessionFlyout"
        Save-HoverTooltipScreenshot "session-picker-podwin-only-$($appearance.ToLowerInvariant())" `
            ($flyoutSettled.Current.BoundingRectangle)
    }
    Write-Host "PASS: $Description SessionPicker is disabled, shows '$expectedItem' once, and lists no other session."

    if ($CaptureDarkTheme -and $EvidenceDirectory) {
        Close-SessionFlyout
        Set-DialogAppearance 'Dark'
        Assert-EmptyPickerKeepsOnlyThePodWinSession "$Description Dark"
        Close-SessionFlyout
        Set-DialogAppearance $appearance
        Assert-EmptyPickerKeepsOnlyThePodWinSession "$Description $appearance restored"
    }
}

function Restart-SessionSwitchProcess([string] $Arguments, [switch] $ReleaseOwner) {
    $script:phase = 'closing PodWin before the next session switch journey'
    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request close between the session switch journeys.' }
    if ($ReleaseOwner) {
        $exitTitle = Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionExitTitle')
        $null = Wait-ForUi { Visible-Name $exitTitle } 'the owned-session exit consent between the session switch journeys'
        Invoke-Button 'PrimaryButton'
    }
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
    if ($script:stderr) { $null = $script:stderr.GetAwaiter().GetResult() }
    $script:process.Dispose()

    $script:phase = "launching PodWin with $Arguments"
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $path
    $startInfo.WorkingDirectory = Split-Path -Parent $path
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardError = $true
    $startInfo.Arguments = $Arguments
    $script:process = Invoke-StartupProcess $startInfo
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the session switch native window'
    $null = Wait-ForInitialShellReadiness
    Assert-Calls 0 $startupTrace
}

function Assert-SessionSwitchAcceptAndCancel {
    Initialize-KeyboardInput
    $switchName = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchActionName')
    $createdTrace = 'info,storage:create,owner:create,owner:start,info,storage:ready:70'
    $checkedTrace = 'info,owned:containers,owned:images,info'
    $switchedTrace = "$connectedTrace,$createdTrace,$checkedTrace,gate:Inventory,info,owned:containers,owned:images"

    Set-DialogAppearance 'Light'
    Select-Navigation 'NavigateContainers' 'Containers navigation before the session switch'
    Connect-SwitchExternalSession 'The switch journey'

    $script:phase = 'the flyout offers the switch to an external connection'
    Assert-SessionFlyoutActions -Present 'SwitchToPodWinSessionButton', 'DisconnectButton' `
        -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton', 'CheckAgainButton' `
        'external connection with no PodWin session'
    $flyoutSwitch = Wait-ForUi { By-Id 'SwitchToPodWinSessionButton' } 'the flyout Switch to PodWin session button'
    if ($flyoutSwitch.Current.Name -cne $switchName) {
        throw "The flyout switch button is named '$($flyoutSwitch.Current.Name)', expected '$switchName'."
    }
    Assert-SessionFlyoutCapability `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceExternalCreate') `
        'external connection that offers the switch'
    Close-SessionFlyout

    $script:phase = 'Networks entry point'
    Select-Navigation 'NavigateNetworks' 'Networks navigation for the session switch'
    $networksTitle = Get-ExpectedUiText (Get-ResourceValue 'NetworksEmptyTitleExternalSession')
    $null = Wait-ForUi { Visible-Name $networksTitle } 'the Networks PodWin session required state'
    $networksSwitch = Wait-ForUi { By-Id 'NetworksSwitchToPodWinSession' } 'the Networks switch action'
    if ($networksSwitch.Current.Name -cne $switchName) {
        throw "The Networks switch action is named '$($networksSwitch.Current.Name)', expected '$switchName'."
    }
    if (By-Id 'NetworksOpenSessionControls') {
        throw 'Networks still tells the person to open session controls while the switch is offered.'
    }
    Save-DetailsScreenshot 'session-switch-networks-light'
    Invoke-Button 'NetworksSwitchToPodWinSession'
    Wait-SwitchSettingsForm 'Networks entry'
    Invoke-Button 'CloseButton'
    Assert-SwitchLeftEverythingAlone 'Cancel at the settings form from Networks'

    $script:phase = 'Images entry point'
    Select-Navigation 'NavigateImages' 'Images navigation for the session switch'
    $barMessage = Get-ExpectedUiText (Get-ResourceValue 'SessionNeedAnotherProgram')
    $null = Wait-ForUi { InfoBar-Message 'ImagesSessionSwitchBar' $barMessage } 'the Images bar that names the PodWin session'
    $imagesSwitch = Wait-ForUi { By-Id 'ImagesSwitchToPodWinSession' } 'the Images bar switch action'
    if ($imagesSwitch.Current.Name -cne $switchName) {
        throw "The Images switch action is named '$($imagesSwitch.Current.Name)', expected '$switchName'."
    }
    Save-DetailsScreenshot 'session-switch-images-bar-light'
    Invoke-Button 'ImagesSwitchToPodWinSession'
    Continue-DefaultSessionSetup 'Images entry'
    Wait-SwitchReview 'Images entry' 'PodWin' -WithSettings
    Invoke-Button 'CloseButton'
    Assert-SwitchLeftEverythingAlone 'Cancel at the review from Images'

    $script:phase = 'Pull dialog entry point'
    Invoke-Button 'ImagesPullOpenButton'
    $pullSwitch = Wait-ForUi {
        $element = By-Id 'ImagePullOpenSessionControls'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'the Pull dialog switch action'
    if ($pullSwitch.Current.Name -cne $switchName) {
        throw "The Pull dialog switch action is named '$($pullSwitch.Current.Name)', expected '$switchName'."
    }
    $pullSwitch.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-SwitchSettingsForm 'Pull dialog entry'
    Invoke-Button 'CloseButton'
    Assert-SwitchLeftEverythingAlone 'Cancel at the settings form from the Pull dialog'

    # Load and Run explain the same cause and offer the same action as Pull. They start nothing: no file is picked and
    # no form opens, and Cancel changes nothing.
    $script:phase = 'Load entry point'
    $loadButton = By-Id 'ImagesLoadOpenButton'
    # At 200% text the page can sit scrolled so that the button is out of view. A button that is there and on is brought into
    # view by Invoke-Button and never skipped. Only a channel without Load, or with Load off, skips.
    if ($loadButton -and $loadButton.Current.IsEnabled) {
        Assert-SessionNeedExplanation 'Load' 'ImagesLoadOpenButton' 'SessionNeedLoadTitle' $switchName
    }
    else {
        Write-Host 'SKIP: this channel does not show Load, so its explanation was not exercised.'
    }
    $script:phase = 'Run entry point'
    if (Open-FirstImageRowRunMenu) {
        Send-Chord @() ([uint16] 0x1B)
        Assert-SessionNeedExplanation 'Run' $null 'SessionNeedRunTitle' $switchName -OpenRun
    }
    else {
        Write-Host 'SKIP: no image row offers Run here, so its explanation was not exercised.'
    }

    $script:phase = 'accepting the switch from the flyout'
    Select-Navigation 'NavigateContainers' 'Containers navigation before accepting the session switch'
    Open-SessionFlyout
    Invoke-Button 'SwitchToPodWinSessionButton'
    Continue-DefaultSessionSetup 'Flyout entry'
    Wait-SwitchReview 'Flyout entry (accept)' 'PodWin' -WithSettings
    Save-DetailsScreenshot 'session-switch-review-light'
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 2 $switchedTrace
    $trace = Get-SmokeCallTrace
    if (@($trace.Entries | Where-Object { $_ -like '*terminate*' }).Count -ne 0) {
        throw 'The switch stopped a session. It may only close PodWin''s own connection to UI smoke.'
    }
    Open-SessionFlyout
    Assert-RunningOwnedSessionFlyout 'switched PodWin session' 'Connected · PodWin session'
    Assert-SessionPickerShowsThePodWinSession
    Close-SessionFlyout
    Assert-SessionFlyoutCapabilityInLight `
        'Connected · PodWin session' `
        (Get-ResourceValue 'SessionCapabilityOwned') `
        '' `
        'PodWin connection after the switch' `
        'session-flyout-switched-podwin-light' `
        'NavigateContainers'

    $script:phase = 'switching to the PodWin session that already runs'
    $secondConnectedTrace = "$switchedTrace,gate:Inventory,info,containers,images"
    $runningSwitchedTrace = "$secondConnectedTrace,gate:Inventory,info,owned:containers,owned:images"
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    Connect-SwitchExternalSession 'The second connection' -Reads 4 -Trace $secondConnectedTrace
    Assert-SessionFlyoutCapability `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceOwned') `
        'external connection with a running PodWin session'
    # The session is held and runs, so no settings form comes first. The review adds the PodWin session's ID.
    Invoke-Button 'SwitchToPodWinSessionButton'
    Wait-SwitchReview 'Running session' 'PodWin' -RunningSession
    Invoke-Button 'CloseButton'
    Assert-Calls 4 $secondConnectedTrace
    Assert-SessionStatusName 'Connected · UI smoke'
    Open-SessionFlyout
    Invoke-Button 'SwitchToPodWinSessionButton'
    Wait-SwitchReview 'Running session (accept)' 'PodWin' -RunningSession
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 4 $runningSwitchedTrace
    Write-Host "PASS: the switch to the session that already runs reviewed once, canceled without a call, then connected; $runningSwitchedTrace"
    Write-Host "PASS: the switch reviewed once, created and checked the PodWin session while UI smoke stayed open, then connected; $switchedTrace"
}

function Assert-SessionSwitchFailureAfterClose {
    Initialize-KeyboardInput
    $createdTrace = 'info,storage:create,owner:create,owner:start,info,storage:ready:70'
    $checkedTrace = 'info,owned:containers,owned:images,info'
    $failedConnectTrace = "$connectedTrace,$createdTrace,$checkedTrace,gate:Inventory,info,owned:containers-fail"

    Set-DialogAppearance 'Light'
    Select-Navigation 'NavigateContainers' 'Containers navigation before the failing session switch'
    Connect-SwitchExternalSession 'The failure journey'
    $script:phase = 'accepting a switch whose connection fails'
    Open-SessionFlyout
    Invoke-Button 'SwitchToPodWinSessionButton'
    Continue-DefaultSessionSetup 'Failure journey'
    Wait-SwitchReview 'Failure journey' 'PodWin' -WithSettings
    Invoke-Button 'PrimaryButton'

    $closedTitle = Get-ExpectedUiText ((Get-ResourceValue 'SessionSwitchClosedTitle') -f 'UI smoke')
    $closedFormat = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchClosedMessage')
    $closedStart = ($closedFormat.Substring(0, $closedFormat.IndexOf('{1}'))) -f 'UI smoke'
    $closedEnd = $closedFormat.Substring($closedFormat.IndexOf('{1}') + 3)
    $notice = Wait-ForUi {
        $element = By-Id 'Notice'
        if ((Test-ElementText $element $closedTitle) -and (By-NamePrefix $closedStart)) { $element }
    } 'the notice that says the connection to UI smoke closed'
    if (-not (Find-NoticeTextEndingWith $closedEnd)) {
        throw 'The closed-connection notice does not end with the one action that connects again.'
    }
    $connectAgain = Wait-ForUi { By-Id 'SessionSwitchConnectAction' } 'the one action that connects again'
    $connectAgainName = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchConnectAction.AutomationProperties.Name')
    if ($connectAgain.Current.Name -cne $connectAgainName) {
        throw "The connect-again action is named '$($connectAgain.Current.Name)', expected '$connectAgainName'."
    }
    Assert-SessionStatusName 'Session running (detached)'
    Assert-Calls 2 $failedConnectTrace
    Save-DetailsScreenshot 'session-switch-closed-light'
    Write-Host "PASS: after the connection to UI smoke closed, the notice says so and offers one action; nothing stopped UI smoke; $failedConnectTrace"

    $script:phase = 'connecting again after the failed switch'
    Invoke-Button 'SessionSwitchConnectAction'
    $connectTitle = Get-ExpectedUiText ((Get-ResourceValue 'ShellConnectTitle') -f 'PodWin')
    $null = Wait-ForUi { Visible-Name $connectTitle } 'the connection consent for the PodWin session'
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 2 "$failedConnectTrace,gate:Inventory,info,owned:containers,owned:images"
    Write-Host 'PASS: the one action connected to the PodWin session after the failed switch.'
}

function Assert-SessionSwitchNothingToReopen {
    Initialize-KeyboardInput
    Set-DialogAppearance 'Light'
    Select-Navigation 'NavigateContainers' 'Containers navigation before the reopening session switch'
    Connect-SwitchExternalSession 'The reopen journey'

    $script:phase = 'the flyout offers to reopen the kept session'
    Assert-SessionFlyoutActions -Present 'SwitchToPodWinSessionButton', 'DisconnectButton' `
        -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton', 'CheckAgainButton' `
        'external connection with a kept PodWin session'
    Assert-SessionFlyoutCapability `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceExternalReconnect') `
        'external connection with a kept PodWin session'
    Invoke-Button 'SwitchToPodWinSessionButton'
    # Reopening goes straight to the review, so no settings form comes first.
    Wait-SwitchReview 'Reopen journey' 'PodWin' -WithSettings
    $setupTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')
    if (Visible-Name $setupTitle) { throw 'Reopening the kept session asked for its settings first.' }
    Invoke-Button 'PrimaryButton'

    $script:phase = 'nothing to reopen'
    $failedTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchFailedTitle')
    $failedFormat = Get-ExpectedUiText (Get-ResourceValue 'SessionSwitchFailedBeforeMessage')
    $failedEnd = (($failedFormat.Substring($failedFormat.IndexOf('{0}') + 3)) -f $null, 'UI smoke').Trim()
    $null = Wait-ForUi {
        $element = By-Id 'Notice'
        if ((Test-ElementText $element $failedTitle) -and (Find-NoticeTextEndingWith $failedEnd)) { $element }
    } 'the notice that says the switch failed and that PodWin is still connected to UI smoke'
    if (By-Id 'SessionSwitchConnectAction') {
        throw 'A failure before the connection closed offered to connect again.'
    }
    Assert-SessionStatusName 'Connected · UI smoke'
    $trace = Get-SmokeCallTrace
    $started = @($trace.Entries | Where-Object { $_ -like 'owner:*' -or $_ -like 'storage:*' })
    if ($trace.Reads -ne 2 -or $started.Count -ne 0) {
        throw "A reopen that could not start still dispatched: reads=$($trace.Reads); started=$($started -join ',')."
    }
    Write-Host 'PASS: with nothing to reopen the switch failed before the connection closed, said so, and left UI smoke connected.'
}

function Assert-SessionSwitchJourney {
    $script:phase = 'session switch: accept and cancel'
    Assert-SessionSwitchAcceptAndCancel
    Restart-SessionSwitchProcess '--native-smoke-session-switch-connect-failure' -ReleaseOwner
    $script:phase = 'session switch: failure after the connection closed'
    Assert-SessionSwitchFailureAfterClose
    Restart-SessionSwitchProcess '--native-smoke-retained-reusable' -ReleaseOwner
    $script:phase = 'session switch: nothing to reopen'
    Assert-SessionSwitchNothingToReopen
    Write-Host 'PASS: session switch accepted, canceled from every entry point, failed after close, and failed with nothing to reopen.'
}
