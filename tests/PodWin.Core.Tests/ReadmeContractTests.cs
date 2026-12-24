using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The README promises safe behavior and lists the first steps. These tests tie both to the product. They look for short
// fragments and for the app's own button names, so rewording stays free but a flipped promise, a renamed button or a
// skipped step fails.
public sealed class ReadmeContractTests
{
    // Each fragment starts at its subject, so "PodWin never asks before it downloads" does not match.
    private static readonly (string Fact, string Fragment)[] safetyFacts =
    [
        ("PodWin asks before it changes anything", "PodWin asks before it downloads"),
        ("two actions don't ask", "The only exception is"),
        ("the consent covers networks too", "volume, or network"),
        ("agent access is off by default", "Agent access is off by default"),
        ("agent access lasts for one launch", "for one launch at a time"),
        ("sandboxes have no network", "networking is off"),
        ("there is no telemetry", "sends no telemetry"),
        ("PodWin reads only when you ask", "PodWin reads a session only when you ask"),
        ("live usage is the one read that repeats", "or while live usage is on"),
        ("live usage is off each time PodWin starts", "Live usage is off each time PodWin starts"),
        ("live usage asks first", "Live usage is off each time PodWin starts, asks first"),
        ("sandbox isolation is not verified", "isolation has not been independently verified"),
        ("retained disks survive uninstall", "disks stay on your PC if you uninstall"),
    ];

    // The labels of the only actions that stop a sandbox without a second dialog.
    private static readonly string[] oneClickStopLabels = ["AgentSandboxKillLabel.Text", "HumanSandboxTrialStop.Content"];

    [Fact]
    public void ReadmeStatesTheSafetyFactsAndRejectsEachFlippedFact()
    {
        var readme = Flat(Read("README.rst"));
        AssertSafetyFacts(readme);
        // The README repeats the app's own statement about sandboxes. Review both if the app's statement changes.
        var capability = LocalizationTests.English.GetString("AgentSandboxesCapability");
        Assert.Contains("networking disabled", capability, StringComparison.Ordinal);
        Assert.Contains("Isolation has not been independently qualified", capability, StringComparison.Ordinal);

        foreach (var (name, original, flipped) in new[]
                 {
                     ("agent access on by default", "Agent access is off by default", "Agent access is on by default"),
                     ("agent access for every launch", "for one launch at a time", "for every launch"),
                     ("sandbox networking on", "networking is off", "networking is on"),
                     ("telemetry sent", "sends no telemetry", "sends telemetry"),
                     ("reading in the background", "reads a session only when you ask", "reads a session in the background"),
                     ("a second repeating read", "or while live usage is on", "or while live usage or events are on"),
                     ("live usage on at every start", "Live usage is off each time PodWin starts", "Live usage is on each time PodWin starts"),
                     ("live usage off only until its first start", "Live usage is off each time PodWin starts", "Live usage is off until you start it"),
                     ("live usage without asking", "starts, asks first", "starts, never asks"),
                     ("PodWin never asks", "PodWin asks before it downloads", "PodWin never asks before it downloads"),
                     ("network consent dropped", "volume, or network", "or volume"),
                     ("an exception the app does not have", "**Stop sandbox**", "**Stop container**"),
                     ("a one-click stop left out", "**Kill Switch**", "the switch"),
                     ("no exception at all", "The only exception is", "There is no exception to"),
                     ("isolation verified", "has not been independently verified", "has been independently verified"),
                     ("disks deleted", "stay on your PC if you uninstall", "are deleted if you uninstall"),
                 })
        {
            var mutant = readme.Replace(original, flipped, StringComparison.Ordinal);
            Assert.NotEqual(readme, mutant);
            Assert.True(Record.Exception(() => AssertSafetyFacts(mutant)) is Xunit.Sdk.XunitException,
                $"The flipped README fact '{name}' was accepted.");
        }
    }

    // Live usage is the one read that PodWin repeats by itself. The README gives its longest time, and the guide says every
    // way that ends it earlier, so a new stop reason or a changed limit fails here until the texts say it too.
    [Fact]
    public void TheGuideNamesEveryWayLiveUsageStopsByItselfAndTheReadmeItsLongestTime()
    {
        var guide = Flat(Read(Path.Combine("docs", "user-guide.rst")));
        var minutes = (int)LiveStatsSession.InactivityLimit.TotalMinutes;
        var words = new Dictionary<LiveStopReason, string>
        {
            [LiveStopReason.DialogClosed] = "close the dialog, minimize the window",
            [LiveStopReason.WindowMinimized] = "minimize the window, a reading fails",
            [LiveStopReason.SessionChanged] = "you change or lose the session",
            [LiveStopReason.ReadingFailed] = "a reading fails, you change",
            [LiveStopReason.Inactive] = $"you give no input for {minutes} minutes",
        };
        Assert.Contains(
            $"Live usage is off each time PodWin starts, asks first, and ends after {minutes} minutes without input at the latest.",
            Flat(Read("README.rst")), StringComparison.Ordinal);

        // The person's own Stop is not "by itself".
        foreach (var reason in Enum.GetValues<LiveStopReason>().Where(reason => reason != LiveStopReason.Person))
        {
            Assert.True(words.TryGetValue(reason, out var fragment), $"The guide must say when {reason} stops live usage.");
            Assert.Contains(fragment, guide, StringComparison.Ordinal);
        }
    }

