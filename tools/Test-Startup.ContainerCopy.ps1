# The container-copy scenario: a synthetic owned session with one container, a fake wslc that streams TARs, and the real
# copy code working on a folder that this script creates. The scenario folder holds targets\ (where a copy from the
# container saves), src\ (what a copy to the container reads) and, after a copy to the container, received\ (what the
# fake container got). The pickers of Windows can't be driven here, so the app reads the next folder and the next source
# from next-target.txt and next-source.txt in the scenario folder. Test-Startup.ps1 holds the folder in
# $script:ContainerCopyRoot.

function New-ContainerCopyFixture {
    $root = Join-Path ([IO.Path]::GetTempPath()) ('PodWinCopy-' + [guid]::NewGuid().ToString('N').Substring(0, 12))
    $null = New-Item -ItemType Directory -Path $root
    # The copy code names the real place of a source, so the folder is spelled the way Windows spells it (no 8.3 names).
    $root = (New-Object -ComObject Scripting.FileSystemObject).GetFolder($root).Path
    foreach ($name in 'out', 'full', 'locked', 'vanish', 'nomarks') {
        $null = New-Item -ItemType Directory -Path (Join-Path $root "targets\$name")
    }
    $null = New-Item -ItemType Directory -Path (Join-Path $root 'src\tree\sub')
    [IO.File]::WriteAllText((Join-Path $root 'src\notes.txt'), 'twelve bytes')
    # A file that only the cloud has: Windows marks it offline, and reading it would download it.
    [IO.File]::WriteAllText((Join-Path $root 'src\online.txt'), 'twelve bytes')
    [IO.File]::SetAttributes((Join-Path $root 'src\online.txt'), [IO.FileAttributes]::Offline)
    [IO.File]::WriteAllText((Join-Path $root 'src\tree\a.txt'), 'aaa')
    [IO.File]::WriteAllText((Join-Path $root 'src\tree\sub\b.txt'), 'bb')
    [IO.File]::WriteAllBytes((Join-Path $root 'src\big.bin'), (New-Object byte[] (4MB)))
    # A junction needs no privilege, and PodWin must refuse it like any other link.
    $null = New-Item -ItemType Junction -Path (Join-Path $root 'src\jlink') -Target (Join-Path $root 'src\tree')
    $root
}

# Removes only the folder that this run made. The junction goes first and alone, so that nothing is followed through it.
function Remove-ContainerCopyFixture([string] $Root) {
    if (-not $script:ContainerCopyRoot -or $Root -cne $script:ContainerCopyRoot -or
        (Split-Path -Leaf $Root) -notmatch '^PodWinCopy-[0-9a-f]{12}$') {
        throw "Refusing to remove a folder that this run did not make: $Root"
    }
    $junction = Join-Path $Root 'src\jlink'
    if (Test-Path -LiteralPath $junction) { [IO.Directory]::Delete($junction) }
    Remove-Item -LiteralPath $Root -Recurse -Force
}

function Set-ContainerCopyChoice([string] $FileName, [string] $Value) {
    [IO.File]::WriteAllText((Join-Path $script:ContainerCopyRoot $FileName), $Value, [Text.UTF8Encoding]::new($false))
}

# The text of a resource as the app shows it, with the values of its placeholders. Get-ResourceValue reads the language of the run,
# and Get-ExpectedUiText makes the pseudo-locale out of the English text.
function Get-ContainerCopyText([string] $Key, [object[]] $Values = @()) {
    $text = Get-ExpectedUiText (Get-ResourceValue $Key)
    if ($Values.Count -gt 0) { return ($text -f $Values) }
    $text
}

# A size as the app writes it: whole bytes, or a limit of a whole number of megabytes or gigabytes.
function Get-ContainerCopySize([long] $Bytes) {
    if ($Bytes -ge 1GB -and $Bytes % 1GB -eq 0) { return Get-ContainerCopyText 'RetainedSandboxSizeGigabytes' @($Bytes / 1GB) }
    if ($Bytes -ge 1MB -and $Bytes % 1MB -eq 0) { return Get-ContainerCopyText 'RetainedSandboxSizeMegabytes' @($Bytes / 1MB) }
    Get-ContainerCopyText 'RetainedSandboxSizeBytes' @($Bytes)
}

# What the detail of the progress looks like when the total is known, in the language of the run, ending with the total in
# megabytes. The decimals of the total follow the culture of the app, so a comma is accepted as well as a point. A copy into the
# container has two parts that say it differently: PodWin first packs the files ("Getting the files ready: {0} of {1}"), and then WSLc
# takes the packed file ("{0} of {1}").
function Get-ContainerCopyProgressPattern([string] $Key, [int] $TotalMegabytes) {
    $parts = (Get-ContainerCopyText $Key) -split '\{[01]\}'
    $total = [regex]::Escape((Get-ContainerCopyText 'RetainedSandboxSizeMegabytes')) -replace '\\\{0\}', ('{0}[.,]00' -f $TotalMegabytes)
    '^' + [regex]::Escape($parts[0]) + '.+?' + [regex]::Escape($parts[1]) + $total + [regex]::Escape($parts[2]) + '$'
}

# The second part: what WSLc has taken. The text of the first part ends the same way, and its words before the first size would
# be taken for that size, so the pattern says that the detail is not the first part. Without that, the step that waits for the
# second part would stop at the end of the first.
function Get-ContainerCopyProgressOfPattern([int] $TotalMegabytes) {
    '(?!' + (Get-ContainerCopyProgressPattern 'ContainerCopyProgressPreparing' $TotalMegabytes) + ')' +
        (Get-ContainerCopyProgressPattern 'ContainerCopyProgressOf' $TotalMegabytes)
}

function Get-ContainerCopyFolder([string] $Name) { Join-Path $script:ContainerCopyRoot "targets\$Name" }

# A path that needs several lines in the review: one long name without a break, then many short folders.
function Get-ContainerCopyLongPath {
    '/data/' + ('unbroken-folder-name-' * 7).TrimEnd('-') + '/' + ((1..8 | ForEach-Object { "nested-folder-$_" }) -join '/') + '/report.txt'
}

