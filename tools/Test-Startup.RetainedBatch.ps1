# The second part of the -RetainedStorage scenario: removing several retained sandboxes after one review. Its first part ends
# with the partial removal of B. From then on the fake lists three more sandboxes, so the list reads C, F, G, B, H, D, E.
# WSLc still lists C. F, G, B and H pass every check when they are selected. G then changes after its review, so that its
# removal is refused alone (NativeSmokeSandboxServices never acquires it). B stays partly removed. F and H are removed.
#   F 2.00 MB, G 1.00 MB, B 516 KB and H 3.00 MB: 6.50 MB (6,819,840 bytes) in the one review.
#   F and H and the partial B were removed: 5.50 MB verified in total.

function Stop-RetainedBatch([string] $Name, [string] $Detail) {
    [Console]::Error.WriteLine("$Name $Detail")
    throw $Detail
}

# The compact IDs of the fake sandboxes. The first journey of the scenario uses A as well, which is removed by then.
function Get-RetainedBatchIds {
    [ordered]@{
        C = '9a2b3c4d111142228333944455556666'
        F = 'd5e6f7a8444445558666c77788889999'
        G = 'e6f7a8b9555546669777d888999900aa'
        B = '7c9e6679742540de944be07fc1f90ae7'
        H = 'f7a8b9c066664777a888e99900aabbbb'
        D = 'b3d4e5f6222243339444a55566667777'
        E = 'c4d5e6f733334444a555b66677778888'
    }
}

