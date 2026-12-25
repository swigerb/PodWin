using Microsoft.Extensions.DependencyInjection;
using PodWin.App;
using PodWin.Presentation;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Resolves the production session graph (AppServices.AddSessionServices) with fake runtime edges only.
[SupportedOSPlatform("windows")]
public sealed class AppServicesCompositionTests
{
    private static SessionCreationRequest Request => new("PodWin", 2, 2048);
    private static RuntimeSession Target => new(29, "PodWin");
    private static readonly string[] infoCall = ["info", "--format", "json"];
    private static readonly string[] startCall = ["start"];
    private static readonly string[] sessionPrefix = ["--session", "PodWin"];

    [Fact]
    public async Task ProductionSessionGraphResolvesWithoutTouchingTheRuntime()
    {
        var edges = new Edges();
        await using var provider = edges.Build();

        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();

        Assert.Same(flow, provider.GetRequiredService<SessionLaunchFlowViewModel>());
        Assert.IsType<OwnedSessionLaunchFlowActions>(provider.GetRequiredService<ISessionLaunchFlowActions>());
        Assert.IsType<OwnedSessionLifecycleActions>(provider.GetRequiredService<ISessionLifecycleActions>());
        Assert.Same(provider.GetRequiredService<OwnedSessionService>(), provider.GetRequiredService<OwnedSessionService>());
        _ = provider.GetRequiredService<SessionLifecycleViewModel>();
        _ = provider.GetRequiredService<SessionObservationFlow>();
        _ = provider.GetRequiredService<SessionShutdownCoordinator>();
        Assert.Equal(SessionLaunchFlowState.Ready, flow.FlowState);
        Assert.Null(flow.Target);
        edges.AssertUntouched();
    }

    [Fact]
    public async Task LifetimeDrainsSandboxAdmissionBeforeAnyOwnerOrProviderReleaseAndOnlyOnce()
    {
        var edges = new Edges();
        var services = edges.Services();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        services.AddSingleton(provider => new AppServiceLifetime((IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>(), async token =>
            {
                calls++;
                entered.SetResult();
                await release.Task.WaitAsync(token);
                Assert.Equal(0, edges.Factory.Owner.DisposeCalls);
                Assert.Equal(0, edges.Storage.DisposeCalls);
            }));
        var provider = services.BuildServiceProvider();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var closing = lifetime.ShutdownAsync(Target, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(closing.IsCompleted);
        Assert.Equal(0, edges.Factory.Owner.DisposeCalls);
        release.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(5));
        await lifetime.DisposeAfterExitAsync();
        Assert.Equal(1, calls);
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, edges.Storage.DisposeCalls);
    }

