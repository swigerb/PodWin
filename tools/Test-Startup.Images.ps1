function Open-ImagePullDialog([string]$reference) {
    Invoke-Button 'ImagesPullOpenButton'
    # The dialog opens on Safe starters. These journeys type their synthetic reference, so they choose Type a reference first.
    $directName = Get-ExpectedUiText (Get-ResourceValue 'ImagePickerSourceDirect')
    $source = Wait-ForUi {
        $element = By-Id 'ImagePullSource'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'the From choice in the Pull image dialog'
    $source.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $directName } 'the Type a reference choice in From').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $box = Wait-ForUi { By-Id 'ImagePullReference' } 'the pull reference box in the Pull image dialog'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($reference)
    return $box
}

# Where the Images page split its height between the controls and the list. The smoke build reports it on the page
# (ImagesPage.PublishSplit): the cap that the controls got, the cap that they get at this height with no result open, the
# page's height, what the list keeps (one whole stacked row and its gap, and half of that), and whether a result is open.
function Get-ImagesSplit {
    try {
        $page = By-Id 'ImagesPageReady'
        if (-not $page) { return }
        $match = [regex]::Match([string] $page.Current.ItemStatus,
            '^NativeSmokeImagesSplit;Cap=(?<Cap>[0-9.]+|Infinity);Usual=(?<Usual>[0-9.]+);Host=(?<Host>[0-9.]+);Room=(?<Room>[0-9.]+);Floor=(?<Floor>[0-9.]+);Result=(?<Result>open|closed)$',
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
        if (-not $match.Success) { return }
        $invariant = [Globalization.CultureInfo]::InvariantCulture
        [pscustomobject]@{
            Cap = if ($match.Groups['Cap'].Value -ceq 'Infinity') { [double]::PositiveInfinity } else {
                [double]::Parse($match.Groups['Cap'].Value, $invariant) }
            Usual = [double]::Parse($match.Groups['Usual'].Value, $invariant)
            Host = [double]::Parse($match.Groups['Host'].Value, $invariant)
            Room = [double]::Parse($match.Groups['Room'].Value, $invariant)
            Floor = [double]::Parse($match.Groups['Floor'].Value, $invariant)
            ResultOpen = $match.Groups['Result'].Value -ceq 'open'
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# An open result takes the room that it needs, and never less than the usual split. A result that needs more than the usual
# split gets it, and the page gives it back when the result closes (Assert-ImagesSplitReturns). One that needs no more
# leaves the split as it is: a failed pull does at 100% text, where the usual split is far taller than the result. The split
# has to be the usual one then. The function says so with a NOTE, and it returns $false so that the caller skips the checks
# that only a larger split can show. It returns $true when the result got more than the usual split.
function Assert-ImagesSplitGivesTheResultRoom([string] $Label) {
    $split = Wait-ForUi {
        $reading = Get-ImagesSplit
        if ($reading -and $reading.ResultOpen -and $reading.Cap -ge $reading.Usual - 0.6) { $reading }
    } "the Images page to give the $Label result its room"
    if ([Math]::Abs($split.Cap - $split.Usual) -le 0.6) {
        Write-Host ('NOTE: the {0} result needs no more than the usual {1:F1} DIP for the controls, so the split stays the usual one ({2:F1} DIP; the page is {3:F1} DIP high). The checks that the page gives it more room, and takes that back when it closes, are skipped.' -f
            $Label, $split.Usual, $split.Cap, $split.Host)
        return $false
    }
    Write-Host ('MEASURED: the {0} result has {1:F1} DIP for the controls, which is {2:F1} more than the usual {3:F1}; the page is {4:F1} DIP high.' -f
        $Label, $split.Cap, ($split.Cap - $split.Usual), $split.Usual, $split.Host)
    return $true
}

# The list keeps one whole stacked row wherever the open result leaves the room for it, and half a row at the least, by the
# rule on ImagesVerticalBudget: the whole result wins over the second half of the row. The cap is an upper bound for the
# controls, so what is left of the page is the least that the list has. A result that is shown whole tells how much room it
# leaves, and its padding may be cut by 6 DIP, so only a result that clears that is held to a whole row. A result that is
# cut off is held to half a row only.
function Assert-ImagesListKeepsItsRow([string] $Label, [double] $ResultDip) {
    $split = Wait-ForUi {
        $reading = Get-ImagesSplit
        if ($reading -and $reading.ResultOpen) { $reading }
    } "the Images page to report its split while the $Label result is open"
    $listDip = $split.Host - $split.Cap
    $detail = 'the list has {0:F1} DIP of a {1:F1} DIP page; a whole row with its gap is {2:F1}, half of it {3:F1}.' -f
        $listDip, $split.Host, $split.Room, $split.Floor
    if ($listDip -lt $split.Floor - 0.6) {
        [Console]::Error.WriteLine("ImagesListEmptied; Label=$Label; $detail")
        throw "The $Label result left the list less than half a row: $detail"
    }
    $leavesARow = -not [double]::IsNaN($ResultDip) -and $ResultDip + 6 -le $split.Host - $split.Room
    if ($leavesARow -and $listDip -lt $split.Room - 0.6) {
        [Console]::Error.WriteLine("ImagesListLostItsRow; Label=$Label; ResultDip=$ResultDip; $detail")
        throw "The $Label result is $([Math]::Round($ResultDip, 1)) DIP and leaves the room for a whole row, but $detail"
    }
    $kept = if ($listDip -ge $split.Room - 0.6) { 'a whole row' } else { 'at least half a row' }
    Write-Host ('MEASURED: with the {0} result open the list keeps {1}: it has {2:F1} DIP of a {3:F1} DIP page.' -f
        $Label, $kept, $listDip, $split.Host)
}

# A bar that closes is collapsed, and a collapsed element is not laid out, so it raises no SizeChanged and the page would
# keep the larger cap until the next resize. Once the result is closed the controls have the usual split again.
function Assert-ImagesSplitReturns([string] $Label) {
    $seen = @{ Last = $null }
    try {
        $null = Wait-ForUi {
            $reading = Get-ImagesSplit
            if ($reading) { $seen.Last = $reading }
            if ($reading -and -not $reading.ResultOpen -and [Math]::Abs($reading.Cap - $reading.Usual) -le 0.6) { $reading }
        } "the Images page to take the usual split back after the $Label result closed"
    }
    catch {
        $last = $seen.Last
        $text = if ($last) {
            'Cap={0}; Usual={1}; Host={2}; ResultOpen={3}' -f $last.Cap, $last.Usual, $last.Host, $last.ResultOpen
        } else { 'no reading' }
        [Console]::Error.WriteLine("ImagesSplitNotReturned; Label=$Label; Last=$text")
        throw
    }
    Write-Host "PASS: the Images page took the usual split back after the $Label result closed."
}

function Open-ImageTagDialog([string]$reference) {
    $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'the image inventory list'
    $row = Wait-ForUi {
        foreach ($item in Get-RealizedListItems $imageList) {
            if ((Get-RowTexts $item) -contains 'smoke') {
                Scroll-ElementIntoView $item 'the source image row'
                return $item
            }
        }
    } 'the source image row'
    $buttons = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
    $more = @($buttons | Where-Object {
        $_.Current.AutomationId.StartsWith('ImagesRowActions_', [StringComparison]::Ordinal)
    })[0]
    if (-not $more) { throw 'The source image row did not expose its More button.' }
    $more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $addName = Get-ResourceValue 'ImageAddTagAction.AutomationProperties.Name'
    $add = Wait-ForUi { By-Name $addName } 'Add local tag menu item'
    $add.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $box = Wait-ForUi { By-Id 'ImageTagTarget' } 'the local tag target box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($reference)
    $id = Wait-ForUi { By-Id 'ImageTagSourceId' } 'the full source image ID'
    if ($id.Current.Name -cne 'sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210') {
        throw 'The local tag dialog did not expose the full source image ID.'
    }
    return $box
}

function Get-ImageTagMutationCount {
    $title = Wait-ForUi {
        $candidate = By-Id 'PageTitle'
        if ($candidate -and $candidate.Current.ItemStatus.StartsWith(
                'NativeSmoke;Reads=', [StringComparison]::Ordinal)) { $candidate }
    } 'native image-tag mutation trace'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=\d+;Trace=(?<Trace>.*);Theme=')
    if (-not $match.Success) {
        throw 'The native smoke state did not expose the image-tag trace.'
    }
    return @($match.Groups['Trace'].Value.Split(',') |
        Where-Object { $_ -ceq 'owned:image-tag' }).Count
}

function Assert-ImageTagMutationDelta(
    [int] $Before, [int] $ExpectedDelta, [string] $Description) {
    $expected = $Before + $ExpectedDelta
    $null = Wait-ForUi {
        if ((Get-ImageTagMutationCount) -eq $expected) { By-Id 'PageTitle' }
    } "$Description mutation count"
    Start-Sleep -Milliseconds 1000
    $settled = Get-ImageTagMutationCount
    if ($settled -ne $expected) {
        throw "$Description dispatched an unexpected image-tag mutation count: $settled (expected $expected)."
    }
}

# A result of a tag is shown by the page's result banner, and a dialog that was declined leaves none.
function Assert-ImageTagNoResult([string] $Description) {
    $null = Wait-ForUi { -not (By-Id 'ImagesOutcome') } "$Description leaves no result"
}

# The second step of the dialog is the consent: the exact image, the exact name and the session, with Cancel in focus.
function Assert-ImageTagReviewStep([string] $Reference, [string] $Description) {
    $consentTitle = Get-ResourceValue 'ImageTagConfirmationTitle'
    $null = Wait-ForUi { Visible-Name $consentTitle } "$Description review step"
    $sourceId = 'sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210'
    $consentMessage = (Get-ResourceValue 'ImageTagConfirmationMessage') -f $sourceId, $Reference, 'PodWin'
    $null = Wait-ForUi { Visible-Name $consentMessage } "$Description exact source, destination, and session"
    Assert-ConsentFocusedId 'CloseButton' "$Description review step: Cancel has the focus"
}

function Assert-ImageTagJourney {
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image tag create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'image tag create consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image-tag owned session' 'Connected · PodWin session'
    Close-SessionFlyout
    Select-Navigation 'NavigateImages' 'Images for local tag journey'
    $null = Wait-ForUi { By-Id 'ImageInventory' } 'local tag image inventory'

    $alias = 'example.invalid/podwin/alias:fixture'
    $existing = 'example.invalid/podwin/existing:fixture'
    $collision = 'example.invalid/podwin/collision:fixture'
    $stale = 'example.invalid/podwin/stale:fixture'
    $uncertain = 'example.invalid/podwin/uncertain:fixture'
    $sourceShort = 'fedcba987654'
    $collisionHolderShort = 'bbbbbbbbbbbb'
    $consentTitle = Get-ResourceValue 'ImageTagConfirmationTitle'

    # Cancel in the review step adds nothing and leaves no result.
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $alias
    Assert-ImageTagNoResult 'cancel'
    Invoke-Button 'ImageTagReview'
    Assert-ImageTagReviewStep $alias 'cancel'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContentScrollViewer') } 'the canceled local tag dialog to close'
    Assert-ImageTagNoResult 'cancel after the dialog closed'
    Assert-ImageTagMutationDelta $before 0 'cancel'

    # Back from the review keeps what was typed, and Cancel there adds nothing either.
    $before = Get-ImageTagMutationCount
    $box = Open-ImageTagDialog $alias
    Invoke-Button 'ImageTagReview'
    Assert-ImageTagReviewStep $alias 'back'
    Invoke-Button 'SecondaryButton'
    $box = Wait-ForUi { By-Id 'ImageTagTarget' } 'the local tag name box after Back'
    if ($box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $alias) {
        throw 'Back from the review did not keep the name that was typed.'
    }
    if (Visible-Name $consentTitle) { throw 'Back from the review left the consent on screen.' }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContentScrollViewer') } 'the local tag dialog to close after Back'
    Assert-ImageTagMutationDelta $before 0 'back'

    # A name that another image has is refused beside the field with that image's short ID. The dialog stays on its first step.
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $collision
    Assert-ImageTagNoResult 'collision'
    Invoke-Button 'ImageTagReview'
    $heldText = (Get-ResourceValue 'ImageTagHeldByAnotherUnnamed') -f $collision, $collisionHolderShort
    $heldReason = Wait-ForUi {
        $candidate = By-Id 'ImageTagTargetError'
        if ($candidate -and $candidate.Current.Name -ceq $heldText) { $candidate }
    } 'the collision reason beside the field, with the short ID of the other image'
    if (Visible-Name $consentTitle) { throw 'A colliding local tag opened confirmation.' }
    Assert-ImageTagMutationDelta $before 0 'collision'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContentScrollViewer') } 'the local tag dialog to close after the collision'

    # The image has the name already: the review is the consent, and the result says that nothing changed.
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $existing
    Invoke-Button 'ImageTagReview'
    Assert-ImageTagReviewStep $existing 'already-tagged'
    Invoke-Button 'ImageTagConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageTagTitleAlreadyTagged') (
        (Get-OutcomeText 'ImageTagResultAlreadyTagged') -f $existing) 'already-tagged'
    Assert-ImageTagMutationDelta $before 0 'already-tagged'

    # A tag that goes out: one list read follows it, and the result says both.
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $alias
    Invoke-Button 'ImageTagReview'
    Assert-ImageTagReviewStep $alias 'alias success'
    Invoke-Button 'ImageTagConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageTagTitleAdded') (
        ((Get-OutcomeText 'ImageTagResultAdded') -f $alias, $sourceShort) + ' ' + (Get-OutcomeText 'OutcomeRefreshed')) 'alias success'
    Assert-ImageTagMutationDelta $before 1 'alias success'

    # The list changed after the review: nothing is sent.
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $stale
    Invoke-Button 'ImageTagReview'
    Assert-ImageTagReviewStep $stale 'stale-plan'
    Invoke-Button 'ImageTagConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Error' (Get-OutcomeText 'ImageTagTitleNotAdded') (
        Get-OutcomeText 'ImageTagPlanStale') 'stale-plan'
    Assert-ImageTagMutationDelta $before 0 'stale-plan'

    # The tag went out and the check of the result failed: unknown, never a repeat.
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $uncertain
    Invoke-Button 'ImageTagReview'
    Assert-ImageTagReviewStep $uncertain 'uncertain outcome'
    Invoke-Button 'ImageTagConfirm'
    Assert-OperationOutcome 'ImagesOutcome' 'Warning' (Get-OutcomeText 'OutcomeUnknownTitle') (
        ((Get-OutcomeText 'OutcomeUnknownMessage') -f $uncertain) + ' ' + (Get-OutcomeText 'OutcomeRefreshed')) 'uncertain outcome'
    Assert-ImageTagMutationDelta $before 1 'uncertain outcome'
    Write-Host 'PASS: local tag cancel, back, collision, already-present, alias, stale-plan, and uncertain-outcome journeys completed.'
}

function Assert-ImagePullSignpostNoOverlap(
    [System.Windows.Rect] $SignpostBounds,
    [System.Windows.Rect] $ReferenceBounds,
    [System.Windows.Rect] $ReviewBounds,
    [System.Windows.Rect] $CloseBounds) {
    foreach ($rect in @(
        @{ Name = 'signpost'; Bounds = $SignpostBounds },
        @{ Name = 'reference'; Bounds = $ReferenceBounds },
        @{ Name = 'review'; Bounds = $ReviewBounds },
        @{ Name = 'close'; Bounds = $CloseBounds })) {
        if ($rect.Bounds.IsEmpty -or $rect.Bounds.Width -le 0 -or $rect.Bounds.Height -le 0) {
            throw "Image pull signpost overlap check requires positive $($rect.Name) bounds."
        }
    }
    $referenceOverlap = $SignpostBounds.IntersectsWith($ReferenceBounds)
    $reviewOverlap = $SignpostBounds.IntersectsWith($ReviewBounds)
    $closeOverlap = $SignpostBounds.IntersectsWith($CloseBounds)
    if ($referenceOverlap -or $reviewOverlap -or $closeOverlap) {
        throw "Image pull signpost overlaps dialog content: reference=$referenceOverlap; review=$reviewOverlap; close=$closeOverlap."
    }
    [pscustomobject]@{
        Reference = $referenceOverlap
        Review = $reviewOverlap
        Close = $closeOverlap
    }
}

function Assert-ImagePullJourney {
    $viewport = $window.Current.BoundingRectangle
    $observeTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $discoveredTrace = "$observeTrace,gate:Discover,info"
    $externalConnectTrace = "$discoveredTrace,gate:Inventory,info,containers,images"
    $switchTrace = "$externalConnectTrace,gate:Inventory,info,owned:containers,owned:images"
    $connectTrace = "$switchTrace,gate:Inventory,info,owned:containers,owned:images"
    $pullTrace = "$connectTrace,owned:image-pull"
    $refreshTrace = "$pullTrace,gate:Inventory,info,owned:containers,owned:images"
    $reference = 'example.invalid/podwin/pulled:fixture'
    $idlePullName = Get-ExpectedUiText (Get-ResourceValue 'ImagesPullOpenIdleLabel')
    $pullingPullName = Get-ExpectedUiText (Get-ResourceValue 'ImagesPullOpenPullingLabel')
    $ownedSessionBaseName = Get-ResourceValue 'SessionStatusOwnedName'
    $ownedConnectedBaseName = (Get-ResourceValue 'SessionStatusConnected') -f `
        $ownedSessionBaseName
    $ownedSessionName = Get-ExpectedUiText $ownedSessionBaseName
    $ownedConnectedName = (
        Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f $ownedSessionName
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image pull create'
    $createTitle = (Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchCreateConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'create and connect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image-pull created and connected session' $ownedConnectedBaseName
    Assert-Calls 0 $observeTrace

    $script:phase = 'connect to the external session before switching'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName (Get-ExpectedUiText (Get-ResourceValue 'SessionStatusRunningDetached'))
    Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning') 'image-pull owner disconnected before discovery'
    Open-SessionFlyout
    Invoke-Button 'DiscoverButton'
    Open-SessionFlyout
    $picker = Wait-ForUi { $element = By-Id 'SessionPicker'; if ($element -and $element.Current.IsEnabled) { $element } } 'session picker after Discover'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'the external UI smoke session in the picker').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $externalConnectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'
    $null = Wait-ForUi { Visible-Name $externalConnectTitle } 'external connection consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $externalConnectTrace
    Assert-SessionStatusName ((Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f 'UI smoke')
    $externalRow = Wait-ForUi { Visible-Name 'smoke-web' } 'external session container row'
    $externalFooter = (Wait-ForUi { By-Id 'SnapshotText' } 'external session footer').Current.Name
    Assert-SessionFlyoutCapability `
        ((Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f 'UI smoke') `
        (Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityExternal')) `
        (Get-ExpectedUiText (Get-ResourceValue 'SessionFlyoutGuidanceOwned')) `
        'external connection with a held PodWin owner'

    $script:phase = 'disconnect the external session before connecting PodWin'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName (Get-ExpectedUiText (Get-ResourceValue 'SessionStatusRunningDetached'))
    Assert-Calls 2 $externalConnectTrace
    Open-SessionFlyout
    $null = Wait-ForUi {
        $picker = Find-VisibleSessionFlyoutElement 'SessionPicker'
        $picker -and $picker.GetCurrentPattern(
            [System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection().Count -eq 0
    } 'external picker selection cleared by Disconnect'
    Write-Host 'PASS: ImagePull Disconnect cleared the external picker selection.'

    $script:phase = 'connect the owned session after Disconnect'
    Invoke-Button 'ConnectButton'
    $ownedConnectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $ownedConnectTitle } 'owned connection consent after external disconnect'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'owned connection consent after external disconnect'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $switchTrace
    Assert-SessionStatusName $ownedConnectedName
    Write-Host 'PASS: ImagePull Disconnect -> Connect switched external to the owned PodWin session.'
    Assert-SessionFlyoutCapability `
        $ownedConnectedName `
        (Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityOwned')) `
        '' `
        'owned connection'
    Save-ShellStatusScreenshots 'shell-status-owned' (
        $ownedConnectedName)
    Assert-SessionFlyoutActions -Present 'ObserveOwnedSessionButton', 'DisconnectButton', 'TerminateOwnedSessionButton' `
        -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' 'connected owned flyout'
    Assert-SessionFlyoutBadge (
        $ownedConnectedBaseName) 'connected owned flyout'
    Close-SessionFlyout

    # Disconnect only clears the connection: the owned session is retained, so no runtime call or termination follows.
    $script:phase = 'disconnect the owned session'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning') 'disconnected owned flyout'
    Assert-SessionFlyoutActions -Present 'ObserveOwnedSessionButton', 'ConnectButton', 'TerminateOwnedSessionButton' `
        -Absent 'DisconnectButton', 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' 'disconnected owned flyout'
    Assert-Calls 2 $switchTrace
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name $ownedConnectTitle } 'reconnect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectTrace
    Assert-SessionStatusName $ownedConnectedName

    $script:phase = 'owned image pull'
    Set-DialogAppearance 'Light'
    (Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor').SetFocus()
    Select-Navigation 'NavigateImages' 'Images navigation for owned image pull'
    $null = Wait-ForUi {
        $open = By-Id 'ImagesPullOpenButton'
        if ($open -and $open.Current.Name -ceq $idlePullName) { $open }
    } "the Pull image button named '$idlePullName' while idle"
    $idlePull = Wait-InViewport { By-Id 'ImagesPullOpenButton' } 'the whole idle Pull image button' -PreserveFocus
    $wholePullHeight = $idlePull.Current.BoundingRectangle.Height
    # A failed pull is the longest result. Every other one is short enough for the smallest window.
    $pullFraming = New-OutcomeFraming @('ImagesPullOpenButton') $wholePullHeight -Short
    $failedPullFraming = New-OutcomeFraming @('ImagesPullOpenButton') $wholePullHeight
    $lightAccentFill = Measure-CommandPaletteAccentFill 'Light'
    if (By-Id 'ImagePullReference') {
        throw 'The Pull image dialog must stay closed until the Pull image button is invoked.'
    }
    $pullReference = Open-ImagePullDialog $reference
    $review = Wait-ForUi { By-Id 'ImagePullStart' } 'the image pull review button'
    $expectedReviewName = Get-ExpectedUiText (Get-ResourceValue 'ImagePullDialog.PrimaryButtonText')
    if ($review.Current.Name -ne $expectedReviewName) {
        throw "The image pull review button read '$($review.Current.Name)'."
    }
    $expectedPullHelp = Get-ExpectedUiText (
        Get-ResourceValue 'ImagePullReference.AutomationProperties.HelpText')
    if ($pullReference.Current.HelpText -ne $expectedPullHelp) {
        throw 'The image reference field did not announce the separate confirmation.'
    }
    $script:phase = 'image pull signpost'
    $signpost = Wait-ForUi { By-Id 'ImagePullSignpost' } 'the image pull signpost'
    $dialogParts = Wait-ForUi { Get-DialogParts } 'the Pull image dialog card'
    $dialogCardBounds = $dialogParts.Host.Current.BoundingRectangle
    $referenceBounds = $pullReference.Current.BoundingRectangle
    $signpostBounds = $signpost.Current.BoundingRectangle
    $reviewBounds = $review.Current.BoundingRectangle
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'the Pull image dialog Close button'
    $closeBounds = $closeButton.Current.BoundingRectangle
    Assert-VisibleBounds $signpost $dialogCardBounds 'the image pull signpost in the dialog card' -UseRoundingTolerance
    $overlaps = Assert-ImagePullSignpostNoOverlap `
        $signpostBounds $referenceBounds $reviewBounds $closeBounds
    if ($PseudoLocale) {
        $textPattern = $signpost.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern)
        $lineRects = @($textPattern.DocumentRange.GetBoundingRectangles())
        $uniqueTops = @($lineRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique)
        if ($uniqueTops.Count -lt 2) { throw "Pseudo-locale ImagePullSignpost wrapped to only $($uniqueTops.Count) line(s)." }
    }
    Write-Host "MEASURED: image pull signpost card=$dialogCardBounds; signpost=$signpostBounds; reference=$referenceBounds; review=$reviewBounds; close=$closeBounds; overlaps=$($overlaps.Reference),$($overlaps.Review),$($overlaps.Close)."
    Write-Host 'PASS: image pull signpost is fully inside the dialog card and does not overlap the reference box or dialog buttons.'
    Save-DetailsScreenshot 'image-pull-signpost'
    Assert-Calls 2 $connectTrace
    $null = Restore-PodWinForegroundForUiCheck 'open image pull consent'
    Invoke-Button 'ImagePullStart'
    $pullConsentTitle = Get-ExpectedUiText (Get-ResourceValue 'ImagePullConfirmationTitle')
    $pullConsentMessage = (Get-ExpectedUiText (Get-ResourceValue 'ImagePullConfirmationMessage')) -f `
        $reference, 'PodWin'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title'
    $null = Wait-ForUi { By-Name $pullConsentMessage } 'pull consent names the exact reference'
    Assert-ConsentFocusedId 'CloseButton' 'initial keyboard focus on the image-pull Close button'
    Assert-ConsentTone 'Image pull consent'
    Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Light' $lightAccentFill
    Invoke-Button 'CloseButton'
    Assert-Calls 2 $connectTrace
    $pullCompleted = Get-OutcomeText 'ImagePullOutcomeSucceededTitle'
    $refreshNeeded = Get-OutcomeText 'OutcomeRefreshNeeded'
    if (By-Name $pullCompleted) { throw 'Declined pull reported completion.' }

    # Cancel on the Pull image dialog closes it without opening consent or dispatching anything.
    $null = Open-ImagePullDialog $reference
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ImagePullReference') } 'the Pull image dialog closed after Cancel'
    if (Visible-Name $pullConsentTitle) { throw 'Cancel on the Pull image dialog opened the consent dialog.' }
    Assert-Calls 2 $connectTrace

    # Declining Check state is zero-dispatch and leaves an unrelated shell notice that the next confirmed pull must not clear.
    $declinedMessage = Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchConsentDeclined')
    Open-SessionContext
    Invoke-Button 'ObserveOwnedSessionButton'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'
    $observeTitle = (Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionObserveTitle')) -f 'PodWin', 70
    $null = Wait-ForUi { Visible-Name $observeTitle } 'check-state consent title (decline)'
    Invoke-Button 'CloseButton'
    Assert-Calls 2 $connectTrace
    Write-Host 'PASS: Check state consent declined with no session flyout and no runtime dispatch.'
    # Owned-session state is Informational, so the shell Notice InfoBar (Warning/Error only) does not show it; read the flyout instead.
    $null = Read-OwnedStatus $declinedMessage 'declined check state (before the confirmed pull)'
    Close-SessionFlyout

    $null = Open-ImagePullDialog $reference
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (confirm)'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Name $pullCompleted } 'pull completion status'
    # The confirmed pull must leave the unrelated owned-session state message intact; close the flyout so it cannot obscure later checks.
    $null = Read-OwnedStatus $declinedMessage 'after the confirmed pull'
    Close-SessionFlyout
    Assert-OperationOutcome 'ImagesOutcome' 'Success' $pullCompleted $refreshNeeded 'completed pull' -OffersRefresh -Framing $pullFraming
    $null = Wait-ForUi {
        $status = By-Id 'ImagesInventoryStatus'
        -not $status -or $status.Current.IsOffscreen
    } 'the duplicate stale inventory sentence hidden behind the completed pull outcome'
    $failedOperation = Get-ExpectedUiText 'failed operation'
    $null = Wait-ForUi {
        $snapshot = By-Id 'SnapshotText'
        $staleAfterPull = Get-ExpectedUiText (Get-ResourceValue 'ShellSnapshotStaleAfterPull')
        $staleAfterPullParts = $staleAfterPull -split '\{0:g\}', 2
        $snapshot -and
            $snapshot.Current.Name.Contains($staleAfterPullParts[0]) -and
            $snapshot.Current.Name.Contains($staleAfterPullParts[1]) -and
            -not $snapshot.Current.Name.Contains($failedOperation)
    } 'the shell snapshot marked stale after the completed pull without claiming failure'
    # Scope self-checks: text present elsewhere in the window must not satisfy either matcher.
    if (Test-ElementText (By-Id 'ImagesOutcome') $declinedMessage) { throw 'The outcome matcher accepted the shell notice message from outside ImagesOutcome.' }
    if (Test-ShellNotice (Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionStateNotice')) $pullCompleted) {
        throw 'The shell notice matcher accepted the pull status text from outside the notice.'
    }
    # Without a framing of its own (an unusual window below 200% text) the old check applies: the harness brings both into view.
    if ((Get-OutcomeFramingNow $pullFraming) -eq 'Legacy') {
        $null = Wait-InViewport { By-Id 'ImagesPullOpenButton' } 'the Pull image button in the completed framing'
        $null = Wait-InViewport { By-Id 'ImagesOutcome' } 'the pull completed result notice in the completed framing'
        $null = Wait-ForUi {
            $chain = Get-ViewportChain (By-Id 'ImagesOutcome')
            $inside = @('ImagesPullOpenButton', 'ImagesOutcome') |
                Where-Object { Test-VisibleBounds (By-Id $_) $chain.Rect }
            # UI Automation reports only the visible part of an element, so a clipped button looks shorter.
            $pull = By-Id 'ImagesPullOpenButton'
            @($inside).Count -eq 2 -and $pull -and
                $pull.Current.BoundingRectangle.Height -ge $wholePullHeight - 2
        } 'the Pull image button and result notice share one viewport'
    }
    Save-DetailsScreenshot 'image-pull-completed'
    Assert-Calls 2 $pullTrace
    if (By-Name 'example.invalid/podwin/pulled') { throw 'The pulled image appeared before inventory was refreshed.' }
    Select-Navigation 'NavigateContainers' 'Containers after owned image pull'
    $pullStaleWarning = Wait-ForUi { By-Id 'ContainersStaleSnapshotWarning' } 'stale Containers warning after image pull'
    if ([string]::IsNullOrWhiteSpace($pullStaleWarning.Current.Name)) {
        throw 'The Containers warning became stale with an empty accessible message after image pull.'
    }
    $containersStale = Get-ExpectedUiText (Get-ResourceValue 'ContainersStaleSnapshotAfterPull')
    $containersStalePrefix = $containersStale.Substring(0, $containersStale.IndexOf('{0}'))
    if ($pullStaleWarning.Current.Name.StartsWith(
            (Get-ExpectedUiText 'Session stopped'), [StringComparison]::Ordinal) -or
        -not $pullStaleWarning.Current.Name.StartsWith($containersStalePrefix,
            [StringComparison]::Ordinal)) {
        throw "Image pull used an untruthful stale Containers warning: '$($pullStaleWarning.Current.Name)'."
    }
    Save-DetailsScreenshot 'containers-stale-after-image-pull'
    Assert-Calls 2 $pullTrace
    Select-Navigation 'NavigateImages' 'Images after stale container warning check'
    $null = Wait-ForUi {
        $open = By-Id 'ImagesPullOpenButton'
        if ($open -and $open.Current.IsEnabled -and $open.Current.Name -ceq $idlePullName) { $open }
    } "the cached Pull image button restored its '$idlePullName' name"

    # The result refresh is explicit and uses the same one-read path as the Images toolbar.
    Invoke-Button 'ImagesOutcomeRefresh'
    Assert-Calls 2 $refreshTrace
    Assert-OperationOutcome 'ImagesOutcome' 'Success' $pullCompleted (Get-OutcomeText 'OutcomeRefreshed') 'pull after Refresh inventory' -Framing $pullFraming
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $row = Wait-ForUi {
        $element = By-Name 'example.invalid/podwin/pulled'
        if ($element -and (Test-VisibleBounds $element $imageList.Current.BoundingRectangle)) { $element }
    } 'pulled image row inside the image inventory'
    Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'pulled image row'
    Write-Host "PASS: image pull declined without dispatch, then confirmed, completed, and listed after refresh; $refreshTrace"

    $script:phase = 'owned image pull with a failed refresh'
    $null = Open-ImagePullDialog 'example.invalid/podwin/refresh-failed:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (failed refresh)'
    Invoke-Button 'PrimaryButton'
    Assert-OperationOutcome 'ImagesOutcome' 'Success' $pullCompleted $refreshNeeded 'pull before its failed refresh' -OffersRefresh -Framing $pullFraming
    Invoke-Button 'ImagesOutcomeRefresh'
    $failedRefreshTrace = "$refreshTrace,owned:image-pull,gate:Inventory,info,owned:containers,owned:images-fail"
    $refreshTrace = "$failedRefreshTrace,gate:Inventory,info,owned:containers,owned:images"
    Assert-FooterReportsFailedRefresh 'pull'
    Assert-FailedRefreshRecovery 'ImagesOutcome' 'ImagePullOutcomeSucceededTitle' '' 'pull' 'image-pull-refresh-failed' `
        $failedRefreshTrace $refreshTrace 2 2 -AtMinimumSize -Framing $pullFraming

    $completed = $pullCompleted
    $failTrace = "$refreshTrace,owned:image-pull-fail"
    $cancelTrace = "$failTrace,owned:image-pull-cancel"
    $finalTrace = "$cancelTrace,gate:Inventory,info,owned:containers,owned:images"
    $failedNotice = (Get-OutcomeText 'ImagePullFailed') + ' ' + $refreshNeeded
    $canceledStatus = (Get-OutcomeText 'ImagePullCanceled') + ' ' + $refreshNeeded

    $script:phase = 'owned image pull failure'
    $null = Open-ImagePullDialog 'example.invalid/podwin/failing:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (failure)'
    Invoke-Button 'PrimaryButton'
    $operationFailedTitle = Get-OutcomeText 'ImagePullOutcomeFailedTitle'
    Assert-OperationOutcome 'ImagesOutcome' 'Error' $operationFailedTitle $failedNotice 'failed pull' -OffersRefresh -Framing $failedPullFraming
    # This is the longest result of the page. Where it needs more than the usual split for the controls, the page gives it
    # that, and gives it back when the result closes (below). Where it needs no more, as at 100% text, the split has to be
    # the usual one and those two checks are skipped. The framing checked the result as the room allows. Where the harness
    # checks no framing, all of it has to show.
    $failedPullNeededRoom = Assert-ImagesSplitGivesTheResultRoom 'failed pull'
    if ((Get-OutcomeFramingNow $failedPullFraming) -eq 'Legacy' -and -not $PseudoLocale) {
        Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' 'failed pull' $failedNotice
    }
    $null = Wait-ForUi {
        $status = By-Id 'ImagesInventoryStatus'
        -not $status -or $status.Current.IsOffscreen
    } 'the duplicate stale inventory sentence hidden behind the failed pull outcome'
    Save-DetailsScreenshot 'image-pull-failed'
    Assert-Calls 2 $failTrace
    if (By-Name $completed) { throw 'A failed pull reported completion.' }

    $script:phase = 'owned image pull cancellation'
    Set-DialogAppearance 'Dark'
    Select-Navigation 'NavigateImages' 'Images navigation for Dark pull consent'
    # The failed pull result stayed open while Images was away. A page that comes back lays itself out before its result bar
    # has loaded, and the bar tells the page that it can be measured when it loads. Without that, the controls keep only the
    # usual split and the result is cut off. So the result is checked as it was before the trip: in view as the room allows,
    # with the split that gave it that room.
    $afterTheTrip = 'failed pull (after Settings)'
    $framingBack = Get-OutcomeFramingNow $failedPullFraming
    if ($framingBack -ne 'Legacy') {
        Assert-OutcomeFraming $framingBack 'ImagesOutcome' $operationFailedTitle $failedNotice $afterTheTrip $failedPullFraming $true
    }
    elseif (-not $PseudoLocale) {
        Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' $afterTheTrip $failedNotice
    }
    if ($failedPullNeededRoom -and -not (Assert-ImagesSplitGivesTheResultRoom $afterTheTrip)) {
        [Console]::Error.WriteLine("ImagesResultLostItsRoom; Label=$afterTheTrip")
        throw "The $afterTheTrip result lost the room that it had before the trip."
    }
    $darkAccentFill = Measure-CommandPaletteAccentFill 'Dark'
    $null = Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (decline before cancel)'
    Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Dark' $darkAccentFill
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi {
        -not (By-Id 'ImagesOutcome') -and -not (By-Name $failedNotice)
    } 'the declined new pull draft leaves no stale outcome'
    if ($failedPullNeededRoom) { Assert-ImagesSplitReturns 'failed pull' }
    Assert-Calls 2 $failTrace
    $null = Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (cancel)'
    Invoke-Button 'PrimaryButton'
    $progressFormat = Get-ExpectedUiText (Get-ResourceValue 'ImagePullProgressKnownFormatted')
    $progressStage = Get-ExpectedUiText (Get-ResourceValue 'ImagePullStageDownloading')
    $progressPrefix = ($progressFormat.Substring(0, $progressFormat.IndexOf('{1}'))) -f $progressStage
    $null = Wait-ForUi { By-NamePrefix $progressPrefix } 'the in-flight pull progress'
    $null = Wait-InViewport { By-Id 'ImagePullProgress' } 'the in-flight image pull progress bar'
    $null = Wait-ForUi {
        -not (By-Name $failedNotice) -and -not (Visible-Name $operationFailedTitle)
    } 'the previous pull failure notice cleared on the confirmed retry'
    Save-DetailsScreenshot 'image-pull-in-progress'
    $null = Wait-ForUi {
        $open = By-Id 'ImagesPullOpenButton'
        $open -and -not $open.Current.IsEnabled -and $open.Current.Name -ceq $pullingPullName
    } "Pull image disabled and named '$pullingPullName' while a pull is in flight"
    Invoke-Button 'ImagePullCancel'
    # The fake settles as soon as its token is cancelled and the activity strip then collapses Cancel, so the
    # one-request waiting state is pinned by unit tests rather than polled here.
    $null = Wait-ForUi { By-Name $canceledStatus } 'the shipped cancellation status'
    Assert-OperationOutcome 'ImagesOutcome' 'Warning' (Get-OutcomeText 'ImagePullOutcomeCanceledTitle') `
        $canceledStatus 'canceled pull' -OffersRefresh -Framing $pullFraming
    $null = Wait-ForUi {
        $status = By-Id 'ImagesInventoryStatus'
        -not $status -or $status.Current.IsOffscreen
    } 'the duplicate stale inventory sentence hidden behind the canceled pull outcome'
    if ((Visible-Name $operationFailedTitle) -or (By-Name $failedNotice)) {
        throw 'The previous pull failure notice reappeared after the cancellation settled.'
    }
    Save-DetailsScreenshot 'image-pull-canceled'
    Assert-Calls 2 $cancelTrace
    if (By-Name $completed) { throw 'A canceled pull reported completion.' }

    Invoke-Button 'ImagesRefreshButton'
    Assert-Calls 2 $finalTrace
    $null = Assert-InventoryViewport 'ImageInventory'
    if ((By-Name 'example.invalid/podwin/failing') -or (By-Name 'example.invalid/podwin/cancelable')) {
        throw 'A failed or canceled pull appeared in the image inventory.'
    }
    Write-Host "PASS: failed pull showed the honest error and stayed unlisted; canceled pull showed the cancellation status and stayed unlisted; $finalTrace"

    $script:phase = 'themed canceled image pull result'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateImages' "Images navigation ($($theme.ToLowerInvariant()))"
        $null = Wait-ForUi { By-Id 'ImagesPullOpenButton' } "the Pull image button ($($theme.ToLowerInvariant()))"
        $null = Wait-InViewport { By-Id 'ImagesOutcome' } "the canceled result notice ($theme)"
        Save-DetailsScreenshot "image-pull-canceled-$($theme.ToLowerInvariant())"
    }
}
