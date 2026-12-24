using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// A shell reports on its own: that it opened, some seconds after the person asked, and that it ended, which can be hours later.
// Neither report may take the banner from a result that still needs the person (#338). The rule is a function with its own
// table, and the view model applies it to the banner that the page really has.
public sealed class LateShellReportTests
{
    private static readonly ShellLaunchState[] lateStates = [ShellLaunchState.Opened, ShellLaunchState.Ended];

    // Every other end state: each says something that no terminal window may be there to say.
    private static readonly ShellLaunchState[] otherStates =
    [
        ShellLaunchState.ShellNotFound, ShellLaunchState.StartFailed, ShellLaunchState.ConnectionLost,
        ShellLaunchState.NoBroker, ShellLaunchState.TerminalNotStarted, ShellLaunchState.ElevationDiffers,
        ShellLaunchState.Refused, ShellLaunchState.Declined, ShellLaunchState.Cancelled, ShellLaunchState.Abandoned,
        ShellLaunchState.Unavailable
    ];

    private static readonly string[] needsThePerson = ["error", "warning", "refresh"];

    private static OutcomePresentation Open(OutcomeSeverity severity, bool offersRefresh) =>
        new(severity, "Title", "Message", offersRefresh);

    public static TheoryData<ShellLaunchState, string> LateReportsOverAResultThatNeedsThePerson()
    {
        var data = new TheoryData<ShellLaunchState, string>();
        foreach (var state in lateStates)
            foreach (var kind in needsThePerson)
                data.Add(state, kind);
        return data;
    }

    public static TheoryData<ShellLaunchState, string> OtherReportsOverAResultThatNeedsThePerson()
    {
        var data = new TheoryData<ShellLaunchState, string>();
        foreach (var state in otherStates)
            foreach (var kind in needsThePerson)
                data.Add(state, kind);
        return data;
    }

    // ---- The rule

    [Theory]
    [InlineData(OutcomeSeverity.Error, false, false)]
    [InlineData(OutcomeSeverity.Error, true, false)]
    [InlineData(OutcomeSeverity.Warning, false, false)]
    [InlineData(OutcomeSeverity.Warning, true, false)]
    [InlineData(OutcomeSeverity.Success, true, false)]
    [InlineData(OutcomeSeverity.Informational, true, false)]
    [InlineData(OutcomeSeverity.Success, false, true)]
    [InlineData(OutcomeSeverity.Informational, false, true)]
    public void AnOpenedOrEndedReportTakesTheBannerOnlyFromAResultThatHasNothingLeftToAsk(
        OutcomeSeverity severity, bool offersRefresh, bool mayReplace)
    {
        foreach (var state in lateStates)
            Assert.Equal(mayReplace, ShellReportRule.MayReplace(state, Open(severity, offersRefresh)));
    }

    [Fact]
    public void AnOpenedOrEndedReportShowsWhenNothingIsOpen()
    {
        foreach (var state in lateStates)
            Assert.True(ShellReportRule.MayReplace(state, null));
    }

    [Fact]
    public void EveryOtherReportOfAShellTakesTheBannerFromAnyResult()
    {
        foreach (var state in otherStates)
            foreach (var (severity, offersRefresh) in new[]
                     {
                         (OutcomeSeverity.Error, true), (OutcomeSeverity.Warning, false), (OutcomeSeverity.Success, true),
                         (OutcomeSeverity.Informational, false)
                     })
                Assert.True(ShellReportRule.MayReplace(state, Open(severity, offersRefresh)), $"{state} {severity}");
    }

    // ---- The page

    private static (ContainersViewModel Model, ShellUiKit Kit) Page()
    {
        var kit = new ShellUiKit();
        return (kit.Model(), kit);
    }

