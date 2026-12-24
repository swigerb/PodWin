using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class InventoryRefreshReadsTests
{
    // The newest read that worked settles it, a later failure never undoes it, and a read that did not run changes nothing.
    [Theory]
    [InlineData(InventoryRefresh.NotRun, InventoryRefresh.NotRun, InventoryRefresh.NotRun)]
    [InlineData(InventoryRefresh.NotRun, InventoryRefresh.Failed, InventoryRefresh.Failed)]
    [InlineData(InventoryRefresh.NotRun, InventoryRefresh.Succeeded, InventoryRefresh.Succeeded)]
    [InlineData(InventoryRefresh.Failed, InventoryRefresh.NotRun, InventoryRefresh.Failed)]
    [InlineData(InventoryRefresh.Failed, InventoryRefresh.Failed, InventoryRefresh.Failed)]
    [InlineData(InventoryRefresh.Failed, InventoryRefresh.Succeeded, InventoryRefresh.Succeeded)]
    [InlineData(InventoryRefresh.Succeeded, InventoryRefresh.NotRun, InventoryRefresh.Succeeded)]
    [InlineData(InventoryRefresh.Succeeded, InventoryRefresh.Failed, InventoryRefresh.Succeeded)]
    [InlineData(InventoryRefresh.Succeeded, InventoryRefresh.Succeeded, InventoryRefresh.Succeeded)]
    public void ALaterReadSettlesTheListOnlyWhenItWorkedAndNeverUndoesAReadThatWorked(
        InventoryRefresh known, InventoryRefresh later, InventoryRefresh expected) =>
        Assert.Equal(expected, InventoryRefreshReads.After(known, later));

    // The banner of a launch rests on the read after the run. A person who read the list in the dialog of the run, and whose read
    // worked, finds a banner that no longer says the list could not be read and no longer offers to read it.
    [Fact]
    public void ABannerThatSaidTheListCouldNotBeReadSaysItWasReadAfterTheRead()
    {
        var strings = LocalizationTests.English;
        var report = new OperationReport(OperationResult.Succeeded, "Image pulled. nginx-web is running");

        var before = OutcomeRule.Present(strings, report, InventoryRefresh.Failed);
        var after = OutcomeRule.Present(strings, report, InventoryRefreshReads.After(InventoryRefresh.Failed, InventoryRefresh.Succeeded));

        Assert.True(before.OffersRefresh);
        Assert.Equal(OutcomeSeverity.Warning, before.Severity);
        Assert.False(after.OffersRefresh);
        Assert.Equal(OutcomeSeverity.Success, after.Severity);
        Assert.Contains(strings.GetString("OutcomeRefreshed"), after.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(strings.GetString("OutcomeRefreshFailed"), after.Message, StringComparison.Ordinal);
    }
}
