using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

internal static class LiveRegionSource
{
    public static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    public static readonly XNamespace Controls = "using:PodWin.App.Controls";

    // "Polite" or "Assertive" when the line uses the shared helper.
    public static string? Announces(XElement element) => (string?)element.Attribute(Controls + "LiveText.Announces");

    public static string? Phase(XElement element) => (string?)element.Attribute(Controls + "LiveText.Phase");

    public static string? Subject(XElement element) => (string?)element.Attribute(Controls + "LiveText.Subject");

    public static string? Page(XElement element) => (string?)element.Attribute(Controls + "LiveText.Page");

    // "{x:Bind ViewModel.Load.StatusPhase, Mode=OneWay}" is the binding path "ViewModel.Load.StatusPhase".
    public static string BindingPath(string? value) =>
        value is null ? "" : Regex.Match(value, @"^\{x:Bind\s+([^,}\s]+)").Groups[1].Value;
}

// Source contracts only: they read the XAML and the C# without comments and string literals, so a commented-out call
// does not count, and they cannot hear anything. What a person hears is proven by SpokenMomentsTests and by the
// harness in the VM.
public sealed class LiveRegionContractTests
{
    private static readonly string[] announcements = ["Polite", "Assertive"];
    private static readonly string[] subjects = ["Read", "Count"];

    // A line that announces. Helper lines use LiveText. Code lines set LiveSetting in XAML and raise the event from code,
    // because they repeat the announcement for the same text, scroll the line into view first, or follow their own
    // conditions. Key is the AutomationId, or the x:Name when the line has none. Subject and Page tell VoiceOrder
    // which kind of line it is and whose result or transfer can cover it. Phase is the binding of a line whose text
    // carries a moving number.
    private sealed record Line(
        string File, string Key, string How = "Helper", string Mode = "Polite", string Subject = "",
        string Phase = "", string Page = "");

    private static Line Code(string file, string key) => new(file, key, "Code");

    // Every TextBlock that is read. A line that is added, removed, or changed must change this list too, so the change
    // is a decision and not an accident.
    private static readonly Line[] pinned =
    [
        new("AboutSection.xaml", "AboutCopyVersionStatus"),
        new("AgentSandboxesPage.xaml", "AgentMcpBadge"),
        new("AgentSandboxesPage.xaml", "AgentMcpCopyStatus"),
        new("AgentSandboxesPage.xaml", "AgentSandboxesNotice"),
        new("AgentSandboxesPage.xaml", "AgentSandboxesRetainedSelection"),
        new("CommandPaletteDialog.xaml", "CommandPaletteInventoryNotice"),
        new("CommandPaletteDialog.xaml", "CommandPaletteResultSummary"),
        new("ConsentLayoutView.xaml", "ConsentReadToEnd"),
        new("ContainerDetailsDialog.xaml", "ContainerDetailsActionStatus"),
        new("ContainerDetailsDialog.xaml", "ContainerDetailsInspectStatus"),
        new("ContainerDetailsDialog.xaml", "ContainerDetailsOverviewStatus"),
        Code("ContainerDetailsDialog.xaml", "ContainerDetailsOverviewActionStatus"),
        new("ContainerDetailsDialog.xaml", "PublishedPortStatus"),
        Code("ContainerLogsView.xaml", "ContainerLogsActionStatus"),
        Code("ContainerLogsView.xaml", "ContainerLogsFilterNote"),
        Code("ContainerLogsView.xaml", "ContainerLogsOptionsStatus"),
        new("ContainerLogsView.xaml", "ContainerLogsState"),
        new("ContainerResourceUsageDialog.xaml", "ContainerResourceUsageStatus"),
        Code("ContainerRunDialog.xaml", "ContainerRunReviewHint"),
        Code("ContainersPage.xaml", "ContainerActionStatus"),
        new("ContainersPage.xaml", "ContainerShellStatus"),
        Code("ContainersPage.xaml", "ContainersInventoryCount"),
        Code("ContainersPage.xaml", "InventoryStatus"),
        new("EnvironmentPage.xaml", "EnvironmentCopyDiagnosticsStatus"),
        new("EnvironmentPage.xaml", "EnvironmentManagedStatus"),
        new("HumanSandboxTrialProgressView.xaml", "HumanSandboxTrialRunStatus"),
        new("ImageDetailsDialog.xaml", "ImageDetailsConfigurationStatus"),
        new("ImageDetailsDialog.xaml", "ImageDetailsEnvironmentStatus"),
        new("ImageDetailsDialog.xaml", "ImageDetailsOverviewStatus"),
        new("ImageLoadDialog.xaml", "ImageLoadDialogProblem"),
        new("ImageLoadDialog.xaml", "ImageLoadDialogStatus", Phase: "ViewModel.StatusPhase"),
        new("ImageTagDialog.xaml", "ImageTagTargetError"),
        new("ImageUpdatesDialog.xaml", "ImageUpdatesStatus"),
        new("CleanupDialog.xaml", "CleanupStatus"),
        new("ImagesPage.xaml", "ImageLoadStatus", Phase: "ViewModel.Load.StatusPhase"),
        new("ImagesPage.xaml", "ImagePullStatus", Phase: "ViewModel.Pull.StatusPhase"),
        new("ImagesPage.xaml", "ImagesActionStatus"),
        new("ImagesPage.xaml", "ImagesInventoryStatus", Subject: "Read", Page: "ViewModel"),
        new("ImagesPage.xaml", "ImagesPullInventoryStatus", Subject: "Read", Page: "ViewModel"),
        new("LaunchAtSignInSection.xaml", "LaunchAtSignInStatus"),
        new("LogViewerDialog.xaml", "LogViewerEntryStatus"),
        new("LogViewerDialog.xaml", "LogViewerStatus"),
        new("LogViewerDialog.xaml", "LogViewerSummary"),
        new("MainWindow.xaml", "FirstRunSessionStatus", Phase: "firstRun.SessionPhase"),
        Code("MainWindow.xaml", "OwnedSessionRecoveryText"),
        Code("MainWindow.xaml", "OwnedSessionStatusText"),
        Code("MainWindow.xaml", "SnapshotText"),
        new("NetworkAttachDialog.xaml", "NetworkAttachReviewHint"),
        new("NetworkCreateDialog.xaml", "NetworkCreateReviewHint"),
        new("NetworksPage.xaml", "NetworksCopyStatus"),
        new("NetworksPage.xaml", "NetworksDeleteStatus"),
        new("NetworksPage.xaml", "NetworksStatus", Subject: "Read", Page: "ViewModel"),
        new("SessionEventsDialog.xaml", "SessionEventsStatus"),
        Code("SettingsPage.xaml", "SettingsSandboxDestinationCount"),
        new("SettingsPage.xaml", "SettingsSandboxDestinationInputError", Mode: "Assertive"),
        new("SettingsPage.xaml", "SettingsSandboxDestinationStatus"),
        new("StartupSection.xaml", "DirectStartupStatus"),
        new("UpdatesSection.xaml", "UpdatesStatus"),
        new("UserGuideDialog.xaml", "UserGuideStatusText"),
        new("VolumeCreateDialog.xaml", "VolumeCreateReviewHint"),
        new("VolumeDetailsDialog.xaml", "VolumeDetailsStatus"),
        new("VolumesPage.xaml", "VolumesDeleteStatus"),
        new("VolumesPage.xaml", "VolumesInventoryCount", Subject: "Count", Page: "ViewModel"),
        new("VolumesPage.xaml", "VolumesInventoryStatus", Subject: "Read", Page: "ViewModel")
    ];