# Every file and folder below a folder with its size, so that a step can prove that nothing changed.
function Get-ContainerCopySnapshot([string] $Folder) {
    $prefix = $Folder.TrimEnd('\').Length
    (@(Get-ChildItem -LiteralPath $Folder -Force -Recurse | ForEach-Object {
        $_.FullName.Substring($prefix) + ':' + $(if ($_.PSIsContainer) { 'dir' } else { $_.Length })
    }) | Sort-Object) -join '|'
}

function Assert-ContainerCopyNoStaging([string] $Folder) {
    $left = @(Get-ChildItem -LiteralPath $Folder -Force | Where-Object { $_.Name -like '.podwin-copy-*' })
    if ($left.Count -ne 0) { throw "A temporary folder is left in ${Folder}: $($left.Name -join ', ')" }
}

function Assert-ContainerCopyFile([string] $Path, [string] $Content, [switch] $Marked) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "The copied file $Path is missing." }
    $actual = [IO.File]::ReadAllText($Path)
    if ($actual -cne $Content) { throw "The copied file $Path holds '$actual' instead of '$Content'." }
    if ($Marked) {
        $zone = @(Get-Content -LiteralPath $Path -Stream Zone.Identifier -ErrorAction Stop)
        if ($zone -notcontains 'ZoneId=3') { throw "The copied file $Path lacks the mark of the web." }
    }
}

# The row of the container is brought into view first. The result of the step before can push it below the visible part of the
# page, and Invoke-Button only looks for a button that is already on screen. A menu that a hosted PC light-dismisses is opened
# again, at most three times, like the menu of the Run journey.
function Open-ContainerCopyDialog([string] $Direction) {
    $item = $null
    for ($attempt = 1; $attempt -le 3 -and -not $item; $attempt++) {
        $actions = Wait-InViewport { Find-DescendantByIdPrefix $window 'ContainerActions_' -IncludeOffscreen } 'the container row actions button'
        try { $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            continue
        }
        $item = Wait-ForUiOptional { By-IdPrefix "ContainerCopy${Direction}Action_" } 5000
    }
    if (-not $item) { throw "The container menu did not offer Copy $Direction." }
    if (-not $item.Current.IsEnabled) { throw "The Copy $Direction menu item is disabled: $($item.Current.HelpText)" }
    Invoke-Button "ContainerCopy${Direction}Action_" -Prefix -Popup
    $null = Wait-ForUi { By-Id "ContainerCopy${Direction}Dialog" } "the Copy $Direction dialog"
}

# A button in the scrolling part of a copy dialog can be below its visible part, at large text or in a long language. It is
# brought into view and then invoked, as in the Run form, because Invoke-Button asks for the focus once and then only waits.
# The buttons in the footer (Review copy, Cancel, Copy) don't scroll and use Invoke-Button.
function Invoke-ContainerCopyDialogButton([string] $Id) { Invoke-ContainerRunButton $Id }

# The list of limits is in the scrolling part, too: it is brought into view, opened and chosen as the lists of the Run form are.
function Select-ContainerCopyLimit([string] $Key) {
    Select-ContainerRunListItem 'ContainerCopyFromLimit' (Get-ContainerCopyText $Key)
}

# The dialog of a copy from the container, filled the way a person fills it. $Limit is the key of a limit to choose.
function Open-ContainerCopyFromDialog([string] $Path, [string] $Target, [string] $Limit = '') {
    Open-ContainerCopyDialog 'From'
    Set-UiValue 'ContainerCopyFromPath' $Path 'the path in the container'
    Set-ContainerCopyChoice 'next-target.txt' $Target
    Invoke-ContainerCopyDialogButton 'ContainerCopyFromBrowse'
    $expected = Get-ContainerCopyFolder $Target
    $null = Wait-ForUi {
        $element = By-Id 'ContainerCopyFromFolder'
        $element -and (Read-ElementText $element) -ceq $expected
    } "the chosen folder $expected"
    if ($Limit) { Select-ContainerCopyLimit $Limit }
}

# The line above the fields of a review that has one, and the description of Copy that says the same: ConsentConsequence decides
# what each shows. A review without a line shows none and describes nothing, and Cancel never carries it.
function Assert-ContainerCopyConsequence([string] $Direction, [string] $Consequence) {
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } "the Copy $Direction review primary button"
    $cancel = Wait-ForUi { By-Id 'CloseButton' } "the Copy $Direction review Cancel button"
    if (-not $Consequence) {
        if (By-Id 'ConsentConsequence') { throw "The Copy $Direction review showed a line above its fields that it doesn't have." }
        if ([string] $primary.Current.HelpText) {
            throw "The Copy $Direction review described Copy as '$($primary.Current.HelpText)' although it has no line above its fields."
        }
        return
    }
    $null = Wait-ForUi {
        $line = By-Id 'ConsentConsequence'
        if ($line -and $line.Current.Name -ceq $Consequence) { $line }
    } "the line above the fields of the Copy $Direction review ('$Consequence')"
    $described = Wait-ForUiOptional {
        $button = By-Id 'PrimaryButton'
        if ($button -and [string] $button.Current.HelpText -ceq $Consequence) { $button }
    } 5000
    if (-not $described) {
        $title = Get-ContainerCopyText "ContainerCopy${Direction}ReviewTitle"
        $shown = Get-UiDiagnosticValue { $primary.Current.HelpText }
        throw "The Copy $Direction review described Copy as '$shown' instead of '$Consequence'. UI Automation shows: $(Get-ConsentPrimaryFacts $title)"
    }
    if ([string] $cancel.Current.HelpText) {
        throw "The Copy $Direction review described Cancel as '$($cancel.Current.HelpText)'. The line belongs only to Copy."
    }
}

# What the review of a copy shows: one value for each field, the line above them when it has one, and the explanation. Cancel
# has to be the default. The fields are read through their ids. The explanation is the last part of the review and can be below
# its visible part, at large text or in a long language, so the review is scrolled to its end and the explanation is read on
# the screen, with its last line inside the view. The scroll is asked for again on each look: the review can still be laying
# out when the first request comes, and a scroll that finds nothing to scroll does nothing.
function Assert-ContainerCopyReview([string] $Direction, [string[]] $Values, [string] $Explanation, [string] $Consequence = '') {
    $null = Wait-ForUi { By-Id "ContainerCopy${Direction}ReviewDialog" } "the Copy $Direction review"
    for ($index = 0; $index -lt $Values.Count; $index++) {
        $expected = $Values[$index]
        $null = Wait-ForUi {
            $element = By-Id "ConsentFieldValue$index"
            $element -and (Read-ElementText $element) -ceq $expected
        } "review field $index '$expected'"
    }
    Assert-ContainerCopyConsequence $Direction $Consequence
    # The focus is judged before the scroll, because UI Automation focuses what it scrolls.
    Assert-FocusedId 'CloseButton' "Cancel is the default of the Copy $Direction review"
    $null = Wait-ForUi {
        $null = Scroll-ConsentContentToEnd "the Copy $Direction review"
        try {
            $text = By-Id 'ConsentExplanation'
            if ($text -and -not $text.Current.IsOffscreen -and $text.Current.Name -ceq $Explanation) {
                $chain = Get-ViewportChain $text { By-Id 'ConsentExplanation' } "the Copy $Direction review explanation"
                $bottom = $text.Current.BoundingRectangle.Bottom
                if ($bottom -gt $chain.Rect.Top -and $bottom -le $chain.Rect.Bottom + $dialogTolerance) { $text }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "the end of the Copy $Direction review explanation in view"
}

function Get-ContainerCopyFromReviewValues([string] $Path, [string] $Target, [long] $LimitBytes = 1GB) {
    @('smoke-files', ('c' * 64), 'PodWin', $Path, (Get-ContainerCopyFolder $Target), (Get-ContainerCopySize $LimitBytes))
}

# A copy into a container replaces files and can delete a folder, and WSLc can't ask first. The review has to say it in the
# words of ContainerCopyToReplaceNotice, which the unit tests keep inside the explanation and the help of the folder field.
function Assert-ContainerCopyReplaceNotice([string] $Notice) {
    $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } 'the explanation of the Copy to review'
    $shown = Read-ElementText $explanation
    if (-not $shown.Contains($Notice)) {
        throw "The Copy to review doesn't say what a copy replaces and deletes. It says: '$shown'."
    }
}

function Close-ContainerCopyReview([string] $Direction) {
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id "ContainerCopy${Direction}ReviewDialog") } "the Copy $Direction review to close"
}

