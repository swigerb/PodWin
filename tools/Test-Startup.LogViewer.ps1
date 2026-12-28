# The log viewer, with the synthetic log files of NativeSmokeRuntime.Logs.cs. Each reading finds their next state: no file, a folder
# without access, a damaged line beside a file that can't be opened, and then a normal file. None of them may look like "no errors".
function Get-LogViewerText([string] $Id) {
    try {
        $element = By-Id $Id
        if ($element) { $element.Current.Name }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Wait-LogViewerWarning([string] $Text, [string] $What) {
    $null = Wait-ForUi {
        $bar = By-Id 'LogViewerWarning'
        if ($bar) {
            $names = foreach ($part in $bar.FindAll([System.Windows.Automation.TreeScope]::Subtree,
                    [System.Windows.Automation.Condition]::TrueCondition)) { $part.Current.Name }
            ($names -join "`n").Contains($Text)
        }
    } $What
}

function Get-LogViewerRow([string] $Contains) {
    $list = By-Id 'LogViewerList'
    if (-not $list) { return }
    foreach ($row in Get-RealizedListItems $list) {
        try { if ($row.Current.Name.Contains($Contains)) { return $row } }
        catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
    }
}

function Close-LogViewer {
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'LogViewerDialog') -and -not (By-Id 'LogViewerList') } 'the log viewer to close'
}

function Assert-LogViewer {
    $button = Wait-ForUi { By-Id 'LogsButton' } 'the button of the log in the footer'
    if (-not $button.Current.Name.StartsWith((Get-ResourceValue 'LogsButtonName'), [StringComparison]::Ordinal)) {
        throw "The button of the log had the name '$($button.Current.Name)'."
    }
    Assert-VisibleBounds $button $window.Current.BoundingRectangle 'the button of the log'
    Invoke-Button 'LogsButton'
    $null = Wait-ForUi { By-Id 'LogViewerSearch' } 'the log viewer'

    Wait-LogViewerWarning (Get-ResourceValue 'LogWarningNoFile') 'the warning that there is no log file'
    Invoke-Button 'LogViewerRefresh'
    Wait-LogViewerWarning (Get-ResourceValue 'LogWarningFolder') 'the warning that the log folder has no access'
    Invoke-Button 'LogViewerRefresh'
    Wait-LogViewerWarning ((Get-ResourceValue 'LogWarningFiles') -f 1) 'the warning about a log file that is locked'
    Wait-LogViewerWarning ((Get-ResourceValue 'LogWarningLines') -f 1) 'the warning about a damaged line'
    Save-DetailsScreenshot 'log-viewer-partly-read'
    Invoke-Button 'LogViewerRefresh'
    $null = Wait-ForUi { -not (By-Id 'LogViewerWarning') } 'no warning for a log that can be read'

    Set-UiValue 'LogViewerSearch' 'nothing in the log has this' 'the search of the log'
    $null = Wait-ForUi { (Get-LogViewerText 'LogViewerEmpty') -ceq (Get-ResourceValue 'LogEmptyFilter') } 'no entry for a search without a match'
    $export = Wait-ForUi { By-Id 'LogViewerExport' } 'Export'
    if ($export.Current.IsEnabled) { throw 'Export was on for an empty list.' }

    $old = 'Synthetic old failure of the log scenario.'
    Set-UiValue 'LogViewerSearch' 'old failure' 'the search of the log'
    $row = Wait-InViewport { Get-LogViewerRow $old } 'the old failure in the list' -PreserveFocus
    Save-DetailsScreenshot 'log-viewer-list'
    $row.SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi { (Get-LogViewerText 'LogEntryWslc') -ceq $old } 'the words of WSLc in the opened entry'
    $code = (Get-ResourceValue 'LogCodeUnknown') -f '0x80004005'
    $null = Wait-ForUi { (Get-LogViewerText 'LogEntryCode') -ceq $code } 'the unknown code in the opened entry'
    $null = Wait-InViewport { By-Id 'LogEntryMessage' } 'the line of the log at the end of the entry' -PreserveFocus
    Invoke-Button 'LogViewerBack'
    $null = Wait-ForUi { Get-LogViewerRow $old } 'the list after going back'
    Close-LogViewer
    Write-Host 'PASS: the log viewer named each log that it could not read, and searched, opened and left an entry.'
}

function Open-LogsFromFailedRun([string] $Image, [string] $Name) {
    $scenario = @{ Name = $Name; Image = $Image }
    Initialize-ContainerRunForm $scenario $Name
    Invoke-Button 'ContainerRunReview'
    $null = Wait-ForUi { By-Id 'ContainerRunReviewDialog' } 'the review of the failing Run'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerRunResultDialog' } 'the result of the failing Run'
    Set-OutcomeSeen
    $null = Wait-InViewport { By-Id 'ContainerRunResultViewLogs' } 'View logs in the result of a failed Run' -PreserveFocus
    Save-DetailsScreenshot "log-viewer-link-$Name"
    Invoke-Button 'ContainerRunResultViewLogs'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunResultDialog') } 'View logs to close the result'
}

# View logs opens the entry of this failure, with the whole message of WSLc and without the value that must never be shown.
function Assert-LogViewerFromRun {
    $prefix = 'example.invalid/podwin/'
    Select-Navigation 'NavigateImages' 'Images for View logs'
    Open-LogsFromFailedRun "${prefix}run-create-failure:fixture" 'smoke-view-logs'
    $message = Get-ContainerRunWslcText
    $null = Wait-ForUi {
        $said = Get-LogViewerText 'LogEntryWslc'
        $said -and $said.StartsWith($message, [StringComparison]::Ordinal)
    } 'the message of WSLc in the entry that View logs opened'
    foreach ($field in @{ LogEntryStep = 'LogStepCreate'; LogEntryCause = 'LogCauseWslcRefused'; LogEntryNext = 'LogNextWslcWords' }.GetEnumerator()) {
        # The fields of an entry reach UI Automation one after the other.
        $text = Get-ResourceValue $field.Value
        $null = Wait-ForUi { (Get-LogViewerText $field.Key) -ceq $text } "$($field.Key) in the entry that View logs opened"
    }
    Assert-NoSecretInWindow 'smoke-log-canary-7f3a' 'in the log viewer'
    Save-DetailsScreenshot 'log-viewer-entry'
    # The fake clipboard refuses a text that has the value.
    Invoke-Button 'LogViewerCopyDetails'
    $null = Wait-ForUi { (Get-LogViewerText 'LogViewerEntryStatus') -ceq (Get-ResourceValue 'LogCopied') } 'Copy details without the hidden value'
    Close-LogViewer
    $button = Wait-ForUi { By-Id 'LogsButton' } 'the button of the log after it was read'
    if ($button.Current.Name -cne (Get-ResourceValue 'LogsButtonName')) { throw "The errors still counted as new: '$($button.Current.Name)'." }

    # The runtime makes the link of this failure one to an entry that is gone.
    Open-LogsFromFailedRun "${prefix}run-port-conflict:fixture" 'smoke-logs-gone'
    $null = Wait-ForUi { By-Id 'LogViewerTargetMissing' } 'the notice that the entry is no longer in the log'
    $null = Wait-ForUi { By-Id 'LogViewerList' } 'the list beside that notice'
    Save-DetailsScreenshot 'log-viewer-entry-gone'
    Close-LogViewer
    Write-Host 'PASS: View logs opened the entry of the failed Run, kept private values out, and said when the entry was gone.'
}