# What the page says, as the texts of the resources with the facts that the fake holds: the sizes, the IDs and the counts.
function Get-RetainedBatchExpected {
    $ids = Get-RetainedBatchIds
    $text = { param([string] $Key) Get-ExpectedUiText (Get-ResourceValue $Key) }
    $short = { param([string] $Letter) ([string] $ids[$Letter]).Substring(0, 8) }
    $guid = { param([string] $Letter) [Guid]::ParseExact([string] $ids[$Letter], 'N').ToString('D') }
    $sized = { param([string] $Size, [long] $Bytes) (& $text 'RetainedSandboxValueSize') -f $Size, $Bytes }
    $withStorage = 'owner-v2.json, storage\storage.vhdx'
    $batch = @(
        [pscustomobject]@{ Letter = 'F'; Files = $withStorage; Size = '2.00 MB'; Bytes = [long] 2097152 },
        [pscustomobject]@{ Letter = 'G'; Files = $withStorage; Size = '1.00 MB'; Bytes = [long] 1048576 },
        [pscustomobject]@{ Letter = 'B'; Files = 'owner-v2.json, storage\swap.vhdx'; Size = '516 KB'; Bytes = [long] 528384 },
        [pscustomobject]@{ Letter = 'H'; Files = $withStorage; Size = '3.00 MB'; Bytes = [long] 3145728 }
    )

    # The last-used time depends on the time zone and the culture of the PC, so a field is checked up to it and after it.
    $detail = & $text 'RetainedSandboxBatchItemDetail'
    $marker = '<last used>'
    $fields = @(foreach ($item in $batch) {
        $line = $detail -f (& $sized $item.Size $item.Bytes), $marker
        $cut = $line.IndexOf($marker, [StringComparison]::Ordinal)
        [pscustomobject]@{
            Label = (& $text 'RetainedSandboxBatchFieldSandbox') -f (& $short $item.Letter)
            Lines = @((& $guid $item.Letter), (Get-RetainedStorageFolderText $ids[$item.Letter]), $item.Files)
            DetailPrefix = $line.Substring(0, $cut)
            DetailSuffix = $line.Substring($cut + $marker.Length)
        }
    })
    $totalBytes = [long] (($batch | Measure-Object -Property Bytes -Sum).Sum)

    [pscustomobject]@{
        Order = 'C,F,G,B,H,D,E'
        OrderAfter = 'C,G,B,D,E'
        Present = @('C', 'F', 'G', 'B', 'H', 'D', 'E')
        PresentAfter = @('C', 'G', 'B', 'D', 'E')
        Selectable = @('C', 'F', 'G', 'B', 'H')
        SelectableAfter = @('C', 'G', 'B')
        Batch = @('F', 'G', 'B', 'H')
        RefusedNote = (& $text 'RetainedSandboxRefusedRegistered') -f (& $short 'C')
        SelectedOne = & $text 'RetainedSandboxSelectedOne'
        SelectedAll = ((& $text 'RetainedSandboxSelectedMany') -f 4) + ' ' + ((& $text 'RetainedSandboxLeftOutMany') -f 3)
        Canceled = & $text 'RetainedSandboxResultCanceled'
        Title = (& $text 'RetainedSandboxBatchTitleMany') -f 4
        Fields = $fields
        Total = [pscustomobject]@{
            Label = & $text 'RetainedSandboxBatchFieldTotal'
            Value = & $sized '6.50 MB' $totalBytes
        }
        Primary = & $text 'RetainedSandboxRemovePrimary'
        Close = & $text 'AgentSandboxConsentCancel'
        Tag = & $text 'RetainedSandboxRemoveTag'
        RemoveSelectedHelp = & $text 'AgentSandboxesRetainedRemoveSelected.AutomationProperties.HelpText'
        SelectAllName = & $text 'AgentSandboxesRetainedSelectAll.AutomationProperties.Name'
        ClearName = & $text 'AgentSandboxesRetainedClearSelection.AutomationProperties.Name'
        RemoveSelectedName = & $text 'AgentSandboxesRetainedRemoveSelected.AutomationProperties.Name'
        CancelName = & $text 'AgentSandboxesRetainedBatchCancel.AutomationProperties.Name'
        ResultsHeading = & $text 'AgentSandboxesRetainedResultsHeading.Text'
        Results = [ordered]@{
            F = (& $text 'RetainedSandboxResultRemoved') -f (& $short 'F'), '2.00 MB'
            G = (& $text 'RetainedSandboxRefusedChanged') -f (& $short 'G')
            B = (& $text 'RetainedSandboxResultIncomplete') -f (& $short 'B'), '512 KB', '4.00 KB', 0x80070091
            H = (& $text 'RetainedSandboxResultRemoved') -f (& $short 'H'), '3.00 MB'
        }
        Summary = (& $text 'RetainedSandboxBatchRemovedSome') -f 2, 4, '5.50 MB'
    }
}

# The trace that the fake records after the first part of the scenario. Every check asks WSLc once, however many sandboxes
# it covers. A sandbox that is removed adds its lock, one more question to WSLc and its deletion, in the order of the list.
# G adds nothing: its lock is refused before anything is recorded.
function Get-RetainedBatchTrace([string] $Prior, [int] $Checks, [bool] $Removed) {
    $ids = Get-RetainedBatchIds
    $trace = $Prior + (',gate:Discover,info' * $Checks)
    if ($Removed) {
        foreach ($letter in @('F', 'B', 'H')) {
            $trace += ",retained:acquire:$($ids[$letter]),gate:Discover,info,retained:delete:$($ids[$letter])"
        }
    }
    $trace
}

function Select-RetainedBatchPage([string] $Theme) {
    Set-DialogAppearance $Theme
    (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $list = By-Id 'AgentSandboxesRetainedList'
        if ($title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;") -and $list) { $list }
    } "$Theme retained sandbox list"
    $null = Wait-InViewport { By-Id 'AgentSandboxesRetainedRefresh' } "$Theme retained Refresh"
}

# The letters of the cards, in the order that the list shows them. The retained list keeps every card realized.
function Get-RetainedBatchCardOrder {
    $ids = Get-RetainedBatchIds
    $list = Wait-ForUi { By-Id 'AgentSandboxesRetainedList' } 'the retained list'
    $prefix = 'RetainedSandboxStatus_'
    $letters = @(foreach ($element in @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition))) {
        $id = [string] $element.Current.AutomationId
        if ($id.StartsWith($prefix, [StringComparison]::Ordinal)) {
            $machineId = $id.Substring($prefix.Length)
            $letter = '?'
            foreach ($known in $ids.GetEnumerator()) {
                if ($known.Value -ceq $machineId) {
                    $letter = $known.Key
                    break
                }
            }
            $letter
        }
    })
    $letters -join ','
}