# The text of a button has to be rendered whole. UI Automation shows a clipped line only through the rectangles of the
# text, so the text element in the button is measured when the button exposes one.
function Assert-ContainerCopyButtonTextFits($Button, [string] $Id) {
    $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
    for ($child = $walker.GetFirstChild($Button); $child; $child = $walker.GetNextSibling($child)) {
        $pattern = $null
        if ($child.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text -and
            $child.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $pattern)) {
            Assert-TextElementFits $child "the $Id button"
            return
        }
    }
    Write-Host "NOTE: the text of the $Id button is not exposed to UI Automation, so only its bounds were checked."
}

# The three buttons of the name clash share one row of the dialog. Whatever the language or the size of the text, each one
# has to lie inside the dialog, show its text whole, and leave the others their own place.
function Assert-ContainerCopyClashButtonsFit {
    $script:phase = 'copy from the container: the buttons of the name clash'
    # The dialog is measured once it has stopped moving, as Assert-DialogGeometry does.
    $script:lastRect = [System.Windows.Rect]::Empty
    $parts = Wait-ForUi {
        $found = Get-DialogParts
        if ($found) {
            $now = $found.Host.Current.BoundingRectangle
            $same = $now -eq $script:lastRect
            $script:lastRect = $now
            if ($same) { $found }
        }
    } 'the name clash dialog to open and settle'
    $client = $parts.Root.Current.BoundingRectangle
    # The id of each button is also the key of its text.
    $placed = foreach ($id in 'ContainerCopyClashKeepBoth', 'ContainerCopyClashReplace', 'ContainerCopyClashCancel') {
        $button = Wait-ForUi { By-Id $id } "the $id button"
        $expectedName = Get-ContainerCopyText $id
        if ($button.Current.Name -cne $expectedName) { throw "The $id button is named '$($button.Current.Name)' instead of '$expectedName'." }
        $bounds = $button.Current.BoundingRectangle
        $null = Assert-RectInside $bounds $client $dialogTolerance "the $id button inside the name clash dialog"
        Assert-ContainerCopyButtonTextFits $button $id
        [pscustomobject]@{ Id = $id; Bounds = $bounds }
    }
    $ordered = @($placed | Sort-Object { $_.Bounds.Left })
    for ($index = 1; $index -lt $ordered.Count; $index++) {
        $before = $ordered[$index - 1]
        $after = $ordered[$index]
        if ($before.Bounds.Right -gt $after.Bounds.Left + $dialogTolerance -and
            $before.Bounds.Bottom -gt $after.Bounds.Top + $dialogTolerance -and $before.Bounds.Top -lt $after.Bounds.Bottom - $dialogTolerance) {
            throw "The $($before.Id) button ($($before.Bounds)) overlaps the $($after.Id) button ($($after.Bounds))."
        }
    }
    Write-Host ('MEASURED: the name clash buttons {0}' -f (($ordered | ForEach-Object { "$($_.Id)=$($_.Bounds)" }) -join '; '))
}

# Nothing may be started or written for a copy that was declined.
function Assert-ContainerCopyDeclined([string] $Entry, [int] $Before, [string] $Label) {
    Assert-ImageLoadTraceDelta $Entry $Before 0 $Label
}

function Assert-ContainerCopyOutcome([string] $Severity, [string] $Title, [string] $Message, [string] $Label) {
    Assert-OperationOutcome 'ContainersOutcome' $Severity $Title $Message $Label
}

# A copy that runs holds the operation gate: its progress shows, and what could start another operation is off.
function Wait-ContainerCopyProgress([string] $DetailPattern, [string] $Label) {
    $null = Wait-ForUi { By-Id 'ContainerCopyProgress' } "the progress of the $Label"
    $null = Wait-ForUi {
        $detail = By-Id 'ContainerCopyProgressDetail'
        $detail -and (Read-ElementText $detail) -match $DetailPattern
    } "the progress of the $Label to report bytes"
    foreach ($element in @((By-Id 'RefreshButton'), (Find-DescendantByIdPrefix $window 'ContainerActions_' -IncludeOffscreen))) {
        if ($element -and $element.Current.IsEnabled) {
            throw "$($element.Current.AutomationId) stayed enabled during the $Label."
        }
    }
    $cancel = By-Id 'ContainerCopyCancel'
    if (-not ($cancel -and $cancel.Current.IsEnabled)) { throw "The $Label can't be canceled." }
}

