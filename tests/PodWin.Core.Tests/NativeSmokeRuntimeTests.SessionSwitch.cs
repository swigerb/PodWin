using System.Text.RegularExpressions;
using PodWin.App;

namespace PodWin.Core.Tests;

// Switch to PodWin session (#336): the harness journeys that the QA lanes run. The traces are proven by
// NativeSmokeOwnedSessionTests against the same fixture; these tests pin that the journeys assert them in the order
// the app does and that Cancel adds no call.
public sealed partial class NativeSmokeRuntimeTests
{
    private static string SessionSwitchHarness() =>
        HarnessSource.ReadSource().ReplaceLineEndings("\n");

    [Fact]
    public void SessionSwitchRunsThreeFixturesInTheOrderOfTheJourney()
    {
        var source = SessionSwitchHarness();
        var journey = FunctionBody(source, "function Assert-SessionSwitchJourney {");

        var accept = journey.IndexOf("Assert-SessionSwitchAcceptAndCancel", StringComparison.Ordinal);
        var failure = journey.IndexOf(
            "Restart-SessionSwitchProcess '--native-smoke-session-switch-connect-failure' -ReleaseOwner",
            accept, StringComparison.Ordinal);
        var afterClose = journey.IndexOf("Assert-SessionSwitchFailureAfterClose", failure, StringComparison.Ordinal);
        var reopen = journey.IndexOf(
            "Restart-SessionSwitchProcess '--native-smoke-retained-reusable' -ReleaseOwner",
            afterClose, StringComparison.Ordinal);
        var nothingToReopen = journey.IndexOf("Assert-SessionSwitchNothingToReopen", reopen, StringComparison.Ordinal);
        Assert.True(accept >= 0 && failure > accept && afterClose > failure && reopen > afterClose &&
            nothingToReopen > reopen, "The journey must run accept and cancel, the failure after close, then reopening.");

        // The two arguments that the harness passes are the fixture's own constants.
        Assert.Equal("--native-smoke-session-switch", NativeSmokeRuntime.SessionSwitchArgument);
        Assert.Equal("--native-smoke-session-switch-connect-failure",
            NativeSmokeRuntime.SessionSwitchConnectFailureArgument);
        Assert.Equal("--native-smoke-retained-reusable", NativeSmokeRuntime.RetainedReusableArgument);
        Assert.Contains("if ($SessionSwitch) { $startInfo.Arguments = '--native-smoke-session-switch' }", source,
            StringComparison.Ordinal);
        Assert.Contains("if ($SessionSwitch) {\n        $phase = 'session switch journey'\n" +
            "        Assert-SessionSwitchJourney\n        return\n    }", source, StringComparison.Ordinal);
        Assert.Contains("if ($SessionSwitch -and $Maximize) { throw", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionSwitchCancelsFromEveryEntryPointWithoutAnyCall()
    {
        var journey = FunctionBody(SessionSwitchHarness(), "function Assert-SessionSwitchAcceptAndCancel {");

        // Networks and the Pull dialog cancel at the settings form, Images at the review. All three prove that no call
        // was added and that the connection to the external session stayed.
        var networks = journey.IndexOf("Invoke-Button 'NetworksSwitchToPodWinSession'", StringComparison.Ordinal);
        var networksCancel = journey.IndexOf("Invoke-Button 'CloseButton'", networks, StringComparison.Ordinal);
        var networksAlone = journey.IndexOf(
            "Assert-SwitchLeftEverythingAlone 'Cancel at the settings form from Networks'", networksCancel,
            StringComparison.Ordinal);
        var images = journey.IndexOf("Invoke-Button 'ImagesSwitchToPodWinSession'", networksAlone,
            StringComparison.Ordinal);
        var review = journey.IndexOf("Wait-SwitchReview 'Images entry' 'PodWin' -WithSettings", images,
            StringComparison.Ordinal);
        var imagesCancel = journey.IndexOf("Invoke-Button 'CloseButton'", review, StringComparison.Ordinal);
        var imagesAlone = journey.IndexOf(
            "Assert-SwitchLeftEverythingAlone 'Cancel at the review from Images'", imagesCancel,
            StringComparison.Ordinal);
        var pull = journey.IndexOf("$pullSwitch.GetCurrentPattern", imagesAlone, StringComparison.Ordinal);
        var pullCancel = journey.IndexOf("Invoke-Button 'CloseButton'", pull, StringComparison.Ordinal);
        var pullAlone = journey.IndexOf(
            "Assert-SwitchLeftEverythingAlone 'Cancel at the settings form from the Pull dialog'", pullCancel,
            StringComparison.Ordinal);
        Assert.True(networks >= 0 && networksCancel > networks && networksAlone > networksCancel &&
            images > networksAlone && review > images && imagesCancel > review && imagesAlone > imagesCancel &&
            pull > imagesAlone && pullCancel > pull && pullAlone > pullCancel,
            "Each entry point must open its dialog, cancel it, and then assert that nothing changed.");

        var alone = FunctionBody(SessionSwitchHarness(), "function Assert-SwitchLeftEverythingAlone(");
        Assert.Contains("Assert-Calls 2 $connectedTrace", alone, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName 'Connected · UI smoke'", alone, StringComparison.Ordinal);

        // Load and Run explain the cause and offer the same action as Pull, and starting nothing is proven the same way.
        var load = journey.IndexOf("Assert-SessionNeedExplanation 'Load' 'ImagesLoadOpenButton' 'SessionNeedLoadTitle'",
            pullAlone, StringComparison.Ordinal);
        var run = journey.IndexOf("Assert-SessionNeedExplanation 'Run' $null 'SessionNeedRunTitle'", load,
            StringComparison.Ordinal);
        Assert.True(load > pullAlone && run > load, "Load and Run are exercised after the Pull dialog.");
        var explanation = FunctionBody(SessionSwitchHarness(), "function Assert-SessionNeedExplanation(");
        Assert.Contains("Get-ResourceValue 'SessionNeedAnotherProgram'", explanation, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentFocusedId 'CloseButton'", explanation, StringComparison.Ordinal);
        Assert.Contains("Assert-SwitchLeftEverythingAlone \"Cancel at the $Entry explanation\"", explanation,
            StringComparison.Ordinal);
        Assert.Contains("Wait-SwitchSettingsForm \"$Entry entry\"", explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionSwitchAcceptReviewsOncePreparesWhileConnectedThenConnectsAndNeverStopsAnything()
    {
        var journey = FunctionBody(SessionSwitchHarness(), "function Assert-SessionSwitchAcceptAndCancel {");

        // The trace is the external connection, then the create and the check, then the connection to the PodWin
        // session. That order is the point: the old connection stays open until the PodWin session is proven to run.
        Assert.Contains("$createdTrace = 'info,storage:create,owner:create,owner:start,info,storage:ready:70'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$checkedTrace = 'info,owned:containers,owned:images,info'", journey, StringComparison.Ordinal);
        Assert.Contains(
            "$switchedTrace = \"$connectedTrace,$createdTrace,$checkedTrace,gate:Inventory,info,owned:containers,owned:images\"",
            journey, StringComparison.Ordinal);
        var flyout = journey.IndexOf("Invoke-Button 'SwitchToPodWinSessionButton'", StringComparison.Ordinal);
        var settings = journey.IndexOf("Continue-DefaultSessionSetup 'Flyout entry'", flyout, StringComparison.Ordinal);
        var review = journey.IndexOf("Wait-SwitchReview 'Flyout entry (accept)' 'PodWin' -WithSettings", settings,
            StringComparison.Ordinal);
        var accept = journey.IndexOf("Invoke-Button 'PrimaryButton'", review, StringComparison.Ordinal);
        var connected = journey.IndexOf("Assert-SessionStatusName 'Connected · PodWin session'", accept,
            StringComparison.Ordinal);
        var trace = journey.IndexOf("Assert-Calls 2 $switchedTrace", connected, StringComparison.Ordinal);
        Assert.True(flyout >= 0 && settings > flyout && review > settings && accept > review && connected > accept &&
            trace > connected, "The flyout entry must ask for settings, review once, accept, connect, then assert the trace.");
        Assert.Contains("$_ -like '*terminate*'", journey, StringComparison.Ordinal);

        // The PodWin session is the connection in the picker, and the others follow it.
        Assert.Contains("Assert-SessionPickerShowsThePodWinSession", journey, StringComparison.Ordinal);
        var picker = FunctionBody(SessionSwitchHarness(), "function Assert-SessionPickerShowsThePodWinSession {");
        Assert.Contains("Get-ResourceValue 'SessionPickerPodWinItem'", picker, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellSessionsChoose'", picker, StringComparison.Ordinal);

        // A session that already runs is reviewed once more, canceled without a call, and then accepted.
        var running = journey.IndexOf("Wait-SwitchReview 'Running session' 'PodWin' -RunningSession",
            StringComparison.Ordinal);
        var runningCancel = journey.IndexOf("Assert-Calls 4 $secondConnectedTrace", running, StringComparison.Ordinal);
        var runningAccept = journey.IndexOf("Wait-SwitchReview 'Running session (accept)' 'PodWin' -RunningSession",
            runningCancel, StringComparison.Ordinal);
        var runningTrace = journey.IndexOf("Assert-Calls 4 $runningSwitchedTrace", runningAccept,
            StringComparison.Ordinal);
        Assert.True(running >= 0 && runningCancel > running && runningAccept > runningCancel &&
            runningTrace > runningAccept);
    }

    [Fact]
    public void SessionSwitchReviewNamesBothSessionsOpensOnCancelAndSaysTheOtherOneKeepsRunning()
    {
        var review = FunctionBody(SessionSwitchHarness(), "function Wait-SwitchReview(");

        Assert.Contains("Assert-ConsentFocusedId 'CloseButton'", review, StringComparison.Ordinal);
        Assert.Contains("Wait-ConsentPrimaryWithoutSessionFlyout", review, StringComparison.Ordinal);
        Assert.Contains("ConsentFieldValue0 = 'UI smoke'", review, StringComparison.Ordinal);
        Assert.Contains("ConsentFieldValue1 = '69'", review, StringComparison.Ordinal);
        Assert.Contains("ConsentFieldValue2 = $PodWinSessionName", review, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'SessionSwitchLead'", review, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionSwitchFailureAfterCloseAssertsTheNoticeTheTraceAndTheOneActionThatConnectsAgain()
    {
        var journey = FunctionBody(SessionSwitchHarness(), "function Assert-SessionSwitchFailureAfterClose {");

        // The failing read is the connection to the PodWin session. The images are never read after it.
        Assert.Contains(
            "$failedConnectTrace = \"$connectedTrace,$createdTrace,$checkedTrace,gate:Inventory,info,owned:containers-fail\"",
            journey, StringComparison.Ordinal);
        var accept = journey.IndexOf("Invoke-Button 'PrimaryButton'", StringComparison.Ordinal);
        var notice = journey.IndexOf("SessionSwitchClosedTitle", accept, StringComparison.Ordinal);
        var action = journey.IndexOf("By-Id 'SessionSwitchConnectAction'", notice, StringComparison.Ordinal);
        var trace = journey.IndexOf("Assert-Calls 2 $failedConnectTrace", action, StringComparison.Ordinal);
        var again = journey.IndexOf("Invoke-Button 'SessionSwitchConnectAction'", trace, StringComparison.Ordinal);
        var recovered = journey.IndexOf(
            "Assert-Calls 2 \"$failedConnectTrace,gate:Inventory,info,owned:containers,owned:images\"", again,
            StringComparison.Ordinal);
        Assert.True(accept >= 0 && notice > accept && action > notice && trace > action && again > trace &&
            recovered > again, "The notice, its one action, and the failed trace come before the second connection.");
        Assert.Contains("Assert-SessionStatusName 'Session running (detached)'", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionSwitchWithNothingToReopenFailsBeforeTheConnectionClosesAndDispatchesNothingToStartIt()
    {
        var journey = FunctionBody(SessionSwitchHarness(), "function Assert-SessionSwitchNothingToReopen {");

        // Reopening goes straight to the review, and a failure before the close offers no action to connect again.
        var review = journey.IndexOf("Wait-SwitchReview 'Reopen journey' 'PodWin' -WithSettings", StringComparison.Ordinal);
        var noForm = journey.IndexOf("Visible-Name $setupTitle", review, StringComparison.Ordinal);
        var accept = journey.IndexOf("Invoke-Button 'PrimaryButton'", noForm, StringComparison.Ordinal);
        var failed = journey.IndexOf("SessionSwitchFailedTitle", accept, StringComparison.Ordinal);
        var noAction = journey.IndexOf("By-Id 'SessionSwitchConnectAction'", failed, StringComparison.Ordinal);
        var connected = journey.IndexOf("Assert-SessionStatusName 'Connected · UI smoke'", noAction,
            StringComparison.Ordinal);
        var noStart = journey.IndexOf("$_ -like 'owner:*' -or $_ -like 'storage:*'", connected,
            StringComparison.Ordinal);
        Assert.True(review >= 0 && noForm > review && accept > noForm && failed > accept && noAction > failed &&
            connected > noAction && noStart > connected);
    }

    [Fact]
    public void RestartingBetweenSessionSwitchJourneysReleasesTheOwnerAndRequiresACleanExit()
    {
        var restart = FunctionBody(SessionSwitchHarness(), "function Restart-SessionSwitchProcess(");

        var close = restart.IndexOf("$process.CloseMainWindow()", StringComparison.Ordinal);
        var consent = restart.IndexOf("Get-ResourceValue 'OwnedSessionExitTitle'", close, StringComparison.Ordinal);
        var release = restart.IndexOf("Invoke-Button 'PrimaryButton'", consent, StringComparison.Ordinal);
        var exit = restart.IndexOf("Assert-NativeSmokeExit", release, StringComparison.Ordinal);
        var launch = restart.IndexOf("Invoke-StartupProcess $startInfo", exit, StringComparison.Ordinal);
        var ready = restart.IndexOf("Wait-ForInitialShellReadiness", launch, StringComparison.Ordinal);
        Assert.True(close >= 0 && consent > close && release > consent && exit > release && launch > exit &&
            ready > launch);
    }

    [Fact]
    public void ChangedJourneysAssertTheNewBehaviorOfTheirOwnScenario()
    {
        var source = SessionSwitchHarness();

        // -OwnedStartFailure: PodWin holds the attempt, so the card says to close and reopen PodWin. Check again reports
        // each time, and Create session never comes back.
        var failure = FunctionBody(source, "function Assert-OwnedStartFailure {");
        var hold = failure.IndexOf("Assert-SessionFlyoutActions -Present 'CheckAgainButton' -Absent 'CreateOwnedSessionButton'",
            StringComparison.Ordinal);
        var card = failure.IndexOf("Get-ResourceValue 'FirstRunSessionResultUnknownHeld'", hold, StringComparison.Ordinal);
        var capture = failure.IndexOf("Save-DetailsScreenshot 'owned-start-failure-card-check-again'", card,
            StringComparison.Ordinal);
        var checkAgain = failure.IndexOf("Invoke-Button 'FirstRunSessionAction'", capture, StringComparison.Ordinal);
        var reported = failure.IndexOf("Get-ResourceValue 'SessionCheckNothingChanged'", checkAgain,
            StringComparison.Ordinal);
        var again = failure.IndexOf("Invoke-Button 'FirstRunSessionAction'", reported, StringComparison.Ordinal);
        Assert.True(hold >= 0 && card > hold && capture > card && checkAgain > capture && reported > checkAgain &&
            again > reported);
        Assert.DoesNotContain("Get-ResourceValue 'FirstRunActionCreate'", failure, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'SessionLaunchOutcomeUnknownRecoveryHeld'", failure, StringComparison.Ordinal);
        Assert.Contains("$afterCheckTrace = \"$startFailureTrace,gate:Discover,info\"", failure, StringComparison.Ordinal);
        Assert.Contains("$afterSecondCheckTrace = \"$afterCheckTrace,gate:Discover,info\"", failure,
            StringComparison.Ordinal);

        // -MinimumSize: the card keeps the 12 DIP gutter between its button and the scroll bar.
        Assert.Contains("$scrollBarGutter = 12 * $scale.Rasterization", source, StringComparison.Ordinal);
        Assert.Contains("The first-run card scroll bar can cover the Create session button.", source,
            StringComparison.Ordinal);

        // -EmptyPicker with -OwnedSession: the PodWin session is the one entry of a disabled picker, and the picker keeps
        // every check of the empty picker: its help text, one visible copy, the header above the box, and the Dark theme.
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains(
            "Assert-EmptyPickerKeepsOnlyThePodWinSession 'Connected owned session with no external sessions' -CaptureDarkTheme",
            owned, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionPickerShowsThePodWinSession", owned, StringComparison.Ordinal);
        var empty = FunctionBody(source, "function Assert-EmptyPickerKeepsOnlyThePodWinSession(");
        Assert.Contains("$picker.Current.HelpText -cne $expectedName", empty, StringComparison.Ordinal);
        Assert.Contains("visible copies of '$expectedName', expected exactly one", empty, StringComparison.Ordinal);
        Assert.Contains("$pickerRect.IntersectsWith($headerRect) -or $pickerRect.Top -lt $headerRect.Bottom", empty,
            StringComparison.Ordinal);
        Assert.Contains("SessionPickerHeaderText", empty, StringComparison.Ordinal);
        var dark = empty.IndexOf("Set-DialogAppearance 'Dark'", StringComparison.Ordinal);
        var darkAgain = empty.IndexOf("Assert-EmptyPickerKeepsOnlyThePodWinSession \"$Description Dark\"", dark,
            StringComparison.Ordinal);
        var restored = empty.IndexOf("Assert-EmptyPickerKeepsOnlyThePodWinSession \"$Description $appearance restored\"",
            darkAgain, StringComparison.Ordinal);
        Assert.True(dark >= 0 && darkAgain > dark && restored > darkAgain, "Dark is checked and the appearance restored.");

        // The selection names the item that the person sees, so it is read before the value.
        var selection = FunctionBody(source, "function Get-SessionPickerSelectionText {");
        var bySelection = selection.IndexOf("[System.Windows.Automation.SelectionPattern]::Pattern", StringComparison.Ordinal);
        var byValue = selection.IndexOf("[System.Windows.Automation.ValuePattern]::Pattern", StringComparison.Ordinal);
        Assert.True(bySelection >= 0 && byValue > bySelection, "The selection pattern comes before the value pattern.");

        // The flyout controls that the switch and the hold add are found inside the flyout popup.
        Assert.Matches(
            new Regex(@"\$SessionFlyoutControlIds = @\([^)]*'SwitchToPodWinSessionButton', 'CheckAgainButton'",
                RegexOptions.Singleline),
            source);
    }
}