    private const string raise = @"RaiseAutomationEvent\(\s*AutomationEvents\.LiveRegionChanged\s*\)";

    // The code that makes each Code line speak. Method raises the event, InMethod says which element it raises it for
    // when the method names it, and Reached is the call or subscription that makes the method run for this line.
    private sealed record Raise(string Key, string CodeFile, string Method, string[] InMethod, string[] Reached);

    private static readonly Raise[] raises =
    [
        new("ContainerDetailsOverviewActionStatus", "ContainerDetailsDialog.xaml.cs", "AnnounceOverviewCopyStatus",
            [@"FromElement\(\s*OverviewCopyStatus\s*\)"], [@"\bAnnounceOverviewCopyStatus\(\)\s*;"]),
        new("ContainerLogsActionStatus", "ContainerLogsView.xaml.cs", "SetStatus",
            [], [@"\bSetStatus\(\s*ActionStatus\s*,"]),
        new("ContainerLogsFilterNote", "ContainerLogsView.xaml.cs", "SetStatus",
            [], [@"\bSetStatus\(\s*FilterNote\s*,"]),
        new("ContainerLogsOptionsStatus", "ContainerLogsView.xaml.cs", "SetStatus",
            [], [@"\bSetStatus\(\s*OptionsStatus\s*,"]),
        new("ContainerRunReviewHint", "ContainerRunDialog.xaml.cs", "AnnounceTimer_Tick",
            [@"FromElement\(\s*ReviewHint\s*\)"],
            [@"announceTimer\.Tick\s*\+=\s*AnnounceTimer_Tick", @"announceTimer\.Start\(\)"]),
        new("ContainerActionStatus", "ContainersPage.xaml.cs", "AnnounceStatus",
            [], [@"\bScheduleStatusAnnouncement\(\s*ActionStatus\s*\)"]),
        new("ContainersInventoryCount", "ContainersPage.xaml.cs", "AnnounceStatus",
            [], [@"\bScheduleStatusAnnouncement\(\s*ItemCount\s*\)"]),
        new("InventoryStatus", "ContainersPage.xaml.cs", "AnnounceStatus",
            [], [@"\bScheduleStatusAnnouncement\(\s*InventoryStatus\s*,"]),
        new("OwnedSessionRecoveryText", @"Shell\SessionFlyoutPresenter.cs", "SessionFlow_PropertyChanged",
            [@"FromElement\(\s*parts\.OwnedRecoveryText\s*\)"],
            [@"sessionFlow\.PropertyChanged\s*\+=\s*SessionFlow_PropertyChanged"]),
        new("OwnedSessionStatusText", @"Shell\SessionFlyoutPresenter.cs", "SessionFlow_PropertyChanged",
            [@"FromElement\(\s*parts\.OwnedStatusText\s*\)"],
            [@"sessionFlow\.PropertyChanged\s*\+=\s*SessionFlow_PropertyChanged"]),
        new("SnapshotText", "MainWindow.xaml.cs", "AnnounceSnapshot",
            [@"FromElement\(\s*SnapshotText\s*\)"],
            [@"\bScheduleSnapshotAnnouncement\(\s*snapshotText\s*\)",
                @"footerAnnouncement\.Tick\s*\+=\s*\(_,\s*_\)\s*=>\s*AppShutdown\.Tick\(\s*AnnounceSnapshot\s*,"]),
        new("SettingsSandboxDestinationCount", "SettingsPage.xaml.cs", "Destinations_PropertyChanged",
            [@"FromElement\(\s*SandboxDestinationCount\s*\)"],
            [@"Destinations\.PropertyChanged\s*\+=\s*Destinations_PropertyChanged"])
    ];

    [Fact]
    public void TheLinesThatAnnounceAreExactlyTheOnesThatMustAnnounce()
    {
        var found = Found().ToArray();
        Assert.All(found, item => Assert.False(
            string.IsNullOrEmpty(item.Key),
            $"{item.File}: a line that is read has neither an AutomationId nor an x:Name, so no check can find it."));

        var actual = found.Select(item => item.ToLine()).ToArray();
        var changed = pinned.Except(actual).Select(Describe).ToArray();
        var added = actual.Except(pinned).Select(Describe).ToArray();

        Assert.True(changed.Length == 0,
            "These lines no longer announce the way they must: " + string.Join("; ", changed));
        Assert.True(added.Length == 0,
            "These lines announce and are not pinned. Pin them on purpose, or take their LiveSetting off: " +
            string.Join("; ", added));
        Assert.Equal(pinned.Length, pinned.Select(line => (line.File, line.Key)).Distinct().Count());
    }

    [Fact]
    public void EveryTextBlockWithALiveSettingUsesTheHelperOrRaisesTheEventItself()
    {
        var offenders = TextBlocks()
            .Where(line => line.Element.Attribute("AutomationProperties.LiveSetting") is not null)
            .Where(line => !pinned.Any(entry => entry.How == "Code" && entry.File == line.File && entry.Key == KeyOf(line)))
            .Select(line => $"{line.File}: {KeyOf(line) ?? "(unnamed)"}")
            .ToArray();

        Assert.True(offenders.Length == 0,
            "A TextBlock never raises LiveRegionChanged, so LiveSetting alone is silent. " +
            "Use controls:LiveText.Announces instead, or remove LiveSetting from a line that changes by itself: " +
            string.Join(", ", offenders));
    }

    [Fact]
    public void ALineThatUsesTheHelperDoesNotAlsoSetALiveSetting()
    {
        var lines = TextBlocks().Where(line => LiveRegionSource.Announces(line.Element) is not null).ToArray();

        Assert.NotEmpty(lines);
        Assert.All(lines, line =>
        {
            Assert.Contains(LiveRegionSource.Announces(line.Element), announcements);
            Assert.Null(line.Element.Attribute("AutomationProperties.LiveSetting"));
        });
    }

    [Fact]
    public void ALineThatNamesItsPhaseOrItsSubjectAlsoUsesTheHelper()
    {
        var special = TextBlocks().Where(line =>
            LiveRegionSource.Phase(line.Element) is not null || LiveRegionSource.Subject(line.Element) is not null ||
            LiveRegionSource.Page(line.Element) is not null).ToArray();

        Assert.NotEmpty(special);
        Assert.All(special, line => Assert.NotNull(LiveRegionSource.Announces(line.Element)));
    }

    // A line of a kind that a page can cover binds its page. Without it the page cannot tell the line when to stay silent.
    [Fact]
    public void ALineWithASubjectBindsItsPageAndEveryReadLineHasASubject()
    {
        var withSubject = TextBlocks().Where(line => LiveRegionSource.Subject(line.Element) is not null).ToArray();

        Assert.NotEmpty(withSubject);
        Assert.All(withSubject, line =>
        {
            Assert.Contains(LiveRegionSource.Subject(line.Element), subjects);
            Assert.Equal("ViewModel", LiveRegionSource.BindingPath(LiveRegionSource.Page(line.Element)));
        });
        Assert.All(
            TextBlocks().Where(line => LiveRegionSource.Page(line.Element) is not null),
            line => Assert.NotNull(LiveRegionSource.Subject(line.Element)));
    }