function Assert-RetainedBatchOrder([string] $Label, [string] $Expected) {
    $state = [pscustomobject]@{ Actual = '' }
    try {
        $null = Wait-ForUi {
            $state.Actual = Get-RetainedBatchCardOrder
            if ($state.Actual -ceq $Expected) { $true }
        } "$Label retained cards in the order $Expected"
    }
    catch {
        Stop-RetainedBatch 'RetainedBatchOrderFailed;' "$Label expected $Expected; ObservedOrder=$($state.Actual)."
    }
}

# The check boxes of the sandboxes that PodWin offers to remove, and never one for a sandbox that it does not. $Ticked
# are the ones that must be ticked.
function Get-RetainedBatchBoxProblem([string[]] $Present, [string[]] $Selectable, [string[]] $Ticked) {
    $ids = Get-RetainedBatchIds
    $selectName = Get-ExpectedUiText (Get-ResourceValue 'RetainedSandboxSelectName')
    foreach ($letter in @($ids.Keys)) {
        $box = By-Id "RetainedSandboxSelect_$($ids[$letter])"
        if (($Present -notcontains $letter) -or ($Selectable -notcontains $letter)) {
            if ($box) { return "offered a check box for $letter, which PodWin cannot remove." }
            continue
        }
        if (-not $box) { return "had no check box for $letter." }
        $fullId = [Guid]::ParseExact([string] $ids[$letter], 'N').ToString('D')
        $isTicked = $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq
            [System.Windows.Automation.ToggleState]::On
        if ([string] $box.Current.Name -cne ($selectName -f $fullId)) {
            return "named the check box of $letter '$($box.Current.Name)'."
        }
        if ($isTicked -ne ($Ticked -contains $letter)) { return "had the check box of $letter ticked=$isTicked." }
        if (-not $box.Current.IsEnabled) { return "had the check box of $letter off." }
    }
    return ''
}

function Assert-RetainedBatchBoxes([string] $Label, [string[]] $Present, [string[]] $Selectable, [string[]] $Ticked) {
    $state = [pscustomobject]@{ Problem = 'not checked' }
    try {
        $null = Wait-ForUi {
            $state.Problem = Get-RetainedBatchBoxProblem $Present $Selectable $Ticked
            if (-not $state.Problem) { $true }
        } "$Label check boxes"
    }
    catch {
        Stop-RetainedBatch 'RetainedBatchBoxesFailed;' "$Label $($state.Problem)"
    }
}

function Wait-RetainedBatchText([string] $Id, [string] $Expected, [string] $Description) {
    # Wait-InViewport runs the block below in a scope below its own, and it has variables named $state and $element, so the
    # block uses names that it does not have.
    $seen = [pscustomobject]@{ Actual = 'not found' }
    try {
        # The text has to be in view, not only in the UI Automation tree: UI Automation also returns text that is cut off, so
        # at 200 percent a journey could pass although nobody could read the result. The focus stays where it is.
        $null = Wait-InViewport {
            try {
                $found = By-Id $Id
                if ($found) {
                    $seen.Actual = [string] $found.Current.Name
                    if ($seen.Actual -ceq $Expected) { $found }
                }
            }
            catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
        } $Description -PreserveFocus
    }
    catch {
        Stop-RetainedBatch 'RetainedBatchTextFailed;' "$Description was '$($seen.Actual)' instead of '$Expected', or was not wholly in view."
    }
}

