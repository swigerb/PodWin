using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The rules behind Switch to PodWin session that decide what the person confirms, when the old connection may close, and
// what the person is told afterwards (#336). Each is a pure function, so a wrong name, a missing proof, a notice for
// Cancel, or a missing Connect fails here instead of in front of a person.
public sealed class SessionSwitchRulesTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];
    private static readonly RuntimeSession connection = new(69, "UI smoke");
    private static readonly RuntimeSession held = new(70, "Held");
    private static readonly SessionCreationRequest chosen = new("Chosen", 2, 2048);
    private static readonly SessionCreationRequest kept = new("Kept", 4, 4096);

    private static ResourceStrings StringsFor(string locale)
    {
        var table = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);
        return new ResourceStrings(key => table.TryGetValue(key, out var value) ? value : "");
    }

    private static readonly ResourceStrings english = StringsFor("en-US");

    // ---- What the review names -----------------------------------------------------------------------------------

    [Fact]
    public void TheReviewNamesTheSessionThatEveryPlanUses()
    {
        // The three sessions have different names, so a review that names the wrong one can't pass.
        var create = SessionSwitchRules.Review(SessionSwitchPlan.Create, connection, chosen, kept, held);
        Assert.Equal("Chosen", create.PodWinSessionName);
        Assert.Same(chosen, create.Settings);
        Assert.Null(create.PodWinSession);

        var reopen = SessionSwitchRules.Review(SessionSwitchPlan.Reopen, connection, null, kept, held);
        Assert.Equal("Kept", reopen.PodWinSessionName);
        Assert.Same(kept, reopen.Settings);
        Assert.Null(reopen.PodWinSession);

        foreach (var plan in new[] { SessionSwitchPlan.Check, SessionSwitchPlan.UseRunning })
        {
            var holding = SessionSwitchRules.Review(plan, connection, chosen, kept, held);
            Assert.Equal("Held", holding.PodWinSessionName);
            Assert.Same(held, holding.PodWinSession);
            Assert.Null(holding.Settings);
        }

        foreach (var review in new[] { create, reopen })
            Assert.Same(connection, review.Connection);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => SessionSwitchRules.Review(SessionSwitchPlan.None, connection, chosen, kept, held));
    }

    [Fact]
    public void TheReviewTextNamesTheConnectionThatClosesAndTheSessionThatOpens()
    {
        var review = SessionSwitchRules.Review(SessionSwitchPlan.UseRunning, connection, null, null, held);

        var content = SessionConsentText.SwitchToPodWinSession(english, RuntimeChannel.Direct, review);

        // The lead is about the connection that closes. The PodWin session has its own field.
        Assert.StartsWith(
            "PodWin will close its connection to UI smoke, then connect to the PodWin session. " +
            "UI smoke keeps running with its containers.", content.Explanation, StringComparison.Ordinal);
        Assert.Contains("You stay connected to UI smoke until the PodWin session runs.", content.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Held", content.Explanation, StringComparison.Ordinal);
        Assert.Contains(content.Fields, field => field.Label == "Connection that closes" && field.Value == "UI smoke");
        Assert.Contains(content.Fields, field => field.Label == "PodWin session" && field.Value == "Held");
        Assert.Contains(content.Fields, field => field.Label == "PodWin session ID" && field.Value == "70");
    }

    [Theory]
    [InlineData("en-US", "WSLc may start its VM", "No containers will be created, started, stopped, or removed.")]
    [InlineData("de-DE", "WSLc kann seine VM starten und Systemressourcen verbrauchen.",
        "Es werden keine Container erstellt, gestartet, gestoppt oder entfernt.")]
    [InlineData("es-ES", "WSLc puede iniciar su VM y consumir recursos del sistema.",
        "No se creará, iniciará, detendrá ni eliminará ningún contenedor.")]
    [InlineData("fr-FR", "WSLc peut démarrer sa VM et consommer des ressources système.",
        "Aucun conteneur ne sera créé, démarré, arrêté ou supprimé.")]
    [InlineData("ja-JP", "WSLc が仮想マシンを起動し、システム リソースを使用する場合があります。",
        "コンテナーの作成、起動、停止、削除は行いません。")]
    public void TheReviewOfARunningSessionKeepsTheTwoSentencesOfTheConnectConsentItReplaces(
        string locale, string mayStartItsVm, string noContainersChange)
    {
        var strings = StringsFor(locale);
        var review = SessionSwitchRules.Review(SessionSwitchPlan.UseRunning, connection, null, null, held);

        var content = SessionConsentText.SwitchToPodWinSession(strings, RuntimeChannel.Direct, review);

        // These sentences are the ones that the Connect consent has always said.
        var connectConsent = strings.GetString("ShellConnectMessage");
        Assert.Contains(mayStartItsVm, connectConsent, StringComparison.Ordinal);
        Assert.Contains(noContainersChange, connectConsent, StringComparison.Ordinal);
        Assert.Contains(mayStartItsVm, content.Explanation, StringComparison.Ordinal);
        Assert.Contains(noContainersChange, content.Explanation, StringComparison.Ordinal);
    }

    // ---- When the old connection may close -----------------------------------------------------------------------

    // The review names "Held" in every plan, so a session with the same name is the reviewed one.
    private static SessionSwitchReview ReviewOf(SessionSwitchPlan plan) => SessionSwitchRules.Review(
        plan, connection, new("Held", 2, 2048), new("Held", 2, 2048), held);

    [Theory]
    [InlineData(SessionSwitchPlan.UseRunning, true, SessionState.Running, false, true)]
    [InlineData(SessionSwitchPlan.UseRunning, true, SessionState.Running, true, true)]
    [InlineData(SessionSwitchPlan.UseRunning, true, SessionState.Unknown, true, false)]
    [InlineData(SessionSwitchPlan.UseRunning, true, SessionState.Stopped, true, false)]
    [InlineData(SessionSwitchPlan.UseRunning, false, SessionState.Running, true, false)]
    [InlineData(SessionSwitchPlan.Check, true, SessionState.Running, true, true)]
    [InlineData(SessionSwitchPlan.Check, true, SessionState.Running, false, false)]
    [InlineData(SessionSwitchPlan.Check, true, SessionState.Unknown, true, false)]
    [InlineData(SessionSwitchPlan.Check, true, SessionState.Stopped, true, false)]
    [InlineData(SessionSwitchPlan.Check, false, SessionState.Running, true, false)]
    [InlineData(SessionSwitchPlan.Reopen, true, SessionState.Running, true, true)]
    [InlineData(SessionSwitchPlan.Reopen, true, SessionState.Running, false, false)]
    [InlineData(SessionSwitchPlan.Reopen, true, SessionState.Unknown, true, false)]
    [InlineData(SessionSwitchPlan.Create, true, SessionState.Running, true, true)]
    [InlineData(SessionSwitchPlan.Create, true, SessionState.Running, false, false)]
    [InlineData(SessionSwitchPlan.Create, true, SessionState.Stopped, true, false)]
    [InlineData(SessionSwitchPlan.Create, false, SessionState.Running, true, false)]
    public void OnlyAProvenRunMayCloseTheOldConnection(
        SessionSwitchPlan plan, bool hasTarget, SessionState state, bool flowFinished, bool proven)
    {
        var result = SessionSwitchRules.ProvenTarget(ReviewOf(plan), hasTarget ? held : null, state, flowFinished);

        Assert.Equal(proven ? held : null, result);
    }

    [Theory]
    [InlineData(SessionSwitchPlan.UseRunning)]
    [InlineData(SessionSwitchPlan.Check)]
    [InlineData(SessionSwitchPlan.Reopen)]
    [InlineData(SessionSwitchPlan.Create)]
    public void OnlyTheSessionThatTheReviewNamedMayCloseTheOldConnection(SessionSwitchPlan plan)
    {
        var review = ReviewOf(plan);

        // Another session that runs is not the one that the person agreed to.
        Assert.Null(SessionSwitchRules.ProvenTarget(review, new RuntimeSession(71, "Other"), SessionState.Running, true));
        Assert.Null(SessionSwitchRules.ProvenTarget(review, new RuntimeSession(70, "held"), SessionState.Running, true));
        Assert.Same(held, SessionSwitchRules.ProvenTarget(review, held, SessionState.Running, true));
    }

    [Theory]
    [InlineData(SessionSwitchPlan.UseRunning)]
    [InlineData(SessionSwitchPlan.Check)]
    public void AHeldSessionMustBeTheVerySessionThatTheReviewShowedNotOneWithTheSameName(SessionSwitchPlan plan)
    {
        var review = ReviewOf(plan);

        // The same name with another ID is another session.
        Assert.Null(SessionSwitchRules.ProvenTarget(review, new RuntimeSession(99, "Held"), SessionState.Running, true));
    }

    // ---- What the person is told afterwards ----------------------------------------------------------------------

    private static SessionSwitchNotice? Notice(
        SessionSwitchResult result, RuntimeSession? connectedNow, IUiStrings? strings = null) =>
        SessionSwitchNotices.For(result, connectedNow, strings ?? english, failure => "OTHER: " + failure.Message);

    [Theory]
    [InlineData(SessionSwitchOutcome.Switched)]
    [InlineData(SessionSwitchOutcome.Canceled)]
    public void ASwitchThatCompletedOrWasCanceledSaysNothingMore(SessionSwitchOutcome outcome)
    {
        Assert.Null(Notice(new(outcome, connection, held), connection));
        Assert.Null(Notice(new(outcome), null));
    }

    [Theory]
    [InlineData(SessionSwitchOutcome.NotOffered, "Switching to the PodWin session isn't available right now",
        "so PodWin changed nothing")]
    [InlineData(SessionSwitchOutcome.Changed, "changed while you were reviewing",
        "stopped before it changed anything")]
    public void ASwitchThatStoppedBeforeItDidAnythingSaysThatNothingWasChangedAndWhy(
        SessionSwitchOutcome outcome, string why, string nothingChanged)
    {
        var notice = Notice(new(outcome), connection)!;

        Assert.Equal("Nothing was switched", notice.Title);
        Assert.Contains(why, notice.Message, StringComparison.Ordinal);
        Assert.Contains(nothingChanged, notice.Message, StringComparison.Ordinal);
        // One way forward: the session controls always show what is offered now.
        Assert.Contains("Open the session controls in the title bar", notice.Message, StringComparison.Ordinal);
        Assert.Equal(SessionSwitchNoticeTone.Informational, notice.Tone);
        Assert.False(notice.OffersConnect);
    }

    [Fact]
    public void AFailureBeforeTheConnectionClosedNamesTheConnectionThatReallyExists()
    {
        var failure = new SessionSwitchPrepareException("PodWin could not confirm the outcome.");
        var result = new SessionSwitchResult(SessionSwitchOutcome.FailedBeforeClose, connection, null, failure);

        var still = Notice(result, connection)!;
        Assert.Equal("Couldn't switch to the PodWin session", still.Title);
        Assert.Equal("PodWin could not confirm the outcome. You are still connected to UI smoke.", still.Message);

        // The connection changed while the PodWin session was prepared: the old name would be wrong.
        var other = Notice(result, new RuntimeSession(81, "Other"))!;
        Assert.Equal("PodWin could not confirm the outcome. PodWin is connected to Other now.", other.Message);
        Assert.DoesNotContain("UI smoke", other.Message, StringComparison.Ordinal);

        var none = Notice(result, null)!;
        Assert.Equal("PodWin could not confirm the outcome. PodWin is not connected to any session now.", none.Message);
        Assert.DoesNotContain("UI smoke", none.Message, StringComparison.Ordinal);

        foreach (var notice in new[] { still, other, none })
        {
            Assert.Equal(SessionSwitchNoticeTone.Warning, notice.Tone);
            Assert.False(notice.OffersConnect);
        }
    }

    [Fact]
    public void AConnectionThatChangedWhilePreparingGetsItsOwnDetail()
    {
        var result = new SessionSwitchResult(
            SessionSwitchOutcome.FailedBeforeClose, connection, held, new SessionSwitchConnectionChangedException());

        var notice = Notice(result, new RuntimeSession(81, "Other"))!;

        Assert.Equal(
            "The connection changed while PodWin prepared the PodWin session, so PodWin did not switch. " +
            "PodWin is connected to Other now.", notice.Message);
    }

    [Fact]
    public void AFailureAfterTheConnectionClosedOffersToConnectAgainAndNothingElseDoes()
    {
        var closed = new SessionSwitchResult(
            SessionSwitchOutcome.FailedAfterClose, connection, held, new IOException("read failed"));

        var notice = Notice(closed, null)!;

        Assert.Equal("Connection to UI smoke closed", notice.Title);
        Assert.Contains("PodWin closed its connection to UI smoke", notice.Message, StringComparison.Ordinal);
        Assert.Contains("UI smoke was not stopped and keeps running.", notice.Message, StringComparison.Ordinal);
        Assert.Contains("OTHER: read failed", notice.Message, StringComparison.Ordinal);
        Assert.Contains("Choose Connect", notice.Message, StringComparison.Ordinal);
        Assert.Equal(SessionSwitchNoticeTone.Warning, notice.Tone);
        Assert.True(notice.OffersConnect);

        foreach (var outcome in Enum.GetValues<SessionSwitchOutcome>().Where(o => o != SessionSwitchOutcome.FailedAfterClose))
            Assert.False(Notice(new(outcome, connection, held, new IOException("x")), connection)?.OffersConnect ?? false,
                outcome.ToString());
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryNoticeIsCompleteInEveryLanguage(string locale)
    {
        var strings = StringsFor(locale);
        var other = new RuntimeSession(81, "Other");
        SessionSwitchResult[] results =
        [
            new(SessionSwitchOutcome.NotOffered),
            new(SessionSwitchOutcome.Changed),
            new(SessionSwitchOutcome.FailedBeforeClose, connection, null, new SessionSwitchPrepareException("DETAIL.")),
            new(SessionSwitchOutcome.FailedBeforeClose, connection, held, new SessionSwitchConnectionChangedException()),
            new(SessionSwitchOutcome.FailedAfterClose, connection, held, new SessionSwitchPrepareException("DETAIL."))
        ];
        foreach (var result in results)
        foreach (var now in new RuntimeSession?[] { null, connection, other })
        {
            var notice = Notice(result, now, strings)!;
            var shown = notice.Title + "\n" + notice.Message;
            Assert.True(notice.Title.Length > 3 && notice.Message.Length > 20, $"{locale} {result.Outcome}");
            Assert.DoesNotContain("SessionSwitch", shown, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\{\d\}", shown);
            if (result.Failure is SessionSwitchPrepareException)
                Assert.Contains("DETAIL.", notice.Message, StringComparison.Ordinal);
            if (result.Outcome == SessionSwitchOutcome.FailedBeforeClose && now == other)
                Assert.Contains("Other", notice.Message, StringComparison.Ordinal);
            if (result.Outcome == SessionSwitchOutcome.FailedBeforeClose && now == connection)
                Assert.Contains("UI smoke", notice.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AConnectThatArrivesWhileAnOperationRunsChangesNothingAndSaysSoInsteadOfReportingAFailure()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        var method = window.IndexOf("private async Task ConnectSessionAsync()", StringComparison.Ordinal);
        var busy = window.IndexOf("if (busy)", method, StringComparison.Ordinal);
        var notice = window.IndexOf("strings.GetString(\"ShellBusyTitle\")", busy, StringComparison.Ordinal);
        var target = window.IndexOf("if (!HasConnectTarget)", busy, StringComparison.Ordinal);
        Assert.True(method >= 0 && busy > method && notice > busy && target > notice,
            "The busy check comes first, and it says that nothing was changed.");
        var refusal = window[busy..target];
        Assert.DoesNotContain("ShowOperationFailureNotice", refusal, StringComparison.Ordinal);

        foreach (var locale in locales)
        {
            var strings = StringsFor(locale);
            Assert.True(strings.GetString("ShellBusyTitle").Length > 3, locale);
            Assert.True(strings.GetString("ShellBusyMessage").Length > 20, locale);
        }

        Assert.Equal("PodWin is busy", english.GetString("ShellBusyTitle"));
        Assert.Equal("Another operation is running, so PodWin changed nothing. Try again when it finishes.",
            english.GetString("ShellBusyMessage"));
    }

    [Fact]
    public void TheShellReportsTheSwitchThroughThePureMappingWithTheConnectionThatExistsNow()
    {
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Contains("SessionSwitchNotices.For(result, connectedSession, strings, SwitchFailureDetail)", window,
            StringComparison.Ordinal);
        // The one action that connects again is shown exactly when the notice offers it.
        var offers = window.IndexOf("if (notice.OffersConnect)", StringComparison.Ordinal);
        var shows = window.IndexOf("NoticeConnectPodWinSessionButton.Visibility = Visibility.Visible;", offers,
            StringComparison.Ordinal);
        Assert.True(offers >= 0 && shows > offers && shows - offers < 120,
            "The Connect button must be made visible by the branch that the notice's own flag selects.");
        // The window no longer decides which outcome says what.
        Assert.DoesNotContain("case SessionSwitchOutcome.", window, StringComparison.Ordinal);
    }

    // SetNotice shows a warning or an error and closes everything else. "Nothing was switched" is informational, so
    // without a line of its own the person who chose Switch saw nothing happen. The report asks SetNotice to open it, as
    // the notice of a Connect that came while PodWin was busy does, and only for a switch that has something to say: a
    // Cancel and a switch that completed return no notice and open nothing. Nothing sets IsOpen after SetNotice: a notice
    // that was open and was closed first made WinUI say "dismissed" and then "opened". An open notice stays open, and
    // SetNotice says the result that replaces it through the bar's peer.
    [Fact]
    public void NothingWasSwitchedOpensTheNoticeThroughSetNoticeSoAnOpenNoticeIsNeverClosedFirst()
    {
        var window = SourceTree.ReadCode(@"src\PodWin.App\MainWindow.xaml.cs");

        var set = window[window.IndexOf("private void SetNotice(", StringComparison.Ordinal)..];
        var opens = set.IndexOf("Notice.IsOpen = alwaysOpen", StringComparison.Ordinal);
        var says = set.IndexOf("if (wasOpen && Notice.IsOpen)", StringComparison.Ordinal);
        Assert.Matches(@"var wasOpen = Notice\.IsOpen;", set);
        Assert.Matches(
            @"Notice\.IsOpen = alwaysOpen \|\| severity is InfoBarSeverity\.Warning or InfoBarSeverity\.Error", set);
        Assert.True(opens > set.IndexOf("var wasOpen", StringComparison.Ordinal) && says > opens,
            "SetNotice remembers whether the notice was open, opens it once, and says a result that replaces an open one.");
        Assert.Matches(@"if \(wasOpen && Notice\.IsOpen\)\s*Controls\.InfoBarVoice\.SayChange\(", set);

        var start = window.IndexOf("private void ReportSwitchResult(", StringComparison.Ordinal);
        var report = window[start..window.IndexOf("\n    private ", start + 1, StringComparison.Ordinal)];
        Assert.Matches(
            @"is \{ \} notice\)\s*\{\s*SetNotice\([^;]*alwaysOpen: true\);\s*if \(notice\.OffersConnect\)", report);
        Assert.DoesNotMatch(@"Notice\.IsOpen\s*=", report);

        // The busy notice of Connect asks the same way.
        var raw = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.Matches(@"GetString\(""ShellBusyMessage""\),\s*alwaysOpen: true\);", raw);
        Assert.DoesNotMatch(@"GetString\(""ShellBusyMessage""\)\);\s*Notice\.IsOpen = true;", raw);
    }

    // The review showed these settings, so these run: not the ones that the kept record or the settings say by the time
    // the person has agreed. SessionJourneyTests run the real preparation over real storage. This pins what it can't:
    // the preparation has nothing to read the settings from, and the presenter hands it the review as it is.
    [Fact]
    public void ThePreparationRunsTheReviewedSettingsAndHasNothingToReadThemFromAgain()
    {
        var preparation = SourceTree.ReadCode(@"src\PodWin.App\Shell\SessionSwitchPreparation.cs");
        var presenter = SourceTree.ReadCode(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Matches(@"var request = review\.Settings \?\? throw new InvalidOperationException\(\);", preparation);
        Assert.Matches(@"sessionFlow\.CreateAsync\(request, Reviewed, cancellationToken\)", preparation);
        Assert.Matches(
            @"sessionFlow\.ReconnectAsync\(\s*review\.Settings \?\? throw new InvalidOperationException\(\), Reviewed, " +
            @"cancellationToken\)", preparation);
        Assert.DoesNotMatch(
            @"ISessionStorage|RetainedSessionRequestResolver|SettingsViewModel|CurrentOwnedSession|" +
            @"ReadRetainedSessionRequest|LegacyRequest", preparation);

        var port = presenter[presenter.IndexOf("public Task<RuntimeSession> PrepareAsync(", StringComparison.Ordinal)..];
        Assert.Matches(@"return presenter\.switchPreparation\.PrepareAsync\(review, cancellationToken\);", port);
        Assert.Matches(
            @"switchPreparation = new\(sessionFlow, \(request, token\) => settings\.SetOwnedSessionAsync\(request, token\)\);",
            presenter);
        Assert.DoesNotContain("PrepareSwitchTargetAsync", presenter, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSwitchTellsEveryPageToWaitFromTheAcceptedReviewUntilItEndsWhateverWayItEnds()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

        var prepare = presenter.IndexOf("public Task<RuntimeSession> PrepareAsync(", StringComparison.Ordinal);
        var begins = presenter.IndexOf("presenter.callbacks.SwitchingChanged(true);", prepare, StringComparison.Ordinal);
        var preparing = presenter.IndexOf("presenter.switchPreparation.PrepareAsync(", prepare, StringComparison.Ordinal);
        Assert.True(prepare >= 0 && begins > prepare && preparing > begins,
            "The pages wait from the moment that the review was accepted, before anything runs.");
        var run = presenter.IndexOf("result = await SessionSwitchFlow.RunAsync(", StringComparison.Ordinal);
        var finallyBlock = presenter.IndexOf("finally", run, StringComparison.Ordinal);
        var ends = presenter.IndexOf("callbacks.SwitchingChanged(false);", finallyBlock, StringComparison.Ordinal);
        Assert.True(run >= 0 && finallyBlock > run && ends > finallyBlock,
            "The wait ends in the finally block, so a failure or a cancel can't leave the pages waiting.");
        Assert.Contains("sessionSwitch.SetSwitching(switching);", window, StringComparison.Ordinal);
        Assert.Contains("viewModel.Networks.IsSwitching = switching;", window, StringComparison.Ordinal);
    }
}