    // What another operation of the page leaves in the banner. Three kinds still need the person: an error, a warning, and a
    // result that offers Refresh. The others have said what they had to say.
    private static void ShowOther(ContainersViewModel model, string kind)
    {
        var (report, refresh) = kind switch
        {
            "error" => (new OperationReport(OperationResult.Failed, "Stop failed", "web did not stop."), InventoryRefresh.Succeeded),
            "warning" => (new OperationReport(OperationResult.NeedsAttention, "Delete needs attention", "Check web."), InventoryRefresh.Succeeded),
            "refresh" => (new OperationReport(OperationResult.Succeeded, "web stopped", ""), InventoryRefresh.NotRun),
            "success" => (new OperationReport(OperationResult.Succeeded, "web stopped", ""), InventoryRefresh.Succeeded),
            "information" => (new OperationReport(OperationResult.NotStarted, "Nothing to stop", "", NothingChanged: true), InventoryRefresh.NotRun),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };
        model.Outcome.Show(report, ShellUiKit.Session, refresh);
        Assert.Equal(
            kind is "error" ? OutcomeSeverity.Error : kind is "warning" ? OutcomeSeverity.Warning :
            kind is "information" ? OutcomeSeverity.Informational : OutcomeSeverity.Success,
            model.Outcome.Severity);
        Assert.Equal(kind is "refresh", model.Outcome.OffersRefresh);
    }

    private static (string Title, OutcomeSeverity Severity, bool OffersRefresh) Banner(ContainersViewModel model) =>
        (model.Outcome.Title, model.Outcome.Severity, model.Outcome.OffersRefresh);

    [Theory]
    [MemberData(nameof(LateReportsOverAResultThatNeedsThePerson))]
    public async Task AShellThatOpensOrEndsLaterLeavesTheResultThatStillNeedsThePerson(ShellLaunchState late, string kind)
    {
        var (model, kit) = Page();
        var launch = new PendingLaunch();
        var opened = await launch.StartAsync(model, kit);
        // The shell opened, and then the person stopped the container, which failed. Or the person began that first.
        if (late == ShellLaunchState.Ended)
            launch.Progress!.Report(ShellLaunchState.Opened);
        ShowOther(model, kind);
        var before = Banner(model);

        if (late == ShellLaunchState.Opened)
            launch.Progress!.Report(ShellLaunchState.Opened);
        else
            launch.End.SetResult(new(ShellLaunchState.Ended));
        if (late == ShellLaunchState.Ended)
            await opened.Completion;

        Assert.Equal(before, Banner(model));
        // The report is dropped, but the line that says the shell is opening must be gone all the same.
        Assert.Equal("", model.ShellStatus);
        launch.End.TrySetResult(new(ShellLaunchState.Ended));
        await opened.Completion;
        Assert.Equal(before, Banner(model));
        Assert.Equal("", model.ShellStatus);
        Assert.True(kit.Shells.Counts.IsNone);
    }

    [Theory]
    [InlineData(ShellLaunchState.Opened, "nothing")]
    [InlineData(ShellLaunchState.Opened, "information")]
    [InlineData(ShellLaunchState.Opened, "success")]
    [InlineData(ShellLaunchState.Ended, "nothing")]
    [InlineData(ShellLaunchState.Ended, "information")]
    [InlineData(ShellLaunchState.Ended, "success")]
    public async Task AShellThatOpensOrEndsLaterTakesTheBannerFromAResultThatHasSaidItsPiece(ShellLaunchState late, string kind)
    {
        var (model, kit) = Page();
        var launch = new PendingLaunch();
        var opened = await launch.StartAsync(model, kit);
        if (late == ShellLaunchState.Ended)
            launch.Progress!.Report(ShellLaunchState.Opened);
        if (kind == "nothing")
            model.Outcome.Dismiss();
        else
            ShowOther(model, kind);

        if (late == ShellLaunchState.Opened)
            launch.Progress!.Report(ShellLaunchState.Opened);
        else
        {
            launch.End.SetResult(new(ShellLaunchState.Ended));
            await opened.Completion;
        }

        Assert.Equal(
            late == ShellLaunchState.Opened ? "Shell opened for web" : "The shell for web ended or was detached",
            model.Outcome.Title);
        launch.End.TrySetResult(new(ShellLaunchState.Ended));
        await opened.Completion;
    }

    [Theory]
    [MemberData(nameof(OtherReportsOverAResultThatNeedsThePerson))]
    public async Task EveryOtherReportOfAShellStillTakesTheBannerFromAResultThatNeedsThePerson(ShellLaunchState state, string kind)
    {
        var (model, kit) = Page();
        var launch = new PendingLaunch();
        var opened = await launch.StartAsync(model, kit);
        ShowOther(model, kind);
        var before = Banner(model);

        launch.End.SetResult(new(state));
        await opened.Completion;

        Assert.True(model.Outcome.IsOpen);
        Assert.NotEqual(before.Title, model.Outcome.Title);
        Assert.True(kit.Shells.Counts.IsNone);
    }
}