    // Kill Switch (Agent Sandboxes) and Stop sandbox (the Try in sandbox result) are the only actions that stop a
    // sandbox on one click. A third one means the README's list of exceptions is incomplete.
    [Fact]
    public void EveryOneClickSandboxStopIsNamedInTheReadme()
    {
        var root = SourceTree.Root();
        var callers = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(path => Regex.IsMatch(
                SourceTree.ReadCode(Path.GetRelativePath(root, path)), @"\.KillFromUserActionAsync\("))
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["AgentSandboxesViewModel.cs", "HumanSandboxTrialViewModel.cs"], callers);
        Assert.Equal(callers.Length, oneClickStopLabels.Length);
    }

    // The setup card offers Create session first. Its one consent creates the session, checks it and connects. If a step
    // fails, the card itself offers the next action, and the guide names both. Pull image… appears only after the
    // connection. The first app is a starter that keeps running, so one flow leads from it to its web page.
    [Fact]
    public void GetStartedNamesTheAppsRealButtonsInTheOrderYouPressThem()
    {
        var steps = Flat(Section(Read("README.rst"), "Get started"));

        AssertInOrder(steps,
            Bold(CardButton(FirstRunSessionSetupState.None, FirstRunSetupAction.Create)),
            Bold(Label("SessionSetupDialog.PrimaryButtonText")),
            Bold(Label("SessionLaunchCreateConnectConfirm")),
            Bold(Label("ImagesPullOpenIdleLabel")),
            Bold(Label("ImagePickerSourceStarters")),
            Bold(Label("StarterLaunchPullAndRunText")),
            Bold(Label("ContainerRunResultOpenInBrowser")));
        var guide = Flat(Read(Path.Combine("docs", "user-guide.rst")));
        Assert.Contains(Bold(CardButton(FirstRunSessionSetupState.VerifyFailed, FirstRunSetupAction.CheckAndConnect)), guide,
            StringComparison.Ordinal);
        Assert.Contains(Bold(CardButton(FirstRunSessionSetupState.ReadFailed, FirstRunSetupAction.Connect)), guide,
            StringComparison.Ordinal);
        AssertInOrder(steps,
            Bold(CardButton(FirstRunSessionSetupState.Retained, FirstRunSetupAction.Reconnect)),
            Bold(Label("SessionLaunchReconnectConnectConfirm")));
    }

    private static void AssertSafetyFacts(string readme)
    {
        foreach (var (fact, fragment) in safetyFacts)
            Assert.True(readme.Contains(fragment, StringComparison.Ordinal), $"The README no longer says that {fact}.");
        foreach (var key in oneClickStopLabels)
            Assert.True(readme.Contains(Bold(Label(key)), StringComparison.Ordinal),
                $"The README must name the one-click stop {Bold(Label(key))} as an exception.");
    }

    private static void AssertInOrder(string text, params string[] fragments)
    {
        var position = 0;
        foreach (var fragment in fragments)
        {
            var found = text.IndexOf(fragment, position, StringComparison.Ordinal);
            Assert.True(found >= 0, $"The steps must name {fragment}, in the order the app shows it.");
            position = found + fragment.Length;
        }
    }

    // The button the setup card shows for a state of its session step, from the view model the card is bound to.
    private static string CardButton(FirstRunSessionSetupState session, FirstRunSetupAction expected)
    {
        var card = new FirstRunSetupViewModel(LocalizationTests.English);
        card.Update(new FirstRunSetupInput(
            FirstRunPrerequisiteState.Ready, FirstRunStorageState.Ready, session, Connected: false, IsBusy: false));
        Assert.Equal(expected, card.SessionAction);
        return card.SessionActionLabel;
    }

    private static string Label(string key)
    {
        var label = LocalizationTests.English.GetString(key);
        Assert.False(string.IsNullOrWhiteSpace(label), $"The app has no label '{key}'.");
        return label;
    }

    private static string Bold(string label) => $"**{label}**";

    private static string Section(string readme, string heading)
    {
        var match = Regex.Match(
            readme,
            $@"^{Regex.Escape(heading)}\n-+\n(?<body>.*?)(?=^[^\n]+\n-{{3,}}\n|\z)",
            RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(match.Success, $"README.rst has no '{heading}' section.");
        return match.Groups["body"].Value;
    }

    private static string Read(string relativePath) => SourceTree.Read(relativePath).Replace("\r\n", "\n");

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");
}
