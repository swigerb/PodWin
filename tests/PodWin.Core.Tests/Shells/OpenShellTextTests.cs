using PodWin.Core;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

public sealed class OpenShellTextTests
{
    private static readonly IUiStrings english = LocalizationTests.English;
    private static readonly RuntimeSession session = new(70, "PodWin");
    private const string fullId = "5555555555555555555555555555555555555555555555555555555555555555";

    [Fact]
    public void TheNameOfAContainerIsCleanedAndFallsBackToItsShortId()
    {
        Assert.Equal("web", OpenShellText.DisplayName("web", fullId));
        Assert.Equal(fullId[..12], OpenShellText.DisplayName(null, fullId));
        Assert.Equal(fullId[..12], OpenShellText.DisplayName("  \t ", fullId));
        Assert.Equal("a b c", OpenShellText.DisplayName("a\r\nb\u0007c", fullId));
    }

    [Theory]
    [InlineData("\u202Eevil")]
    [InlineData("a\u2028b")]
    [InlineData("a\u2029b")]
    [InlineData("a\u200Eb")]
    public void CharactersThatChangeTheLookOfATextBecomeSpaces(string value)
    {
        var clean = OpenShellText.Clean(value);

        Assert.DoesNotContain(clean, char.IsControl);
        Assert.DoesNotMatch("[\u2028\u2029\u200E\u202E]", clean);
    }

    [Fact]
    public void ALongNameIsCutAtAWholeCharacterAndMarkedAsCut()
    {
        var name = string.Concat(Enumerable.Repeat("\U0001F600", 150));

        var clean = OpenShellText.Clean(name);

        Assert.Equal(string.Concat(Enumerable.Repeat("\U0001F600", 100)) + "…", clean);
    }

    [Fact]
    public void EachReasonHasItsOwnWordsAndNothingIsSaidWhenTheActionIsNotOffered()
    {
        var reasons = Enum.GetValues<ShellUnavailableReason>()
            .Where(reason => reason is not (ShellUnavailableReason.None or ShellUnavailableReason.Hidden)).ToArray();

        var texts = reasons.Select(reason => OpenShellText.Reason(english, reason)).ToArray();

        Assert.All(texts, text => Assert.NotEmpty(text));
        Assert.Equal(texts.Length, texts.Distinct().Count());
        Assert.Equal("", OpenShellText.Reason(english, ShellUnavailableReason.None));
        Assert.Equal("", OpenShellText.Reason(english, ShellUnavailableReason.Hidden));
        Assert.Equal(
            "Open shell is unavailable: The processor architecture could not be recognized.",
            OpenShellText.Reason(english, ShellUnavailableReason.Capability, "The processor architecture could not be recognized."));
    }

    [Theory]
    [InlineData(ShellUnavailableReason.NotRunning, "Open shell needs a running container.")]
    [InlineData(ShellUnavailableReason.NotPodWinSession, "Open shell needs the connected PodWin session.")]
    [InlineData(ShellUnavailableReason.WslcVersion, "Open shell needs WSLc client and runtime 3.1.0 or later.")]
    [InlineData(ShellUnavailableReason.TerminalMissing, "Windows Terminal isn't installed. Get it from the Microsoft Store.")]
    [InlineData(ShellUnavailableReason.TerminalAliasOff, "Turn on the wt.exe app execution alias in Windows Settings.")]
    public void TheReasonsThatPeopleActOnAreSaidPlainly(ShellUnavailableReason reason, string expected) =>
        Assert.Equal(expected, OpenShellText.Reason(english, reason));

    [Theory]
    [InlineData(ShellLaunchReason.None, ShellUnavailableReason.None)]
    [InlineData(ShellLaunchReason.BrokerNotPackaged, ShellUnavailableReason.BrokerMissing)]
    [InlineData(ShellLaunchReason.BrokerAliasMissing, ShellUnavailableReason.BrokerAliasOff)]
    [InlineData(ShellLaunchReason.BrokerPathUnsafe, ShellUnavailableReason.BrokerPath)]
    [InlineData(ShellLaunchReason.TerminalMissing, ShellUnavailableReason.TerminalMissing)]
    [InlineData(ShellLaunchReason.TerminalAliasOff, ShellUnavailableReason.TerminalAliasOff)]
    [InlineData(ShellLaunchReason.PipeUnavailable, ShellUnavailableReason.Capability)]
    public void AMissingPrerequisiteBecomesTheReasonThatNamesIt(ShellLaunchReason prerequisite, ShellUnavailableReason expected) =>
        Assert.Equal(expected, OpenShellText.FromPrerequisite(prerequisite));