    // A screen reader reads the accessible name when a live region changes. A fixed name, such as the label that an
    // x:Uid resource gives, would be read in place of the new text. This holds for a line that raises the event itself too.
    [Fact]
    public void ALineThatIsReadHasNoFixedAccessibleName()
    {
        var resources = EnglishResources();
        var offenders = TextBlocks()
            .Where(line => line.Element.Attribute("AutomationProperties.LiveSetting") is not null ||
                LiveRegionSource.Announces(line.Element) is not null)
            .Where(line => line.Element.Attribute("AutomationProperties.Name") is not null ||
                resources.ContainsKey((string?)line.Element.Attribute(LiveRegionSource.Xaml + "Uid") +
                    ".AutomationProperties.Name"))
            .Select(line => $"{line.File}: {KeyOf(line) ?? (string?)line.Element.Attribute(LiveRegionSource.Xaml + "Uid")}")
            .ToArray();

        Assert.True(offenders.Length == 0,
            "These lines are read, so their text must be their name: " + string.Join(", ", offenders));
    }

    [Fact]
    public void EveryLineThatRaisesTheEventItselfDoesItThroughARealCallThatRuns()
    {
        Assert.Equal(
            pinned.Where(line => line.How == "Code").Select(line => line.Key).Order(),
            raises.Select(entry => entry.Key).Order());

        foreach (var entry in raises)
        {
            var line = Assert.Single(pinned, candidate => candidate.How == "Code" && candidate.Key == entry.Key);
            Assert.Single(TextBlocks(), candidate => candidate.File == line.File && KeyOf(candidate) == entry.Key);
            var code = Stripped(entry.CodeFile);
            var body = Member(code, $@"\b{Regex.Escape(entry.Method)}\s*\(");

            Assert.True(Regex.IsMatch(body, raise),
                $"{entry.CodeFile}: {entry.Method} does not raise LiveRegionChanged, so {entry.Key} is silent.");
            foreach (var pattern in entry.InMethod)
                Assert.True(Regex.IsMatch(body, pattern),
                    $"{entry.CodeFile}: {entry.Method} does not raise the event for {entry.Key} ({pattern}).");
            foreach (var pattern in entry.Reached)
                Assert.True(Regex.IsMatch(code, pattern),
                    $"{entry.CodeFile}: nothing calls {entry.Method} for {entry.Key} ({pattern}).");
        }
    }

