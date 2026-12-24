using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Issue #79 evidence for the session flyout's "Existing WSLc session" picker.
//
// Category A (executed): the real SessionLaunchFlowViewModel driven through a fake ISessionLaunchFlowActions. The
// connected session lives only in the WinUI MainWindow, so a real disconnect cannot run headlessly; the
// "busy/availability" steps replay the ordered SetCanUseRuntime(false) -> SetCanUseRuntime(true) calls the
// real owned-start RunOwnedOperationAsync / RunOperationAsync chain makes and are a replay, not an executed
// native disconnect or WSLc operation.
//
// Category B (source wiring): the actual disconnect chain is
// SessionFlyoutPresenter.Disconnect -> callbacks.Disconnect -> MainWindow.DisconnectSession ->
// ClearConnection / Networks.UpdateAvailability / SetNotice / UpdateControls -> ApplySessionStatus ->
// sessionFlyout.ApplyState, then the presenter's Select(null). These checks pin that no step in that chain, at any
// helper depth, can reset discovery or write the picker placeholder.
public sealed class SessionPickerDisconnectLifecycleTests
{
    private static readonly SessionCreationRequest request = new("PodWin owned", 4, 4096);
    private static readonly RuntimeSession owned = new(29, request.Name);
    private static readonly RuntimeSession external = new(41, "external");
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private const string choose = "Choose a session";
    private const string noExternal = "No external WSLc sessions discovered";

    [Fact]
    public async Task OwnedStartReplayMovesRuntimeAvailabilityFalseThenTrueWithoutChangingOwnedProjection()
    {
        var (viewModel, actions) = Create();

        Expect(viewModel, [], "Session discovery has not started", enabled: false);
        viewModel.BeginDiscovery();
        Expect(viewModel, [], "Discovering sessions…", enabled: false);
        viewModel.ApplyDiscoveredSessions([external]);
        Expect(viewModel, [external], choose, enabled: true);

        viewModel.SetCanUseRuntime(false);
        await StartOwnedAsync(viewModel);
        Assert.Equal(owned, viewModel.Target);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, viewModel.FlowState);
        Expect(viewModel, [external], choose, enabled: false);

        viewModel.ConsentedConnectionCompleted(owned);
        Assert.Equal(SessionState.Running, viewModel.State);
        Assert.Equal(SessionLaunchFlowState.Running, viewModel.FlowState);
        Expect(viewModel, [external], choose, enabled: false);