    [Fact]
    public void TheReviewNamesTheSessionTheContainerItsFullIdAndWhoTheShellRunsAs()
    {
        var content = OpenShellText.Review(english, session, "web", fullId, "app");

        Assert.Equal("Open a shell in web?", content.Title);
        Assert.Equal(
            [english.GetString("ConsentFieldSession"), english.GetString("ContainersActionFieldContainer"), "Full ID", "Runs as"],
            content.Fields.Select(field => field.Label));
        Assert.Equal(["PodWin", "web", fullId, "app"], content.Fields.Select(field => field.Value));
        Assert.Equal([false, false, true, false], content.Fields.Select(field => field.Monospace));
        Assert.Equal("Open shell", content.PrimaryButton);
        Assert.Equal("Cancel", content.CloseButton);
        Assert.Equal(ConsentTone.Caution, content.Tone);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AContainerWithoutAUserRunsTheShellAsRoot(string? user) =>
        Assert.Equal("root (the default)", OpenShellText.RunsAs(english, user));

    [Fact]
    public void TheUserOfTheContainerIsShownAsOneCleanLine() =>
        Assert.Equal("1000 : 1000", OpenShellText.RunsAs(english, "1000\r\n:\u00071000"));

    [Fact]
    public void TheReviewSaysWhatAShellCanChangeThatClosingTheWindowKeepsTheContainerAndWhatTerminalKeeps()
    {
        var paragraphs = OpenShellText.Review(english, session, "web", fullId, null).Explanation.Split("\n\n");

        Assert.Equal(4, paragraphs.Length);
        Assert.Contains("read and change data in this container", paragraphs[0]);
        Assert.Contains("secrets", paragraphs[0]);
        Assert.Contains("Windows folders that are mounted in it", paragraphs[0]);
        Assert.Contains("Closing the window doesn't stop the container", paragraphs[1]);
        Assert.Contains("Programs that you started in the shell may keep running", paragraphs[1]);
        Assert.Contains("If you close PodWin first, the session keeps running until this shell ends", paragraphs[2]);
        Assert.Contains("Windows Terminal may keep its own history", paragraphs[3]);
        Assert.Contains("PodWin doesn't record what you type or see", paragraphs[3]);
    }

    [Fact]
    public void TheTextsOfTheTerminalWindowCarryTheNamesAndThePathAndNothingElse()
    {
        var texts = OpenShellText.BrokerTexts(english, "web", "PodWin", "/bin/bash");

        Assert.Equal("PodWin shell: container web in session PodWin", texts.Banner);
        Assert.Equal("The shell didn't start. This image may not have /bin/bash.", texts.ShellNotFound);
        Assert.Contains("wslc.exe", texts.StartFailed);
        Assert.Equal("Press Enter to close this window.", texts.PressEnter);
        Assert.True(ShellInput.IsValid(texts));
        Assert.StartsWith("The shell wasn't opened.", OpenShellText.DeclinedText(english));
    }

    [Fact]
    public void TheStatusLineIsOneShortSentence() =>
        Assert.Equal("Opening shell…", OpenShellText.OpeningStatus(english));

    public static TheoryData<ShellLaunchState, ShellLaunchReason, OperationResult, string, bool> Results()
    {
        var data = new TheoryData<ShellLaunchState, ShellLaunchReason, OperationResult, string, bool>();
        data.Add(ShellLaunchState.Opened, ShellLaunchReason.None, OperationResult.Succeeded, "Shell opened for web", true);
        data.Add(ShellLaunchState.Ended, ShellLaunchReason.None, OperationResult.NotStarted,
            "The shell for web ended or was detached", false);
        data.Add(ShellLaunchState.ShellNotFound, ShellLaunchReason.None, OperationResult.Failed, "The shell didn't start", true);
        data.Add(ShellLaunchState.StartFailed, ShellLaunchReason.None, OperationResult.Failed, "The shell didn't start", true);
        data.Add(ShellLaunchState.ConnectionLost, ShellLaunchReason.None, OperationResult.NeedsAttention,
            "PodWin lost contact with the shell window for web", true);
        data.Add(ShellLaunchState.Abandoned, ShellLaunchReason.None, OperationResult.NeedsAttention,
            "PodWin lost contact with the shell window for web", true);
        data.Add(ShellLaunchState.NoBroker, ShellLaunchReason.None, OperationResult.NeedsAttention, "The shell wasn't opened", true);
        data.Add(ShellLaunchState.TerminalNotStarted, ShellLaunchReason.None, OperationResult.Failed, "The shell wasn't opened", true);
        data.Add(ShellLaunchState.ElevationDiffers, ShellLaunchReason.None, OperationResult.NeedsAttention, "The shell wasn't opened", true);
        data.Add(ShellLaunchState.Refused, ShellLaunchReason.ImageDiffers, OperationResult.Failed, "The shell wasn't opened", true);
        data.Add(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged, OperationResult.NeedsAttention, "The shell wasn't opened", true);
        data.Add(ShellLaunchState.Cancelled, ShellLaunchReason.None, OperationResult.NotStarted, "The shell wasn't opened", true);
        data.Add(ShellLaunchState.Unavailable, ShellLaunchReason.TerminalMissing, OperationResult.NeedsAttention, "The shell wasn't opened", true);
        return data;
    }

    [Theory]
    [MemberData(nameof(Results))]
    public void EveryEndStateHasAResultThatSaysOnlyWhatPodWinSaw(
        ShellLaunchState state, ShellLaunchReason reason, OperationResult result, string title, bool nothingChanged)
    {
        var report = OpenShellText.Report(english, new ShellLaunchResult(state, reason), "web", "/bin/sh");

        Assert.NotNull(report);
        Assert.Equal(result, report.Result);
        Assert.Equal(title, report.Title);
        Assert.Equal(nothingChanged, report.NothingChanged);
        Assert.False(report.Title.EndsWith('.'), "A title has no final period.");
        Assert.DoesNotContain("Windows Terminal", report.Title);
    }

    [Fact]
    public void EveryStateIsMappedAndOnlyThePendingOnesHaveNoResultYet()
    {
        foreach (var state in Enum.GetValues<ShellLaunchState>())
        {
            var report = OpenShellText.Report(english, new ShellLaunchResult(state), "web", "/bin/sh");

            if (state is ShellLaunchState.Pending or ShellLaunchState.Running)
                Assert.Null(report);
            else
                Assert.False(string.IsNullOrEmpty(report?.Title), $"{state} has no result text.");
        }
    }

    [Fact]
    public void AShellThatOpenedIsNotSaidToBeInWindowsTerminal()
    {
        var report = OpenShellText.Report(english, new ShellLaunchResult(ShellLaunchState.Opened), "web", "/bin/sh")!;

        Assert.Equal("Shell opened for web", report.Title);
        Assert.Equal("", report.Detail);
    }

    [Fact]
    public void ASessionOrContainerThatChangedIsNotTheSameAsOneThatCouldNotBeConfirmed()
    {
        var changed = OpenShellText.Report(
            english, new ShellLaunchResult(ShellLaunchState.Declined, ShellLaunchReason.ContainerChanged), "web", "/bin/sh")!;
        var unconfirmed = OpenShellText.Report(
            english, new ShellLaunchResult(ShellLaunchState.Declined, ShellLaunchReason.NotConfirmed), "web", "/bin/sh")!;

        Assert.Equal("The container or the connection changed. Refresh the list and try again.", changed.Detail);
        Assert.Equal("PodWin couldn't confirm that the container is still the one you reviewed.", unconfirmed.Detail);
    }

    [Fact]
    public void TheElevationResultDoesNotSayWhichSideRunsAsAdministrator()
    {
        var detail = OpenShellText.Report(english, new ShellLaunchResult(ShellLaunchState.ElevationDiffers), "web", "/bin/sh")!.Detail;

        Assert.Contains("don't have the same rights", detail);
        Assert.Contains("Check whether one of them runs as administrator", detail);
        Assert.DoesNotContain("PodWin runs as", detail);
        Assert.DoesNotContain("terminal window runs as", detail);
    }

    [Theory]
    [InlineData(ShellLaunchReason.InvalidRequest, "PodWin couldn't prepare the request.")]
    [InlineData(ShellLaunchReason.UnexpectedFailure, "PodWin couldn't prepare the request.")]
    [InlineData(ShellLaunchReason.ImageDiffers, "PodWin couldn't verify the program in the terminal window")]
    public void ARefusalSaysWhetherPodWinCouldNotPrepareOrCouldNotVerify(ShellLaunchReason reason, string expected) =>
        Assert.Contains(expected, OpenShellText.Report(
            english, new ShellLaunchResult(ShellLaunchState.Refused, reason), "web", "/bin/sh")!.Detail);

    [Fact]
    public void AShellThatWasNotFoundNamesThePathAndAStartFailureSaysThatTheTerminalShowsWhy()
    {
        var notFound = OpenShellText.Report(english, new ShellLaunchResult(ShellLaunchState.ShellNotFound), "web", "/bin/bash")!;
        var failed = OpenShellText.Report(english, new ShellLaunchResult(ShellLaunchState.StartFailed), "web", "/bin/bash")!;

        Assert.Equal("This image may not have /bin/bash.", notFound.Detail);
        Assert.Equal("The terminal window shows why.", failed.Detail);
        Assert.DoesNotContain("/bin/bash", failed.Detail);
    }

    [Fact]
    public void AStoppedContainerIsAddedOnlyWhenPodWinReadThatItIsStopped()
    {
        var failed = new ShellLaunchResult(ShellLaunchState.StartFailed);

        Assert.Equal("The terminal window shows why.", OpenShellText.Report(english, failed, "web", "/bin/sh")!.Detail);
        Assert.Equal(
            "The terminal window shows why. The container isn't running.",
            OpenShellText.Report(english, failed, "web", "/bin/sh", containerStopped: true)!.Detail);
    }

    [Theory]
    [InlineData(ShellLaunchState.ConnectionLost)]
    [InlineData(ShellLaunchState.Abandoned)]
    public void ALostShellSaysThatTheShellAndItsProgramsMayKeepRunning(ShellLaunchState state)
    {
        var report = OpenShellText.Report(english, new ShellLaunchResult(state), "web", "/bin/sh")!;

        Assert.Equal("The shell and programs started in it may keep running.", report.Detail);
        Assert.Equal(OperationResult.NeedsAttention, report.Result);
    }

    [Fact]
    public void TheEndOfAShellSaysThatProgramsMayKeepRunning()
    {
        var report = OpenShellText.Report(english, new ShellLaunchResult(ShellLaunchState.Ended), "web", "/bin/sh")!;

        Assert.Equal("Programs started in it may keep running.", report.Detail);
        Assert.False(report.MayHaveChanged);
    }

    [Fact]
    public void ThePathOfTheShellIsCleanedBeforeItIsShown()
    {
        var report = OpenShellText.Report(
            english, new ShellLaunchResult(ShellLaunchState.ShellNotFound), "web", "/bin/sh\r\n\u202E")!;

        Assert.Equal("This image may not have /bin/sh.", report.Detail);
    }

    [Fact]
    public void ANotOpenedBannerSaysThatNothingWasStarted()
    {
        var report = OpenShellText.NotOpened(english, "ContainerShellDetailNotRead");

        Assert.Equal("The shell wasn't opened", report.Title);
        Assert.Equal(OperationResult.Failed, report.Result);
        Assert.True(report.NothingChanged);
        Assert.Contains("Nothing was started in the container", report.Detail);
        Assert.Equal(
            "Open shell needs a running container.",
            OpenShellText.NotOpened(english, ShellUnavailableReason.NotRunning).Detail);
    }

    [Theory]
    [InlineData(1, 0, "1 shell is still open. If you close PodWin now, the session keeps running until the shell ends. Then the session and all its containers stop.")]
    [InlineData(3, 0, "3 shells are still open. If you close PodWin now, the session keeps running until the shells end. Then the session and all its containers stop.")]
    [InlineData(0, 1, "1 shell is still opening. If you close PodWin now, the session may keep running until the shell ends. Then the session and all its containers stop.")]
    [InlineData(0, 2, "2 shells are still opening. If you close PodWin now, the session may keep running until the shells end. Then the session and all its containers stop.")]
    public void ClosingPodWinSaysWhatHappensToTheSessionWhileAShellIsOpenOrOpening(int open, int opening, string expected) =>
        Assert.Equal(expected, OpenShellText.Exit(english, new ShellCounts(open, opening)));

    [Fact]
    public void ClosingPodWinWithShellsInBothStatesSaysBothAndNoShellsSaysNothing()
    {
        var both = OpenShellText.Exit(english, new ShellCounts(2, 1));

        Assert.Equal(
            OpenShellText.Exit(english, new ShellCounts(2, 0)) + " " + OpenShellText.Exit(english, new ShellCounts(0, 1)),
            both);
        Assert.Equal("", OpenShellText.Exit(english, ShellCounts.None));
    }

    [Fact]
    public void ThePendingShellCountsAsOpenInTheQuestionsThatAreAboutTheSessionAndTheContainer()
    {
        var counts = new ShellCounts(Open: 1, Opening: 2);

        Assert.StartsWith("3 shells are open or opening in this session.", OpenShellText.Terminate(english, counts));
        Assert.StartsWith("3 shells are open or opening in this container.", OpenShellText.Container(english, counts));
    }

    [Theory]
    [InlineData(1, 0, "1 shell is open. Disconnecting doesn't close it. It stays open and keeps the session running.")]
    [InlineData(3, 0, "3 shells are open. Disconnecting doesn't close them. They stay open and keep the session running.")]
    [InlineData(0, 1, "1 shell is still opening. If you disconnect now, it may not open.")]
    [InlineData(0, 2, "2 shells are still opening. If you disconnect now, they may not open.")]
    public void DisconnectingSaysWhatHappensToAnOpenShellAndToOneThatIsStillOpening(int open, int opening, string expected) =>
        Assert.Equal(expected, OpenShellText.Disconnect(english, new ShellCounts(open, opening)));

    [Fact]
    public void DisconnectingWithShellsInBothStatesSaysBothAndNeverPromisesAnOpeningShellStaysOpen()
    {
        var both = OpenShellText.Disconnect(english, new ShellCounts(2, 1));
        var openingOnly = OpenShellText.Disconnect(english, new ShellCounts(0, 2));

        Assert.Equal(
            OpenShellText.Disconnect(english, new ShellCounts(2, 0)) + " " + OpenShellText.Disconnect(english, new ShellCounts(0, 1)),
            both);
        Assert.DoesNotContain("stay", openingOnly, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("may not open", openingOnly);
        Assert.Equal("", OpenShellText.Disconnect(english, ShellCounts.None));
    }

    [Fact]
    public void OneShellGetsTheSingularInEveryQuestion()
    {
        var one = new ShellCounts(1, 0);

        Assert.Equal("1 shell is open or opening in this session. It ends when the session stops.", OpenShellText.Terminate(english, one));
        Assert.Equal("1 shell is open or opening in this container. It ends when the container stops.", OpenShellText.Container(english, one));
        Assert.Equal(
            "1 shell is open. Disconnecting doesn't close it. It stays open and keeps the session running.",
            OpenShellText.Disconnect(english, one));
    }

    [Fact]
    public void WithoutShellsNoQuestionGainsASentence()
    {
        Assert.Equal("", OpenShellText.Terminate(english, ShellCounts.None));
        Assert.Equal("", OpenShellText.Container(english, ShellCounts.None));
        Assert.Equal("", OpenShellText.Disconnect(english, ShellCounts.None));
        Assert.Equal("Existing.", OpenShellText.Append("Existing.", ""));
        Assert.Equal("Existing.\n\nMore.", OpenShellText.Append("Existing.", "More."));
    }
}
