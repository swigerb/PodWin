using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class SessionLifecycleTests
{
    [Fact]
    public async Task ObservationAndConfirmedTransitionsUseOneExactOwner()
    {
        var runtime = new FakeRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Empty(runtime.Calls);
        Assert.Equal(new RuntimeSession(29, "PodWin Direct & exact"), lifecycle.Target);
        Assert.Equal(SessionState.Stopped, await lifecycle.ObserveAsync(CancellationToken.None));
        Assert.Equal(SessionState.Running, await lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(SessionState.Stopped, await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(["observe", "start", "terminate"], runtime.Calls);
    }

    [Theory]
    [InlineData(null, 29)]
    [InlineData("PodWin Direct & exact", 30)]
    [InlineData("podwin direct & exact", 29)]
    [InlineData("default", 29)]
    public async Task DeniedOrMismatchedConsentMakesZeroRuntimeCalls(string? name, long id)
    {
        var runtime = new FakeRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        RuntimeSession? consent = name is null ? null : new(id, name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.StartAsync(consent, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.TerminateAsync(consent, CancellationToken.None));
        Assert.Empty(runtime.Calls);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
    }

    [Theory]
    [InlineData("observe")]
    [InlineData("start")]
    [InlineData("terminate")]
    public async Task FailureOrInFlightCancellationLeavesUnknownWithoutRetry(string operation)
    {
        var runtime = new FakeRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        await lifecycle.StartAsync(lifecycle.Target, CancellationToken.None);
        foreach (var error in new Exception[] { new IOException("synthetic"), new OperationCanceledException() })
        {
            runtime.Next = _ => Task.FromException<SessionState>(error);
            Assert.Same(error, await Record.ExceptionAsync(() => InvokeAsync(lifecycle, operation, CancellationToken.None)));
            Assert.Equal(SessionState.Unknown, lifecycle.State);
        }
        Assert.Equal(["start", operation, operation], runtime.Calls);
    }

    [Fact]
    public async Task PreDispatchCancellationPreservesStateAndMakesNoNewCall()
    {
        var runtime = new FakeRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        await lifecycle.ObserveAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        foreach (var operation in new[] { "observe", "start", "terminate" })
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InvokeAsync(lifecycle, operation, cancellation.Token));
        Assert.Equal(SessionState.Stopped, lifecycle.State);
        Assert.Equal(["observe"], runtime.Calls);
    }

    [Theory]
    [InlineData(SessionState.Unknown)]
    [InlineData((SessionState)99)]
    public async Task UncertainOutcomeIsNeverPromotedToRunning(SessionState result)
    {
        var runtime = new FakeRuntime { Next = _ => Task.FromResult(result) };
        var lifecycle = new SessionLifecycle(runtime);
        Assert.Equal(SessionState.Unknown, await lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Equal(["start"], runtime.Calls);
    }

    [Fact]
    public async Task OverlapIsRejectedAndLateCancellationCannotPublishSuccess()
    {
        var completion = new TaskCompletionSource<SessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var runtime = new FakeRuntime { Next = token =>
        {
            Assert.Equal(cancellation.Token, token);
            return completion.Task;
        }};
        var lifecycle = new SessionLifecycle(runtime);
        var pending = lifecycle.StartAsync(lifecycle.Target, cancellation.Token);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        await Assert.ThrowsAsync<SessionOperationBusyException>(
            () => lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        cancellation.Cancel();
        completion.SetResult(SessionState.Running);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Equal(["start"], runtime.Calls);
        runtime.Next = null;
        Assert.Equal(SessionState.Stopped, await lifecycle.ObserveAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ReplacementTargetIsRejectedWithoutRuntimeWork()
    {
        var runtime = new FakeRuntime();
        var lifecycle = new SessionLifecycle(runtime);
        runtime.Target = new(30, lifecycle.Target.Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Empty(runtime.Calls);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
    }

    [Fact]
    public async Task TargetChangeDuringDispatchCannotPublishRunning()
    {
        var runtime = new FakeRuntime();
        runtime.Next = _ =>
        {
            runtime.Target = new(30, runtime.Target.Name);
            return Task.FromResult(SessionState.Running);
        };
        var lifecycle = new SessionLifecycle(runtime);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Equal(["start"], runtime.Calls);
    }

    [Theory]
    [InlineData("", 29)]
    [InlineData(" ", 29)]
    [InlineData("--default", 29)]
    [InlineData("PodWin", -1)]
    public void InvalidTargetCannotConstructALifecycle(string name, long id)
    {
        var runtime = new FakeRuntime { Target = new(id, name) };
        Assert.ThrowsAny<ArgumentException>(() => new SessionLifecycle(runtime));
        Assert.Empty(runtime.Calls);
    }

    private static Task<SessionState> InvokeAsync(SessionLifecycle lifecycle, string operation, CancellationToken token) =>
        operation switch
        {
            "observe" => lifecycle.ObserveAsync(token),
            "start" => lifecycle.StartAsync(lifecycle.Target, token),
            _ => lifecycle.TerminateAsync(lifecycle.Target, token)
        };

    private sealed class FakeRuntime : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; set; } = new(29, "PodWin Direct & exact");
        public List<string> Calls { get; } = [];
        public Func<CancellationToken, Task<SessionState>>? Next { get; set; }
        public Task<SessionState> ObserveAsync(CancellationToken token) => CallAsync("observe", SessionState.Stopped, token);
        public Task<SessionState> StartAsync(CancellationToken token) => CallAsync("start", SessionState.Running, token);
        public Task<SessionState> TerminateAsync(CancellationToken token) => CallAsync("terminate", SessionState.Stopped, token);
        private Task<SessionState> CallAsync(string operation, SessionState result, CancellationToken token)
        {
            Calls.Add(operation);
            return Next?.Invoke(token) ?? Task.FromResult(result);
        }
    }
}
