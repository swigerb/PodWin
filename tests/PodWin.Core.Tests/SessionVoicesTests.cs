using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// One voice per moment while PodWin sets up its session (#336): the card speaks while it is on screen and the title bar
// speaks otherwise, and a failure is spoken once, by the notice that the operation ends with.
public sealed class SessionVoicesTests
{
    private static readonly IUiStrings english = LocalizationTests.English;

    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, true, true, false, false)]
    [InlineData(false, false, false, true, false)]
    [InlineData(false, true, true, false, false)]
    [InlineData(false, true, false, true, false)]
    public void TheCardSpeaksOnlyWhileItIsOnScreenAndTheTitleBarOnlyWhenItIsNot(
        bool cardShown, bool isFailure, bool covered, bool expectedTitleBar, bool expectedCard)
    {
        Assert.Equal(expectedCard, SessionVoices.CardSpeaks(cardShown, isFailure, covered));
        Assert.Equal(expectedTitleBar, SessionVoices.TitleBarSpeaks(cardShown, isFailure, covered));
    }

    [Fact]
    public void TheTitleBarAndTheCardNeverSpeakForTheSameMoment()
    {
        foreach (var cardShown in new[] { false, true })
        foreach (var isFailure in new[] { false, true })
        foreach (var covered in new[] { false, true })
            Assert.False(
                SessionVoices.TitleBarSpeaks(cardShown, isFailure, covered) &&
                SessionVoices.CardSpeaks(cardShown, isFailure, covered),
                $"cardShown={cardShown}, failure={isFailure}, covered={covered}");
    }

    [Fact]
    public void WhenTheCardIsHiddenTheTitleBarSpeaksEverythingButAFailureThatTheNoticeSays()
    {
        Assert.True(SessionVoices.TitleBarSpeaks(false, false, true));
        Assert.True(SessionVoices.TitleBarSpeaks(false, false, false));
        // A failure with nobody else to say it is still said, by the title bar.
        Assert.True(SessionVoices.TitleBarSpeaks(false, true, false));
        Assert.False(SessionVoices.TitleBarSpeaks(false, true, true));
        // While the card is on screen, the title bar is silent even when nothing else says a failure.
        Assert.False(SessionVoices.TitleBarSpeaks(true, true, false));
        Assert.False(SessionVoices.TitleBarSpeaks(true, false, false));
    }

    [Fact]
    public void AFailureIsCoveredWhileAnOperationWorksBecauseItsNoticeComesAtTheEnd()
    {
        Assert.True(SessionVoices.FailureIsCovered(operationWorks: true, failureNoticeIsShown: false));
        Assert.True(SessionVoices.FailureIsCovered(operationWorks: false, failureNoticeIsShown: true));
        Assert.True(SessionVoices.FailureIsCovered(operationWorks: true, failureNoticeIsShown: true));
        Assert.False(SessionVoices.FailureIsCovered(operationWorks: false, failureNoticeIsShown: false));
    }

    [Fact]
    public void AFailureOfAnyFlowOrOfDiscoveryIsAFailureForTheVoices()
    {
        Assert.False(SessionVoices.IsFailure(Status()));
        Assert.True(SessionVoices.IsFailure(Status() with { OwnedFlowFailed = true }));
        Assert.True(SessionVoices.IsFailure(Status() with { OwnedOutcomeUnknown = true }));
        Assert.True(SessionVoices.IsFailure(Status() with { DiscoveryFailed = true }));
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.VerifyFailed, true)]
    [InlineData(FirstRunSessionSetupState.ReadFailed, true)]
    [InlineData(FirstRunSessionSetupState.ResultUnknown, true)]
    [InlineData(FirstRunSessionSetupState.ResultUnknownHeld, true)]
    [InlineData(FirstRunSessionSetupState.NameInUse, true)]
    [InlineData(FirstRunSessionSetupState.NameInUseHeld, true)]
    [InlineData(FirstRunSessionSetupState.StartingSession, false)]
    [InlineData(FirstRunSessionSetupState.VerifyingSession, false)]
    [InlineData(FirstRunSessionSetupState.ReadingLists, false)]
    public void OnlyTheFailuresThatTheNoticeSaysAreMarkedAsFailures(FirstRunSessionSetupState state, bool failure)
    {
        var model = new FirstRunSetupViewModel(english);

        model.Update(Card(state));

        Assert.NotEmpty(model.SessionAnnouncement);
        Assert.Equal(failure, model.SessionAnnouncementIsFailure);
    }

    [Theory]
    [InlineData(FirstRunSessionSetupState.ResultUnknownHeld, SetupCheckReport.NothingChanged)]
    [InlineData(FirstRunSessionSetupState.NameInUse, SetupCheckReport.Checked)]
    [InlineData(FirstRunSessionSetupState.ResultUnknown, SetupCheckReport.CouldNotRead)]
    public void TheAnswerOfCheckAgainIsNotAFailureSoItIsAlwaysSpoken(
        FirstRunSessionSetupState state, SetupCheckReport report)
    {
        var model = new FirstRunSetupViewModel(english);

        model.Update(Card(state) with { CheckReport = report, CheckSerial = 1 });

        Assert.NotEmpty(model.SessionAnnouncement);
        Assert.False(model.SessionAnnouncementIsFailure);
    }

    [Fact]
    public void AStateWithNothingToSayIsNeitherAnAnnouncementNorAFailure()
    {
        var model = new FirstRunSetupViewModel(english);

        model.Update(Card(FirstRunSessionSetupState.None));

        Assert.Empty(model.SessionAnnouncement);
        Assert.False(model.SessionAnnouncementIsFailure);
    }

    [Fact]
    public void TheWindowAsksTheOneRuleBeforeEitherLiveRegionRaisesItsEvent()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        var apply = Method(window, "private void ApplySessionStatus()");
        var card = apply.IndexOf("ApplyFirstRunSetup();", StringComparison.Ordinal);
        var rule = apply.IndexOf("SessionVoices.TitleBarSpeaks(", StringComparison.Ordinal);
        var raise = apply.IndexOf("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", StringComparison.Ordinal);
        Assert.True(card >= 0 && rule > card && raise > rule,
            "The card is placed first, so the title bar can tell whether it is on screen, and the rule decides the event.");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(apply, "RaiseAutomationEvent"));

        var announce = Method(window, "private void AnnounceSessionStep()");
        var gate = announce.IndexOf("sessionStepGate.ShouldAnnounce(", StringComparison.Ordinal);
        var cardRule = announce.IndexOf("SessionVoices.CardSpeaks(", StringComparison.Ordinal);
        var cardRaise = announce.IndexOf("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", StringComparison.Ordinal);
        Assert.True(gate >= 0 && cardRule > gate && cardRaise > cardRule,
            "What the card leaves to the notice still counts as read, so the gate comes first.");

        // The notice speaks a failure only while it is open as a warning or an error.
        Assert.Contains("Notice.IsOpen && Notice.Severity is InfoBarSeverity.Warning or InfoBarSeverity.Error", window,
            StringComparison.Ordinal);
        Assert.Contains("private bool OperationWorks => busy || sessionFlow.IsBusy;", window, StringComparison.Ordinal);
    }

    private static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " was not found.");
        var depth = 0;
        for (var i = source.IndexOf('{', start); i < source.Length; i++)
        {
            if (source[i] == '{')
                depth++;
            else if (source[i] == '}' && --depth == 0)
                return source[start..(i + 1)];
        }

        throw new InvalidOperationException(signature + " was unterminated.");
    }

    private static SessionStatusInput Status() => new(
        "UI smoke", false, ContainerInventoryState.Ready, null, false, SessionState.Unknown,
        SessionStatusOperation.None, false, false, false, false, true, true, true);

    private static FirstRunSetupInput Card(FirstRunSessionSetupState state) => new(
        FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, state, false, false);
}