function Assert-ContainerCopyFrom {
    $out = Get-ContainerCopyFolder 'out'
    $reportName = 'report.txt'
    $reportText = "hello from the container`n"
    $reviewExplanation = Get-ContainerCopyText 'ContainerCopyFromReviewExplanation'

    # A review that is declined starts nothing and says nothing. The explanation and Cancel are what the person sees first.
    $script:phase = 'copy from the container: declined review'
    $starts = Get-ImageLoadTraceCount 'copy:from'
    Open-ContainerCopyFromDialog '/data/report.txt' 'out'
    if (-not (By-Id 'ContainerCopyFromReview')) { throw 'The Copy dialog lacks its review button.' }
    Save-DetailsScreenshot 'container-copy-from-dialog'
    Invoke-Button 'ContainerCopyFromReview'
    Assert-ContainerCopyReview 'From' (Get-ContainerCopyFromReviewValues '/data/report.txt' 'out') $reviewExplanation
    Save-DetailsScreenshot 'container-copy-from-review'
    Close-ContainerCopyReview 'From'
    Assert-ContainerCopyDeclined 'copy:from' $starts 'declined copy from the container'
    if (By-Id 'ContainersOutcome') { throw 'A declined copy from the container must not show a result.' }
    Assert-ContainerCopyNoStaging $out
    Write-Host 'PASS: a declined review of a copy from the container started nothing, and Cancel was its default.'

    # A long path wraps inside the review and stays fully readable and inside the dialog.
    $script:phase = 'copy from the container: long path in the review'
    $longPath = Get-ContainerCopyLongPath
    Open-ContainerCopyFromDialog $longPath 'out'
    Invoke-Button 'ContainerCopyFromReview'
    Assert-ContainerCopyReview 'From' (Get-ContainerCopyFromReviewValues $longPath 'out') $reviewExplanation
    # The explanation is too tall for the view in a long language at large text, so only its end is checked, by the review step
    # above. The long value is measured whole.
    Assert-DialogGeometry 'Copy from review with a long path' 'Light' -Ids @('ConsentFieldValue3') `
        -Buttons @('PrimaryButton', 'CloseButton')
    Save-DetailsScreenshot 'container-copy-from-review-long-path'
    Close-ContainerCopyReview 'From'
    Assert-ContainerCopyDeclined 'copy:from' $starts 'declined copy of a long path'
    Write-Host 'PASS: a long path wrapped in the review, which stayed fully inside the dialog.'

    # A file: saved, marked as downloaded, and the staging folder is gone.
    $script:phase = 'copy from the container: file'
    Open-ContainerCopyFromDialog '/data/report.txt' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    Assert-ContainerCopyReview 'From' (Get-ContainerCopyFromReviewValues '/data/report.txt' 'out') $reviewExplanation
    Invoke-Button 'PrimaryButton'
    $done = Get-ContainerCopyText 'ContainerCopyFromDoneDetail' @($reportName, 'smoke-files', (Join-Path $out $reportName), 1, 0, (Get-ContainerCopySize 25))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyFromDoneTitle') `
        ($done + ' ' + (Get-ContainerCopyText 'ContainerCopyCleanupDone')) 'copy of a file from the container'
    Save-DetailsScreenshot 'container-copy-from-done'
    Assert-ContainerCopyFile (Join-Path $out $reportName) $reportText -Marked
    Assert-ContainerCopyNoStaging $out
    Assert-ImageLoadTraceDelta 'copy:from' $starts 1 'copy of a file from the container'
    Assert-ImageLoadTraceDelta 'copy:from-end' 0 1 'copy of a file from the container'
    Write-Host 'PASS: a file was saved with the mark of the web, the result named it, and no temporary folder is left.'

    # Open folder belongs to this result and asks Windows to open the folder only.
    $script:phase = 'copy from the container: open folder'
    $open = Wait-ForUi { By-Id 'ContainerCopyOpenFolder' } 'Open folder after a completed copy'
    $expectedName = Get-ContainerCopyText 'ContainerCopyOpenFolder.AutomationProperties.Name'
    if ($open.Current.Name -cne $expectedName) { throw "Open folder is named '$($open.Current.Name)' instead of '$expectedName'." }
    $opened = Get-ImageLoadTraceCount 'copy:open-folder'
    Invoke-Button 'ContainerCopyOpenFolder'
    Assert-ImageLoadTraceDelta 'copy:open-folder' $opened 1 'Open folder'

    # A folder with its files and folders.
    $script:phase = 'copy from the container: folder'
    Open-ContainerCopyFromDialog '/data/tree' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review of the folder copy'
    Invoke-Button 'PrimaryButton'
    $treeDone = Get-ContainerCopyText 'ContainerCopyFromDoneDetail' @('tree', 'smoke-files', (Join-Path $out 'tree'), 2, 2, (Get-ContainerCopySize 5))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyFromDoneTitle') `
        ($treeDone + ' ' + (Get-ContainerCopyText 'ContainerCopyCleanupDone')) 'copy of a folder from the container'
    Assert-ContainerCopyFile (Join-Path $out 'tree\a.txt') 'aaa' -Marked
    Assert-ContainerCopyFile (Join-Path $out 'tree\sub\b.txt') 'bb' -Marked
    Write-Host 'PASS: a folder with two files and two folders was saved whole.'

    # The name is taken: Esc cancels, Keep both is the default and adds a number, Replace replaces a plain file.
    $script:phase = 'copy from the container: name clash'
    $before = Get-ContainerCopySnapshot $out
    Open-ContainerCopyFromDialog '/data/report.txt' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review before the clash'
    Invoke-Button 'PrimaryButton'
    $clashMessage = Get-ContainerCopyText 'ContainerCopyClashMessage' @($reportName, $out)
    $clashExplanation = Get-ContainerCopyText 'ContainerCopyClashExplanation'
    # The question is read by its text and not asked whether it is on screen: the dialog scrolls its content, and what a long
    # language or large text pushes below the view is still there to be read.
    $null = Wait-ForUi { By-Name $clashMessage } 'the question about the name that is taken'
    $null = Wait-ForUi { By-Id 'ContainerCopyClashKeepBoth' } 'Keep both'
    $null = Wait-ForUi { By-Id 'ContainerCopyClashReplace' } 'Replace for a single file'
    $null = Wait-ForUi { By-Name $clashExplanation } 'the explanation of Keep both and Replace'
    Assert-ContainerCopyClashButtonsFit
    Save-DetailsScreenshot 'container-copy-clash'
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromCanceledTitle') `
        (Get-ContainerCopyText 'ContainerCopyFromCanceledDetail') 'copy canceled at the name clash'
    if ((Get-ContainerCopySnapshot $out) -cne $before) { throw 'Canceling the name clash changed the folder.' }
    Assert-ContainerCopyNoStaging $out

    Open-ContainerCopyFromDialog '/data/report.txt' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review before Keep both'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerCopyClashKeepBoth' } 'Keep both'
    Invoke-Button 'ContainerCopyClashKeepBoth'
    $second = Get-ContainerCopyText 'ContainerCopyFromDoneDetail' @($reportName, 'smoke-files', (Join-Path $out 'report (2).txt'), 1, 0, (Get-ContainerCopySize 25))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyFromDoneTitle') `
        ($second + ' ' + (Get-ContainerCopyText 'ContainerCopyKeptBoth') + ' ' + (Get-ContainerCopyText 'ContainerCopyCleanupDone')) `
        'copy that kept both'
    Assert-ContainerCopyFile (Join-Path $out 'report (2).txt') $reportText -Marked
    Assert-ContainerCopyFile (Join-Path $out $reportName) $reportText
    Write-Host 'PASS: Esc canceled the name clash without a change, and Keep both added a number.'

    [IO.File]::WriteAllText((Join-Path $out $reportName), 'old content')
    Open-ContainerCopyFromDialog '/data/report.txt' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review before Replace'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerCopyClashReplace' } 'Replace'
    Invoke-Button 'ContainerCopyClashReplace'
    $replaced = Get-ContainerCopyText 'ContainerCopyFromDoneDetail' @($reportName, 'smoke-files', (Join-Path $out $reportName), 1, 0, (Get-ContainerCopySize 25))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyFromDoneTitle') `
        ($replaced + ' ' + (Get-ContainerCopyText 'ContainerCopyReplaced') + ' ' + (Get-ContainerCopyText 'ContainerCopyCleanupDone')) `
        'copy that replaced a file'
    Assert-ContainerCopyFile (Join-Path $out $reportName) $reportText -Marked
    Write-Host 'PASS: Replace put the new file in the place of the old one.'

    # Cancel in the middle: the copy holds the gate, the progress shows, and nothing is left.
    $script:phase = 'copy from the container: cancel'
    $before = Get-ContainerCopySnapshot $out
    Open-ContainerCopyFromDialog '/data/slow.bin' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review of the slow copy'
    Invoke-Button 'PrimaryButton'
    $soFar = (Get-ContainerCopyText 'ContainerCopyProgressSoFar') -split '\{0\}' | Select-Object -First 1
    Wait-ContainerCopyProgress ('^' + [regex]::Escape($soFar)) 'slow copy from the container'
    Save-DetailsScreenshot 'container-copy-from-progress'
    Invoke-Button 'ContainerCopyCancel'
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromCanceledTitle') `
        (Get-ContainerCopyText 'ContainerCopyFromCanceledDetail') 'canceled copy from the container'
    $null = Wait-ForUi { -not (By-Id 'ContainerCopyProgress') } 'the progress to go after Cancel'
    if ((Get-ContainerCopySnapshot $out) -cne $before) { throw 'A canceled copy changed the folder.' }
    Assert-ContainerCopyNoStaging $out
    Assert-ImageLoadTraceDelta 'copy:from-canceled' 0 1 'canceled copy from the container'
    Write-Host 'PASS: Cancel ended the copy, the gate was held while it ran, and the folder is as it was.'

    # The container has nothing at the path.
    $script:phase = 'copy from the container: not found'
    Open-ContainerCopyFromDialog '/data/missing.txt' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review of the missing path'
    Invoke-Button 'PrimaryButton'
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromNotFoundTitle') `
        (Get-ContainerCopyText 'ContainerCopyFromNotFoundDetail' @('/data/missing.txt')) 'copy of a path that is not there'
    if ((Get-ContainerCopySnapshot $out) -cne $before) { throw 'A copy of a missing path changed the folder.' }

    # What the container sends is checked. A link is refused, and the folder is as it was.
    $script:phase = 'copy from the container: hostile archive'
    Open-ContainerCopyFromDialog '/data/hostile' 'out'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review of the hostile archive'
    Invoke-Button 'PrimaryButton'
    $refused = (Get-ContainerCopyText 'ContainerCopyReasonLink') + ' ' + (Get-ContainerCopyText 'ContainerCopyRefusedUnchanged') + ' ' +
        (Get-ContainerCopyText 'ContainerCopyCleanupDone')
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromRefusedTitle') $refused 'copy that the container made hostile'
    Save-DetailsScreenshot 'container-copy-from-refused'
    if ((Get-ContainerCopySnapshot $out) -cne $before) { throw 'A refused archive changed the folder.' }
    Assert-ContainerCopyNoStaging $out
    Write-Host 'PASS: a link in the archive was refused, with its reason, and the folder is as it was.'

    # A limit that the person chose: the review shows it, and a copy over it is refused at its header.
    $script:phase = 'copy from the container: size limit'
    Open-ContainerCopyFromDialog '/data/big.bin' 'out' 'ContainerCopyLimit100MB.Content'
    Invoke-Button 'ContainerCopyFromReview'
    Assert-ContainerCopyReview 'From' (Get-ContainerCopyFromReviewValues '/data/big.bin' 'out' 100MB) $reviewExplanation
    Invoke-Button 'PrimaryButton'
    $tooBig = (Get-ContainerCopyText 'ContainerCopyReasonTooManyBytes' @((Get-ContainerCopySize 100MB))) + ' ' + (Get-ContainerCopyText 'ContainerCopyRefusedUnchanged') + ' ' +
        (Get-ContainerCopyText 'ContainerCopyCleanupDone')
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromRefusedTitle') $tooBig 'copy over the chosen limit'
    if ((Get-ContainerCopySnapshot $out) -cne $before) { throw 'A copy over the limit changed the folder.' }
    Write-Host 'PASS: the chosen limit was in the review, and a copy over it was refused.'

    # A drive without room is refused before wslc starts.
    $script:phase = 'copy from the container: no space'
    $starts = Get-ImageLoadTraceCount 'copy:from'
    Open-ContainerCopyFromDialog '/data/report.txt' 'full'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review for the full drive'
    Invoke-Button 'PrimaryButton'
    $noSpace = (Get-ContainerCopyText 'ContainerCopyReasonNoSpace' @((Get-ContainerCopySize 1GB))) + ' ' + (Get-ContainerCopyText 'ContainerCopyRefusedUnchanged')
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromNotStartedTitle') $noSpace 'copy to a drive without room'
    Assert-ImageLoadTraceDelta 'copy:from' $starts 0 'copy to a drive without room'
    Assert-ContainerCopyNoStaging (Get-ContainerCopyFolder 'full')
    Write-Host 'PASS: a drive without room was refused before wslc started.'

    # The folder goes away between the review and the confirmation. What was reviewed is not what is there.
    $script:phase = 'copy from the container: folder gone after the review'
    $starts = Get-ImageLoadTraceCount 'copy:from'
    Open-ContainerCopyFromDialog '/data/report.txt' 'vanish'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review before the folder goes'
    Remove-Item -LiteralPath (Get-ContainerCopyFolder 'vanish') -Recurse -Force
    Invoke-Button 'PrimaryButton'
    $gone = (Get-ContainerCopyText 'ContainerCopyReasonTargetMissing') + ' ' + (Get-ContainerCopyText 'ContainerCopyRefusedUnchanged')
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromNotStartedTitle') $gone 'copy into a folder that went away'
    Assert-ImageLoadTraceDelta 'copy:from' $starts 0 'copy into a folder that went away'
    Write-Host 'PASS: a folder that went away after the review was refused before wslc started.'

    # The temporary folder can't be removed: the copy is saved, and the result says where the leftover is.
    $script:phase = 'copy from the container: leftover temporary folder'
    $locked = Get-ContainerCopyFolder 'locked'
    Open-ContainerCopyFromDialog '/data/report.txt' 'locked'
    Invoke-Button 'ContainerCopyFromReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyFromReviewDialog' } 'the review for the locked folder'
    Invoke-Button 'PrimaryButton'
    $leftover = Wait-ForUi {
        $found = @(Get-ChildItem -LiteralPath $locked -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -like '.podwin-copy-*' })
        if ($found.Count -eq 1) { $found[0] }
    } 'the temporary folder that could not be removed'
    $lockedDone = Get-ContainerCopyText 'ContainerCopyFromDoneDetail' @($reportName, 'smoke-files', (Join-Path $locked $reportName), 1, 0, (Get-ContainerCopySize 25))
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyFromDoneTitle') `
        ($lockedDone + ' ' + (Get-ContainerCopyText 'ContainerCopyCleanupFailed' @($leftover.FullName))) 'copy with a leftover temporary folder'
    Save-DetailsScreenshot 'container-copy-from-leftover'
    Assert-ContainerCopyFile (Join-Path $locked $reportName) $reportText -Marked
    Write-Host 'PASS: a temporary folder that could not be removed was named in the result.'

    # A drive that can't keep the mark of the web: the review says so before the person confirms, and the result counts the files.
    $script:phase = 'copy from the container: a drive without the mark of the web'
    $unmarked = Get-ContainerCopyFolder 'nomarks'
    Open-ContainerCopyFromDialog '/data/report.txt' 'nomarks'
    Invoke-Button 'ContainerCopyFromReview'
    $noMarksExplanation = $reviewExplanation + ' ' + (Get-ContainerCopyText 'ContainerCopyFromReviewNoMarks')
    Assert-ContainerCopyReview 'From' (Get-ContainerCopyFromReviewValues '/data/report.txt' 'nomarks') $noMarksExplanation
    Save-DetailsScreenshot 'container-copy-from-review-no-marks'
    Invoke-Button 'PrimaryButton'
    $unmarkedDone = Get-ContainerCopyText 'ContainerCopyFromDoneDetail' @($reportName, 'smoke-files', (Join-Path $unmarked $reportName), 1, 0, (Get-ContainerCopySize 25))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyFromDoneTitle') `
        ($unmarkedDone + ' ' + (Get-ContainerCopyText 'ContainerCopyMarksMissing' @(1)) + ' ' + (Get-ContainerCopyText 'ContainerCopyCleanupDone')) `
        'copy to a drive that can not keep the mark of the web'
    Assert-ContainerCopyFile (Join-Path $unmarked $reportName) $reportText
    if (@(Get-Item -LiteralPath (Join-Path $unmarked $reportName) -Stream * | Where-Object { $_.Stream -eq 'Zone.Identifier' }).Count -ne 0) {
        throw 'A drive that can not keep the mark of the web still got a mark.'
    }
    Write-Host 'PASS: a drive that can not keep the mark of the web was said in the review, and the result counted the file.'
}

function Open-ContainerCopyToDialog([string] $Source, [string] $Folder, [switch] $Directory) {
    Open-ContainerCopyDialog 'To'
    Set-ContainerCopyChoice 'next-source.txt' $Source
    Invoke-ContainerCopyDialogButton $(if ($Directory) { 'ContainerCopyToChooseFolder' } else { 'ContainerCopyToChooseFile' })
    $expected = Join-Path $script:ContainerCopyRoot "src\$Source"
    $null = Wait-ForUi {
        $element = By-Id 'ContainerCopyToSource'
        $element -and (Read-ElementText $element) -ceq $expected
    } "the chosen source $expected"
    if ($Folder) { Set-UiValue 'ContainerCopyToFolder' $Folder 'the folder in the container' }
}

# The message of the InfoBar of a copy dialog, found through the id of the bar and its text. It is not asked whether the message
# is on screen: the dialog scrolls, and Assert-ContainerCopyIssueShown says whether the dialog brought the message into view.
function Find-ContainerCopyIssue([string] $BarId, [string] $Message) {
    try {
        $bar = By-Id $BarId
        if (-not $bar) { return }
        $text = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
        @($bar.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text) |
            Where-Object { $_.Current.Name -ceq $Message }) | Select-Object -First 1
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# What the dialog says about its last reveal, which the NativeSmoke build publishes in the ItemStatus of the scrolling part of the
# dialog (ScrollReveal): how many reveals were asked for and began, what each look saw and asked for, and why the last one ended.
# A build that publishes nothing, or a dialog that is gone, gives nothing. It holds numbers and ids and never a text of the dialog.
function Get-ContainerCopyRevealReading([string] $ViewerId) {
    try {
        $viewer = By-Id $ViewerId
        if ($viewer) { [string] $viewer.Current.ItemStatus }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

# A problem that a dialog found is brought into view by the dialog itself (ScrollReveal), without a scroll from here. After a
# refused Review the focus is also on the control that fixes it. The look is repeated until the dialog has done it, because the
# reveal runs after the layout that opens the message. When it does not come, the failure says why the reveal of the dialog
# ended, so that a hosted run explains itself. Anything but the timeout of the wait goes on as it was, and a reading that can't
# be made never hides the failure.
function Assert-ContainerCopyIssueShown([string] $BarId, [string] $Message, [string] $Label, [string] $FocusId = '') {
    try {
        $null = Wait-ForUi {
            $text = Find-ContainerCopyIssue $BarId $Message
            if ($text) {
                try {
                    $chain = Get-ViewportChain $text { Find-ContainerCopyIssue $BarId $Message } "the $Label message"
                    $bounds = $chain.Element.Current.BoundingRectangle
                    if (-not $chain.Element.Current.IsOffscreen -and (Test-RectInside $bounds $chain.Rect)) { $text }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            }
        } "the $Label message in view, brought there by the dialog"
    }
    catch {
        if ($_.Exception.Message -cne 'Native UI assertion timed out.') { throw }
        $reading = try { Get-ContainerCopyRevealReading ($BarId -replace 'Issue$', 'Scroll') } catch { '' }
        if (-not $reading) { $reading = 'The dialog published no reading of its reveal.' }
        [Console]::Error.WriteLine("ContainerCopyRevealReading; Message=$Label; $reading")
        throw "The $Label message did not come into view. $reading"
    }
    if ($FocusId) { Assert-FocusedId $FocusId "the control that fixes the $Label problem has the focus" }
}

function Assert-ContainerCopyTo {
    $src = Join-Path $script:ContainerCopyRoot 'src'
    $received = Join-Path $script:ContainerCopyRoot 'received'
    $toExplanation = Get-ContainerCopyText 'ContainerCopyToReviewExplanation'
    $toConsequence = Get-ContainerCopyText 'ContainerCopyToReviewTag'

    # A source that PodWin refuses says why in the dialog, and the dialog can't go on without a source. The texts are looked
    # up once: a lookup reads a whole resource file, which a wait would repeat. A problem comes into view by itself, and a
    # refused Review puts the focus on the control that fixes it.
    $script:phase = 'copy to the container: refused sources'
    $missingReason = Get-ContainerCopyText 'ContainerCopyUploadReasonMissing'
    $linkReason = Get-ContainerCopyText 'ContainerCopyUploadReasonLink'
    $noSource = Get-ContainerCopyText 'ContainerCopyIssueNoSource'
    $starts = Get-ImageLoadTraceCount 'copy:to'
    Open-ContainerCopyToDialog 'gone.txt' ''
    Assert-ContainerCopyIssueShown 'ContainerCopyToIssue' $missingReason 'a source that is not there'
    Set-ContainerCopyChoice 'next-source.txt' 'jlink'
    Invoke-ContainerCopyDialogButton 'ContainerCopyToChooseFolder'
    Assert-ContainerCopyIssueShown 'ContainerCopyToIssue' $linkReason 'a junction as the source'
    Save-DetailsScreenshot 'container-copy-to-refused-source'
    Set-UiValue 'ContainerCopyToFolder' '/srv/inbox' 'the folder in the container'
    Invoke-Button 'ContainerCopyToReview'
    Assert-ContainerCopyIssueShown 'ContainerCopyToIssue' $noSource 'the missing source' -FocusId 'ContainerCopyToChooseFile'
    Save-DetailsScreenshot 'container-copy-to-no-source'
    if (By-Id 'ContainerCopyToReviewDialog') { throw 'The review opened for a source that PodWin refused.' }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerCopyToDialog') } 'the Copy to dialog to close'
    Assert-ImageLoadTraceDelta 'copy:to' $starts 0 'refused sources'
    Write-Host 'PASS: a missing source and a junction were refused in the dialog, with their reasons, and no review opened.'

    # A file, reviewed. Declining starts nothing. The review says that files are replaced and what the owner is.
    $script:phase = 'copy to the container: file'
    $notes = Join-Path $src 'notes.txt'
    $contents = Get-ContainerCopyText 'ContainerCopyContentsValue' @(1, 0, (Get-ContainerCopySize 12))
    $values = @($notes, $contents, 'smoke-files', ('c' * 64), 'PodWin', '/srv/inbox')
    $replaceNotice = Get-ContainerCopyText 'ContainerCopyToReplaceNotice'
    $planText = Get-ContainerCopyText 'ContainerCopyToPlanSummary' @(1, 0, (Get-ContainerCopySize 12))
    Open-ContainerCopyToDialog 'notes.txt' '/srv/inbox'
    $folderHelp = (Wait-ForUi { By-Id 'ContainerCopyToFolder' } 'the folder field').Current.HelpText
    if (-not $folderHelp.Contains($replaceNotice)) {
        throw "The help of the folder field doesn't say what a copy replaces and deletes: '$folderHelp'."
    }
    $null = Wait-ForUi {
        $plan = By-Id 'ContainerCopyToPlan'
        $plan -and $plan.Current.Name -ceq $planText
    } 'the plan of the file'
    # The two choose buttons sit in a row that wraps, and every part of the dialog has to be inside it at any text size.
    Assert-DialogGeometry 'Copy to dialog' 'Light' -Ids @('ContainerCopyToChooseFile', 'ContainerCopyToChooseFolder', 'ContainerCopyToFolder') `
        -Buttons @('ContainerCopyToReview', 'CloseButton')
    Save-DetailsScreenshot 'container-copy-to-dialog'
    Invoke-Button 'ContainerCopyToReview'
    Assert-ContainerCopyReview 'To' $values $toExplanation $toConsequence
    Assert-ContainerCopyReplaceNotice $replaceNotice
    Assert-ConsentTone 'Copy to the container review' -Caution
    Save-DetailsScreenshot 'container-copy-to-review'
    Close-ContainerCopyReview 'To'
    Assert-ContainerCopyDeclined 'copy:to' $starts 'declined copy to the container'

    # Files that are only online are counted in the review before the person confirms.
    $script:phase = 'copy to the container: a file that is only online'
    $onlineFile = Join-Path $src 'online.txt'
    Open-ContainerCopyToDialog 'online.txt' '/srv/inbox'
    Invoke-Button 'ContainerCopyToReview'
    Assert-ContainerCopyReview 'To' @($onlineFile, $contents, 'smoke-files', ('c' * 64), 'PodWin', '/srv/inbox') `
        ($toExplanation + ' ' + (Get-ContainerCopyText 'ContainerCopyOnlineOnlyOne' @(1))) $toConsequence
    Save-DetailsScreenshot 'container-copy-to-review-online'
    Close-ContainerCopyReview 'To'
    Assert-ContainerCopyDeclined 'copy:to' $starts 'declined copy of a file that is only online'
    Write-Host 'PASS: a file that is only online was counted in the review before anything was sent.'

    # A long folder of the container wraps inside the review, too.
    $script:phase = 'copy to the container: long folder in the review'
    $longFolder = Get-ContainerCopyLongPath
    Open-ContainerCopyToDialog 'notes.txt' $longFolder
    Invoke-Button 'ContainerCopyToReview'
    Assert-ContainerCopyReview 'To' @($notes, $contents, 'smoke-files', ('c' * 64), 'PodWin', $longFolder) $toExplanation $toConsequence
    # The explanation is too tall for the view in a long language at large text, so only its end is checked, by the review
    # step above. The long value is measured whole.
    Assert-DialogGeometry 'Copy to review with a long folder' 'Light' -Ids @('ConsentFieldValue5') `
        -Buttons @('PrimaryButton', 'CloseButton')
    Close-ContainerCopyReview 'To'
    Assert-ContainerCopyDeclined 'copy:to' $starts 'declined copy to a long folder'
    Write-Host 'PASS: a long folder wrapped in the review, which stayed fully inside the dialog.'
    Open-ContainerCopyToDialog 'notes.txt' '/srv/inbox'
    Invoke-Button 'ContainerCopyToReview'
    Assert-ContainerCopyReview 'To' $values $toExplanation $toConsequence
    Invoke-Button 'PrimaryButton'
    $done = Get-ContainerCopyText 'ContainerCopyToDoneDetail' @('notes.txt', '/srv/inbox', 'smoke-files', 1, 0, (Get-ContainerCopySize 12))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyToDoneTitle') $done 'copy of a file to the container'
    Save-DetailsScreenshot 'container-copy-to-done'
    Assert-ImageLoadTraceDelta 'copy:to' $starts 1 'copy of a file to the container'
    Assert-ImageLoadTraceDelta 'copy:to-end' 0 1 'copy of a file to the container'
    $manifest = Wait-ForUi { if (Test-Path -LiteralPath (Join-Path $received '1.txt')) { [IO.File]::ReadAllText((Join-Path $received '1.txt')) } } 'what the container received'
    if ($manifest -cne "folder /srv/inbox`nF notes.txt 12`n") { throw "The container received '$manifest' instead of one file of 12 bytes." }
    Write-Host 'PASS: a declined review sent nothing, and the confirmed copy sent exactly the one file.'

    # A folder: the container gets every file and folder, and nothing else.
    $script:phase = 'copy to the container: folder'
    Open-ContainerCopyToDialog 'tree' '/srv/inbox' -Directory
    Invoke-Button 'ContainerCopyToReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyToReviewDialog' } 'the review of the folder'
    Invoke-Button 'PrimaryButton'
    $treeDone = Get-ContainerCopyText 'ContainerCopyToDoneDetail' @('tree', '/srv/inbox', 'smoke-files', 2, 2, (Get-ContainerCopySize 5))
    Assert-ContainerCopyOutcome 'Success' (Get-ContainerCopyText 'ContainerCopyToDoneTitle') $treeDone 'copy of a folder to the container'
    $second = Wait-ForUi { if (Test-Path -LiteralPath (Join-Path $received '2.txt')) { [IO.File]::ReadAllText((Join-Path $received '2.txt')) } } 'what the container received of the folder'
    $lines = @(($second -split "`n") | Where-Object { $_ } | Sort-Object)
    $expectedLines = @('D tree', 'D tree/sub', 'F tree/a.txt 3', 'F tree/sub/b.txt 2', 'folder /srv/inbox') | Sort-Object
    if (($lines -join '|') -cne ($expectedLines -join '|')) { throw "The container received '$($lines -join ' | ')' instead of the folder." }
    Write-Host 'PASS: the folder reached the container with its two files and two folders.'

    # A folder of the container that is not there is reported, and nothing is sent.
    $script:phase = 'copy to the container: folder not found'
    Open-ContainerCopyToDialog 'notes.txt' '/missing'
    Invoke-Button 'ContainerCopyToReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyToReviewDialog' } 'the review for the missing folder'
    Invoke-Button 'PrimaryButton'
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyToNotFoundTitle') `
        (Get-ContainerCopyText 'ContainerCopyToNotFoundDetail' @('/missing')) 'copy to a folder that is not there'

    # Something changes between the review and the copy: the copy refuses. PodWin packs the files into a temporary file before it
    # starts WSLc, and it checks each file when it packs it, so a change in the only file or in a later one ends the copy before
    # a byte reached WSLc. The result says that: PodWin didn't copy this, and nothing was sent. WSLc is not started at all.
    $script:phase = 'copy to the container: source changed after the review'
    $starts = Get-ImageLoadTraceCount 'copy:to'
    Open-ContainerCopyToDialog 'notes.txt' '/srv/inbox'
    Invoke-Button 'ContainerCopyToReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyToReviewDialog' } 'the review before the change'
    [IO.File]::WriteAllText($notes, 'twelve bytes, and more')
    Invoke-Button 'PrimaryButton'
    $changed = (Get-ContainerCopyText 'ContainerCopyUploadReasonChanged') + ' ' + (Get-ContainerCopyText 'ContainerCopyToRefusedUnchanged')
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyToRefusedTitle') $changed 'copy of a file that changed'
    Assert-ContainerCopyDeclined 'copy:to' $starts 'copy of a file that changed'
    [IO.File]::WriteAllText($notes, 'twelve bytes')
    Write-Host 'PASS: a file that changed after the review was refused, and the result said that nothing was sent.'

    $script:phase = 'copy to the container: a later file changed after the review'
    $starts = Get-ImageLoadTraceCount 'copy:to'
    $later = Join-Path $src 'tree\sub\b.txt'
    Open-ContainerCopyToDialog 'tree' '/srv/inbox' -Directory
    Invoke-Button 'ContainerCopyToReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyToReviewDialog' } 'the review before the later change'
    [IO.File]::WriteAllText($later, 'bb, and more')
    Invoke-Button 'PrimaryButton'
    $changedLater = (Get-ContainerCopyText 'ContainerCopyUploadReasonChanged') + ' ' + (Get-ContainerCopyText 'ContainerCopyToRefusedUnchanged')
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyToRefusedTitle') $changedLater 'copy of a folder with a file that changed'
    Assert-ContainerCopyDeclined 'copy:to' $starts 'copy of a folder with a file that changed'
    [IO.File]::WriteAllText($later, 'bb')
    Write-Host 'PASS: a later file that changed after the review was refused like the first one, and the result said that nothing was sent.'

    # Cancel in the middle: the progress knows the total, and the result says that some files may be there and which file may be
    # cut off. A copy has two parts: PodWin packs the files first, which is quick here and shows "Getting the files ready", and then
    # WSLc takes the packed file. The copy holds still after its first data, so that the harness can take its time, and the wait is
    # for the progress of the second part, which a pattern that also fits the first part would not be.
    $script:phase = 'copy to the container: cancel'
    Open-ContainerCopyToDialog 'big.bin' '/slow'
    Invoke-Button 'ContainerCopyToReview'
    $null = Wait-ForUi { By-Id 'ContainerCopyToReviewDialog' } 'the review of the slow copy'
    Invoke-Button 'PrimaryButton'
    Wait-ContainerCopyProgress (Get-ContainerCopyProgressOfPattern 4) 'slow copy to the container'
    Invoke-Button 'ContainerCopyCancel'
    $canceledTo = (Get-ContainerCopyText 'ContainerCopyToPartial' @('/slow')) + ' ' + (Get-ContainerCopyText 'ContainerCopyToIncomplete' @('/slow/big.bin'))
    Assert-ContainerCopyOutcome 'Warning' (Get-ContainerCopyText 'ContainerCopyToCanceledTitle') $canceledTo 'canceled copy to the container'
    Save-DetailsScreenshot 'container-copy-to-canceled'
    $null = Wait-ForUi { -not (By-Id 'ContainerCopyProgress') } 'the progress to go after Cancel'
    Assert-ImageLoadTraceDelta 'copy:to-canceled' 0 1 'canceled copy to the container'
    Write-Host 'PASS: Cancel ended the copy to the container, and the result said that some files may be there and named the file that may be cut off.'
}

function Assert-ContainerCopy {
    # The name clash is answered with a key.
    Initialize-KeyboardInput
    Connect-ContainerRunOwnedSession
    Select-Navigation 'NavigateContainers' 'Containers for the copy journey'
    $null = Wait-ForUi { By-IdPrefix 'ContainerActions_' } 'the row of the synthetic container'
    Assert-ContainerCopyFrom
    Assert-ContainerCopyTo
    Write-Host 'PASS: copy from and to the container: reviews, results, cancel, clashes, refusals and cleanup against a synthetic container.'
}
