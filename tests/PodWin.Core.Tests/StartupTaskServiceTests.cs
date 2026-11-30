using System.Runtime.InteropServices;
using PodWin.App.StoreStartup;

namespace PodWin.Core.Tests;

public sealed class StartupTaskServiceTests
{
    private const string sentinel = "windows-detail-that-must-not-be-shown";

    public static TheoryData<Exception> HandledFailures => new()
    {
#pragma warning disable CA2201 // Windows Runtime calls raise COMException for a failed HRESULT, so the service must handle that exact type.
        new COMException(sentinel, unchecked((int)0x80070490)),
#pragma warning restore CA2201
        new InvalidOperationException(sentinel),
        new ArgumentException(sentinel),
        new UnauthorizedAccessException(sentinel),
        new IOException(sentinel),
        new NotSupportedException(sentinel)
    };

    public static TheoryData<Exception> UnhandledFailures => new()
    {
        new OperationCanceledException(sentinel),
        new FormatException(sentinel),
        new TimeoutException(sentinel)
    };

    [Theory]
    [InlineData(LaunchAtSignInState.Unknown)]
    [InlineData(LaunchAtSignInState.Disabled)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.EnabledByPolicy)]
    public async Task ReadingOpensTheDeclaredTaskAndReportsExactlyWhatWindowsSays(LaunchAtSignInState reported)
    {
        var windows = new FakeWindows { State = reported };

        var state = await new StartupTaskService(windows).GetStateAsync(CancellationToken.None);

        Assert.Equal(reported, state);
        Assert.Equal(["open:PodWinStartup"], windows.Events);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.EnabledByPolicy)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    [InlineData(LaunchAtSignInState.Disabled)]
    public async Task EnableRequestsWindowsAndReportsTheOutcomeEvenWhenItIsARefusal(LaunchAtSignInState outcome)
    {
        var windows = new FakeWindows { State = LaunchAtSignInState.Disabled, StateAfterRequest = outcome };

        var state = await new StartupTaskService(windows).EnableAsync(CancellationToken.None);

        Assert.Equal(outcome, state);
        Assert.Equal(["open:PodWinStartup", "request-enable"], windows.Events);
    }

    [Theory]
    [InlineData(LaunchAtSignInState.Disabled)]
    [InlineData(LaunchAtSignInState.DisabledByUser)]
    [InlineData(LaunchAtSignInState.DisabledByPolicy)]
    [InlineData(LaunchAtSignInState.Enabled)]
    [InlineData(LaunchAtSignInState.EnabledByPolicy)]
    [InlineData(LaunchAtSignInState.Unknown)]
    public async Task DisableReopensTheTaskSoTheResultIsWhatWindowsReportsNow(LaunchAtSignInState outcome)
    {
        var windows = new FakeWindows { State = LaunchAtSignInState.Enabled, StateAfterDisable = outcome };

        var state = await Service(windows).DisableAsync(CancellationToken.None);

        Assert.Equal(outcome, state);
        Assert.Equal("open:PodWinStartup", windows.Events[0]);
        Assert.Equal("disable", windows.Events[1]);
        Assert.All(windows.Events.Skip(2), @event => Assert.Equal("open:PodWinStartup", @event));
    }

    [Fact]
    public async Task DisableWaitsForWindowsToStopReportingThePreviouslyEnabledState()
    {
        var windows = new FakeWindows
        {
            State = LaunchAtSignInState.Enabled,
            StateAfterDisable = LaunchAtSignInState.Disabled
        };
        windows.ReopenedStates.Enqueue(LaunchAtSignInState.Enabled);
        windows.ReopenedStates.Enqueue(LaunchAtSignInState.Unknown);
        windows.ReopenedStates.Enqueue(LaunchAtSignInState.DisabledByUser);
        var delays = new List<TimeSpan>();

        var state = await Service(windows, (interval, _) =>
        {
            delays.Add(interval);
            return Task.CompletedTask;
        }).DisableAsync(CancellationToken.None);

        Assert.Equal(LaunchAtSignInState.DisabledByUser, state);
        Assert.Equal(5, windows.Events.Count);
        Assert.Equal(["open:PodWinStartup", "disable", "open:PodWinStartup",
            "open:PodWinStartup", "open:PodWinStartup"], windows.Events);
        Assert.Equal(2, delays.Count);
        Assert.All(delays, interval => Assert.True(interval > TimeSpan.Zero));
    }

    [Theory]
    [MemberData(nameof(HandledFailures))]
    public async Task FailingToOpenTheTaskIsTranslatedForEveryOperation(Exception failure)
    {
        var service = new StartupTaskService(new FakeWindows { OpenFault = failure });

        AssertTranslated(failure, await Assert.ThrowsAsync<LaunchAtSignInException>(
            () => service.GetStateAsync(CancellationToken.None)));
        AssertTranslated(failure, await Assert.ThrowsAsync<LaunchAtSignInException>(
            () => service.EnableAsync(CancellationToken.None)));
        AssertTranslated(failure, await Assert.ThrowsAsync<LaunchAtSignInException>(
            () => service.DisableAsync(CancellationToken.None)));
    }

    [Theory]
    [MemberData(nameof(HandledFailures))]
    public async Task FailingToReadTheStateIsTranslated(Exception failure)
    {
        var service = new StartupTaskService(new FakeWindows { StateFault = failure });

        AssertTranslated(failure, await Assert.ThrowsAsync<LaunchAtSignInException>(
            () => service.GetStateAsync(CancellationToken.None)));
    }

    [Theory]
    [MemberData(nameof(HandledFailures))]
    public async Task FailingTheEnableRequestIsTranslated(Exception failure)
    {
        var windows = new FakeWindows { RequestFault = failure };

        AssertTranslated(failure, await Assert.ThrowsAsync<LaunchAtSignInException>(
            () => new StartupTaskService(windows).EnableAsync(CancellationToken.None)));

        Assert.Equal(["open:PodWinStartup", "request-enable"], windows.Events);
    }

    [Theory]
    [MemberData(nameof(HandledFailures))]
    public async Task FailingToTurnTheTaskOffIsTranslatedWithoutAssumingTheResult(Exception failure)
    {
        var windows = new FakeWindows { State = LaunchAtSignInState.Enabled, DisableFault = failure };

        AssertTranslated(failure, await Assert.ThrowsAsync<LaunchAtSignInException>(
            () => new StartupTaskService(windows).DisableAsync(CancellationToken.None)));

        Assert.Equal(["open:PodWinStartup", "disable"], windows.Events);
    }

    [Theory]
    [MemberData(nameof(UnhandledFailures))]
    public async Task OtherFailuresAreNotTranslated(Exception failure)
    {
        var service = new StartupTaskService(new FakeWindows { OpenFault = failure });

        Assert.Same(failure, await Assert.ThrowsAnyAsync<Exception>(
            () => service.GetStateAsync(CancellationToken.None)));
        Assert.Same(failure, await Assert.ThrowsAnyAsync<Exception>(
            () => service.EnableAsync(CancellationToken.None)));
        Assert.Same(failure, await Assert.ThrowsAnyAsync<Exception>(
            () => service.DisableAsync(CancellationToken.None)));
    }

    [Fact]
    public async Task TheCallersCancellationTokenReachesWindows()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var windows = new FakeWindows();
        var service = new StartupTaskService(windows);

        await service.GetStateAsync(token);
        await service.EnableAsync(token);
        await Service(windows).DisableAsync(token);

        Assert.Equal(4, windows.OpenTokens.Count);
        Assert.All(windows.OpenTokens, opened => Assert.Equal(token, opened));
        Assert.Equal(token, windows.RequestToken);
    }

    private static void AssertTranslated(Exception original, LaunchAtSignInException translated)
    {
        Assert.Equal(original.HResult, translated.HResult);
        Assert.Same(original, translated.InnerException);
        Assert.DoesNotContain(sentinel, translated.Message);
    }

    private static StartupTaskService Service(
        FakeWindows windows,
        Func<TimeSpan, CancellationToken, Task>? wait = null) =>
        new(windows, wait ?? ((_, _) => Task.CompletedTask));

    private sealed class FakeWindows : IStartupTaskSource
    {
        public List<string> Events { get; } = [];
        public List<CancellationToken> OpenTokens { get; } = [];
        public CancellationToken RequestToken { get; private set; }
        public LaunchAtSignInState State { get; set; }
        public LaunchAtSignInState? StateAfterRequest { get; set; }
        public LaunchAtSignInState? StateAfterDisable { get; set; }
        public Exception? OpenFault { get; set; }
        public Exception? StateFault { get; set; }
        public Exception? RequestFault { get; set; }
        public Exception? DisableFault { get; set; }
        public Queue<LaunchAtSignInState> ReopenedStates { get; } = new();
        public bool WasDisabled { get; private set; }

        public Task<IStartupTask> OpenAsync(string taskId, CancellationToken cancellationToken)
        {
            Events.Add($"open:{taskId}");
            OpenTokens.Add(cancellationToken);
            if (OpenFault is { } fault)
                return Task.FromException<IStartupTask>(fault);
            var opened = WasDisabled && ReopenedStates.Count > 0 ? ReopenedStates.Dequeue() : State;
            return Task.FromResult<IStartupTask>(new FakeTask(this, opened));
        }

        public Task<LaunchAtSignInState> RequestEnableAsync(CancellationToken cancellationToken)
        {
            Events.Add("request-enable");
            RequestToken = cancellationToken;
            if (RequestFault is { } fault)
                return Task.FromException<LaunchAtSignInState>(fault);
            State = StateAfterRequest ?? LaunchAtSignInState.Enabled;
            return Task.FromResult(State);
        }

        public void Disable()
        {
            Events.Add("disable");
            if (DisableFault is { } fault)
                throw fault;
            WasDisabled = true;
            State = StateAfterDisable ?? LaunchAtSignInState.Disabled;
        }
    }

    // Like the Windows object, a task keeps the state it had when it was opened.
    private sealed class FakeTask(FakeWindows windows, LaunchAtSignInState opened) : IStartupTask
    {
        public LaunchAtSignInState State => windows.StateFault is { } fault ? throw fault : opened;

        public Task<LaunchAtSignInState> RequestEnableAsync(CancellationToken cancellationToken) =>
            windows.RequestEnableAsync(cancellationToken);

        public void Disable() => windows.Disable();
    }
}