        AssertBusyAvailabilityFalseThenTrueReplayKeepsProjection(
            viewModel, [external], choose, enabled: true);
        Assert.Equal(["observe"], actions.Calls);
    }

    [Fact]
    public async Task OwnedOnlyDiscoveryNeverImpliesNoSessionsAndNeverOffersTheOwnedTarget()
    {
        var (viewModel, _) = Create();

        viewModel.ApplyDiscoveredSessions([]);
        Expect(viewModel, [], noExternal, enabled: false);

        await StartOwnedAsync(viewModel);
        Expect(viewModel, [], noExternal, enabled: false);

        viewModel.ConsentedConnectionCompleted(owned);
        Expect(viewModel, [], noExternal, enabled: false);
        Assert.Equal(SessionPickerConnectionTarget.Owned, viewModel.ResolveConnectionTarget(owned));

        AssertBusyAvailabilityFalseThenTrueReplayKeepsProjection(
            viewModel, [], noExternal, enabled: false);
    }

    [Fact]
    public async Task RediscoveryThatListsTheOwnedTargetStillOffersOnlyExternalSessions()
    {
        var (viewModel, _) = Create();
        await StartOwnedAsync(viewModel);
        viewModel.ConsentedConnectionCompleted(owned);

        viewModel.ApplyDiscoveredSessions([owned, external]);

        Expect(viewModel, [external], choose, enabled: true);
        Assert.Equal(SessionPickerConnectionTarget.Owned, viewModel.ResolveConnectionTarget(owned));
        Assert.Equal(SessionPickerConnectionTarget.External, viewModel.ResolveConnectionTarget(external));
        AssertBusyAvailabilityFalseThenTrueReplayKeepsProjection(
            viewModel, [external], choose, enabled: true);
    }

    [Fact]
    public void OnlyDiscoveryEntryPointsMayChangeDiscoveryState()
    {
        var discover = Body("MainWindow.xaml.cs", "private async Task DiscoverAsync(");
        var operation = Body("MainWindow.xaml.cs", "private async Task RunOperationAsync(");
        var names = @"\b(?:BeginDiscovery|ApplyDiscoveredSessions|FailDiscovery)\b";
        var viewModelFile = Path.Combine("src", "PodWin.App", "SessionLaunchFlowViewModel.cs");

        var elsewhere = AppFiles("*.cs")
            .Where(file => !file.EndsWith(viewModelFile, StringComparison.OrdinalIgnoreCase))
            .Sum(file => Regex.Count(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file)), names));

        Assert.Equal(1, Regex.Count(discover, @"\bBeginDiscovery\b"));
        Assert.Equal(1, Regex.Count(discover, @"\bApplyDiscoveredSessions\b"));
        Assert.Equal(1, Regex.Count(operation, @"\bFailDiscovery\b"));
        Assert.Equal(3, elsewhere);
    }

    [Fact]
    public void TheDisconnectChainNeverTouchesDiscoveryStateOrThePickerPlaceholder()
    {
        var chain = new (string File, string Signature, string[] AllowedSessionFlowCalls)[]
        {
            ("MainWindow.xaml.cs", "private void DisconnectSession(", []),
            ("MainWindow.xaml.cs", "private void ClearConnection(", []),
            ("MainWindow.xaml.cs", "private void UpdateControls(", ["SetCanUseRuntime"]),
            ("MainWindow.xaml.cs", "private void ApplySessionStatus(", []),
            ("MainWindow.xaml.cs", "private void SetNotice(", []),
            (@"Shell\SessionFlyoutPresenter.cs", "private void Disconnect(", []),
            (@"Shell\SessionFlyoutPresenter.cs", "public void ApplyState(", []),
            (@"Shell\SessionFlyoutPresenter.cs", "public void ApplyAccent(", [])
        };

        foreach (var (file, signature, allowed) in chain)
        {
            var body = Body(file, signature);
            Assert.DoesNotMatch(@"\b(?:BeginDiscovery|ApplyDiscoveredSessions|FailDiscovery)\b", body);
            Assert.DoesNotMatch(@"\b(?:discoveryFailed|discoveryInProgress)\s*=(?!=)", body);
            Assert.DoesNotMatch(@"\b(?:SessionPicker|Picker)\s*\.\s*(?:PlaceholderText|ItemsSource)\s*=(?!=)", body);
            var calls = Regex.Matches(body, @"\bsessionFlow\s*\.\s*(\w+)\s*\(")
                .Select(match => match.Groups[1].Value).Distinct().Order();
            Assert.True(!calls.Except(allowed).Any(),
                $"{signature} calls sessionFlow.{string.Join(", ", calls.Except(allowed))}.");
        }
    }

    [Fact]
    public void ThePlaceholderHasOneCodeWriterAndOneBindingBothFedByTheSameProjection()
    {
        var writers = AppFiles("MainWindow*.cs").Concat(AppFiles(@"Shell\*.cs"))
            .SelectMany(file => Regex.Matches(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(file)),
                @"\b(?:SessionPicker|Picker)\s*\.\s*PlaceholderText(?:Property)?\b").Select(_ => file))
            .ToArray();
        var select = Body(@"Shell\SessionFlyoutPresenter.cs", "private void Select(");
        var disconnect = Body(@"Shell\SessionFlyoutPresenter.cs", "private void Disconnect(");
        var picker = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\MainWindow.xaml")).Descendants()
            .Single(element => (string?)element.Attribute(xaml + "Name") == "SessionPicker");

        Assert.Single(writers);
        Assert.EndsWith(@"Shell\SessionFlyoutPresenter.cs", writers[0], StringComparison.OrdinalIgnoreCase);
        Assert.Matches(
            @"parts\.Picker\.ItemsSource\s*=\s*items;\s*" +
            @"parts\.Picker\.PlaceholderText\s*=\s*sessionFlow\.SessionPickerPlaceholderText;\s*" +
            @"parts\.Picker\.SelectedItem\s*=\s*selectedItem\s+is\s+null", select);
        Assert.Equal("{x:Bind sessionFlow.SessionPickerPlaceholderText, Mode=OneWay}",
            (string?)picker.Attribute("PlaceholderText"));
        Assert.Null(picker.Attribute("ItemsSource"));
        Assert.DoesNotMatch(@"PlaceholderText", disconnect);
    }

    [Fact]
    public void DisconnectRunsTheWindowChainThenResetsThePickerLast()
    {
        var disconnect = Body(@"Shell\SessionFlyoutPresenter.cs", "private void Disconnect(");
        var window = SourceTree.ReadCode(@"src\PodWin.App\MainWindow.xaml.cs");
        var presenter = SourceTree.ReadCode(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var windowChain = Regex.Replace(Body("MainWindow.xaml.cs", "private void DisconnectSession("), @"\s+", "");

        Assert.Matches(@"callbacks\.Disconnect\(\);\s*Select\(null\);\s*\}\s*\}\s*$", disconnect);
        Assert.Matches(@"Func<Task>\s+ConnectSelectedAsync,\s*Action\s+Disconnect,\s*Action\s+InvalidSelection", presenter);
        Assert.Matches(@"ConnectSessionAsync,\s*DisconnectSession,\s*\(\)\s*=>\s*ShowOperationFailureNotice", window);
        Assert.Matches(@"DisconnectSession\s*=\s*\(\)\s*=>\s*sessionFlyout\.DisconnectFromPage\(\)", window);
        // Disconnecting has no question, except while a shell is open (#338): then DisconnectFlow asks first, and only a Yes
        // runs the local disconnection.
        Assert.Matches(
            @"public void DisconnectFromPage\(\)\s*\{\s*Dismiss\(\);\s*" +
            @"_ = FinishDisconnectAsync\(DisconnectFlow\.RunAsync\(DisconnectQuestion\(\), Disconnect\), restoreFocus: false\);\s*\}",
            presenter);
        Assert.StartsWith("{ClearConnection();viewModel.Networks.UpdateAvailability();SetNotice(", windowChain);
        Assert.EndsWith("UpdateControls();}", windowChain);
    }

    private static (SessionLaunchFlowViewModel ViewModel, FakeActions Actions) Create()
    {
        var actions = new FakeActions();
        var viewModel = new SessionLaunchFlowViewModel(
            actions, LocalizationTests.English, PodWinChannelCapabilities.Direct);
        viewModel.SetCanUseRuntime(true);
        return (viewModel, actions);
    }

    private static async Task StartOwnedAsync(SessionLaunchFlowViewModel viewModel)
    {
        viewModel.AuthorizeConsolidatedConnect();
        await viewModel.CreateAsync(request, (_, _) => Task.FromResult(true), default);
    }

    private static void Expect(
        SessionLaunchFlowViewModel viewModel, RuntimeSession[] items, string placeholder, bool enabled)
    {
        Assert.Equal(items, viewModel.ExternalSessions);
        Assert.DoesNotContain(owned, viewModel.ExternalSessions);
        Assert.Equal(placeholder, viewModel.SessionPickerPlaceholderText);
        Assert.Equal(enabled, viewModel.SessionPickerIsEnabled);
    }

    // Replays the actual owned-operation availability boundary: UpdateControls sets false when busy starts,
    // then sets true in RunOperationAsync's finally block after the operation/owned connection completes.
    private static void AssertBusyAvailabilityFalseThenTrueReplayKeepsProjection(
        SessionLaunchFlowViewModel viewModel, RuntimeSession[] items, string placeholder, bool enabled)
    {
        var target = viewModel.Target;
        var state = viewModel.State;
        var flow = viewModel.FlowState;

        viewModel.SetCanUseRuntime(false);
        Expect(viewModel, items, placeholder, enabled: false);
        viewModel.SetCanUseRuntime(true);

        Expect(viewModel, items, placeholder, enabled);
        Assert.Equal(SessionDiscoveryState.Succeeded, viewModel.SessionDiscoveryState);
        Assert.Equal(target, viewModel.Target);
        Assert.Equal(state, viewModel.State);
        Assert.Equal(flow, viewModel.FlowState);
    }

    private static IEnumerable<string> AppFiles(string pattern)
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"));
    }

    private static string Body(string appRelativeFile, string signature)
    {
        var source = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", appRelativeFile)).ReplaceLineEndings("\n");
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method not found: {signature}");
        Assert.Equal(-1, source.IndexOf(signature, start + 1, StringComparison.Ordinal));
        var open = source.IndexOf('{', start);
        Assert.True(open >= 0, $"Method body not found: {signature}");
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[open..(index + 1)];
        }

        throw new InvalidOperationException($"Method body is incomplete: {signature}");
    }

    private sealed class FakeActions : ISessionLaunchFlowActions
    {
#pragma warning disable CS0067
        public event Action<SessionState>? StateChanged;
#pragma warning restore CS0067

        public List<string> Calls { get; } = [];
        public RuntimeSession? Target { get; private set; }
        public SessionState State { get; } = SessionState.Running;
        public bool HoldsUnfinishedAttempt => false;

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken token)
        {
            Target = owned;
            return Task.FromResult(new SessionLaunchOutcome(SessionLaunchFailureKind.None, owned, "not displayed"));
        }

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken token)
        {
            Calls.Add("observe");
            return Task.FromResult(SessionState.Running);
        }

        public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