    [Fact]
    public async Task ProductionLifetimeAwaitsOwnerReleaseAndDisposesTheActualProviderOnce()
    {
        var edges = new Edges();
        var provider = edges.Build();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var owner = provider.GetRequiredService<OwnedSessionService>();
        var lifecycle = await owner.CreateAsync(Request, Request, CancellationToken.None);
        var helper = await owner.AcquireHelperLeaseAsync(Target, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => lifetime.ShutdownAsync(null, default));
        Assert.Equal(0, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(0, edges.Storage.DisposeCalls);
        Assert.Same(owner, provider.GetRequiredService<OwnedSessionService>());

        await Task.WhenAll(lifetime.ShutdownAsync(lifecycle.Target, default),
            lifetime.ShutdownAsync(lifecycle.Target, default)).WaitAsync(TimeSpan.FromSeconds(10));
        await lifetime.DisposeAfterExitAsync();
        await helper.DisposeAsync();

        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, edges.Storage.DisposeCalls);
        Assert.Equal(startCall, edges.Factory.Owner.Calls);
        Assert.Throws<ObjectDisposedException>(() => provider.GetRequiredService<OwnedSessionService>());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => helper.ReadInventoryAsync(default));
    }

    [Fact]
    public async Task ProductionLifetimeRetriesOwnerFailureBeforeDisposingProvider()
    {
        var edges = new Edges();
        var provider = edges.Build();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var owner = provider.GetRequiredService<OwnedSessionService>();
        await owner.CreateAsync(Request, Request, default);
        edges.Factory.Owner.ReleaseFailure = new IOException("synthetic release failure");
        await Assert.ThrowsAsync<SessionOwnerException>(() => lifetime.ShutdownAsync(Target, default));
        Assert.Equal(0, edges.Storage.DisposeCalls);
        Assert.Same(owner, provider.GetRequiredService<OwnedSessionService>());

        edges.Factory.Owner.ReleaseFailure = null;
        await lifetime.ShutdownAsync(Target, default);
        Assert.Equal(2, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, edges.Storage.DisposeCalls);
    }

    [Fact]
    public async Task LifetimeForwardsUnknownRequestConfirmation()
    {
        var edges = new Edges();
        var provider = edges.Build();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var owner = provider.GetRequiredService<OwnedSessionService>();
        edges.Factory.Owner.StartFailure = new IOException("synthetic start failure");
        await Assert.ThrowsAsync<SessionOwnerException>(() => owner.CreateAsync(Request, Request, default));

        // Refusal does not dispose the provider.
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifetime.ShutdownAsync(null, default));
        Assert.Equal(0, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(0, edges.Storage.DisposeCalls);
        Assert.Same(owner, provider.GetRequiredService<OwnedSessionService>());

        // Confirmation disposes the provider once.
        await lifetime.ShutdownAsync(null, default, Request);
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, edges.Storage.DisposeCalls);
        Assert.Throws<ObjectDisposedException>(() => provider.GetRequiredService<OwnedSessionService>());
    }

    [Fact]
    public async Task ProductionLifetimeWaitsForContainerOwnedAsyncCleanupWithinTheBound()
    {
        var edges = new Edges();
        var services = edges.Services();
        services.AddSingleton<GatedAsyncDisposable>();
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>(),
            serviceDisposalBound: TimeSpan.FromSeconds(10)));
        var provider = services.BuildServiceProvider();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var gated = provider.GetRequiredService<GatedAsyncDisposable>();
        var shutdown = lifetime.ShutdownAsync(null, default);
        await gated.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var repeat = lifetime.DisposeAfterExitAsync();
        try
        {
            Assert.False(shutdown.IsCompleted);
            Assert.False(repeat.IsCompleted);
        }
        finally { gated.Release.TrySetResult(); }
        await Task.WhenAll(shutdown, repeat).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, gated.DisposeCalls);
    }

    [Fact]
    public async Task ProductionLifetimeRetriesStorageFailureWithoutReleasingOwnerTwice()
    {
        var edges = new Edges();
        var provider = edges.Build();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        edges.Storage.ReleaseFailure = new IOException("synthetic storage release failure");
        await Assert.ThrowsAsync<IOException>(() => lifetime.ShutdownAsync(Target, default));
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, edges.Storage.DisposeCalls);

        edges.Storage.ReleaseFailure = null;
        await lifetime.ShutdownAsync(Target, default);
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(2, edges.Storage.DisposeCalls);
    }

    [Fact]
    public async Task ProductionLifetimeReplaysProviderFailureRatherThanReportingSuccess()
    {
        var edges = new Edges();
        var services = edges.Services();
        services.AddSingleton<FailingDisposable>();
        var provider = services.BuildServiceProvider();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var failing = provider.GetRequiredService<FailingDisposable>();
        var first = await Assert.ThrowsAsync<IOException>(() => lifetime.ShutdownAsync(null, default));
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(() => lifetime.ShutdownAsync(null, default)));
        Assert.Same(first, await Assert.ThrowsAsync<IOException>(lifetime.DisposeAfterExitAsync));
        Assert.Equal(1, failing.DisposeCalls);
    }

    [Fact]
    public async Task ProviderDisposalAfterTheOwnerPhaseIsBoundedAndRecorded()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        var services = edges.Services(log.Diagnostics);
        services.AddSingleton<NeverCompletingAsyncDisposable>();
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>(),
            diagnostics: log.Diagnostics,
            serviceDisposalBound: TimeSpan.FromMilliseconds(50)));
        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var never = provider.GetRequiredService<NeverCompletingAsyncDisposable>();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();

        await lifetime.ShutdownAsync(null, default).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(lifetime.OwnerPhaseCompleted);
        Assert.Contains("ShutdownServicesTimedOut", log.Events());

        Assert.False(await lifetime.DisposeAfterExitAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        never.Release();
        await never.Completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await lifetime.DisposeAfterExitAsync().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task OwnerReleaseIsNeverTimeBoxed()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        edges.Factory.Owner.ReleaseGate = new BlockingGate();
        var services = edges.Services(log.Diagnostics);
        var bound = TimeSpan.FromMilliseconds(50);
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>(),
            diagnostics: log.Diagnostics,
            serviceDisposalBound: bound));
        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var owner = provider.GetRequiredService<OwnedSessionService>();
        await owner.CreateAsync(Request, Request, default);
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var shutdown = lifetime.ShutdownAsync(Target, default);

        await edges.Factory.Owner.ReleaseGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(TimeSpan.FromMilliseconds(bound.TotalMilliseconds * 10));
        Assert.False(shutdown.IsCompleted);
        Assert.False(lifetime.OwnerPhaseCompleted);

        edges.Factory.Owner.ReleaseGate.Release();
        await shutdown.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(lifetime.OwnerPhaseCompleted);
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
    }

    [Fact]
    public async Task AbnormalExitWithAHeldOwnerWaitsForRelease()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        edges.Factory.Owner.ReleaseGate = new BlockingGate();
        var services = edges.Services(log.Diagnostics);
        var bound = TimeSpan.FromMilliseconds(50);
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>(),
            diagnostics: log.Diagnostics,
            serviceDisposalBound: bound));
        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var owner = provider.GetRequiredService<OwnedSessionService>();
        await owner.CreateAsync(Request, Request, default);
        var exit = provider.GetRequiredService<AppServiceLifetime>().DisposeAfterExitAsync();

        await edges.Factory.Owner.ReleaseGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(TimeSpan.FromMilliseconds(bound.TotalMilliseconds * 10));
        Assert.False(exit.IsCompleted);

        edges.Factory.Owner.ReleaseGate.Release();
        Assert.True(await exit.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
    }

    [Fact]
    public async Task ShutdownNeverNeedsTheCallersContextToFinish()
    {
        var edges = new Edges();
        var services = edges.Services();
        services.AddSingleton<DelayedAsyncDisposable>();
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>()));
        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var delayed = provider.GetRequiredService<DelayedAsyncDisposable>();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var previous = SynchronizationContext.Current;
        Task shutdown;
        Task<bool> exit;

        SynchronizationContext.SetSynchronizationContext(new DroppedSynchronizationContext());
        try
        {
            shutdown = lifetime.ShutdownAsync(null, default);
            exit = lifetime.DisposeAfterExitAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        await Task.WhenAll(shutdown, exit).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await exit);
        Assert.Equal(1, delayed.DisposeCalls);
    }

    [Fact]
    public async Task CloseRequestedWhileBusyIsDeferredAndResumesOnceWhenIdle()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var host = new FakeCloseHost { Busy = true };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestClose());
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["notice:Deferred"], host.Calls);
        Assert.Equal(["ShutdownRequested", "ShutdownDeferredBusy"], log.Events());

        host.Busy = false;
        close.NotifyIdle();
        Assert.Single(host.Posted);
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["notice:Deferred", "begin-teardown", "close-window"], host.Calls);
        Assert.Equal(1, host.Calls.Count(call => call == "close-window"));
        Assert.Equal(1, log.Events().Count(item => item == "ShutdownResumed"));
        Assert.Equal("ShutdownWindowClosed", log.Events().Last());
    }

    [Fact]
    public async Task DeclinedWindowCloseCanBeRequestedAgain()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var host = new FakeCloseHost { ExitConfirmation = false };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        Assert.Empty(host.Calls);
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(close.RequestCloseFromWindow());
        Assert.Single(host.Posted);
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, host.Calls.Count(call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal)));
        Assert.Equal(2, host.Calls.Count(call => call == "notice:Cleared"));
        Assert.Equal(2, log.Events().Count(item => item == "ShutdownDeclined"));
        Assert.DoesNotContain("close-window", host.Calls);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task WindowCloseArrivingDuringConsentIsCoalesced()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var confirmation = new TaskCompletionSource<bool?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost();
        host.ExitConfirmations.Enqueue(confirmation);
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        host.RunPosted();
        Assert.Single(host.Calls, call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal));

        Assert.True(close.RequestCloseFromWindow());
        Assert.Empty(host.Posted);
        confirmation.SetResult(false);
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(host.Calls, call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal));
        Assert.Equal(2, log.Events().Count(item => item == "ShutdownRequested"));
        Assert.Single(log.Events(), item => item == "ShutdownDeclined");
        Assert.Empty(host.Posted);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task WindowCloseArrivingAfterConsentStartsClosingWaitsForDeclineThenRetries()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var first = new TaskCompletionSource<bool?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost { ExitConfirmation = false };
        host.ExitConfirmations.Enqueue(first);
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestCloseFromWindow();
        host.RunPosted();
        host.InvokePostsInline = true;
        close.NotifyCloseConsentClosing();
        close.RequestCloseFromWindow();
        Assert.Empty(host.Posted);

        var firstCompletion = close.Completion;
        first.SetResult(false);
        await firstCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, host.Calls.Count(call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal)));
        Assert.Equal(2, log.Events().Count(item => item == "ShutdownRequested"));
        Assert.Equal(2, log.Events().Count(item => item == "ShutdownDeclined"));
        Assert.Empty(host.Posted);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task QueuedWindowCloseIsNotRetriedWhenConsentIsAccepted()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var confirmation = new TaskCompletionSource<bool?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost();
        host.ExitConfirmations.Enqueue(confirmation);
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        host.RunPosted();
        close.NotifyCloseConsentClosing();
        Assert.True(close.RequestCloseFromWindow());
        Assert.Empty(host.Posted);

        confirmation.SetResult(true);
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(host.Calls, call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal));
        Assert.Single(host.Calls, call => call == "begin-teardown");
        Assert.Single(host.Calls, call => call == "close-window");
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Empty(host.Posted);
    }

    [Fact]
    public async Task ConsentExceptionAfterQueuedWindowCloseLeavesCoordinatorRetryable()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var confirmation = new TaskCompletionSource<bool?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost { ExitConfirmation = false };
        host.ExitConfirmations.Enqueue(confirmation);
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestCloseFromWindow();
        host.RunPosted();
        close.NotifyCloseConsentClosing();
        close.RequestCloseFromWindow();
        confirmation.SetException(new IOException("synthetic consent failure"));
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains("notice:ConsentUnavailable", host.Calls);
        Assert.Contains("ShutdownFailed", log.Events());
        Assert.Empty(host.Posted);
        Assert.False(close.IsActive);
        Assert.DoesNotContain("close-window", host.Calls);

        Assert.True(close.RequestCloseFromWindow());
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, host.Calls.Count(call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal)));
        Assert.Contains("notice:Cleared", host.Calls);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task FailedWindowClosePostIsExplainedAndCanBeRetried()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var confirmation = new TaskCompletionSource<bool?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost { ExitConfirmation = false };
        host.ExitConfirmations.Enqueue(confirmation);
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        host.RunPosted();
        close.NotifyCloseConsentClosing();
        close.RequestCloseFromWindow();
        host.PostsSucceed = false;
        confirmation.SetResult(false);
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(host.Posted);
        Assert.Contains("notice:ConsentUnavailable", host.Calls);
        Assert.Contains("ShutdownConsentUnavailable", log.Events());
        Assert.False(close.IsActive);
        Assert.Single(host.Calls, call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal));

        host.PostsSucceed = true;
        Assert.True(close.RequestCloseFromWindow());
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, host.Calls.Count(call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal)));
        Assert.Contains("notice:Cleared", host.Calls);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task WindowCloseFromWindowIsPostedBeforeStartingCoordinator()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var host = new FakeCloseHost { ExitConfirmation = false };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        Assert.Single(host.Posted);
        Assert.Empty(host.Calls);
        Assert.True(close.Completion.IsCompleted);
        Assert.True(close.IsActive);

        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(host.Calls, call => call.StartsWith(
            "confirm-exit:", StringComparison.Ordinal));
        Assert.Empty(host.Posted);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task WindowCloseWithActiveDialogCancelsHidesAwaitsAndReentersOnce()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost
        {
            ActiveDialog = true,
            DialogHidden = hidden.Task
        };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        Assert.Equal(["hide-dialog"], host.Calls);
        Assert.False(close.Completion.IsCompleted);
        Assert.True(close.IsActive);

        Assert.True(close.RequestCloseFromWindow());
        Assert.Single(host.Calls, call => call == "hide-dialog");
        Assert.Empty(host.Posted);

        host.ActiveDialog = false;
        hidden.SetResult();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(host.Posted);

        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["hide-dialog", "begin-teardown", "close-window"], host.Calls);
        Assert.Single(host.Calls, call => call == "hide-dialog");
        Assert.Single(host.Calls, call => call == "begin-teardown");
        Assert.Single(host.Calls, call => call == "close-window");
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task WindowCloseWithActiveDialogStillShowsOwnedSessionExitConsent()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost
        {
            ActiveDialog = true,
            DialogHidden = hidden.Task,
            ExitConfirmation = false
        };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        host.ActiveDialog = false;
        hidden.SetResult();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["hide-dialog", $"confirm-exit:{Target.Id}", "notice:Cleared"], host.Calls);
        Assert.DoesNotContain("begin-teardown", host.Calls);
        Assert.DoesNotContain("close-window", host.Calls);
        Assert.Contains("ShutdownDeclined", log.Events());
    }

    [Fact]
    public async Task DeferredCloseStartingDirectlyClearsResumeStateBeforeConsentCompletes()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var declined = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stillOpen = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost { Busy = true };
        host.ExitConfirmations.Enqueue(declined);
        host.ExitConfirmations.Enqueue(stillOpen);
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        Assert.Equal(1, host.SealCalls);
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        host.Busy = false;
        close.NotifyIdle();
        Assert.Single(host.Posted);

        close.RequestClose();
        Assert.Single(host.Calls, call => call.StartsWith("confirm-exit:", StringComparison.Ordinal));
        host.RunPosted();
        declined.SetResult(false);
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        close.NotifyIdle();
        if (host.Posted.TryDequeue(out var resume))
            resume();
        var prompts = host.Calls.Count(call => call.StartsWith("confirm-exit:", StringComparison.Ordinal));
        Assert.Equal((false, 1), (close.IsActive, prompts));
    }

    [Fact]
    public async Task ResumedCloseStillAsksBeforeReleasingAnOwner()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var host = new FakeCloseHost { Busy = true, ExitConfirmation = false };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        host.Busy = false;
        close.NotifyIdle();
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([
            "notice:Deferred", $"confirm-exit:{Target.Id}", "notice:Cleared"
        ], host.Calls);
        Assert.Contains("ShutdownDeclined", log.Events());
        Assert.Equal(0, edges.Factory.Owner.DisposeCalls);
        Assert.DoesNotContain("close-window", host.Calls);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task DeferredCloseHidesADialogOpenedBeforeResume()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var hidden = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost { Busy = true, DialogHidden = hidden.Task };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        host.ActiveDialog = true;
        host.Busy = false;
        close.NotifyIdle();
        host.RunPosted();
        await Task.Yield();
        Assert.Equal(["notice:Deferred", "hide-dialog"], host.Calls);

        host.ActiveDialog = false;
        hidden.SetResult();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["notice:Deferred", "hide-dialog", "begin-teardown", "close-window"], host.Calls);
    }

    [Fact]
    public async Task ScheduledCloseRechecksForADialogBeforeStartingTeardown()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var firstHide = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new FakeCloseHost { ActiveDialog = true, DialogHidden = firstHide.Task };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestCloseFromWindow();
        Assert.Equal(1, host.SealCalls);
        host.ActiveDialog = false;
        firstHide.SetResult();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(host.Posted);

        host.ActiveDialog = true;
        host.RunPosted();
        await Task.Yield();
        host.ActiveDialog = false;
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        host.RunPosted();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, host.Calls.Count(call => call == "hide-dialog"));
        Assert.Single(host.Calls, call => call == "begin-teardown");
        Assert.Single(host.Calls, call => call == "close-window");
    }

    [Fact]
    public async Task CloseWaitsForAnInFlightOwnerOperationInsteadOfFailing()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        edges.Factory.CreateGate = new BlockingGate();
        await using var provider = edges.Build(log.Diagnostics);
        var owner = provider.GetRequiredService<OwnedSessionService>();
        var creating = owner.CreateAsync(Request, Request, default);
        await edges.Factory.CreateGate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var host = new FakeCloseHost();
        var close = new WindowCloseCoordinator(host, owner,
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics,
            TimeSpan.FromMilliseconds(50));

        try
        {
            close.RequestClose();
            await host.NoticeShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Contains("notice:Closing", host.Calls);
            Assert.DoesNotContain("ShutdownFailed", log.Events());
            Assert.DoesNotContain(host.Calls, call => call.StartsWith("confirm-", StringComparison.Ordinal));
            Assert.False(close.Completion.IsCompleted);
        }
        finally
        {
            edges.Factory.CreateGate.Release();
        }

        await creating.WaitAsync(TimeSpan.FromSeconds(5));
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains($"confirm-exit:{Target.Id}", host.Calls);
        Assert.Equal(1, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, host.Calls.Count(call => call == "close-window"));
        Assert.DoesNotContain("ShutdownFailed", log.Events());
    }

    [Fact]
    public async Task WindowCloseDuringTeardownIsCoalesced()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        var closeSandboxesCalls = 0;
        var services = edges.Services(log.Diagnostics);
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider,
            provider.GetRequiredService<SessionShutdownCoordinator>(),
            _ =>
            {
                closeSandboxesCalls++;
                return Task.CompletedTask;
            },
            log.Diagnostics));
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var teardown = new BlockingGate();
        var host = new FakeCloseHost { TeardownGate = teardown };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        Assert.True(close.RequestCloseFromWindow());
        Assert.Single(host.Posted);
        host.RunPosted();
        await teardown.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(close.RequestCloseFromWindow());
        Assert.Empty(host.Posted);
        teardown.Release();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, log.Events().Count(item => item == "ShutdownRequested"));
        Assert.Equal(1, log.Events().Count(item => item == "ShutdownTeardownStarted"));
        Assert.DoesNotContain(host.Calls, item =>
            item.StartsWith("confirm-", StringComparison.Ordinal));
        Assert.Equal(1, host.Calls.Count(item => item == "begin-teardown"));
        Assert.Equal(1, host.Calls.Count(item => item == "close-window"));
        Assert.Equal(1, closeSandboxesCalls);
    }

    [Fact]
    public async Task ConfirmationThatCannotBeShownIsExplainedAndReleasesNothing()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var host = new FakeCloseHost { ExitConfirmation = null };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains("notice:ConsentUnavailable", host.Calls);
        Assert.Contains("ShutdownConsentUnavailable", log.Events());
        Assert.Equal(0, edges.Factory.Owner.DisposeCalls);
        Assert.DoesNotContain("close-window", host.Calls);
        Assert.False(close.IsActive);
    }

    [Fact]
    public async Task UnknownOutcomeConfirmationIsForwardedAndRetriesSkipConsent()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        edges.Factory.Owner.StartFailure = new IOException("synthetic start failure");
        await using var provider = edges.Build(log.Diagnostics);
        var owner = provider.GetRequiredService<OwnedSessionService>();
        await Assert.ThrowsAsync<SessionOwnerException>(() => owner.CreateAsync(Request, Request, default));
        edges.Factory.Owner.ReleaseFailure = new IOException("synthetic release failure");
        var host = new FakeCloseHost();
        var close = new WindowCloseCoordinator(host, owner,
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("confirm-unknown", host.Calls);
        Assert.Contains("notice:Failed", host.Calls);
        Assert.DoesNotContain("close-window", host.Calls);

        edges.Factory.Owner.ReleaseFailure = null;
        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(host.Calls, call => call == "confirm-unknown");
        Assert.Equal(2, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, host.Calls.Count(call => call == "close-window"));
    }

    [Fact]
    public async Task CleanupFailureAfterTheOwnerPhaseStillClosesTheWindow()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        var services = edges.Services(log.Diagnostics);
        services.AddSingleton<FailingDisposable>();
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var failure = provider.GetRequiredService<FailingDisposable>().Failure;
        var host = new FakeCloseHost();
        var lifetime = provider.GetRequiredService<AppServiceLifetime>();
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            lifetime, log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(lifetime.OwnerPhaseCompleted);
        Assert.Contains(log.Lines(),
            line => line.EndsWith($" ShutdownFailed HResult={failure.HResult}", StringComparison.Ordinal));
        Assert.Equal(["begin-teardown", "close-window"], host.Calls);
    }

    [Fact]
    public async Task OwnerReleaseFailureKeepsTheWindowOpenForRetry()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var owner = provider.GetRequiredService<OwnedSessionService>();
        await owner.CreateAsync(Request, Request, default);
        edges.Factory.Owner.ReleaseFailure = new IOException("synthetic release failure");
        var host = new FakeCloseHost();
        var close = new WindowCloseCoordinator(host, owner,
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("notice:Failed", host.Calls);
        Assert.DoesNotContain("close-window", host.Calls);
        Assert.True(close.IsActive);

        edges.Factory.Owner.ReleaseFailure = null;
        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(host.Calls, call => call.StartsWith("confirm-exit:", StringComparison.Ordinal));
        Assert.Equal(2, edges.Factory.Owner.DisposeCalls);
        Assert.Equal(1, host.Calls.Count(call => call == "close-window"));
    }

    [Fact]
    public async Task NoOwnerCloseRecordsOnlyFixedPhaseNamesInOrder()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var host = new FakeCloseHost();
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([
            "ShutdownRequested", "ShutdownTeardownStarted", "ShutdownSandboxesClosed",
            "ShutdownOwnerPhaseCompleted", "ShutdownServicesDisposed", "ShutdownWindowClosed"
        ], log.Events());
        Assert.All(log.Lines(), line =>
            Assert.Matches(@"^\S+ [A-Za-z]+ HResult=none$", line));
        Assert.Equal(["begin-teardown", "close-window"], host.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShellsThatAreOpenMakeCloseAskEvenWhenPodWinHoldsNoSessionOfItsOwn(bool accepted)
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        var host = new FakeCloseHost { Shells = new ShellCounts(Open: 1, Opening: 2), ShellsConfirmation = accepted };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(
            ["confirm-shells:1:2"], host.Calls.Where(call => call.StartsWith("confirm-", StringComparison.Ordinal)));
        Assert.Equal(accepted, host.Calls.Contains("begin-teardown"));
        Assert.Equal(accepted, host.Calls.Contains("close-window"));
        Assert.Equal(!accepted, log.Events().Contains("ShutdownDeclined"));
    }

    [Fact]
    public async Task ASessionOfPodWinsOwnAndOpenShellsAreOneQuestionAndNotTwo()
    {
        using var log = new DiagnosticScope();
        var edges = new Edges();
        await using var provider = edges.Build(log.Diagnostics);
        await provider.GetRequiredService<OwnedSessionService>().CreateAsync(Request, Request, default);
        var host = new FakeCloseHost { Shells = new ShellCounts(1, 0) };
        var close = new WindowCloseCoordinator(host,
            provider.GetRequiredService<OwnedSessionService>(),
            provider.GetRequiredService<AppServiceLifetime>(), log.Diagnostics);

        close.RequestClose();
        await close.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(host.Calls, call => call.StartsWith("confirm-exit:", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Calls, call => call.StartsWith("confirm-shells:", StringComparison.Ordinal));
        Assert.Contains("close-window", host.Calls);
    }

    private sealed class FailingDisposable : IDisposable
    {
        public IOException Failure { get; } = new("synthetic provider cleanup failure");
        public int DisposeCalls { get; private set; }
        public void Dispose()
        {
            DisposeCalls++;
            throw Failure;
        }

    }

    private sealed class GatedAsyncDisposable : IAsyncDisposable
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DisposeCalls { get; private set; }

        public async ValueTask DisposeAsync()
        {
            DisposeCalls++;
            Entered.TrySetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class NeverCompletingAsyncDisposable : IAsyncDisposable
    {
        private readonly TaskCompletionSource release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Completed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask DisposeAsync()
        {
            await release.Task;
            Completed.TrySetResult();
        }

        public void Release() => release.TrySetResult();
    }

    private sealed class DelayedAsyncDisposable : IAsyncDisposable
    {
        public int DisposeCalls { get; private set; }

        public async ValueTask DisposeAsync()
        {
            DisposeCalls++;
            await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
        }
    }

    private sealed class DroppedSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) { }
    }

    [Fact]
    public async Task DeclinedCreateConsentDispatchesNothing()
    {
        var edges = new Edges();
        await using var provider = edges.Build();
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();
        var (confirm, seen) = Consent(accept: false);

        var state = await flow.CreateAsync(Request, confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, state);
        var confirmation = Assert.Single(seen);
        Assert.Equal(SessionLaunchAction.Create, confirmation.Action);
        Assert.Equal(Request, confirmation.Request);
        Assert.Contains(confirmation.Content.Fields, field => field.Value == "2048 MiB");
        Assert.Null(flow.Target);
        edges.AssertUntouched();
    }

    [Fact]
    public async Task ConsentedCreateDispatchesTheExactRequestAndIsNeverReportedRunning()
    {
        var edges = new Edges();
        await using var provider = edges.Build();
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();

        var state = await flow.CreateAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, state);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(Target, flow.Target);
        Assert.Equal(Request, Assert.Single(edges.Storage.Created));
        Assert.Equal((Request, "fake-private-storage"), Assert.Single(edges.Factory.Created));
        Assert.Equal(startCall, edges.Factory.Owner.Calls);
        Assert.All(edges.Runner.Calls, call => Assert.Equal(infoCall, call));
        Assert.NotEqual(LocalizationTests.English.GetString("OwnedSessionStateRunning"), flow.StatusText);
    }

    [Fact]
    public async Task UnreviewedRuntimeBlocksCreateBeforeAnyOwnerIsBuilt()
    {
        var edges = new Edges();
        edges.Runner.ClientVersion = "2.9.0";
        await using var provider = edges.Build();
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();

        var state = await flow.CreateAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.Failed, state);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Null(flow.Target);
        Assert.Empty(edges.Storage.Created);
        Assert.Empty(edges.Factory.Created);
    }

    [Fact]
    public async Task ConsentedReconnectOpensTheRetainedExactRequestAndStaysUnknown()
    {
        var edges = new Edges();
        edges.Storage.Retain(Target);
        edges.Runner.Registered = true;
        await using var provider = edges.Build();
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();

        var state = await flow.ReconnectAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, state);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(Target, flow.Target);
        Assert.Equal(Request, Assert.Single(edges.Storage.Opened));
        Assert.Empty(edges.Storage.Created);
        Assert.Equal(Request, Assert.Single(edges.Factory.Created).Request);
    }

    [Fact]
    public async Task ObserveNeedsItsOwnConsentAndIsRunningOnlyAfterAnExactTargetRead()
    {
        var edges = new Edges();
        await using var provider = edges.Build();
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();
        await flow.CreateAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);
        var callsAfterCreate = edges.Runner.Calls.Count;

        var (decline, declined) = Consent(accept: false);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await flow.ObserveAsync(decline, CancellationToken.None));
        Assert.Equal(Target, Assert.Single(declined).Target);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(callsAfterCreate, edges.Runner.Calls.Count);
        // The Networks and Images gates read this same singleton owner, so they open only with the flow.
        var networks = new OwnedNetworkReader(provider.GetRequiredService<OwnedSessionService>());
        Assert.Null(networks.Target);

        var (accept, accepted) = Consent(accept: true);
        var state = await flow.ObserveAsync(accept, CancellationToken.None);

        Assert.Equal(Target, Assert.Single(accepted).Target);
        Assert.Equal(SessionLaunchFlowState.Running, state);
        Assert.Equal(SessionState.Running, flow.State);
        Assert.Equal(Target, networks.Target);
        var reads = edges.Runner.Calls.Skip(callsAfterCreate)
            .Where(call => !call.SequenceEqual(infoCall)).ToArray();
        Assert.NotEmpty(reads);
        Assert.All(reads, call => Assert.Equal(sessionPrefix, call.Take(2)));
    }

    [Fact]
    public async Task TerminateNeedsConfirmationAndStopsOnlyWhenTheOwnerReportsTermination()
    {
        var edges = new Edges();
        await using var provider = edges.Build();
        provider.GetRequiredService<OwnedSessionService>().TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(50);
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();
        await flow.CreateAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);

        var (decline, declined) = Consent(accept: false);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await flow.TerminateAsync(decline, CancellationToken.None));
        Assert.Equal(Target, Assert.Single(declined).Target);
        Assert.DoesNotContain("terminate", edges.Factory.Owner.Calls);

        var (accept, accepted) = Consent(accept: true);
        var unconfirmed = await flow.TerminateAsync(accept, CancellationToken.None);

        Assert.Equal(Target, Assert.Single(accepted).Target);
        Assert.Equal(1, edges.Factory.Owner.Calls.Count(call => call == "terminate"));
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, unconfirmed);
        Assert.Equal(SessionState.Unknown, flow.State);

        edges.Factory.Owner.SignalOnTerminate = true;
        var stopped = await flow.TerminateAsync(Consent(accept: true).Confirm, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.Stopped, stopped);
        Assert.Equal(SessionState.Stopped, flow.State);
    }

    [Fact]
    public async Task TerminateNamesTheShellsOfThatSessionAndNoOthers()
    {
        var edges = new Edges();
        var shells = new OpenShellList();
        await using var provider = edges.Services().AddSingleton(shells)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();
        await flow.CreateAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);
        using var here = shells.Begin(Target, new string('5', 64), "web");
        using var there = shells.Begin(new RuntimeSession(Target.Id + 1, "Other"), new string('6', 64), "db");
        var (decline, declined) = Consent(accept: false);

        await flow.TerminateAsync(decline, CancellationToken.None);

        Assert.EndsWith(
            "\n\n1 shell is open or opening in this session. It ends when the session stops.",
            Assert.Single(declined).Content.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TerminateWithoutShellsAsksTheQuestionItAlwaysAsked()
    {
        var edges = new Edges();
        await using var provider = edges.Services().AddSingleton(new OpenShellList())
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var flow = provider.GetRequiredService<SessionLaunchFlowViewModel>();
        await flow.CreateAsync(Request, Consent(accept: true).Confirm, CancellationToken.None);
        var (decline, declined) = Consent(accept: false);

        await flow.TerminateAsync(decline, CancellationToken.None);

        Assert.Equal(
            SessionConsentText.Terminate(LocalizationTests.English, Target), Assert.Single(declined).Content);
    }

    private static (Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> Confirm,
        List<SessionLaunchConfirmation> Seen) Consent(bool accept)
    {
        var seen = new List<SessionLaunchConfirmation>();
        return ((confirmation, _) => { seen.Add(confirmation); return Task.FromResult(accept); }, seen);
    }

    private sealed class Edges
    {
        public Runner Runner { get; } = new();
        public Storage Storage { get; } = new();
        public Factory Factory { get; }

        public Edges() => Factory = new(Runner);

        public IServiceCollection Services(LocalDiagnostics? diagnostics = null)
        {
            var services = new ServiceCollection()
            .AddSingleton<ICommandRunner>(Runner)
            .AddSingleton<ISessionStorage>(Storage)
            .AddSingleton<ISessionOwnerFactory>(Factory)
            .AddSingleton(LocalizationTests.English)
            .AddSingleton(PodWinChannelCapabilities.Direct)
            .AddSessionServices();
            if (diagnostics is not null)
                services.AddSingleton(diagnostics);
            return services;
        }

        public ServiceProvider Build(LocalDiagnostics? diagnostics = null) => Services(diagnostics)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        public void AssertUntouched()
        {
            Assert.Empty(Runner.Calls);
            Assert.Empty(Storage.Created);
            Assert.Empty(Storage.Opened);
            Assert.Empty(Factory.Created);
            Assert.Empty(Factory.Owner.Calls);
        }
    }

    private sealed class Runner : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];
        public bool Registered { get; set; }
        public string ClientVersion { get; set; } = "3.0.4";

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            if (!arguments.SequenceEqual(infoCall))
                return Task.FromResult(new CommandResult(0, "", ""));
            var sessions = Registered ? "[{\"ID\":29,\"Name\":\"PodWin\"}]" : "[]";
            return Task.FromResult(new CommandResult(0, "{\"Client\":{\"Version\":\"" + ClientVersion +
                "\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}", ""));
        }
    }

    private sealed class Storage : ISessionStorage, ISessionStorageLease
    {
        public List<SessionCreationRequest> Created { get; } = [];
        public List<SessionCreationRequest> Opened { get; } = [];
        public string StoragePath => "fake-private-storage";
        public RuntimeSession? ExpectedSession { get; private set; }
        public int DisposeCalls { get; private set; }
        public Exception? ReleaseFailure { get; set; }

        public void Retain(RuntimeSession session) => ExpectedSession = session;
        public ISessionStorageLease CreateNew(SessionCreationRequest request) { Created.Add(request); return this; }
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) { Opened.Add(request); return this; }
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        public void Dispose()
        {
            DisposeCalls++;
            if (ReleaseFailure is not null)
                throw ReleaseFailure;
        }
    }

    private sealed class Factory(Runner runner) : ISessionOwnerFactory
    {
        public Owner Owner { get; } = new(runner);
        public List<(SessionCreationRequest Request, string Path)> Created { get; } = [];
        public BlockingGate? CreateGate { get; set; }

        public ISessionOwner Create(SessionCreationRequest request, string storagePath)
        {
            CreateGate?.Wait();
            Created.Add((request, storagePath));
            return Owner;
        }
    }

    private sealed class Owner(Runner runner) : ISessionOwner
    {
        public event Action? Terminated;
        public bool SignalOnTerminate { get; set; }
        public List<string> Calls { get; } = [];
        public int DisposeCalls { get; private set; }
        public Exception? ReleaseFailure { get; set; }
        public Exception? StartFailure { get; set; }
        public BlockingGate? ReleaseGate { get; set; }

        public void Start()
        {
            Calls.Add("start");
            if (StartFailure is not null)
                throw StartFailure;
            runner.Registered = true;
        }

        public void Terminate()
        {
            Calls.Add("terminate");
            if (SignalOnTerminate)
                Terminated?.Invoke();
        }

        public void Dispose()
        {
            DisposeCalls++;
            ReleaseGate?.Wait();
            if (ReleaseFailure is not null)
                throw ReleaseFailure;
        }
    }

    private sealed class BlockingGate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Wait()
        {
            Entered.TrySetResult();
            Released.Task.GetAwaiter().GetResult();
        }

        public async Task WaitAsync()
        {
            Entered.TrySetResult();
            await Released.Task;
        }

        public void Release() => Released.TrySetResult();
    }

    private sealed class FakeCloseHost : IWindowCloseHost
    {
        public bool Busy { get; set; }
        public bool ActiveDialog { get; set; }
        public Task DialogHidden { get; set; } = Task.CompletedTask;
        public bool InvokePostsInline { get; set; }
        public bool PostsSucceed { get; set; } = true;
        public int SealCalls { get; private set; }
        public bool? ExitConfirmation { get; set; } = true;
        public bool? UnknownConfirmation { get; set; } = true;
        public ShellCounts Shells { get; set; }
        public bool? ShellsConfirmation { get; set; } = true;
        public BlockingGate? TeardownGate { get; set; }
        public List<string> Calls { get; } = [];
        public Queue<TaskCompletionSource<bool?>> ExitConfirmations { get; } = [];
        public Queue<Action> Posted { get; } = [];
        public TaskCompletionSource NoticeShown { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsBusy => Busy;
        public bool HasActiveDialog => ActiveDialog;

        public void SealDialogPresentation() => SealCalls++;

        public async Task HideActiveDialogAndWaitAsync()
        {
            if (ActiveDialog)
                Calls.Add("hide-dialog");
            await DialogHidden;
            ActiveDialog = false;
        }

        public void ResumeDialogPresentation() { }

        public Task<bool?> ConfirmExitAsync(RuntimeSession target)
        {
            Calls.Add($"confirm-exit:{target.Id}");
            if (ExitConfirmations.TryDequeue(out var confirmation))
                return confirmation.Task;
            return Task.FromResult(ExitConfirmation);
        }

        public Task<bool?> ConfirmUnknownExitAsync(SessionCreationRequest request)
        {
            Calls.Add("confirm-unknown");
            return Task.FromResult(UnknownConfirmation);
        }

        public ShellCounts OpenShells => Shells;

        public Task<bool?> ConfirmShellsExitAsync(ShellCounts shells)
        {
            Calls.Add($"confirm-shells:{shells.Open}:{shells.Opening}");
            return Task.FromResult(ShellsConfirmation);
        }

        public async Task BeginTeardownAsync()
        {
            Calls.Add("begin-teardown");
            if (TeardownGate is not null)
                await TeardownGate.WaitAsync();
        }

        public void ShowNotice(WindowCloseNotice notice)
        {
            Calls.Add($"notice:{notice}");
            NoticeShown.TrySetResult();
        }

        public void CloseStateChanged() { }
        public void CloseWindow() => Calls.Add("close-window");

        public bool Post(Action action)
        {
            if (!PostsSucceed)
                return false;
            if (InvokePostsInline)
                action();
            else
                Posted.Enqueue(action);
            return true;
        }

        public void RunPosted()
        {
            Assert.Single(Posted);
            Posted.Dequeue()();
        }
    }

    private sealed class DiagnosticScope : IDisposable
    {
        private readonly string directory =
            Path.Combine(Path.GetTempPath(), "close-diagnostics-" + Guid.NewGuid().ToString("N"));

        public LocalDiagnostics Diagnostics { get; }

        public DiagnosticScope() => Diagnostics = new(directory);

        public string[] Lines() =>
            File.Exists(Path.Combine(directory, "diagnostics.log"))
                ? File.ReadAllLines(Path.Combine(directory, "diagnostics.log"))
                : [];

        public string[] Events()
        {
            return Lines().Select(line =>
            {
                var match = Regex.Match(line, @"^\S+ ([A-Za-z]+) HResult=(none|-?\d+)$");
                Assert.True(match.Success, line);
                return match.Groups[1].Value;
            }).ToArray();
        }

        public void Dispose()
        {
            Diagnostics.Dispose();
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }
}
