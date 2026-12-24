using PodWin.Core;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// The questions that PodWin asks anyway, and the one that it asks only while a shell is open (#338). With shells they
// keep every sentence that they had and add the one about the shells. Without shells they are what they were.
public sealed class OpenShellConfirmationTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeSession connected = new(71, "Other");
    private static readonly SessionCreationRequest request = new("alpha-7", 2, 2048);
    private static readonly ShellCounts one = new(1, 0);
    private static readonly ShellCounts several = new(2, 1);
    private const string containerId = "5555555555555555555555555555555555555555555555555555555555555555";

    // A shell of a session in the list: open once wslc runs, pending until then.
    private static OpenShellHandle Shell(OpenShellList list, RuntimeSession on, bool open)
    {
        var handle = list.Begin(on, containerId, "web");
        if (open)
            handle.Report(ShellLaunchState.Running);
        return handle;
    }

    [Theory]
    [InlineData(SessionState.Running)]
    [InlineData(SessionState.Stopped)]
    [InlineData(SessionState.Unknown)]
    public void ClosingPodWinKeepsEverySentenceOfTheOldQuestionAndAddsTheShells(SessionState state)
    {
        var plain = SessionConsentText.Exit(english, session, state);
        var withShells = SessionConsentText.Exit(english, session, state, several);

        Assert.Equal(plain.Explanation + "\n\n" + OpenShellText.Exit(english, several), withShells.Explanation);
        Assert.Equal((plain.Title, plain.PrimaryButton, plain.Tone), (withShells.Title, withShells.PrimaryButton, withShells.Tone));
        Assert.Equal(plain.Fields.AsEnumerable(), withShells.Fields.AsEnumerable());
        Assert.Equal("Cancel", plain.CloseButton);
        Assert.Equal("Keep PodWin open", withShells.CloseButton);
    }

    [Fact]
    public void WithoutShellsTheQuestionOfClosingPodWinIsExactlyWhatItWas()
    {
        Assert.Equal(SessionConsentText.Exit(english, session, SessionState.Running), SessionConsentText.Exit(english, session, SessionState.Running, ShellCounts.None));
        Assert.Equal(SessionConsentText.UnknownExit(english, request), SessionConsentText.UnknownExit(english, request, ShellCounts.None));
    }

    [Fact]
    public void AnUnknownOutcomeStillNamesTheShellsAndKeepsPodWinOpenByDefault()
    {
        var plain = SessionConsentText.UnknownExit(english, request);
        var withShells = SessionConsentText.UnknownExit(english, request, one);

        Assert.Equal(plain.Explanation + "\n\n" + OpenShellText.Exit(english, one), withShells.Explanation);
        Assert.Equal(plain.Fields.AsEnumerable(), withShells.Fields.AsEnumerable());
        Assert.Equal("Keep PodWin open", withShells.CloseButton);
        Assert.Equal(ConsentTone.Caution, withShells.Tone);
    }

    [Fact]
    public void ClosingPodWinWithOnlyShellsAsksOneShortQuestionAndKeepsPodWinOpenByDefault()
    {
        var content = SessionConsentText.ExitWithShells(english, several);

        Assert.Equal("Close PodWin while a shell is open?", content.Title);
        Assert.Empty(content.Fields);
        Assert.Equal(OpenShellText.Exit(english, several), content.Explanation);
        Assert.Equal("Close PodWin", content.PrimaryButton);
        Assert.Equal("Keep PodWin open", content.CloseButton);
        Assert.Equal(ConsentTone.Caution, content.Tone);
    }

    [Fact]
    public void EndingTheSessionSaysThatTheShellsEndWithIt()
    {
        var plain = SessionConsentText.Terminate(english, session);
        var withShells = SessionConsentText.Terminate(english, session, one);

        Assert.Equal(plain.Explanation + "\n\n1 shell is open or opening in this session. It ends when the session stops.", withShells.Explanation);
        Assert.Equal((plain.Title, plain.PrimaryButton, plain.CloseButton, plain.Tone), (withShells.Title, withShells.PrimaryButton, withShells.CloseButton, withShells.Tone));
    }

    [Fact]
    public void DisconnectingAsksWhileAShellIsOpenOrOpeningAndNamesWhatHappensToEach()
    {
        var content = SessionConsentText.Disconnect(english, session, several);

        Assert.Equal("Disconnect from PodWin?", content.Title);
        Assert.Equal(["PodWin", "70"], content.Fields.Select(field => field.Value));
        Assert.Equal(
            "2 shells are open. Disconnecting doesn't close them. They stay open and keep the session running. " +
            "1 shell is still opening. If you disconnect now, it may not open.",
            content.Explanation);
        Assert.Equal("Disconnect", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
        Assert.Equal(ConsentTone.Informational, content.Tone);
    }

    [Fact]
    public void SwitchingAwayNamesTheShellsOfTheConnectionThatCloses()
    {
        var plain = SessionConsentText.Switch(english, session, connected);
        var withShells = SessionConsentText.Switch(english, session, connected, one);
        var whileOpening = SessionConsentText.Switch(english, session, connected, new ShellCounts(0, 1));

        Assert.Equal(
            plain.Explanation + "\n\n1 shell is open. Disconnecting doesn't close it. It stays open and keeps the session running.",
            withShells.Explanation);
        Assert.Equal(
            plain.Explanation + "\n\n1 shell is still opening. If you disconnect now, it may not open.",
            whileOpening.Explanation);
        Assert.Equal((plain.Title, plain.PrimaryButton), (withShells.Title, withShells.PrimaryButton));
        Assert.Equal(plain.Fields.AsEnumerable(), withShells.Fields.AsEnumerable());
    }

    [Fact]
    public void DisconnectAsksNothingUntilAShellOfTheSessionThatClosesIsOpenOrOpening()
    {
        var list = new OpenShellList();

        Assert.Null(SessionConsentText.DisconnectQuestion(english, session, list));
        Assert.Null(SessionConsentText.DisconnectQuestion(english, null, list));

        using var opening = Shell(list, session, open: false);
        Assert.NotNull(SessionConsentText.DisconnectQuestion(english, session, list));
        Assert.Null(SessionConsentText.DisconnectQuestion(english, null, list));
    }

    [Fact]
    public void ADisconnectQuestionNamesTheOpenShellsAndTheOnesThatAreStillOpeningOfThatSessionOnly()
    {
        var list = new OpenShellList();
        using var open1 = Shell(list, session, open: true);
        using var open2 = Shell(list, session, open: true);
        using var opening = Shell(list, session, open: false);
        using var elsewhere = Shell(list, connected, open: true);

        var question = SessionConsentText.DisconnectQuestion(english, session, list)!;

        Assert.Equal(SessionConsentText.Disconnect(english, session, new ShellCounts(2, 1)), question);
        Assert.Equal(
            "2 shells are open. Disconnecting doesn't close them. They stay open and keep the session running. " +
            "1 shell is still opening. If you disconnect now, it may not open.",
            question.Explanation);
        Assert.Equal("Cancel", question.CloseButton);
        Assert.Equal("Disconnect", question.PrimaryButton);
    }

    [Theory]
    [InlineData(1, 0, "1 shell is open. Disconnecting doesn't close it. It stays open and keeps the session running.")]
    [InlineData(0, 1, "1 shell is still opening. If you disconnect now, it may not open.")]
    public void ADisconnectQuestionForOneShellStillAsksWhetherItIsOpenOrOnlyOpening(int open, int opening, string text)
    {
        var list = new OpenShellList();
        using var shell = Shell(list, session, open: open == 1);

        Assert.Equal(text, SessionConsentText.DisconnectQuestion(english, session, list)!.Explanation);
        Assert.Equal(new ShellCounts(open, opening), list.CountsIn(session));
    }

    [Fact]
    public void ShellsOfAnotherSessionNeverMakeDisconnectAsk()
    {
        var list = new OpenShellList();
        using var elsewhere = Shell(list, connected, open: true);
        using var elsewhereOpening = Shell(list, connected, open: false);

        Assert.Null(SessionConsentText.DisconnectQuestion(english, session, list));
    }

    [Fact]
    public void ADisconnectQuestionGoesAwayWhenTheShellsEnded()
    {
        var list = new OpenShellList();
        var shell = Shell(list, session, open: true);
        Assert.NotNull(SessionConsentText.DisconnectQuestion(english, session, list));

        shell.End();

        Assert.Null(SessionConsentText.DisconnectQuestion(english, session, list));
    }

    [Fact]
    public void ChoosingASessionWhileAnotherIsConnectedIsASwitchThatNamesTheShellsOfTheSessionThatCloses()
    {
        var list = new OpenShellList();
        using var open = Shell(list, connected, open: true);
        using var opening = Shell(list, connected, open: false);
        using var elsewhere = Shell(list, session, open: true);

        var review = SessionConsentText.ConnectOrSwitch(english, session, connected, list);

        Assert.Equal(SessionConsentText.Switch(english, session, connected, new ShellCounts(1, 1)), review);
        Assert.EndsWith(
            "\n\n1 shell is open. Disconnecting doesn't close it. It stays open and keeps the session running. " +
            "1 shell is still opening. If you disconnect now, it may not open.",
            review.Explanation);
        Assert.NotEqual(SessionConsentText.Switch(english, session, connected).Explanation, review.Explanation);
    }

    [Fact]
    public void ASwitchSaysNothingAboutShellsThatAreNotInTheSessionThatCloses()
    {
        var list = new OpenShellList();
        using var inTheTarget = Shell(list, session, open: true);
        using var inTheTargetOpening = Shell(list, session, open: false);

        var review = SessionConsentText.ConnectOrSwitch(english, session, connected, list);

        Assert.Equal(SessionConsentText.Switch(english, session, connected), review);
        Assert.DoesNotContain("shell", review.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConnectingWithNothingConnectedOrToTheSameSessionIsThePlainConnectWhateverShellsExist()
    {
        var list = new OpenShellList();
        using var open = Shell(list, session, open: true);
        using var elsewhere = Shell(list, connected, open: true);

        Assert.Equal(SessionConsentText.Connect(english, session), SessionConsentText.ConnectOrSwitch(english, session, null, list));
        Assert.Equal(SessionConsentText.Connect(english, session), SessionConsentText.ConnectOrSwitch(english, session, session, list));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("restart")]
    [InlineData("delete")]
    public void StoppingRestartingOrDeletingAContainerNamesTheShellsInItAndNothingElseChanges(string action)
    {
        var row = new ContainerSummary(containerId, "web", "example:latest", "running", "Up", "");
        Func<ShellCounts, ContainerMutationPrompt> build = shells => action switch
        {
            "stop" => ContainerMutationConsentText.Stop(english, session, row, shells),
            "restart" => ContainerMutationConsentText.Restart(english, session, row, shells),
            _ => ContainerMutationConsentText.Remove(english, session, row, shells)
        };

        var plain = build(ShellCounts.None);
        var withShells = build(several);

        Assert.Equal(
            plain.Content.Explanation + "\n\n3 shells are open or opening in this container. They end when the container stops.",
            withShells.Content.Explanation);
        Assert.Equal(
            (plain.Content.Title, plain.Content.PrimaryButton, plain.Content.CloseButton, plain.ShowForce, plain.ShowRemoveVolumes),
            (withShells.Content.Title, withShells.Content.PrimaryButton, withShells.Content.CloseButton, withShells.ShowForce, withShells.ShowRemoveVolumes));
        Assert.Equal(plain.Content.Fields.AsEnumerable(), withShells.Content.Fields.AsEnumerable());
    }

    [Fact]
    public void StartingAStoppedContainerNeverMentionsShells()
    {
        var row = new ContainerSummary(containerId, "web", "example:latest", "exited", "Exited", "");

        var prompt = ContainerMutationConsentText.Start(english, session, row);

        Assert.DoesNotContain("shell", prompt.Content.Explanation, StringComparison.OrdinalIgnoreCase);
    }
}