function Assert-RetainedBatchAbsent([string] $Id, [string] $Description) {
    $null = Wait-ForUi { if (-not (By-Id $Id)) { $true } } "$Description to be absent"
}

# The text of the notice, which is the message of its InfoBar and has no ID of its own. Unlike InfoBar-Message it also finds
# the text when it is scrolled out of view, so that Wait-InViewport can bring it into view.
function Find-RetainedBatchNoticeText([string] $Expected) {
    try {
        $bar = By-Id 'AgentSandboxesRetainedNotice'
        if (-not $bar) { return $null }
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        @($bar.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)) |
            Where-Object { $_.Current.Name -ceq $Expected } |
            Select-Object -First 1
    }
    catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
}

# The notice has to be in view as well, with the same reason as for the other texts.
function Wait-RetainedBatchNotice([string] $Expected, [string] $Description) {
    try {
        $null = Wait-InViewport { Find-RetainedBatchNoticeText $Expected } $Description -PreserveFocus
    }
    catch {
        Stop-RetainedBatch 'RetainedBatchTextFailed;' "$Description did not show '$Expected' wholly in view."
    }
}

# The keyboard way: the control gets the focus, and the key is pressed on it.
function Send-RetainedBatchKey([string] $Id, [uint16] $Key, [string] $Description) {
    $element = Wait-InViewport { By-Id $Id } $Description
    Show-Element $element
    Assert-FocusedId $Id $Description
    Send-Chord ([uint16[]] @()) $Key
}

# Select all is always on. Clear selection and Remove selected are on only while something is selected, and the Cancel of
# a removal is on only while one runs. The tag stays under Remove selected as under Remove retained data.
function Assert-RetainedBatchToolbar([string] $Label, [bool] $HasSelection) {
    $expected = Get-RetainedBatchExpected
    $wanted = [ordered]@{
        AgentSandboxesRetainedSelectAll = @($expected.SelectAllName, $true)
        AgentSandboxesRetainedClearSelection = @($expected.ClearName, $HasSelection)
        AgentSandboxesRetainedRemoveSelected = @($expected.RemoveSelectedName, $HasSelection)
        AgentSandboxesRetainedBatchCancel = @($expected.CancelName, $false)
    }
    $state = [pscustomobject]@{ Problem = 'not checked' }
    try {
        $null = Wait-ForUi {
            $state.Problem = ''
            foreach ($id in @($wanted.Keys)) {
                $button = By-Id $id
                if (-not $button) {
                    $state.Problem = "had no $id."
                    break
                }
                if ([string] $button.Current.Name -cne $wanted[$id][0] -or
                    [bool] $button.Current.IsEnabled -ne [bool] $wanted[$id][1]) {
                    $state.Problem = "$id was '$($button.Current.Name)', enabled=$($button.Current.IsEnabled)."
                    break
                }
            }
            if (-not $state.Problem) {
                $remove = By-Id 'AgentSandboxesRetainedRemoveSelected'
                $tag = By-Id 'AgentSandboxesRetainedRemoveSelectedTag'
                if ([string] $remove.Current.HelpText -cne $expected.RemoveSelectedHelp) {
                    $state.Problem = "described Remove selected as '$($remove.Current.HelpText)'."
                }
                elseif (-not $tag -or [string] $tag.Current.Name -cne $expected.Tag) {
                    $state.Problem = 'did not show the tag under Remove selected.'
                }
            }
            if (-not $state.Problem) { $true }
        } "$Label selection buttons"
    }
    catch {
        Stop-RetainedBatch 'RetainedBatchToolbarFailed;' "$Label $($state.Problem)"
    }
}

