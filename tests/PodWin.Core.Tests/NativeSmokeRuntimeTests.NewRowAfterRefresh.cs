namespace PodWin.Core.Tests;

// A create whose list read failed, or whose list didn't show the new row yet, is settled by the read that Refresh inventory
// starts, and that read is the first time that the list shows the row. The page selects it and brings it into view then, as it
// does when the list was read at once, so the Volumes journey checks the row after both reads: selected, in view, with its
// driver and a Delete action that is on. At 200% text the list shows only a few rows, and a row far down the list is below
// the visible part until the page scrolls to it.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public void TheVolumesJourneyChecksTheNewRowAfterEachReadThatSettledACreate()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumeCreateJourney(");

        var lagRead = journey.IndexOf("Assert-Calls ($BaselineReads + 11) $createdLagReadTrace", StringComparison.Ordinal);
        var lagRow = journey.IndexOf("Assert-NewVolumeRowSelected 'zz-lag' 'guest'", lagRead, StringComparison.Ordinal);
        var failedRefresh = journey.IndexOf("$script:phase = 'Create volume: a failed refresh'", lagRow, StringComparison.Ordinal);
        Assert.True(lagRead > 0 && lagRow > lagRead && failedRefresh > lagRow,
            "the zz-lag row is checked right after the read that settled it, before the next create");

        var recoveredRead = journey.IndexOf("Assert-Calls ($BaselineReads + 13) $createdRecoveredTrace", failedRefresh, StringComparison.Ordinal);
        var recoveredRow = journey.IndexOf("Assert-NewVolumeRowSelected 'zz-refresh-fails' 'guest'", recoveredRead, StringComparison.Ordinal);
        Assert.True(recoveredRead > 0 && recoveredRow > recoveredRead,
            "the zz-refresh-fails row is checked right after the read that settled it");
    }
}
