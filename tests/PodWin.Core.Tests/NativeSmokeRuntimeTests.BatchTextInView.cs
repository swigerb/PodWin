namespace PodWin.Core.Tests;

// The texts of the retained batch and of the storage journey must be in view, not only in the UI Automation tree, which also
// returns text that is cut off (#343). The functions of the harness run here in PowerShell, with a stand-in for the wait that
// scrolls. The stand-in runs the block in a scope below its own, as the real one does, and that scope has variables of its own.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheBatchAndStorageTextsAreWaitedForInViewWithTheFocusKeptAndTheWaitDoesNotMeetItsOwnVariables()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-RetainedBatchText", "Wait-RetainedBatchNotice", "Wait-StorageName"],
            """
            $script:found = @{}
            $script:calls = [System.Collections.ArrayList]::new()
            function By-Id([string] $Id) { $script:found[$Id] }
            function Test-UiElementUnavailable($Exception) { $false }
            function Stop-RetainedBatch([string] $Name, [string] $Detail) { throw "$Name $Detail" }
            function Stop-StorageInsights([string] $Name, [string] $Detail) { throw "$Name $Detail" }
            function Find-RetainedBatchNoticeText([string] $Expected) { $script:found["notice:$Expected"] }
            # The real one has $state and $element of its own, and it gives up when the block finds nothing.
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $state = 'element not found'
                $element = $null
                [void] $script:calls.Add("$Description|focus-kept=$([bool] $PreserveFocus)")
                $result = & $Find
                if (-not $result) { throw 'Wait-InViewport gave up.' }
                $result
            }
            function Item([string] $Name) { [pscustomobject]@{ Current = [pscustomobject]@{ Name = $Name } } }
            function Try-Case([string] $Name, [scriptblock] $Run) {
                $script:calls.Clear()
                try {
                    & $Run *> $null
                    "$Name`tpassed`t`t$($script:calls -join ',')"
                }
                catch { "$Name`tfailed`t$($_.Exception.Message)`t$($script:calls -join ',')" }
            }
            $script:found['Result_F'] = Item 'Removed 2.00 MB'
            $script:found['notice:Done'] = Item 'Done'
            Try-Case 'text' { Wait-RetainedBatchText 'Result_F' 'Removed 2.00 MB' 'the result for F' }
            Try-Case 'text-other' { Wait-RetainedBatchText 'Result_F' 'Nothing' 'the result for F' }
            Try-Case 'text-missing' { Wait-RetainedBatchText 'Result_X' 'Nothing' 'the result for X' }
            Try-Case 'notice' { Wait-RetainedBatchNotice 'Done' 'the summary' }
            Try-Case 'notice-missing' { Wait-RetainedBatchNotice 'Other' 'the summary' }
            Try-Case 'storage' { Wait-StorageName 'Result_F' 'Removed 2.00 MB' 'the storage text' }
            Try-Case 'storage-other' { Wait-StorageName 'Result_F' 'Nothing' 'the storage text' }
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var cases = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .ToDictionary(parts => parts[0], parts => (Status: parts[1], Message: parts[2], Calls: parts[3]));
        Assert.Equal(7, cases.Count);

        // Every text is looked for with the wait that scrolls it into view, and the focus stays where it is.
        Assert.Equal(("passed", "", "the result for F|focus-kept=True"), cases["text"]);
        Assert.Equal(("passed", "", "the summary|focus-kept=True"), cases["notice"]);
        Assert.Equal(("passed", "", "the storage text|focus-kept=True"), cases["storage"]);
        // A text that is there with other words, or is not there, fails with what it said and that it may be out of view.
        Assert.Equal(("failed",
            "RetainedBatchTextFailed; the result for F was 'Removed 2.00 MB' instead of 'Nothing', or was not wholly in view.",
            "the result for F|focus-kept=True"), cases["text-other"]);
        Assert.Equal(("failed",
            "RetainedBatchTextFailed; the result for X was 'not found' instead of 'Nothing', or was not wholly in view.",
            "the result for X|focus-kept=True"), cases["text-missing"]);
        Assert.Equal(("failed", "RetainedBatchTextFailed; the summary did not show 'Other' wholly in view.",
            "the summary|focus-kept=True"), cases["notice-missing"]);
        Assert.Equal(("failed",
            "StorageCompactionTextFailed; the storage text was 'Removed 2.00 MB' instead of 'Nothing', or was not wholly in view.",
            "the storage text|focus-kept=True"), cases["storage-other"]);
    }
}
