using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionPickerRediscoveryTests
{
    private static readonly RuntimeSession owned = new(29, "owned");
    private static readonly RuntimeSession first = new(41, "first");
    private static readonly RuntimeSession second = new(42, "second");

    [Fact]
    public void SessionPickerRediscoveryKeepsLastKnownItemsWhileDisabled()
    {
        var viewModel = CreateViewModel();
        viewModel.ApplyDiscoveredSessions([owned, first]);

        viewModel.BeginDiscovery();

        Assert.Equal([first], viewModel.ExternalSessions);
        Assert.Equal(SessionDiscoveryState.Discovering, viewModel.SessionDiscoveryState);
        Assert.False(viewModel.SessionPickerIsEnabled);
        Assert.True(viewModel.SessionPickerShowsEmptyState);
        Assert.Equal(
            LocalizationTests.English.GetString("SessionPickerDiscoveryInProgress"),
            viewModel.SessionPickerName);
    }

    [Fact]
    public void SessionPickerFailedRediscoveryKeepsLastKnownItems()
    {
        var viewModel = CreateViewModel();
        viewModel.ApplyDiscoveredSessions([owned, first]);
        viewModel.BeginDiscovery();

        viewModel.FailDiscovery();

        Assert.Equal([first], viewModel.ExternalSessions);
        Assert.Equal(SessionDiscoveryState.Failed, viewModel.SessionDiscoveryState);
        Assert.False(viewModel.SessionPickerIsEnabled);
        var failureText = LocalizationTests.English.GetString("SessionPickerDiscoveryFailed");
        Assert.Equal(failureText, viewModel.SessionPickerName);
        Assert.Equal(failureText, viewModel.SessionPickerHelpText);
        Assert.Equal(failureText, viewModel.SessionPickerPlaceholderText);
    }

    [Fact]
    public void MainWindowRediscoveryDoesNotClearConnectionOrInventory()
    {
        var method = Method(
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"),
            "private async Task DiscoverAsync()");

        Assert.DoesNotContain("ClearConnection();", method, StringComparison.Ordinal);
        Assert.DoesNotContain("connection.Disconnect();", method, StringComparison.Ordinal);
        Assert.DoesNotContain("inventory = null;", method, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionPickerSuccessfulRediscoveryReplacesLastKnownProjection()
    {
        var viewModel = CreateViewModel();
        viewModel.ApplyDiscoveredSessions([owned, first]);
        viewModel.BeginDiscovery();

        Assert.Equal([first], viewModel.ExternalSessions);
        viewModel.ApplyDiscoveredSessions([owned, second]);

        Assert.Equal([second], viewModel.ExternalSessions);
        Assert.DoesNotContain(first, viewModel.ExternalSessions);
        Assert.Equal(SessionDiscoveryState.Succeeded, viewModel.SessionDiscoveryState);
        Assert.True(viewModel.SessionPickerIsEnabled);
    }

    private static string Method(string source, string signature)
    {
        source = source.ReplaceLineEndings("\n");
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method not found: {signature}");
        var open = source.IndexOf('{', start);
        Assert.True(open >= 0, $"Method body not found: {signature}");
        var depth = 0;
        for (var index = open; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[start..(index + 1)];
        }

        throw new InvalidOperationException($"Method body is incomplete: {signature}");
    }

    private static SessionLaunchFlowViewModel CreateViewModel() =>
        new(new FakeActions { Target = owned }, LocalizationTests.English, PodWinChannelCapabilities.Direct);

    private sealed class FakeActions : ISessionLaunchFlowActions
    {
#pragma warning disable CS0067
        public event Action<SessionState>? StateChanged;
#pragma warning restore CS0067

        public RuntimeSession? Target { get; init; }
        public SessionState State { get; init; } = SessionState.Running;
        public bool HoldsUnfinishedAttempt => false;

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest request,
            SessionCreationRequest? confirmedRequest,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest request,
            SessionCreationRequest? confirmedRequest,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SessionState> ObserveAsync(
            RuntimeSession? confirmedTarget,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SessionState> TerminateAsync(
            RuntimeSession? confirmedTarget,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