# The one review of all of them: every ID, folder, file, size and last use, the total, the tag as a line above the fields and
# in the description of the primary action, and Cancel as the default.
function Assert-RetainedBatchReview([string] $Theme, $Expected) {
    $script:phase = "retained batch review ($Theme)"
    $null = Wait-ForUi { Visible-Name $Expected.Title } "$Theme retained batch review title"
    Assert-ConsentTone 'Retained batch review' -Caution
    $geometryIds = @('ConsentConsequence', 'ConsentFieldValue0', 'ConsentExplanation')
    if ($Theme -eq 'Light') {
        $geometryIds = @('ConsentConsequence', 'ConsentExplanation') +
            @(0..$Expected.Fields.Count | ForEach-Object { "ConsentFieldValue$_" })
    }
    Assert-DialogGeometry 'Retained batch review' $Theme -Ids $geometryIds `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme

    $index = 0
    foreach ($field in $Expected.Fields) {
        $label = Wait-ForUi { By-Id "ConsentFieldLabel$index" } "$Theme batch review label $index"
        $value = Wait-ForUi { By-Id "ConsentFieldValue$index" } "$Theme batch review value $index"
        $start = (($field.Lines -join "`r`n") + "`r`n" + $field.DetailPrefix)
        $actual = [string] $value.Current.Name
        $lastUsed = $actual.Length - $start.Length - $field.DetailSuffix.Length
        if ([string] $label.Current.Name -cne $field.Label -or
            -not $actual.StartsWith($start, [StringComparison]::Ordinal) -or
            -not $actual.EndsWith($field.DetailSuffix, [StringComparison]::Ordinal) -or $lastUsed -lt 1) {
            Stop-RetainedBatch 'RetainedBatchReviewFieldFailed;' (
                "$Theme field $index was '$($label.Current.Name)': '$actual' instead of '$($field.Label)': '$start...'.")
        }
        $index++
    }
    $totalLabel = Wait-ForUi { By-Id "ConsentFieldLabel$index" } "$Theme batch review total label"
    $totalValue = Wait-ForUi { By-Id "ConsentFieldValue$index" } "$Theme batch review total"
    if ([string] $totalLabel.Current.Name -cne $Expected.Total.Label -or
        [string] $totalValue.Current.Name -cne $Expected.Total.Value) {
        Stop-RetainedBatch 'RetainedBatchReviewTotalFailed;' (
            "$Theme total was '$($totalLabel.Current.Name)': '$($totalValue.Current.Name)' instead of " +
            "'$($Expected.Total.Label)': '$($Expected.Total.Value)'.")
    }
    if (By-Id "ConsentFieldValue$($index + 1)") {
        Stop-RetainedBatch 'RetainedBatchReviewFieldFailed;' "$Theme review listed more fields than the sandboxes and the total."
    }

    $primary = Wait-ForUi { By-Id 'PrimaryButton' } "$Theme batch review PrimaryButton"
    $close = Wait-ForUi { By-Id 'CloseButton' } "$Theme batch review CloseButton"
    if ([string] $primary.Current.Name -cne $Expected.Primary -or [string] $close.Current.Name -cne $Expected.Close) {
        Stop-RetainedBatch 'RetainedBatchReviewButtonsFailed;' "$Theme review buttons were '$($primary.Current.Name)' and '$($close.Current.Name)'."
    }
    $consequence = By-Id 'ConsentConsequence'
    if (-not $consequence -or [string] $consequence.Current.Name -cne $Expected.Tag) {
        Stop-RetainedBatch 'RetainedBatchReviewTagFailed;' "$Theme review did not show the tag as a line above the fields."
    }
    if ([string] $primary.Current.HelpText -cne $Expected.Tag -or [string] $close.Current.HelpText) {
        Stop-RetainedBatch 'RetainedBatchReviewTagFailed;' (
            "$Theme review described its primary action as '$($primary.Current.HelpText)' and Cancel as '$($close.Current.HelpText)'.")
    }
}

function Get-RetainedBatchResultOrder {
    $ids = Get-RetainedBatchIds
    $results = Wait-ForUi { By-Id 'AgentSandboxesRetainedResults' } 'the results of the removal'
    $prefix = 'RetainedBatchResult_'
    $letters = @(foreach ($element in @($results.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition))) {
        $id = [string] $element.Current.AutomationId
        if ($id.StartsWith($prefix, [StringComparison]::Ordinal)) {
            $machineId = $id.Substring($prefix.Length)
            $letter = '?'
            foreach ($known in $ids.GetEnumerator()) {
                if ($known.Value -ceq $machineId) {
                    $letter = $known.Key
                    break
                }
            }
            $letter
        }
    })
    $letters -join ','
}

function Assert-RetainedBatchJourney([string] $PriorTrace) {
    $ids = Get-RetainedBatchIds
    $expected = Get-RetainedBatchExpected
    $checks = 0

    $script:phase = 'retained batch: the second set of sandboxes in Light'
    Select-RetainedBatchPage 'Light'
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Assert-RetainedBatchOrder 'Light' $expected.Order
    Assert-RetainedBatchBoxes 'Light before any selection' $expected.Present $expected.Selectable @()
    Assert-RetainedBatchToolbar 'Light before any selection' $false
    foreach ($absent in @('AgentSandboxesRetainedSelection', 'AgentSandboxesRetainedBatchStatus', 'AgentSandboxesRetainedResults')) {
        if (By-Id $absent) { Stop-RetainedBatch 'RetainedBatchIdleFailed;' "Light showed $absent before anything was selected." }
    }

    # A sandbox that WSLc still lists is refused with its reason, and the check box stays clear.
    $script:phase = 'retained batch: a check box that is refused'
    Send-RetainedBatchKey "RetainedSandboxSelect_$($ids.C)" 0x20 'check box C'
    Wait-RetainedBatchText "RetainedSandboxSelectionNote_$($ids.C)" $expected.RefusedNote 'the reason beside the check box of C'
    $checks++
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Assert-RetainedBatchBoxes 'Light after the refused check box' $expected.Present $expected.Selectable @()
    Assert-RetainedBatchAbsent 'AgentSandboxesRetainedSelection' 'the selection text after a refused check'
    Assert-FocusedId "RetainedSandboxSelect_$($ids.C)" 'C check box focus after its refused check'

    $script:phase = 'retained batch: one check box and Select all'
    Send-RetainedBatchKey "RetainedSandboxSelect_$($ids.F)" 0x20 'check box F'
    Wait-RetainedBatchText 'AgentSandboxesRetainedSelection' $expected.SelectedOne 'the text of one selected sandbox'
    $checks++
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Assert-RetainedBatchBoxes 'Light after F' $expected.Present $expected.Selectable @('F')
    Assert-RetainedBatchToolbar 'Light after F' $true
    Assert-FocusedId "RetainedSandboxSelect_$($ids.F)" 'F check box focus after its check'

    Send-RetainedBatchKey 'AgentSandboxesRetainedSelectAll' 0x0D 'Select all'
    Wait-RetainedBatchText 'AgentSandboxesRetainedSelection' $expected.SelectedAll 'Select all and the sandboxes that it left out'
    Wait-RetainedBatchText "RetainedSandboxSelectionNote_$($ids.C)" $expected.RefusedNote 'the reason beside C after Select all'
    $checks++
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Assert-RetainedBatchBoxes 'Light after Select all' $expected.Present $expected.Selectable $expected.Batch
    Assert-FocusedId 'AgentSandboxesRetainedSelectAll' 'Select all focus after its check'

    # One review for all of them. Cancel is the default, so Enter removes nothing and leaves them selected.
    $script:phase = 'retained batch: the one review, declined'
    Send-RetainedBatchKey 'AgentSandboxesRetainedRemoveSelected' 0x0D 'Remove selected'
    $checks++
    Assert-RetainedBatchReview 'Light' $expected
    Save-DetailsScreenshot 'retained-storage-batch-review-Light'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    Wait-RetainedBatchNotice $expected.Canceled 'the notice of the declined review'
    Assert-FocusedId 'AgentSandboxesRetainedRemoveSelected' 'Remove selected focus after the declined review'
    Assert-RetainedBatchBoxes 'Light after the declined review' $expected.Present $expected.Selectable $expected.Batch
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Write-Host 'PASS: retained batch refused C beside its check box, counted what Select all left out, and removed nothing when the one review was declined by default.'

    $script:phase = 'retained batch: the one review, confirmed'
    Select-RetainedBatchPage 'Dark'
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Assert-RetainedBatchOrder 'Dark' $expected.Order
    Send-RetainedBatchKey 'AgentSandboxesRetainedSelectAll' 0x0D 'Select all'
    Wait-RetainedBatchText 'AgentSandboxesRetainedSelection' $expected.SelectedAll 'Select all in Dark'
    $checks++
    Assert-Calls 0 (Get-RetainedBatchTrace $PriorTrace $checks $false)
    Assert-RetainedBatchBoxes 'Dark after Select all' $expected.Present $expected.Selectable $expected.Batch
    Send-RetainedBatchKey 'AgentSandboxesRetainedRemoveSelected' 0x0D 'Remove selected'
    $checks++
    Assert-RetainedBatchReview 'Dark' $expected
    Save-DetailsScreenshot 'retained-storage-batch-review-Dark'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'Dark batch review PrimaryButton to confirm'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    # One result for each sandbox, in the order of the list: F removed, G refused alone because it changed, B partly
    # removed again, and H removed after them.
    Wait-RetainedBatchNotice $expected.Summary 'the summary of the removal'
    foreach ($letter in $expected.Batch) {
        Wait-RetainedBatchText "RetainedBatchResult_$($ids[$letter])" $expected.Results[$letter] "the result for $letter"
    }
    $resultOrder = Get-RetainedBatchResultOrder
    if ($resultOrder -cne ($expected.Batch -join ',')) {
        Stop-RetainedBatch 'RetainedBatchResultOrderFailed;' "The results were listed as $resultOrder instead of $($expected.Batch -join ',')."
    }
    Wait-RetainedBatchText 'AgentSandboxesRetainedResultsHeading' $expected.ResultsHeading 'the heading of the results'
    $trace = Get-RetainedBatchTrace $PriorTrace $checks $true
    Assert-Calls 0 $trace

    $script:phase = 'retained batch: what is left'
    Assert-RetainedBatchOrder 'Dark after the removal' $expected.OrderAfter
    Assert-RetainedBatchBoxes 'Dark after the removal' $expected.PresentAfter $expected.SelectableAfter @()
    Assert-RetainedBatchToolbar 'Dark after the removal' $false
    foreach ($absent in @('AgentSandboxesRetainedSelection', 'AgentSandboxesRetainedBatchStatus')) {
        Assert-RetainedBatchAbsent $absent "$absent after the removal"
    }
    foreach ($statusEntry in @(@('G', 'Retained'), @('B', 'Partially removed'))) {
        $status = Wait-ForUi { By-Id "RetainedSandboxStatus_$($ids[$statusEntry[0]])" } "status of $($statusEntry[0])"
        $statusText = Read-ElementText $status
        if ($statusText -cne $statusEntry[1]) {
            Stop-RetainedBatch 'RetainedBatchStatusFailed;' "$($statusEntry[0]) was '$statusText' instead of '$($statusEntry[1])'."
        }
    }
    Assert-FocusedId 'AgentSandboxesRetainedRefresh' 'Refresh focus after the removal of several sandboxes'
    Save-DetailsScreenshot 'retained-storage-batch-results-Dark'
    Write-Host "PASS: retained batch removed F and H after one review, refused G alone because it changed, left B partly removed, gave one result for each sandbox, and ran only the exact fake dispatch: $trace"
}