    // Narrator treats an element as a live region only when it sets a LiveSetting, so an element that code raises the event
    // for sets one. The calls are read from the code, not from the pinned list, so a call that names a new element without
    // pinning it is caught too. An element that its own XAML does not declare is created in code and checked below.
    [Fact]
    public void EveryElementThatCodeRaisesTheEventForSetsALiveSetting()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var raised = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*.xaml.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(Path.GetRelativePath(root, path)) || !File.Exists(path[..^3]))
                continue;
            var code = SourceTree.StripCommentsAndLiterals(File.ReadAllText(path));
            if (!Regex.IsMatch(code, raise))
                continue;
            var declared = XDocument.Load(path[..^3]).Descendants()
                .Where(element => element.Attribute(LiveRegionSource.Xaml + "Name") is not null)
                .ToLookup(element => (string)element.Attribute(LiveRegionSource.Xaml + "Name")!);
            var named = Regex.Matches(
                    code, @"\b(?:FromElement|CreatePeerForElement|ScheduleStatusAnnouncement|SetStatus)\(\s*([A-Za-z_]\w*)\s*[,)]")
                .Select(match => match.Groups[1].Value)
                .Where(declared.Contains)
                .Distinct();
            foreach (var name in named)
            {
                raised.Add($"{Path.GetFileName(path)}: {name}");
                Assert.All(declared[name], element => Assert.True(
                    element.Attribute("AutomationProperties.LiveSetting") is not null,
                    $"{Path.GetFileName(path)} raises LiveRegionChanged for {name}, which sets no LiveSetting, so a " +
                    "screen reader does not treat it as a live region."));
            }
        }

        Assert.Contains("ContainersPage.xaml.cs: ItemCount", raised);
        Assert.Contains("ContainersPage.xaml.cs: InventoryStatus", raised);
        Assert.Contains("MainWindow.xaml.cs: SnapshotText", raised);
    }

    // A line that code creates has no XAML to scan. The files that create one are pinned, and each is read from code.
    [Fact]
    public void ALineThatCodeCreatesIsPinnedAndRaisesTheEventAfterItsTextChanges()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var creators = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(root, path)))
            .Where(path => Path.GetFileName(path) != "LiveText.cs")
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)),
                @"\bSetLiveSetting\s*\(|\bLiveText\.SetAnnounces\s*\(|\bLiveSetting\s*=|\bLiveText\.AnnouncesProperty"))
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["ContainerRunResultDialog.cs"], creators);

        var code = Stripped("ContainerRunResultDialog.cs");
        Assert.Matches(
            @"AutomationProperties\.SetLiveSetting\(\s*status\s*,\s*AutomationLiveSetting\.Polite\s*\)", code);
        Assert.Matches(
            @"status\.Text\s*=[^;]*;\s*\(FrameworkElementAutomationPeer\.FromElement\(\s*status\s*\)\s*\?\?\s*" +
            @"FrameworkElementAutomationPeer\.CreatePeerForElement\(\s*status\s*\)\)\s*\?\." + raise,
            code);
    }

    // The adapter holds no decision, but each answer it gives is one that the controller relies on. A mutation here
    // cannot be run without WinUI, so the source says it.
    [Fact]
    public void TheAdapterAnswersEveryQuestionTheControllerAsks()
    {
        var code = Stripped(@"Controls\LiveText.cs");

        Assert.Matches(
            @"AutomationProperties\.SetLiveSetting\(\s*text\s*,\s*setting\s*\)",
            Member(code, @"\bOnAnnouncesChanged\s*\(", 4));
        Assert.Matches(@"announcer\?\.Enable\(", Member(code, @"\bOnAnnouncesChanged\s*\(", 4));

        const int inClass = 8;
        Assert.Contains("text.Loaded += Text_Loaded;", code, StringComparison.Ordinal);
        Assert.Contains("text.Unloaded += Text_Unloaded;", code, StringComparison.Ordinal);
        Assert.Matches(@"line\.Loaded\(\)", Member(code, @"\bText_Loaded\s*\(", inClass));
        Assert.Matches(@"line\.Unloaded\(\)", Member(code, @"\bText_Unloaded\s*\(", inClass));

        // WinUI keeps the parent and the XamlRoot of a line that leaves the tree, so the controller tells a removed line
        // from a late Unloaded only by IsLoaded. A check on either of them would never see a line leave.
        Assert.Matches(@"text\.IsLoaded", Member(code, @"bool ILiveLineHost\.IsLoaded\b", inClass));
        // A closing window's elements answer nothing, so the window says that it is closing, and nothing else does.
        Assert.Matches(@"=>\s*AppShutdown\.HasBegun", Member(code, @"bool ILiveLineHost\.WindowIsClosing\b", inClass));
        Assert.DoesNotContain("IsInTree", code, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"text\.XamlRoot is not null\s*&&", code);
        Assert.Matches(@"text\.ActualHeight\s*>\s*0", Member(code, @"bool ILiveLineHost\.HasHeight\b", inClass));
        // A line behind a dialog waits until none has been open for a pause, so the question is the one with the grace.
        Assert.Matches(
            @"ContentDialogPresenter\.IsShowingOrJustClosed\(",
            Member(code, @"bool ILiveLineHost\.DialogIsOpen\b", inClass));
        Assert.DoesNotMatch(@"ContentDialogPresenter\.IsShowing\(", code);
        Assert.Matches(
            @"ContentDialogPresenter\.IsGivingResult\(",
            Member(code, @"bool ILiveLineHost\.DialogGivesResult\b", inClass));
        Assert.Matches(@"line\.Confirm\(\)", Member(code, @"public void Confirm\(\)", inClass));
        Assert.Matches(@"line\.EndConfirm\(\)", Member(code, @"public void EndConfirm\(\)", inClass));
        // The confirmation lasts as long as the request, and it ends in a finally, whatever the request did.
        var confirming = Member(code, @"public static async Task Confirming\(", 4);
        Assert.Matches(@"line\.GetValue\(announcerProperty\)", confirming);
        Assert.True(Regex.IsMatch(
            confirming,
            @"announcer\.Confirm\(\);.*try\s*\{\s*await request\(\);\s*\}\s*finally\s*\{.*announcer\.EndConfirm\(\);",
            RegexOptions.Singleline));
        Assert.Matches(@"is ContentDialog", Member(code, @"private bool IsInsideDialog\(\)", inClass));
        Assert.Matches(@"=>\s*IsInsideDialog\(\)", Member(code, @"bool ILiveLineHost\.IsInsideDialog\b", inClass));

        // A line is on screen only when it and every parent are visible, not just the line.
        var visible = Member(code, @"ILiveLineHost\.VisibleSelfAndParents\(\)", inClass);
        Assert.Matches(@"VisualTreeHelper\.GetParent\(current\)", visible);
        Assert.Matches(@"yield return element\.Visibility == Visibility\.Visible", visible);

        // One registration path, one list of ways to undo it, and the undoing is run when the line detaches.
        var observe = Member(code, @"void ILiveLineHost\.Observe\(\)", inClass);
        Assert.Matches(@"Observe\(TextBlock\.TextProperty\)", observe);
        Assert.Matches(@"Observe\(UIElement\.VisibilityProperty\)", observe);
        Assert.Matches(@"Observe\(PhaseProperty\)", observe);
        var register = Member(code, @"private void Observe\(DependencyProperty property\)", inClass);
        Assert.Matches(@"text\.RegisterPropertyChangedCallback\(property,\s*Changed\)", register);
        Assert.Matches(
            @"stopObserving\.Add\(\(\)\s*=>\s*text\.UnregisterPropertyChangedCallback\(property,\s*token\)\)", register);
        var stop = Member(code, @"void ILiveLineHost\.StopObserving\(\)", inClass);
        Assert.Matches(@"foreach \(var stop in stopObserving\)\s*stop\(\);", stop);
        Assert.Matches(@"stopObserving\.Clear\(\)", stop);
        Assert.Equal(1, Regex.Count(code, @"\bRegisterPropertyChangedCallback\s*\("));
        Assert.Equal(1, Regex.Count(code, @"\bUnregisterPropertyChangedCallback\s*\("));

        // The timer stops when the controller says so, and one pause never runs twice at once.
        Assert.Matches(@"timer\?\.Stop\(\)", Member(code, @"void IPauseTimer\.Cancel\(\)", inClass));
        var start = Member(code, @"void IPauseTimer\.Start\(TimeSpan delay\)", inClass);
        Assert.True(start.IndexOf("timer.Stop();", StringComparison.Ordinal) <
            start.IndexOf("timer.Start();", StringComparison.Ordinal));
        Assert.Matches(@"timer\.Interval\s*=\s*delay", start);
        Assert.Matches(@"line\.Tick\(\)", Member(code, @"private void Timer_Tick\(", inClass));

        var raiseMember = Member(code, @"void ILiveLineHost\.Raise\(\)", inClass);
        Assert.Matches(@"FrameworkElementAutomationPeer\.FromElement\(text\)", raiseMember);
        Assert.Matches(@"CreatePeerForElement\(text\)", raiseMember);
        Assert.Matches(raise, raiseMember);

        // Saying a result clears the line first, because the same text again is not a change. Showing a result
        // quietly tells the line first that the person has heard it.
        Assert.Matches(
            @"element\.Text\s*=\s*;\s*element\.Text\s*=\s*text\s*;", Member(code, @"public static void Say\(", 4));
        var quietly = Member(code, @"public static void ShowQuietly\(", 4);
        Assert.True(quietly.IndexOf(".Quiet(text)", StringComparison.Ordinal) is var quiet and >= 0 &&
            quiet < quietly.IndexOf("element.Text = text", StringComparison.Ordinal));
    }

    // The two places that raise the event from code and are not a status line of a page ask the voice order before
    // they raise it, so they cannot speak over an open dialog, a result banner or the page's own line.
    [Fact]
    public void TheFooterAndTheContainersLinesAskTheVoiceOrderBeforeTheyRaiseTheEvent()
    {
        // The footer is the last voice. It waits for the pause that a status line waits, and for the end of the operation,
        // so that a dialog or a result that the same operation ends in speaks first, and it asks the voice order then.
        var window = Stripped("MainWindow.xaml.cs");
        var schedule = Member(window, @"void ScheduleSnapshotAnnouncement\(", 4);
        Assert.Matches(@"footerAnnouncement\.Interval\s*=\s*StatusLineAnnouncement\.Pause", schedule);
        Assert.True(schedule.IndexOf("footerAnnouncement.Stop();", StringComparison.Ordinal) <
            schedule.IndexOf("footerAnnouncement.Start();", StringComparison.Ordinal));
        Assert.DoesNotContain("RaiseAutomationEvent", schedule, StringComparison.Ordinal);

        var footer = Member(window, @"void AnnounceSnapshot\(", 4);
        Assert.Matches(@"if \(busy\)\s*\{\s*footerAnnouncement!\.Start\(\);\s*return;\s*\}", footer);
        Assert.Matches(@"VoiceOrder\.FooterCover\(", footer);
        Assert.Matches(@"PageThatSpeaksForFooter\(\s*navigation\.Current\s*\)", footer);
        Assert.Matches(@"ContentDialogPresenter\.IsShowingOrJustClosed\(\s*Root\.XamlRoot\s*\)", footer);
        Assert.DoesNotMatch(@"ContentDialogPresenter\.IsShowing\(", footer);
        Assert.Matches(@"ContentDialogPresenter\.IsGivingResult\(\s*Root\.XamlRoot\s*\)", footer);
        Assert.True(footer.IndexOf("if (busy)", StringComparison.Ordinal) <
            footer.IndexOf("VoiceOrder.FooterCover(", StringComparison.Ordinal));
        Assert.True(footer.IndexOf("VoiceOrder.FooterCover(", StringComparison.Ordinal) <
            footer.IndexOf("RaiseAutomationEvent", StringComparison.Ordinal));
        // A dialog that hides the footer makes it wait, as the end of an operation does, and a voice that says the read
        // makes it stay silent for good.
        Assert.Matches(
            @"if \(cover == StatusLineCover\.Dialog\)\s*\{\s*footerAnnouncement!\.Start\(\);\s*return;\s*\}", footer);
        Assert.Matches(@"if \(cover == StatusLineCover\.Said\)\s*return;", footer);
        Assert.Matches(@"footerAnnouncement\?\.Stop\(\);", window);

        // Both ask it when they are about to speak, which can be after their page left the window.
        var presenter = Stripped("ContentDialogPresenter.cs");
        Assert.Matches(@"public static bool IsShowing\(XamlRoot\? xamlRoot\)\s*=>\s*xamlRoot is not null\s*&&", presenter);
        // A dialog that opens another one leaves a moment with none open. The voices that wait for a dialog ask whether one
        // is open or closed less than the pause of the lines ago, and the tracker answers from the time the gate was left.
        Assert.Matches(
            @"public static bool IsShowingOrJustClosed\(XamlRoot\? xamlRoot\)\s*=>\s*xamlRoot is not null\s*&&" +
            @"\s*states\.TryGetValue\(xamlRoot,\s*out var state\)\s*&&\s*state\.IsActiveWithin\(\s*StatusLineAnnouncement\.Pause\s*\);",
            presenter);
        Assert.Matches(
            @"public static bool IsGivingResult\(XamlRoot\? xamlRoot\)\s*=>\s*xamlRoot is not null\s*&&.*ActiveGivesResult",
            presenter);

        var containersCode = Stripped("ContainersPage.xaml.cs");
        var containers = Member(containersCode, @"void AnnounceStatus\(", 4);
        Assert.Matches(@"VoiceOrder\.Cover\(", containers);
        Assert.Matches(@"subject is null \? null : ViewModel", containers);
        Assert.Matches(@"ContentDialogPresenter\.IsShowingOrJustClosed\(\s*XamlRoot\s*\)", containers);
        Assert.DoesNotMatch(@"ContentDialogPresenter\.IsShowing\(", containers);
        Assert.Matches(@"ContentDialogPresenter\.IsGivingResult\(\s*XamlRoot\s*\)", containers);
        Assert.True(containers.IndexOf("VoiceOrder.Cover(", StringComparison.Ordinal) <
            containers.IndexOf("RaiseAutomationEvent", StringComparison.Ordinal));
        // A dialog that hides the line makes it ask again after the pause, for as long as the line is the newest one.
        Assert.Matches(@"if \(cover == StatusLineCover\.Said\)\s*return;", containers);
        Assert.Matches(
            @"if \(cover == StatusLineCover\.Dialog\)\s*\{\s*AskAgainAfterThePause\(\s*status\s*,\s*version\s*,\s*subject\s*\);" +
            @"\s*return;\s*\}", containers);
        var again = Member(containersCode, @"void AskAgainAfterThePause\(", 4);
        Assert.Matches(@"Task\.Delay\(StatusLineAnnouncement\.Pause\)\.ContinueWith\(", again);
        Assert.Matches(
            @"queue\.TryEnqueue\(\(\)\s*=>\s*AnnounceStatus\(\s*status\s*,\s*version\s*,\s*subject\s*\)\)", again);
        Assert.Matches(@"if \(announcementVersions\[status\]\s*!=\s*version\)\s*return;", containers);
        var scheduled = Member(containersCode, @"void ScheduleStatusAnnouncement\(", 4);
        Assert.Matches(
            @"DispatcherQueue\.TryEnqueue\(\(\)\s*=>\s*AnnounceStatus\(\s*status\s*,\s*version\s*,\s*subject\s*\)\)", scheduled);

        // Only the dialogs that give the result of what finished behind them are shown as such: the result of a Run and the
        // result of a trial. Every other dialog hides the page and says nothing about it.
        Assert.Matches(
            @"givesResult:\s*kind\s*==\s*ContentDialogPresentationKind\.Result", presenter);
        Assert.Matches(
            @"ContentDialogPresenter\.ShowAsync\(\s*dialog\s*,\s*ContentDialogPresentationKind\.Result\s*,",
            Stripped("ContainerRunResultDialog.cs"));
        Assert.Matches(@"givesResult:\s*true\s*\)", Member(Stripped("ImagesPage.xaml.cs"), @"\bShowTrialResultAsync\("));
        var appRoot = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var givers = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(appRoot, path)))
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)),
                @"\bgivesResult:\s*true\b|ContentDialogPresentationKind\.Result\b"))
            .Select(path => Path.GetRelativePath(appRoot, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["ContainerRunResultDialog.cs", "ContentDialogPresenter.cs", "ImagesPage.xaml.cs"], givers);

        var calls = Stripped("ContainersPage.xaml.cs");
        Assert.Matches(@"ScheduleStatusAnnouncement\(\s*InventoryStatus\s*,\s*VoiceSubject\.Read\s*\)", calls);

        // The count caption has no line of the helper. A new snapshot is a read that the footer says, so the page raises the
        // event for the count only when filtering changed it.
        Assert.Matches(
            @"var filtered = VoiceOrder\.PageSpeaksForCount\(\s*countSnapshot\s*,\s*ViewModel\.CapturedAt\s*\);\s*" +
            @"countSnapshot = ViewModel\.CapturedAt;\s*if \(filtered\)\s*ScheduleStatusAnnouncement\(\s*ItemCount\s*\);",
            calls);
        Assert.Matches(@"countSnapshot = ViewModel\.CapturedAt;\s*ViewModel\.PropertyChanged \+= Inventory_PropertyChanged;", calls);
    }

    // A timer or a queued callback can run after its window has closed, and an element answers "The object has been
    // closed" from then on (see LateWork). The lines of the helper get the guard from LiveLine, which StatusLineClosingTests
    // closes at the worst moments. These are the callbacks that live in the app: each one runs as late work, so a close at
    // the worst moment ends it silently, and none starts while the window is closing.
    [Fact]
    public void EveryTimerAndQueuedCallbackOfTheStatusLinesRunsAsLateWork()
    {
        var window = Stripped("MainWindow.xaml.cs");
        var schedule = Member(window, @"void ScheduleSnapshotAnnouncement\(", 4);
        Assert.True(schedule.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) is var begun and >= 0 &&
            begun < schedule.IndexOf("CreateTimer()", StringComparison.Ordinal));
        Assert.Matches(
            @"footerAnnouncement\.Tick\s*\+=\s*\(_,\s*_\)\s*=>\s*AppShutdown\.Tick\(\s*AnnounceSnapshot\s*,\s*" +
            @"\(\)\s*=>\s*footerAnnouncement\?\.Stop\(\)\s*\)", schedule);

        // The Containers lines: the queued callback is late work of the page. The wait for a dialog runs on a pool thread, so
        // it takes the queue first, while the page can still say it, and it asks the window before it queues anything.
        var containers = Stripped("ContainersPage.xaml.cs");
        Assert.Matches(@"=>\s*AppShutdown\.Run\(\s*this\s*,", Member(containers, @"void AnnounceStatus\(", 4));
        var again = Member(containers, @"void AskAgainAfterThePause\(", 4);
        Assert.True(again.IndexOf("var queue = DispatcherQueue;", StringComparison.Ordinal) is var taken and >= 0 &&
            taken < again.IndexOf("Task.Delay(", StringComparison.Ordinal));
        Assert.Matches(@"if \(!AppShutdown\.HasBegun\)\s*queue\.TryEnqueue\(", again);
        Assert.DoesNotMatch(@"\bDispatcherQueue\b", again[(again.IndexOf("Task.Delay(", StringComparison.Ordinal))..]);

        // The adapter of the lines of the helper has no callback of its own: every one goes to LiveLine.
        var adapter = Stripped(@"Controls\LiveText.cs");
        Assert.Matches(@"line\.Tick\(\)", Member(adapter, @"private void Timer_Tick\(", 8));
        Assert.Matches(@"line\.Changed\(\)", Member(adapter, @"private void Changed\(", 8));
        Assert.Matches(@"line\.Loaded\(\)", Member(adapter, @"private void Text_Loaded\(", 8));
        Assert.Matches(@"line\.Unloaded\(\)", Member(adapter, @"private void Text_Unloaded\(", 8));
        Assert.Matches(@"line\.Enable\(", Member(adapter, @"public void Enable\(", 8));
    }

    // Five bars can show a new result while they are open: the result banner, the result of an Agent Sandboxes action, the
    // two notices of that page (retained storage, earlier configurations) and the notice of the shell. WinUI says nothing for
    // that, and closing a bar to say it makes WinUI say "dismissed", so every one of them gets its peer from the shared voice
    // and says a replaced result through it. No other file raises a notification for a bar.
    [Fact]
    public void BarsThatChangeWhileOpenAreHeardThroughOneSharedVoice()
    {
        var voice = Stripped(@"Controls\InfoBarVoice.cs");
        Assert.Matches(
            @"FrameworkElementAutomationPeer\.CreatePeerForElement\(\s*bar\s*\)",
            Member(voice, @"private static void CreatePeer\("));
        var say = Member(voice, @"\bSayChange\s*\(");
        // A bar that is not on screen stays silent, and so does a window that is closing: both are what AppShutdown.Run asks.
        Assert.Matches(@"AppShutdown\.Run\(\s*bar\s*,", say);
        Assert.Matches(@"FrameworkElementAutomationPeer\.FromElement\(\s*bar\s*\)", say);
        Assert.Matches(
            @"RaiseNotificationEvent\(\s*AutomationNotificationKind\.ActionCompleted,\s*" +
            @"AutomationNotificationProcessing\.ImportantMostRecent,", say);

        var banner = Stripped(@"Controls\OutcomeBar.xaml.cs");
        Assert.Contains("InfoBarVoice.Prepare(Bar);", banner, StringComparison.Ordinal);
        Assert.Matches(@"InfoBarVoice\.SayChange\(\s*Bar\s*,", Member(banner, @"void Outcome_OpenResultChanged\("));

        var page = Stripped("AgentSandboxesPage.xaml.cs");
        foreach (var bar in new[] { "AgentSandboxesLastAction", "RetainedNotice", "EarlierConfigurationsNotice" })
        {
            Assert.Contains($"InfoBarVoice.Prepare({bar});", page, StringComparison.Ordinal);
            Assert.Matches($@"InfoBarVoice\.SayChange\(\s*{bar}\s*,", page);
        }
        // Narrator tells one kind of notification from another by its id, so each bar says what changes in it with an id of its own.
        Assert.Matches(
            @"InfoBarVoice\.SayChange\(\s*EarlierConfigurationsNotice\s*,[^;]*InfoBarVoice\.EarlierConfigurationsNotice\s*\)", page);
        foreach (var subscription in new[]
        {
            "ViewModel.OpenResultChanged {0}= LastAction_OpenResultChanged;",
            "retained.OpenNoticeChanged {0}= RetainedStorage_OpenNoticeChanged;",
            "ViewModel.OpenEarlierConfigurationsChanged {0}= EarlierConfigurations_OpenChanged;"
        })
            foreach (var sign in new[] { "+", "-" })
                Assert.Contains(string.Format(System.Globalization.CultureInfo.InvariantCulture, subscription, sign),
                    page, StringComparison.Ordinal);

        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var raisers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(root, path)))
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)), @"\bRaiseNotificationEvent\s*\("))
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        // The Run form, Pull image and the forms that Create and Connect use say their own messages in an open dialog.
        // None of them speaks for a bar.
        Assert.Equal(
            ["ContainerRunDialog.xaml.cs", @"Controls\InfoBarVoice.cs", "FormMessageAnnouncer.cs", "ImagePullDialog.xaml.cs", "MainWindow.xaml.cs"],
            raisers);
    }

    // The one exception to "dialog first": a person who waits for the result of an operation hears it at once, also while the
    // user guide is open. Nothing that speaks for the banner asks whether a dialog is open: not the bar, not the shared voice
    // of the bars, and not the view model that tells the bar that its result changed. The lines that the banner covers are the
    // ones that ask (VoiceOrder), and SpokenMomentsTests shows that they stay silent behind the dialog and when it closes.
    [Fact]
    public void TheResultBannerIsHeardAtOnceWhateverDialogIsOpenAndTheDocsSayThatItIsTheOneException()
    {
        const string asksAboutADialog =
            @"ContentDialogPresenter|\bIsShowing\b|\bIsGivingResult\b|\bDialogIsOpen\b|\bDialogGivesResult\b|" +
            @"DialogPresentationTracker|\bActiveGivesResult\b|\bVoiceOrder\b|\bStatusLineCover\b";
        foreach (var voice in new[] { @"Controls\InfoBarVoice.cs", @"Controls\OutcomeBar.xaml.cs" })
            Assert.False(Regex.IsMatch(Stripped(voice), asksAboutADialog), $"{voice} asks whether a dialog is open.");
        Assert.False(
            Regex.IsMatch(SourceTree.ReadCode(@"src\PodWin.Presentation\OperationOutcome.cs"), asksAboutADialog),
            "OperationOutcome asks whether a dialog is open.");
        // The page that shows the notices of Agent Sandboxes raises them through the same voice, with no question of its own.
        Assert.Matches(@"InfoBarVoice\.SayChange\(\s*AgentSandboxesLastAction\s*,", Stripped("AgentSandboxesPage.xaml.cs"));

        var docs = Regex.Replace(SourceTree.Read(@"docs\accessibility.rst"), @"\s+", " ");
        Assert.Contains(
            "A result banner is the one exception to \"dialog first\". It speaks at once, also while a dialog is open",
            docs, StringComparison.Ordinal);
    }

    // WinUI says that a bar opened when it applies the bar's template, but only if the bar has its peer by then. A page that
    // is visited again shows the result that it still has in a bar that opens while the page is built, before the template,
    // so a peer from the constructor made every visit read the old result aloud again. The peer comes with Loaded, which
    // follows the template, and each bar asks for it where the bar is built. Nothing makes a peer for a bar before that.
    [Fact]
    public void ABarGetsItsPeerWhenItHasLoadedSoThatAnOldResultIsNotReadAgainWhenItsPageIsVisited()
    {
        var voice = Stripped(@"Controls\InfoBarVoice.cs");
        var prepare = Member(voice, @"\bPrepare\s*\(");
        Assert.Matches(@"bar\.Loaded\s*\+=\s*\(_,\s*_\)\s*=>\s*CreatePeer\(\s*bar\s*\);", prepare);
        Assert.Matches(@"if \(bar\.IsLoaded\)\s*CreatePeer\(\s*bar\s*\);", prepare);
        Assert.DoesNotContain("CreatePeerForElement", prepare, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(voice, @"\bCreatePeerForElement\("));
        Assert.Matches(@"FromElement\(\s*bar\s*\)\s*\?\?\s*FrameworkElementAutomationPeer\.CreatePeerForElement\(\s*bar\s*\)",
            Member(voice, @"\bSayChange\s*\("));

        var banner = Stripped(@"Controls\OutcomeBar.xaml.cs");
        Assert.Matches(@"InfoBarVoice\.Prepare\(\s*Bar\s*\);", Member(banner, @"public OutcomeBar\(\)"));
        var page = Stripped("AgentSandboxesPage.xaml.cs");
        var built = Member(page, @"public AgentSandboxesPage\(\)");
        foreach (var bar in new[] { "AgentSandboxesLastAction", "RetainedNotice", "EarlierConfigurationsNotice" })
            Assert.Matches($@"InfoBarVoice\.Prepare\(\s*{bar}\s*\);", built);
        Assert.DoesNotContain("InfoBarVoice.Prepare", Member(page, @"override void OnNavigatedTo\("), StringComparison.Ordinal);

        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var makers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(root, path)))
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)), @"\bCreatePeerForElement\s*\(\s*(?:Bar|bar)\s*\)"))
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal([@"Controls\InfoBarVoice.cs"], makers);
    }

    // The notice of the shell is a bar whose result can change while it is open: a second failed check replaces the first.
    // It gets its peer from the shared voice, says a result that replaces an open one through it, and tells the setup
    // card's line that the notice said a failure, so that the card does not say it again. The title bar leaves a new
    // failure to the notice as well: it asks the voice order, which knows whether the card is on screen, whether an
    // operation still runs and whether the notice is open as a warning or an error, before it raises its event, and
    // nothing else decides it. SessionSpokenMomentsTests runs that rule over the real status.
    [Fact]
    public void TheShellNoticeIsHeardThroughTheSharedVoiceAndTheCardAndTheTitleBarLeaveItAFailure()
    {
        var window = Stripped("MainWindow.xaml.cs");

        Assert.Matches(@"InitializeComponent\(\);.*?Controls\.InfoBarVoice\.Prepare\(\s*Notice\s*\);",
            Regex.Replace(Member(window, @"public MainWindow\(", 4), @"\s+", " "));
        var set = Member(window, @"void SetNotice\(");
        Assert.Matches(@"var wasOpen = Notice\.IsOpen;", set);
        var opens = set.IndexOf("Notice.IsOpen = ", StringComparison.Ordinal);
        var says = Regex.Match(set,
            @"if \(wasOpen && Notice\.IsOpen\)\s*Controls\.InfoBarVoice\.SayChange\(\s*Notice\s*,\s*title\s*,\s*message\s*,\s*" +
            @"Controls\.InfoBarVoice\.ShellNotice\s*\);");
        Assert.True(says.Success && says.Index > opens, "SetNotice must say a result that replaces an open one after it opened.");
        var quiet = Regex.Match(set,
            @"if \(Notice\.IsOpen && severity is InfoBarSeverity\.Warning or InfoBarSeverity\.Error &&\s*" +
            @"FirstRunSetupCard\.Visibility == Visibility\.Visible\)\s*" +
            @"Controls\.LiveText\.ShowQuietly\(\s*FirstRunSessionStatusText\s*,\s*firstRun\.SessionStatus\s*\);");
        Assert.True(quiet.Success && quiet.Index > says.Index, "The card's line counts a failure as said after the notice said it.");
        Assert.Equal(1, Regex.Count(window, @"\bInfoBarVoice\.SayChange\("));

        var apply = Member(window, @"void ApplySessionStatus\(\)");
        Assert.Equal(1, Regex.Count(apply, "RaiseAutomationEvent"));
        Assert.Matches(
            @"if \(titleBarVoice\.Speaks\(\s*input,\s*status\.AutomationName,\s*" +
            @"FirstRunSetupCard\.Visibility == Visibility\.Visible,\s*OperationWorks,\s*NoticeShowsFailure\)\)\s*" +
            @"\(FrameworkElementAutomationPeer\.FromElement\(SessionStatusButton\)[^;]*RaiseAutomationEvent",
            apply);
        Assert.True(apply.IndexOf("ApplyFirstRunSetup();", StringComparison.Ordinal) <
            apply.IndexOf("titleBarVoice.Speaks(", StringComparison.Ordinal),
            "The card is placed first, so the title bar can tell whether it is on screen.");
        // The notice covers the title bar while an operation runs, because its notice comes when the operation ends, and
        // after it opened as a warning or an error. Nothing else decides it.
        Assert.Matches(@"private bool OperationWorks => busy \|\| sessionFlow\.IsBusy;", window);
        Assert.Matches(
            @"private bool NoticeShowsFailure =>\s*Notice\.IsOpen && Notice\.Severity is InfoBarSeverity\.Warning or " +
            @"InfoBarSeverity\.Error;", window);
        Assert.Equal(1, Regex.Count(window, @"\btitleBarVoice\b\s*\.Speaks\("));
        Assert.DoesNotMatch(@"AutomationProperties\.GetName\(\s*SessionStatusButton\s*\)", window);
        // Nothing else raises the event for the card's line: the helper does, after a pause, if a voice above is silent.
        Assert.DoesNotMatch(@"FromElement\(\s*FirstRunSessionStatusText\s*\)", window);
    }

    // A pressed Refresh is confirmed once by whichever voice reports the read, also when the read looks the same as the last
    // one. Each page asks the lines that report its read to confirm it for as long as the request lasts (LiveText.Confirming
    // drops what no read used), and the shell does the same for the footer, which is the voice of the Containers page. The
    // line that a page names must be the live read line of that page.
    [Fact]
    public void EveryPressedRefreshConfirmsTheVoiceThatReportsItsRead()
    {
        var images = Member(Stripped("ImagesPage.xaml.cs"), @"\bTask ExecuteAsync\(");
        Assert.Matches(
            @"LiveText\.Confirming\(\s*\(\)\s*=>\s*refreshPlace\.KeepAsync\(pages\.RefreshAsync\)\s*,\s*" +
            @"ImagesInventoryStatusLine\s*,\s*ImagesPullInventoryStatusLine\s*\);",
            images);
        var volumes = Member(Stripped("VolumesPage.xaml.cs"), @"\basync Task ExecuteAsync\(");
        Assert.Matches(
            @"await LiveText\.Confirming\(\s*\(\)\s*=>\s*refreshPlace\.KeepAsync\(pages\.RefreshVolumesAsync\)\s*,\s*" +
            @"VolumesCountLine\s*\);",
            volumes);
        var networks = Member(Stripped("NetworksPage.xaml.cs"), @"\basync Task ReadAsync\(");
        Assert.True(Regex.IsMatch(
            networks,
            @"await LiveText\.Confirming\(\s*\(\)\s*=>\s*refreshPlace\.KeepAsync\(\s*\(\)\s*=>\s*" +
            @"ViewModel\.RefreshAsync\(.*?\)\s*\)\s*,\s*NetworksStatusLine\s*\);",
            RegexOptions.Singleline));
        // Nothing confirms a line by hand: the confirmation would outlive a request that ran no read.
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var byHand = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(root, path)))
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)), @"\bLiveText\.Confirm\s*\("))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();
        Assert.Empty(byHand);

        var window = Stripped("MainWindow.xaml.cs");
        Assert.True(Regex.IsMatch(
            Member(window, @"\basync Task RefreshAsync\(\)"),
            @"footerConfirmsRead = true;\s*try\s*\{.*RunOperationAsync.*\}\s*finally\s*\{\s*footerConfirmsRead = false;\s*\}",
            RegexOptions.Singleline));
        var apply = Member(window, @"\bvoid ApplyInventory\(Inventory snapshot\)");
        Assert.Matches(@"var confirmed = footerConfirmsRead;", apply);
        Assert.Matches(@"\(confirmed \|\| !string\.Equals\(previousSnapshotText,\s*snapshotText", apply);
        Assert.Matches(@"ScheduleSnapshotAnnouncement\(\s*snapshotText\s*\)", apply);

        foreach (var (file, name, id) in new[]
        {
            ("ImagesPage.xaml", "ImagesInventoryStatusLine", "ImagesInventoryStatus"),
            ("ImagesPage.xaml", "ImagesPullInventoryStatusLine", "ImagesPullInventoryStatus"),
            ("VolumesPage.xaml", "VolumesCountLine", "VolumesInventoryCount"),
            ("NetworksPage.xaml", "NetworksStatusLine", "NetworksStatus")
        })
        {
            var line = Assert.Single(TextBlocks(), candidate => candidate.File == file && candidate.Name == name);
            Assert.Equal(id, KeyOf(line));
            Assert.NotNull(LiveRegionSource.Announces(line.Element));
            Assert.NotNull(LiveRegionSource.Subject(line.Element));
        }
    }

    // The trial result dialog tells the person the status, so the line on the page shows it without saying it again. A
    // trial that could not be shown has only the page to say so.
    [Fact]
    public void TheTrialStatusIsShownQuietlyOnlyWhenTheDialogGaveIt()
    {
        var page = Stripped("ImagesPage.xaml.cs");

        Assert.Matches(
            @"if \(HumanSandboxTrialLaunchFlow\.DialogGaveTheStatus\(outcome\)\)\s*LiveText\.ShowQuietly\(ImagesActionStatus,\s*trial\.Status\);\s*" +
            @"else\s*LiveText\.Say\(ImagesActionStatus,",
            page);
        Assert.Matches(
            @"if \(shown\)\s*LiveText\.ShowQuietly\(ImagesActionStatus,\s*shownTrial!\.Status\);\s*else\s*LiveText\.Say\(ImagesActionStatus,",
            page);
        // A line of the page is set through the helper, so the same result a second time is still said. Only clearing
        // sets the text directly.
        Assert.DoesNotMatch(
            @"ImagesActionStatus\.Text\s*=\s*(?:[^""\s]|""[^""])", SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs"));
        Assert.Matches(@"LiveText\.Say\(CopyConfigStatus,", Stripped("AgentSandboxesPage.xaml.cs"));
    }

    // The end of a consent text is a change that nothing else says, so the helper reads it once. The first hint is what the
    // person hears with the dialog that opens, so it is shown quietly: the dialog is the one voice of that moment.
    [Fact]
    public void TheEndOfAConsentTextIsReadOnceAndItsFirstHintIsShownQuietly()
    {
        var view = Stripped("ConsentLayoutView.xaml.cs");
        Assert.Matches(
            @"if \(announce\)\s*LiveText\.Say\(\s*ReadToEndText\s*,\s*text\s*\);\s*else\s*" +
            @"LiveText\.ShowQuietly\(\s*ReadToEndText\s*,\s*text\s*\);",
            Member(view, @"\bvoid ShowReadToEnd\("));

        var gate = Stripped("ConsentReadToEnd.cs");
        Assert.Matches(
            @"view\.ShowReadToEnd\(\s*content\.ReadToEndDone\s*,\s*announce:\s*true\s*\)", Member(gate, @"\bvoid Open\("));
        Assert.Matches(@"view\.ShowReadToEnd\(\s*content\.ReadToEndHint\s*\)", Member(gate, @"\bvoid ShowHint\("));
        Assert.Equal(1, Regex.Count(gate, @"announce:\s*true"));
    }

    // The end of the text replaces the hint above it while the scroll that got there can still run. A line that got lower would
    // move the end away from under that scroll (#396), so the line keeps the height of the hint before it takes the new text.
    [Fact]
    public void TheLineAboveAConsentTextKeepsItsHeightWhenTheEndReplacesTheHint()
    {
        var show = Member(Stripped("ConsentLayoutView.xaml.cs"), @"\bvoid ShowReadToEnd\(");

        var keep = show.IndexOf("ReadToEndText.MinHeight = ReadToEndText.ActualHeight;", StringComparison.Ordinal);
        var say = show.IndexOf("LiveText.Say(", StringComparison.Ordinal);
        Assert.True(keep >= 0 && keep < say, "The line takes its new text before it keeps its height.");
    }

    // The kept height is enough only while the second text needs no more lines than the hint, in every language.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void TheTextForTheEndOfAConsentIsShorterThanItsHint(string locale)
    {
        var values = XDocument.Parse(SourceTree.Read($@"src\PodWin.App\Strings\{locale}\Resources.resw")).Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

        Assert.True(values["ConsentReadToEndDone"].Length < values["ConsentReadToEndHint"].Length * 3 / 4);
    }

    // WinUI raises ContentDialog.Opened when the popup opens and the content's Loaded event on the next frame. A status
    // line takes the text it finds at load for old news, so these dialogs wait for their content before they load,
    // whichever of the two comes first.
    [Theory]
    [InlineData("ImageDetailsDialog.xaml.cs")]
    [InlineData("VolumeDetailsDialog.xaml.cs")]
    [InlineData("ContainerDetailsDialog.xaml.cs")]
    public void ADetailsDialogLoadsItsDataAfterItsContentHasLoaded(string file)
    {
        var code = Stripped(file);

        Assert.Contains("DialogBody.Loaded += (_, _) => contentLoaded.Loaded();", code, StringComparison.Ordinal);
        var opened = Member(code, @"async void Dialog_Opened\(", 4);
        var wait = opened.IndexOf("await contentLoaded.WaitAsync(cancellationToken);", StringComparison.Ordinal);
        var load = opened.IndexOf("await ViewModel.LoadAsync(cancellationToken);", StringComparison.Ordinal);
        Assert.True(wait >= 0 && load > wait, $"{file}: Dialog_Opened loads before the content has loaded.");
        // The wait can last two seconds, and the window can begin to close in them: a dialog that wakes in a closing window
        // loads nothing.
        var closing = Regex.Match(opened, @"if \(AppShutdown\.HasBegun\)\s*return;");
        Assert.True(closing.Success && closing.Index > wait && closing.Index < load,
            $"{file}: Dialog_Opened loads in a window that is closing.");
    }

    // Members of these classes start at the indent that they are given, so a member ends where the next line at that
    // indent begins. The braces of the member itself are at that indent too.
    private static string Member(string code, string declaration, int indent = 4)
    {
        var pad = new string(' ', indent);
        var start = Regex.Match(code, "(?m)^" + pad + @"(?=\S)[^\r\n]*" + declaration);
        Assert.True(start.Success, $"The member {declaration} was not found.");
        var from = start.Index + start.Length;
        var next = Regex.Match(code[from..], "(?m)^" + pad + @"(?![\s{}])");
        return code[start.Index..(next.Success ? from + next.Index : code.Length)];
    }

    private static string Stripped(string fileUnderTheApp) =>
        SourceTree.ReadCode(Path.Combine("src", "PodWin.App", fileUnderTheApp));

    private static bool IsBuildOutput(string relative) =>
        relative.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin");

    private static string Describe(Line line) =>
        $"{line.File} {line.Key} [{line.How}, {line.Mode}" +
        $"{(line.Subject.Length > 0 ? ", subject " + line.Subject : "")}" +
        $"{(line.Phase.Length > 0 ? ", phase " + line.Phase : "")}" +
        $"{(line.Page.Length > 0 ? ", page " + line.Page : "")}]";

    private static string? KeyOf((string File, string? Name, XElement Element) line) =>
        (string?)line.Element.Attribute("AutomationProperties.AutomationId") ?? line.Name;

    private sealed record FoundLine(string File, string? Key, Line Line)
    {
        public Line ToLine() => Line;
    }

    private static IEnumerable<FoundLine> Found()
    {
        foreach (var line in TextBlocks())
        {
            var helper = LiveRegionSource.Announces(line.Element);
            var setting = (string?)line.Element.Attribute("AutomationProperties.LiveSetting");
            if (helper is null && setting is null)
                continue;
            var key = KeyOf(line);
            yield return new(line.File, key, new Line(
                line.File, key ?? "", helper is not null ? "Helper" : "Code", helper ?? setting!,
                LiveRegionSource.Subject(line.Element) ?? "",
                LiveRegionSource.BindingPath(LiveRegionSource.Phase(line.Element)),
                LiveRegionSource.BindingPath(LiveRegionSource.Page(line.Element))));
        }
    }

    private static IEnumerable<(string File, string? Name, XElement Element)> TextBlocks()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        foreach (var path in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(Path.GetRelativePath(root, path)))
                continue;
            var file = Path.GetFileName(path);
            foreach (var element in XDocument.Load(path).Descendants(LiveRegionSource.Presentation + "TextBlock"))
                yield return (file, (string?)element.Attribute(LiveRegionSource.Xaml + "Name"), element);
        }
    }

    private static Dictionary<string, string> EnglishResources() =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!,
                StringComparer.Ordinal);
}
