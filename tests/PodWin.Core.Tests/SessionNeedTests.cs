using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Pull, Load, and Run read one answer to "why can't I use this connection": one reason in the person's language and at
// most one action, which always has a label and an accessible name (#336). These tests walk every state that can be
// reached, and then prove the text of every answer in every shipped language.
public sealed class SessionNeedTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static ResourceStrings StringsFor(string locale)
    {
        var table = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);
        return new ResourceStrings(key => table.TryGetValue(key, out var value) ? value : "");
    }

    private static SessionStatusInput Input(
        string? connected = "PodWin",
        bool owned = true,
        bool hasTarget = true,
        SessionState state = SessionState.Running,
        SessionStatusOperation operation = SessionStatusOperation.None,
        bool unknown = false,
        bool failed = false,
        bool discoveryInProgress = false,
        bool discoveryFailed = false,
        bool runtimeReady = true,
        bool supported = true,
        RetainedSessionProbeResult retained = RetainedSessionProbeResult.None,
        SessionSetupHold hold = SessionSetupHold.None,
        bool probeInFlight = false,
        bool probeFailed = false) =>
        new(connected, connected is not null && owned, ContainerInventoryState.Unknown, connected,
            hasTarget, state, operation, unknown, failed, discoveryInProgress, discoveryFailed, runtimeReady, true,
            supported, retained, false, probeInFlight, probeFailed, hold);

    // Every combination of the inputs that decide the answer.
    private static IEnumerable<(SessionStatusInput Input, bool Switching)> EveryState()
    {
        foreach (var connected in new string?[] { null, "UI smoke" })
        foreach (var owned in new[] { false, true })
        foreach (var hasTarget in new[] { false, true })
        foreach (var state in Enum.GetValues<SessionState>())
        foreach (var operation in Enum.GetValues<SessionStatusOperation>())
        foreach (var unknown in new[] { false, true })
        foreach (var failed in new[] { false, true })
        foreach (var discoveryInProgress in new[] { false, true })
        foreach (var discoveryFailed in new[] { false, true })
        foreach (var runtimeReady in new[] { false, true })
        foreach (var supported in new[] { false, true })
        foreach (var retained in Enum.GetValues<RetainedSessionProbeResult>())
        foreach (var hold in Enum.GetValues<SessionSetupHold>())
        foreach (var switching in new[] { false, true })
            yield return (Input(connected, owned, hasTarget, state, operation, unknown, failed,
                discoveryInProgress, discoveryFailed, runtimeReady, supported, retained, hold), switching);
    }

    [Fact]
    public void NoReachableStateShowsAButtonWithoutALabelAndAName()
    {
        var model = new SessionSwitchViewModel(StringsFor("en-US"));
        var outcomes = new HashSet<string>();
        var count = 0;
        foreach (var (input, switching) in EveryState())
        {
            model.SetSwitching(switching);
            model.Update(input);
            count++;
            outcomes.Add($"{model.Need}/{model.Action}");

            var broken =
                model.IsBarVisible != (model.Need != SessionNeed.None) ? "the bar must show exactly when something stands in the way" :
                model.Reason.Length > 0 != model.IsBarVisible ? "a reason must exist exactly when the bar shows" :
                model.BarMessage != model.Reason ? "the bar and the entry points must read one reason" :
                model.PullMessage.Length == 0 ? "the Pull dialog must always have a text" :
                !model.PullName.Contains(model.PullMessage, StringComparison.Ordinal)
                    ? "the Pull dialog's bar must carry its reason in its accessible name" :
                model.HasAction != (model.Action != SessionSwitchAction.None) ? "HasAction must follow Action" :
                model.HasAction != (model.ActionText.Length > 0) ? "a button must have a label" :
                model.HasAction != (model.ActionName.Length > 0) ? "a button must have an accessible name" :
                model.Action == SessionSwitchAction.Switch &&
                    (model.Need != SessionNeed.AnotherProgram || model.Plan == SessionSwitchPlan.None)
                    ? "the switch is only for another program's session, and only while it is offered" :
                model.Need == SessionNeed.Working && model.HasAction ? "while PodWin works there is nothing to choose" :
                null;
            if (broken is not null)
                Assert.Fail($"{broken}: {model.Need}/{model.Action}, switching={switching}, {input}");
        }

        Assert.True(count > 100_000, "The walk must cover the states, not a sample.");
        // A new kind of answer needs its own text, so it has to be added here on purpose.
        Assert.Equal(
            ["AnotherProgram/OpenSessionControls", "AnotherProgram/Switch", "None/None",
                "NotConfirmed/OpenSessionControls", "Working/None"],
            outcomes.OrderBy(outcome => outcome, StringComparer.Ordinal).ToArray());
    }

    public static TheoryData<string> Locales() => new(locales);

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryAnswerHasItsOwnTextAndNamedActionInEveryLanguage(string locale)
    {
        var strings = StringsFor(locale);
        var model = new SessionSwitchViewModel(strings);
        var answers = new Dictionary<string, SessionStatusInput>
        {
            ["AnotherProgram/Switch"] = Input(owned: false),
            ["AnotherProgram/OpenSessionControls"] = Input(owned: false, discoveryFailed: true),
            ["NotConfirmed/OpenSessionControls"] = Input(state: SessionState.Unknown),
            ["Working/None"] = Input(operation: SessionStatusOperation.Checking)
        };
        var reasons = new HashSet<string>();
        foreach (var (name, input) in answers)
        {
            model.Update(input);
            Assert.Equal(name, $"{model.Need}/{model.Action}");
            Assert.True(model.Reason.Length > 20, $"{locale} {name}: the reason is missing or only a key.");
            Assert.DoesNotContain("SessionNeed", model.Reason, StringComparison.Ordinal);
            reasons.Add(model.Reason);
            if (!model.HasAction)
                continue;
            Assert.DoesNotContain("SessionSwitch", model.ActionText, StringComparison.Ordinal);
            Assert.DoesNotContain("SessionSwitch", model.ActionName, StringComparison.Ordinal);
            Assert.True(model.ActionText.Length > 3 && model.ActionName.Length > 3, $"{locale} {name}");
        }

        // The two causes that have an action each say their own thing, and so does working.
        Assert.Equal(3, reasons.Count);
        model.Update(Input());
        Assert.True(model.PullMessage.Length > 20 && !model.PullMessage.StartsWith("ImagePull", StringComparison.Ordinal),
            $"{locale}: the Pull dialog's busy text is missing.");
        Assert.DoesNotContain(model.PullMessage, reasons);
        // The bar of the Pull dialog opens with the dialog, so its name is what a screen reader reads: the title of the
        // bar, then the reason, in this language and not a key or a placeholder.
        foreach (var input in answers.Values.Append(Input()))
        {
            model.Update(input);
            Assert.EndsWith(model.PullMessage, model.PullName, StringComparison.Ordinal);
            Assert.True(model.PullName.Length > model.PullMessage.Length + 3, $"{locale}: the bar's name has no title.");
            Assert.DoesNotContain("ImagePull", model.PullName, StringComparison.Ordinal);
            Assert.DoesNotContain("{0}", model.PullName, StringComparison.Ordinal);
        }
        foreach (var key in new[] { "SessionNeedLoadTitle", "SessionNeedRunTitle" })
        {
            var title = strings.GetString(key);
            Assert.True(title.Length > 3 && title != key, $"{locale}: {key}");
        }
    }

    [Fact]
    public void EveryReasonSaysWhatIsWrongAndWhatToDoInEnglish()
    {
        var model = new SessionSwitchViewModel(StringsFor("en-US"));

        model.Update(Input(owned: false));
        Assert.Equal(SessionNeed.AnotherProgram, model.Need);
        Assert.Equal(
            "The connected session belongs to another program, so it is read-only. Pull, Load, and Run need the PodWin session.",
            model.Reason);
        Assert.Equal("Switch to PodWin session", model.ActionText);

        // The same connection with the switch not offered sends the person to the session controls.
        model.Update(Input(owned: false, discoveryFailed: true));
        Assert.Equal("Open session controls", model.ActionText);
        Assert.Equal("Open session controls in the title bar", model.ActionName);

        // The PodWin session is the connection and ended late: it is not another program's, and it isn't read-only.
        model.Update(Input(state: SessionState.Unknown));
        Assert.Equal(
            "PodWin couldn't confirm that its session is running. Pull, Load, and Run need a running PodWin session.",
            model.Reason);
        Assert.Equal("Open session controls", model.ActionText);

        model.Update(Input(operation: SessionStatusOperation.Checking));
        Assert.Equal(
            "PodWin is working on its session. Pull, Load, and Run are available again when it finishes.",
            model.Reason);
        Assert.Empty(model.ActionText);
        Assert.Empty(model.ActionName);

        // A running PodWin session, or no connection at all, has nothing to explain.
        model.Update(Input());
        Assert.False(model.IsBarVisible);
        Assert.Empty(model.Reason);
        model.Update(Input(connected: null));
        Assert.False(model.IsBarVisible);
        Assert.Equal("PodWin is busy with another operation. Pull is available again when it finishes.",
            model.PullMessage);
    }

    // The Pull dialog's unavailable bar opens together with the dialog, so WinUI never says it. What the person hears is
    // the name of the bar and the help text of its button, and both hold the reason. A name that held only the title
    // ("Pull unavailable") left the person without it.
    [Fact]
    public void ThePullBarsNameAndItsButtonCarryTheReasonAndFollowItWhenItChanges()
    {
        var model = new SessionSwitchViewModel(StringsFor("en-US"));
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.Update(Input(owned: false));
        Assert.Equal(
            "Pull unavailable. The connected session belongs to another program, so it is read-only. " +
            "Pull, Load, and Run need the PodWin session.", model.PullName);
        Assert.Contains(nameof(SessionSwitchViewModel.PullName), changed);
        Assert.Contains(nameof(SessionSwitchViewModel.PullMessage), changed);

        model.Update(Input(operation: SessionStatusOperation.Checking));
        Assert.Equal(
            "Pull unavailable. PodWin is working on its session. Pull, Load, and Run are available again when it finishes.",
            model.PullName);

        model.Update(Input());
        Assert.Equal(
            "Pull unavailable. PodWin is busy with another operation. Pull is available again when it finishes.",
            model.PullName);
    }

    [Fact]
    public void ASwitchThatIsRunningMakesEveryEntryPointWaitInsteadOfOfferingItAgain()
    {
        var model = new SessionSwitchViewModel(StringsFor("en-US"));
        model.Update(Input(owned: false));
        Assert.Equal(SessionSwitchAction.Switch, model.Action);

        model.SetSwitching(true);

        Assert.Equal(SessionNeed.Working, model.Need);
        Assert.False(model.HasAction);
        Assert.True(model.IsBarVisible);

        model.SetSwitching(false);
        Assert.Equal(SessionSwitchAction.Switch, model.Action);
    }

    [Fact]
    public void LoadAndRunExplainTheSameReasonAndOfferTheSameActionAsPull()
    {
        var strings = StringsFor("en-US");
        var model = new SessionSwitchViewModel(strings);
        model.Update(Input(owned: false));

        var load = SessionConsentText.SessionNeeded(strings, "SessionNeedLoadTitle", model);
        var run = SessionConsentText.SessionNeeded(strings, "SessionNeedRunTitle", model);

        Assert.Equal("Load unavailable", load.Title);
        Assert.Equal("Run unavailable", run.Title);
        foreach (var content in new[] { load, run })
        {
            Assert.Equal(model.Reason, content.Explanation);
            Assert.Equal(model.ActionText, content.PrimaryButton);
            Assert.Equal("Cancel", content.CloseButton);
            Assert.Empty(content.Fields);
        }

        // With nothing to choose, the dialog has only its close button.
        model.Update(Input(operation: SessionStatusOperation.Terminating));
        Assert.Empty(SessionConsentText.SessionNeeded(strings, "SessionNeedLoadTitle", model).PrimaryButton);
    }

    [Fact]
    public void LoadAndRunAskTheSharedQuestionBeforeTheirOwnFlows()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");

        var load = Method(page, "private async void Load_Click(");
        var run = Method(page, "private async void Run_Click(");
        var loadNeed = load.IndexOf("SessionSwitch.Need != SessionNeed.None", StringComparison.Ordinal);
        Assert.True(loadNeed >= 0 && load.IndexOf("pages.LoadImageAsync()", StringComparison.Ordinal) > loadNeed,
            "Load must explain the missing session before it opens the file picker.");
        Assert.Contains("ExplainSessionNeedAsync(\"SessionNeedLoadTitle\")", load, StringComparison.Ordinal);
        var runNeed = run.IndexOf("SessionSwitch.Need != SessionNeed.None", StringComparison.Ordinal);
        Assert.True(runNeed >= 0 && run.IndexOf("pages.CreateContainerRunViewModel(", StringComparison.Ordinal) > runNeed,
            "Run must explain the missing session before it builds the Run form.");
        Assert.Contains("ExplainSessionNeedAsync(\"SessionNeedRunTitle\")", run, StringComparison.Ordinal);

        // The dialog's action is the bar's action: one command for every entry point.
        var explain = Method(page, "private async Task<bool> ExplainSessionNeedAsync(");
        Assert.Contains("RequestSessionSwitchAction();", explain, StringComparison.Ordinal);
        Assert.Contains("SessionConsentText.SessionNeeded(", explain, StringComparison.Ordinal);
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
}
