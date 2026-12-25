using System.Collections.Immutable;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.McpServer;

namespace PodWin.Core.Tests;

// Focused tests for the App-owned sandbox registry with retained, exact owner lifetimes.
// Hand-written fakes only; no packages. The fake clock supports scheduled timers so the real
// TTL deadline is exercised, and controlled TaskCompletionSources drive in-flight native work.
// Native outputs never imply Running/Destroyed without observation, agent input is not consent,
// and network policy is enforced before dispatch.
public sealed partial class WslcSandboxManagerTests
{
    private const string privateContainerCreateFailure = "PRIVATE_CONTAINER_CREATE_FAILURE HCS_E_SERVICE_NOT_AVAILABLE";

    private static SandboxConfig Config(int ttl = 1800, int? budget = null, int outputLimit = SandboxLimits.DefaultOutputLimitBytes,
        int? cumulative = null)
    {
        var timeout = Math.Min(SandboxLimits.DefaultCommandTimeoutSeconds, ttl);
        return new("nginx", new NetworkPolicy(["example.com"]),
            new SandboxLimits(runtimeTtlSeconds: ttl, commandTimeoutSeconds: timeout, outputLimitBytes: outputLimit, tokenBudget: budget,
                cumulativeOutputBudgetBytes: cumulative ?? SandboxLimits.DefaultCumulativeOutputBudgetBytes));
    }

    private static TestHarness Harness() => new();

    // --- TTL: the real scheduled deadline fires and stops the exact owner ---

    [Fact]
    public async Task TtlExpiryFiresScheduledTimerAndStopsOwner()
    {
        var h = Harness();
        var created = await h.Manager.CreateAsync(Config(ttl: 10), CancellationToken.None);
        var id = created.Id;
        var owner = h.Scopes.Scopes[0].Owner;
        Assert.Empty(owner.KillCalls); // no kill before the deadline
        await h.Clock.WhenTimerArmedAsync(created.ExpiresAt);
        h.Clock.Advance(TimeSpan.FromSeconds(11)); // fire the scheduled TTL timer
        await owner.Killed.WhenAsync(1); // the expiry task ran
        Assert.Equal(["container-1"], owner.KillCalls); // the exact owner was signaled
        await WaitForAsync(() => h.Manager.ListAsync(CancellationToken.None).Result.Single().State == SandboxState.Stopped);
        // Admission is closed; a new command is refused without dispatching.
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            h.Manager.ExecuteAsync(id, ["echo", "hi"], CancellationToken.None));
        Assert.Empty(owner.ExecuteCalls);
    }

    [Fact]
    public async Task TtlIncludesConsentAndSetupTime()
    {
        var h = Harness();
        // The authorizer delays consent, consuming part of the TTL before setup.
        h.Authorizer.Delay = TimeSpan.FromSeconds(6);
        var created = await h.Manager.CreateAsync(Config(ttl: 10), CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        await h.Clock.WhenTimerArmedAsync(created.ExpiresAt);
        // Only ~4s of TTL remain after the 6s consent delay; advancing 5s crosses the deadline.
        h.Clock.Advance(TimeSpan.FromSeconds(5));
        await owner.Killed.WhenAsync(1);
        Assert.Equal(["container-1"], owner.KillCalls);
    }

    [Fact]
    public async Task ExpirySignalsBeforeDrainingUncooperativeExecution()
    {
        var h = Harness();
        var created = await h.Manager.CreateAsync(Config(ttl: 10), CancellationToken.None);
        var id = created.Id;
        // The execution deadline is capped at the same instant, so wait for the lifetime timer first.
        await h.Clock.WhenTimerArmedAsync(created.ExpiresAt);
        var fakes = h.Scopes.Scopes[0];
        fakes.Owner.ExecuteTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fakes.Owner.KillTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fakes.Owner.OnKill = () =>
        {
            Assert.False(fakes.Owner.Disposed);
            Assert.False(fakes.Storage.Disposed);
            fakes.Owner.ExecuteTcs.SetResult(new(0, "", "", false));
        };
        var execution = h.Manager.ExecuteAsync(id, ["blocked"], CancellationToken.None);
        await fakes.Owner.Executed.WhenAsync(1);
        h.Clock.Advance(TimeSpan.FromSeconds(11));
        await Assert.ThrowsAsync<TimeoutException>(() => execution.WaitAsync(hangGuard));
        await fakes.Owner.Killed.WhenAsync(1);
        var disposal = h.Manager.DisposeAsync().AsTask();
        Assert.False(disposal.IsCompleted);
        Assert.False(fakes.Owner.Disposed);
        Assert.False(fakes.Storage.Disposed);
        fakes.Owner.KillTcs.SetResult();
        await disposal;
        Assert.True(fakes.Storage.Disposed);
        h.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Single(fakes.Owner.KillCalls);
    }

    [Fact]
    public async Task ConcurrentLeaseAndScopeDisposalShareTheDrain()
    {
        var h = Harness();
        await h.Manager.CreateAsync(Config(), CancellationToken.None);
        var fakes = h.Scopes.Scopes[0];
        var lease = await fakes.Scope.AcquireSandboxOwnerLeaseAsync(fakes.Scope.Lifecycle!.Target, CancellationToken.None);
        fakes.Owner.ExecuteTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = lease.Owner.ExecuteAsync("container-1", ["blocked"], Config().Limits, CancellationToken.None);
        var first = lease.DisposeAsync().AsTask();
        var second = lease.DisposeAsync().AsTask();
        var scopeDisposal = fakes.Scope.DisposeAsync().AsTask();
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        Assert.False(scopeDisposal.IsCompleted);
        Assert.False(fakes.Owner.Disposed);
        Assert.False(fakes.Storage.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            lease.Owner.KillAsync("container-1", CancellationToken.None));
        fakes.Owner.ExecuteTcs.SetResult(new(0, "", "", false));
        await Task.WhenAll(execution, first, second, scopeDisposal);
        Assert.Equal(1, fakes.Owner.DisposeCalls);
        Assert.True(fakes.Storage.Disposed);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task CreateWithPatchFiveClientReachesTheSandboxOwner()
    {
        var h = Harness();
        h.Scopes.ClientVersion = "3.0.5";

        var sandbox = await h.Manager.CreateAsync(Config(), CancellationToken.None);

        Assert.Equal(SandboxState.Running, sandbox.State);
        var fakes = Assert.Single(h.Scopes.Scopes);
        Assert.Single(fakes.Owner.CreateContainerCalls);
        Assert.Empty(fakes.Owner.ExecuteCalls);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task EgressCreationUsesTheExactLeaseAndPublishesOnlyAfterRelayStartup()
    {
        var h = Harness();
        var lease = NewEgressLease();
        h.Network.EgressLease = lease;
        h.Scopes.ConfigureOwner = owner =>
            owner.EgressCreateResult = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var creating = h.Manager.CreateAsync(Config(), CancellationToken.None);
        await WaitForAsync(() => h.Scopes.Scopes.Count == 1);
        var owner = h.Scopes.Scopes[0].Owner;
        await owner.CreateCalled.WhenAsync(1);

        Assert.IsAssignableFrom<ISandboxEgressOwner>(owner);
        Assert.Same(lease, Assert.Single(owner.EgressCreateLeases));
        Assert.False(creating.IsCompleted);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));

        owner.EgressCreateResult!.SetResult(owner.ContainerId);
        var instance = await creating;

        Assert.Single(await h.Manager.ListAsync(CancellationToken.None));
        var status = ((ISandboxActivitySource)h.Manager).GetNetworkStatus(instance.Id);
        Assert.Equal(lease.Status, status);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task EgressCreateFailureLeavesNothingRegisteredAndDisposesTheLease()
    {
        var h = Harness();
        var lease = NewEgressLease();
        h.Network.EgressLease = lease;
        h.Scopes.ConfigureOwner = owner =>
            owner.EgressCreateFailure = new IOException("relay failed");
        int statusChanges = 0;
        lease.Changed += () => statusChanges++;

        await Assert.ThrowsAsync<IOException>(
            () => h.Manager.CreateAsync(Config(), CancellationToken.None));

        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        Assert.Same(lease, Assert.Single(h.Scopes.Scopes[0].Owner.EgressCreateLeases));
        Assert.Equal(SandboxNetworkState.Stopped, lease.Status.State);
        Assert.Equal(1, statusChanges);
        await h.Manager.DisposeAsync();
        Assert.Equal(1, statusChanges);
    }

    [Fact]
    public async Task KillThenDestroyDisposesTheNetworkLeaseExactlyOnce()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var network = Assert.Single(h.Network.Leases);
        owner.ObservedState = SessionState.Stopped;

        await h.Manager.KillAsync(id, CancellationToken.None);
        Assert.Equal(1, network.DisposeCalls);

        await h.Manager.DestroyAsync(id, CancellationToken.None);
        await h.Manager.DisposeAsync();
        Assert.Equal(1, network.DisposeCalls);
    }

    [Fact]
    public async Task ConcurrentNetworkReleasesShareOneDisposal()
    {
        var lease = new BlockingNetworkLease();
        var resources = NewSandboxResources(lease);

        var first = ReleaseNetworkAsync(resources);
        await lease.DisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var second = ReleaseNetworkAsync(resources);

        Assert.Same(first, second);
        Assert.Equal(1, lease.DisposeCalls);
        lease.AllowDispose.TrySetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(1, lease.DisposeCalls);
    }

    [Fact]
    public async Task ReleasingNetworkUnsubscribesTheChangedHandler()
    {
        var lease = NewEgressLease();
        var resources = NewSandboxResources(lease);
        int changes = 0;
        InvokeMethod(resources, "ObserveNetwork", (Action)(() => changes++));

        InvokeMethod(lease, "RaiseChanged");
        Assert.Equal(1, changes);
        await ReleaseNetworkAsync(resources);
        Assert.Equal(2, changes);

        InvokeMethod(lease, "RaiseChanged");
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task LateNetworkChangeAfterDestroyIsIgnored()
    {
        var h = Harness();
        var lease = NewEgressLease();
        h.Network.EgressLease = lease;
        var instance = await h.Manager.CreateAsync(Config(), CancellationToken.None);
        var lateChange = Assert.IsType<Action>(
            typeof(SandboxEgressLease)
                .GetField("Changed", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(lease));

        await h.Manager.DestroyAsync(instance.Id, CancellationToken.None);
        int notifications = 0;
        h.Manager.Changed += (_, _) => notifications++;

        lateChange();

        Assert.Equal(0, notifications);
    }

    [Fact]
    public async Task StopPreservesTheStopAndNetworkReleaseFailures()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var network = Assert.Single(h.Network.Leases);
        owner.KillThrows = true;
        network.FailuresRemaining = 1;

        var failure = await Assert.ThrowsAsync<AggregateException>(
            () => h.Manager.KillAsync(id, CancellationToken.None));

        Assert.Collection(
            failure.InnerExceptions,
            stop => Assert.Equal("private expiry failure", stop.Message),
            release => Assert.Equal("private network failure", release.Message));
        owner.KillThrows = false;
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task CancellationDuringContainerCreationDoesNotLeakTheNetworkLease()
    {
        var h = Harness();
        using var cancellation = new CancellationTokenSource();
        h.Scopes.ConfigureOwner = owner => owner.CreateWaitsForCancellation = true;

        var creating = h.Manager.CreateAsync(Config(), cancellation.Token);
        await WaitForAsync(() => h.Scopes.Scopes.Count == 1);
        await h.Scopes.Scopes[0].Owner.CreateCalled.WhenAsync(1);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => creating);
        Assert.Equal(1, Assert.Single(h.Network.Leases).DisposeCalls);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task CreateConsentPastDeadlineAllocatesNothing()
    {
        var h = Harness();
        h.Authorizer.Delay = TimeSpan.FromSeconds(11);
        await Assert.ThrowsAsync<SandboxTtlExpiredException>(() => h.Manager.CreateAsync(Config(ttl: 10), CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes);
        Assert.Empty(h.Network.Policies);
        Assert.True(Assert.Single(h.Authorizer.Leases).Disposed);
    }

    [Fact]
    public async Task AgentCreateContainerFailureReportsAgentCreateOnceAndRegistersNothing()
    {
        var h = Harness();
        h.Scopes.ConfigureOwner = owner =>
            owner.CreateContainerFailure = new WslcCommandException(31, privateContainerCreateFailure);

        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => h.Manager.CreateAsync(Config(), CancellationToken.None));

        Assert.Equal((SandboxFailureOperation.AgentCreate, failure.HResult),
            Assert.Single(h.Failures.Events));
    }

    [Fact]
    public async Task HumanCreateUsesBaseCommandsAndDoesNotReportFailure()
    {
        var h = Harness();
        h.Scopes.ConfigureOwner = owner =>
            owner.CreateContainerFailure = new WslcCommandException(31, privateContainerCreateFailure);
        var human = (ISandboxUserOperations)h.Manager;
        await Assert.ThrowsAsync<WslcCommandException>(() =>
            human.CreateAsync(SandboxUserApproval.ForCreate(Config()), CancellationToken.None));
        Assert.Empty(h.Failures.Events);
        AssertBaseCreateCommands(Assert.Single(h.Scopes.Scopes).Runner);
        h.Scopes.ConfigureOwner = null;
        var successful = Harness();
        await ((ISandboxUserOperations)successful.Manager).CreateAsync(
            SandboxUserApproval.ForCreate(Config()), CancellationToken.None);
        AssertBaseCreateCommands(Assert.Single(successful.Scopes.Scopes).Runner);
        await successful.Manager.DisposeAsync();
        await h.Manager.DisposeAsync();
    }

    [Theory]
    [InlineData("io", "SandboxOperationFailed", true)]
    [InlineData("invalid", "SandboxOperationFailed", true)]
    [InlineData("podwin-too-old", "PodWinUpdateNeeded", true)]
    [InlineData("wsl-too-old", "WslUpdateNeeded", true)]
    [InlineData("containers-off", "ContainersBlockedByPolicy", true)]
    [InlineData("registry-blocked", "RegistryBlockedByPolicy", true)]
    [InlineData("consent", "ConsentRequired", false)]
    [InlineData("capability", "CapabilityUnavailable", false)]
    [InlineData("busy", "Busy", false)]
    [InlineData("not-found", "SandboxNotFound", false)]
    [InlineData("ttl", "Timeout", false)]
    [InlineData("token", "TokenBudgetUnavailable", false)]
    [InlineData("output", "OutputBudgetExhausted", false)]
    [InlineData("timeout", "Timeout", false)]
    [InlineData("cancel", "Canceled", false)]
    [InlineData("disposed", "SandboxOperationFailed", false)]
    public async Task AgentCreateReportDecisionMatchesMcpFailureMapping(
        string failureKind, string expectedCode, bool shouldReport)
    {
        var h = Harness();
        h.Authorizer.BeforeGrant = _ => throw AgentCreateFailure(failureKind);
        using var arguments = JsonDocument.Parse("""{"image":"nginx"}""");

        var result = await new SandboxMcpTools(h.Manager).CallAsync(
            "create_sandbox", arguments.RootElement, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(expectedCode, Assert.IsType<TextContentBlock>(result.Content[0]).Text);
        var reported = h.Failures.Events.Where(
            item => item.Operation == SandboxFailureOperation.AgentCreate).ToArray();
        if (shouldReport)
            Assert.Single(reported);
        else
            Assert.Empty(reported);
    }

    private static Exception AgentCreateFailure(string failureKind) => failureKind switch
    {
        "io" => new IOException("private create failure"),
        "invalid" => new InvalidOperationException("private create failure"),
        "podwin-too-old" => new IOException("private create failure", unchecked((int)0x8004060B)),
        "wsl-too-old" => new IOException("private create failure", unchecked((int)0x80040615)),
        "containers-off" => new IOException("private create failure", unchecked((int)0x8004060C)),
        "registry-blocked" => new IOException("private create failure", unchecked((int)0x8004060D)),
        "consent" => new SandboxConsentRequiredException("refused"),
        "capability" => new SandboxCapabilityUnavailableException("unavailable"),
        "busy" => new SandboxBusyException("busy"),
        "not-found" => new SandboxNotFoundException(Guid.NewGuid()),
        "ttl" => new SandboxTtlExpiredException("expired"),
        "token" => new SandboxTokenBudgetException("budget"),
        "output" => new SandboxOutputBudgetExhaustedException(1, 1),
        "timeout" => new TimeoutException("timeout"),
        "cancel" => new OperationCanceledException("canceled"),
        "disposed" => new ObjectDisposedException("sandbox manager"),
        _ => throw new ArgumentOutOfRangeException(nameof(failureKind)),
    };

    [Theory]
    [InlineData(null)]
    [InlineData(-1L)]
    [InlineData(100L)]
    public async Task CreateUnenforceableBudgetAllocatesNothing(long? usage)
    {
        var h = Harness();
        h.Meter.Usage = usage;
        await Assert.ThrowsAsync<SandboxTokenBudgetException>(() => h.Manager.CreateAsync(Config(budget: 100), CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes);
        Assert.All(h.Network.Leases, l => Assert.True(l.Disposed));
        Assert.All(h.Authorizer.Leases, l => Assert.True(l.Disposed));
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("network")]
    [InlineData("authorization")]
    public async Task FailedCreateRetainsFailedCleanupForDisposalRetry(string stage)
    {
        var h = Harness();
        var originalFailure = new IOException("private create failure");
        h.Scopes.ConfigureOwner = owner =>
        {
            owner.OnStart = () =>
            {
                if (stage == "network")
                    h.Network.Leases[0].FailuresRemaining = 1;
                if (stage == "authorization")
                    h.Authorizer.Leases[0].FailuresRemaining = 1;
                throw originalFailure;
            };
            owner.DisposeThrows = stage == "owner";
        };
        h.Failures.OnReport = () =>
        {
            h.ReleaseOrder.Add("report");
            throw new IOException("private reporter failure");
        };
        var aggregate = await Assert.ThrowsAsync<AggregateException>(
            () => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.StartsWith("Sandbox creation and cleanup failed.", aggregate.Message, StringComparison.Ordinal);
        Assert.Same(originalFailure,
            Assert.IsType<SessionOwnerException>(aggregate.InnerExceptions[0]).InnerException);
        Assert.IsAssignableFrom<IOException>(
            stage == "owner"
                ? Assert.IsType<SessionOwnerException>(aggregate.InnerExceptions[1]).InnerException
                : aggregate.InnerExceptions[1]);
        Assert.Single(h.Failures.Events,
            item => item.Operation == SandboxFailureOperation.AgentCreate);
        Assert.Equal("report", h.ReleaseOrder[^1]);
        var fakes = Assert.Single(h.Scopes.Scopes);
        Assert.Equal(stage != "owner", fakes.Storage.Disposed);
        fakes.Owner.DisposeThrows = false;
        await h.Manager.DisposeAsync();
        Assert.True(fakes.Owner.Disposed);
        Assert.True(fakes.Storage.Disposed);
        Assert.All(h.Network.Leases, l => Assert.True(l.Disposed));
        Assert.All(h.Authorizer.Leases, l => Assert.True(l.Disposed));
        Assert.Equal(stage == "owner" ? 2 : 1, fakes.Owner.DisposeCalls);
    }

    private static void AssertBaseCreateCommands(FakeRunner runner) =>
        Assert.Equal([["info", "--format", "json"], ["info", "--format", "json"]], runner.Arguments);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DestroyRetriesOnlyUnreleasedStages(bool failAuthorization)
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        if (failAuthorization)
            h.Authorizer.Leases[0].FailuresRemaining = 1;
        else
            h.Network.Leases[0].FailuresRemaining = 1;
        await Assert.ThrowsAsync<IOException>(() => h.Manager.DestroyAsync(id, CancellationToken.None));
        var fakes = h.Scopes.Scopes[0];
        Assert.True(fakes.Owner.Disposed);
        Assert.True(fakes.Storage.Disposed);
        Assert.Equal(SandboxState.Destroyed, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);
        await h.Manager.DestroyAsync(id, CancellationToken.None);
        Assert.Single(fakes.Owner.DestroyCalls);
        Assert.Equal(1, fakes.Owner.DisposeCalls);
        Assert.Equal(failAuthorization ? 1 : 2, h.Network.Leases[0].DisposeCalls);
        Assert.Equal(failAuthorization ? 2 : 1, h.Authorizer.Leases[0].DisposeCalls);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ExecuteRejectsDefaultArrayWithoutAuthorization()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        await Assert.ThrowsAsync<ArgumentException>(() => h.Manager.ExecuteAsync(id, default, CancellationToken.None));
        Assert.Equal([SandboxOperation.Create], h.Authorizer.Operations);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    [Fact]
    public async Task ExecuteUsesInjectedCommandDeadline()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteWaitsForCancellation = true;
        var execution = h.Manager.ExecuteAsync(id, ["blocked"], CancellationToken.None);
        await owner.Executed.WhenAsync(1);
        h.Clock.Advance(TimeSpan.FromSeconds(SandboxLimits.DefaultCommandTimeoutSeconds));
        await Assert.ThrowsAsync<TimeoutException>(() => execution.WaitAsync(hangGuard));
        Assert.Empty(owner.KillCalls);
        await h.Manager.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UncooperativeOwnerDrainsBeforeCanceledOrTimedOutResult(bool callerCancels)
    {
        var h = Harness();
        using var caller = new CancellationTokenSource();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var fakes = h.Scopes.Scopes[0];
        fakes.Owner.ExecuteTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = h.Manager.ExecuteAsync(id, ["blocked"], caller.Token);
        await fakes.Owner.Executed.WhenAsync(1);
        if (callerCancels)
            await caller.CancelAsync();
        else
            h.Clock.Advance(TimeSpan.FromSeconds(SandboxLimits.DefaultCommandTimeoutSeconds));
        Assert.False(execution.IsCompleted);
        Assert.False(fakes.Owner.Disposed);
        Assert.False(fakes.Storage.Disposed);
        fakes.Owner.ExecuteTcs.SetResult(new(0, "late success", "", false));
        if (callerCancels)
        {
            var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution);
            Assert.Equal(caller.Token, failure.CancellationToken);
        }
        else
            await Assert.ThrowsAsync<TimeoutException>(() => execution);
        await h.Manager.DisposeAsync();
        Assert.True(fakes.Storage.Disposed);
    }

    [Fact]
    public async Task FiredExecutionDeadlineSurvivesWallClockAdjustment()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var ownerCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.OnExecute = token => { token.Register(() => ownerCanceled.TrySetResult()); };
        var execution = h.Manager.ExecuteAsync(id, ["blocked"], CancellationToken.None);
        await owner.Executed.WhenAsync(1);
        h.Clock.Advance(TimeSpan.FromSeconds(SandboxLimits.DefaultCommandTimeoutSeconds));
        await ownerCanceled.Task.WaitAsync(hangGuard);
        h.Clock.Now = h.Clock.Now.AddHours(-1);
        Assert.False(execution.IsCompleted);
        owner.ExecuteTcs.SetResult(new(0, "late success", "", false));
        await Assert.ThrowsAsync<TimeoutException>(() => execution);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ExecuteUnicodeByteBoundaryIsExact()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var text = new string('\u00e9', 16382) + "\uD83D\uDE00";
        await h.Manager.ExecuteAsync(id, [text], CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(() => h.Manager.ExecuteAsync(id, [text + "a"], CancellationToken.None));
        Assert.Equal(text, Assert.Single(h.Scopes.Scopes[0].Owner.ExecuteCalls).Command[0]);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ChangedFailureIsReportedWithoutLosingLaterObserversOrOwner()
    {
        var h = Harness();
        var notifications = 0;
        h.Manager.Changed += (_, _) => throw new IOException("private payload");
        h.Manager.Changed += (_, _) => notifications++;
        await h.Manager.CreateAsync(Config(), CancellationToken.None);
        Assert.Equal(1, notifications);
        Assert.Single(h.Failures.Events);
        Assert.Single(await h.Manager.ListAsync(CancellationToken.None));
        Assert.False(h.Scopes.Scopes[0].Owner.Disposed);
        await h.Manager.DisposeAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateWaitPastDeadlineDoesNotAllocateScope(bool waitForMeter)
    {
        var h = Harness();
        h.Meter.Usage = 0;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (waitForMeter)
            h.Meter.BeforeMeasure = () => ready.Task;
        else
            h.Network.BeforeEnforce = () => ready.Task;
        var creation = h.Manager.CreateAsync(Config(ttl: 10, budget: 100), CancellationToken.None);
        h.Clock.Advance(TimeSpan.FromSeconds(11));
        ready.SetResult();
        await Assert.ThrowsAsync<SandboxTtlExpiredException>(() => creation);
        Assert.Empty(h.Scopes.Scopes);
        Assert.All(h.Authorizer.Leases, l => Assert.True(l.Disposed));
        Assert.All(h.Network.Leases, l => Assert.True(l.Disposed));
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task DisposalClosesAdmissionBeforeDrainingCreateConsent()
    {
        var h = Harness();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Authorizer.BeforeGrant = _ => ready.Task; // Deliberately ignores cancellation.
        var creation = h.Manager.CreateAsync(Config(), CancellationToken.None);
        var disposal = h.Manager.DisposeAsync().AsTask();
        Assert.False(disposal.IsCompleted);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            h.Manager.CreateAsync(Config(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Empty(h.Scopes.Scopes);
        ready.SetResult();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => creation);
        await disposal;
        Assert.Empty(h.Scopes.Scopes);
        Assert.True(Assert.Single(h.Authorizer.Leases).Disposed);
        Assert.Empty(h.Failures.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteRevalidatesAfterConsentOrMeterWhileKillClosesAdmission(bool waitForMeter)
    {
        var h = Harness();
        h.Meter.Usage = 0;
        var id = (await h.Manager.CreateAsync(Config(budget: 100), CancellationToken.None)).Id;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (waitForMeter)
            h.Meter.BeforeMeasure = () => ready.Task;
        else
            h.Authorizer.BeforeGrant = op => op == SandboxOperation.Execute ? ready.Task : Task.CompletedTask;
        var execution = h.Manager.ExecuteAsync(id, ["echo"], CancellationToken.None);
        await h.Manager.KillAsync(id, CancellationToken.None);
        ready.SetResult();
        await Assert.ThrowsAsync<SandboxBusyException>(() => execution);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ExecuteConsentAcrossTtlCannotDispatch()
    {
        var h = Harness();
        var created = await h.Manager.CreateAsync(Config(ttl: 10), CancellationToken.None);
        var id = created.Id;
        await h.Clock.WhenTimerArmedAsync(created.ExpiresAt);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Authorizer.BeforeGrant = _ => ready.Task;
        var execution = h.Manager.ExecuteAsync(id, ["echo"], CancellationToken.None);
        h.Clock.Advance(TimeSpan.FromSeconds(11));
        await h.Scopes.Scopes[0].Owner.Killed.WhenAsync(1);
        ready.SetResult();
        await Assert.ThrowsAsync<SandboxBusyException>(() => execution);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task DestroyRefusesWhileExecuteIsAwaitingConsent()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Authorizer.BeforeGrant = op => op == SandboxOperation.Execute ? ready.Task : Task.CompletedTask;
        var execution = h.Manager.ExecuteAsync(id, ["echo"], CancellationToken.None);
        await Assert.ThrowsAsync<SandboxBusyException>(() => h.Manager.DestroyAsync(id, CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes[0].Owner.DestroyCalls);
        Assert.False(h.Scopes.Scopes[0].Storage.Disposed);
        ready.SetResult();
        await execution;
        await h.Manager.DestroyAsync(id, CancellationToken.None);
        Assert.Single(h.Scopes.Scopes[0].Owner.DestroyCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateKillConsentCannotDispatchAfterShutdownOrDestroy(bool destroy)
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Authorizer.BeforeGrant = op => op == SandboxOperation.Kill ? ready.Task : Task.CompletedTask;
        var kill = h.Manager.KillAsync(id, CancellationToken.None);
        var release = destroy
            ? h.Manager.DestroyAsync(id, CancellationToken.None)
            : h.Manager.DisposeAsync().AsTask();
        if (destroy)
            await release;
        else
        {
            Assert.False(release.IsCompleted);
            Assert.False(h.Scopes.Scopes[0].Storage.Disposed);
        }
        ready.SetResult();
        var error = await Record.ExceptionAsync(() => kill);
        Assert.True(error is SandboxNotFoundException or ObjectDisposedException or OperationCanceledException);
        await release;
        Assert.Empty(h.Scopes.Scopes[0].Owner.KillCalls);
        Assert.All(h.Authorizer.Leases, l => Assert.True(l.Disposed));
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task KillSeesExecutionReservationDuringNativeDispatch()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        Task? kill = null;
        var canceledBeforeDispatchReturned = false;
        owner.OnExecute = token =>
        {
            kill = h.Manager.KillAsync(id, CancellationToken.None);
            canceledBeforeDispatchReturned = token.IsCancellationRequested;
        };
        owner.ExecuteWaitsForCancellation = true;
        var execution = h.Manager.ExecuteAsync(id, ["blocked"], CancellationToken.None);
        Assert.True(canceledBeforeDispatchReturned);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(3)));
        await kill!;
        Assert.Single(owner.KillCalls);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ConcurrentKillAndDisposalDrainNativeWorkOnce()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var fakes = h.Scopes.Scopes[0];
        fakes.Owner.KillTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var kill = h.Manager.KillAsync(id, CancellationToken.None);
        var anotherKill = h.Manager.KillAsync(id, CancellationToken.None);
        var disposal = h.Manager.DisposeAsync().AsTask();
        var anotherDisposal = h.Manager.DisposeAsync().AsTask();
        Assert.False(disposal.IsCompleted);
        Assert.False(anotherDisposal.IsCompleted);
        Assert.False(fakes.Storage.Disposed);
        fakes.Owner.KillTcs.SetResult();
        await Record.ExceptionAsync(() => kill);
        await Record.ExceptionAsync(() => anotherKill);
        await Task.WhenAll(disposal, anotherDisposal);
        Assert.Single(fakes.Owner.KillCalls);
        Assert.Equal(1, fakes.Owner.DisposeCalls);
        Assert.Equal(1, h.Network.Leases[0].DisposeCalls);
        Assert.All(h.Authorizer.Leases, l => Assert.Equal(1, l.DisposeCalls));
    }

    [Fact]
    public async Task ExpiryFailureIsReportedAndAdmissionStaysClosed()
    {
        var h = Harness();
        var created = await h.Manager.CreateAsync(Config(ttl: 10), CancellationToken.None);
        var id = created.Id;
        h.Scopes.Scopes[0].Owner.KillThrows = true;
        await h.Clock.WhenTimerArmedAsync(created.ExpiresAt);
        h.Clock.Advance(TimeSpan.FromSeconds(11));
        await h.Failures.Reported.WhenAsync(1);
        Assert.Equal((SandboxFailureOperation.Expiry, new IOException().HResult), Assert.Single(h.Failures.Events));
        Assert.Equal(SandboxState.Stopping, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);
        await Assert.ThrowsAsync<SandboxBusyException>(() => h.Manager.ExecuteAsync(id, ["echo"], CancellationToken.None));
        await h.Manager.DisposeAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a\0b")]
    [InlineData("low-surrogate")]
    public async Task ExecuteRejectsInvalidExecutableBeforeConsent(string executable)
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        if (executable == "low-surrogate")
            executable = "\uDC00";
        await Assert.ThrowsAsync<ArgumentException>(() => h.Manager.ExecuteAsync(id, [executable], CancellationToken.None));
        Assert.Equal([SandboxOperation.Create], h.Authorizer.Operations);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ExecuteRejectsNullArgumentAndEmptyArray()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        await Assert.ThrowsAsync<ArgumentException>(() => h.Manager.ExecuteAsync(id, [], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => h.Manager.ExecuteAsync(id, ["echo", null!], CancellationToken.None));
        Assert.Equal([SandboxOperation.Create], h.Authorizer.Operations);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        await h.Manager.DisposeAsync();
    }

    [Fact]
    public async Task ExecuteRequiresObservedRunningNotJustSuccessfulStart()
    {
        var h = Harness();
        h.Scopes.ConfigureOwner = owner => owner.ObservedState = SessionState.Unknown;
        var sandbox = await h.Manager.CreateAsync(Config(), CancellationToken.None);
        Assert.Equal(SandboxState.Unknown, sandbox.State);
        await Assert.ThrowsAsync<SandboxBusyException>(() => h.Manager.ExecuteAsync(sandbox.Id, ["echo"], CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        await h.Manager.DisposeAsync();
    }

    // --- Command validation: exact maximum accepted, multibyte overflow rejected ---

    [Fact]
    public async Task ExecuteAcceptsExactMaximumArgv()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var command = ExactMaxCommand(); // 128 args, exactly 32768 UTF-8 bytes
        var result = await h.Manager.ExecuteAsync(id, command, CancellationToken.None);
        Assert.Equal(0, result.ExitCode);
        var (containerId, dispatched) = Assert.Single(owner.ExecuteCalls);
        Assert.Equal(command, dispatched); // the exact argv is preserved
    }

    [Fact]
    public async Task ExecuteRejectsMultibyteOverflowArgv()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        // 128 args whose combined UTF-8 bytes exceed 32768 because of multibyte characters.
        var command = MultibyteOverflowCommand();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Manager.ExecuteAsync(id, command, CancellationToken.None));
        Assert.Empty(owner.ExecuteCalls); // nothing dispatched
    }

    [Fact]
    public async Task ExecuteRejectsTooManyArguments()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var command = ImmutableArray.Create(Enumerable.Repeat("x", 129).ToArray());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Manager.ExecuteAsync(id, command, CancellationToken.None));
        Assert.Empty(owner.ExecuteCalls);
    }

    [Fact]
    public async Task ExecuteRejectsUnpairedSurrogate()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var command = ImmutableArray.Create("printf", "\uD800"); // lone high surrogate
        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Manager.ExecuteAsync(id, command, CancellationToken.None));
        Assert.Empty(owner.ExecuteCalls);
    }

    [Fact]
    public async Task ExecuteRejectsEmptyGuid()
    {
        var h = Harness();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Manager.ExecuteAsync(Guid.Empty, ["echo"], CancellationToken.None));
    }

    // --- Output budget: oversized owner output is truncated with an explicit flag ---

    [Fact]
    public async Task OversizedOutputIsTruncatedWithFlag()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, new string('a', 70000), new string('e', 70000), false);
        var result = await h.Manager.ExecuteAsync(id, ["echo", "big"], CancellationToken.None);
        Assert.True(result.OutputTruncated);
        var total = Encoding.UTF8.GetByteCount(result.StandardOutput) + Encoding.UTF8.GetByteCount(result.StandardError);
        Assert.True(total <= SandboxLimits.DefaultOutputLimitBytes, $"total {total} exceeds the budget");
    }

    [Fact]
    public async Task OwnerOutputWithoutAccountingIsRecomposedWithStderrReserve()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, new string('a', 70000), new string('e', 70000), false);
        var result = await h.Manager.ExecuteAsync(id, ["echo", "big"], CancellationToken.None);
        Assert.True(result.OutputTruncated);
        Assert.False(string.IsNullOrEmpty(result.StandardError));
        Assert.NotNull(result.StandardOutputAccounting);
        Assert.NotNull(result.StandardErrorAccounting);
        Assert.Equal(70000, result.StandardOutputAccounting.ObservedBytes);
        Assert.Equal(70000, result.StandardErrorAccounting.ObservedBytes);
        Assert.Equal(Encoding.UTF8.GetByteCount(result.StandardOutput), result.StandardOutputAccounting.DeliveredBytes);
        Assert.Equal(Encoding.UTF8.GetByteCount(result.StandardError), result.StandardErrorAccounting.DeliveredBytes);
    }

    [Fact]
    public async Task NoisyStdoutDoesNotEraseStderr()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(outputLimit: 128), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, new string('a', 1000), new string('e', 10), false);
        var result = await h.Manager.ExecuteAsync(id, ["echo", "noisy"], CancellationToken.None);
        Assert.True(result.OutputTruncated);
        Assert.Equal(new string('e', 10), result.StandardError);
        Assert.Equal(10, result.StandardErrorAccounting!.DeliveredBytes);
        Assert.Equal(118, result.StandardOutputAccounting!.DeliveredBytes);
        Assert.Equal(118, Encoding.UTF8.GetByteCount(result.StandardOutput));
    }

    [Fact]
    public async Task ConsistentOwnerAccountingPassesThroughUnchanged()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var stdoutAccounting = new ExecStreamAccounting(5000, 3, 0, 0, 3);
        var stderrAccounting = new ExecStreamAccounting(0, 0, 0, 0, 0);
        owner.NextExecResult = new ExecResult(0, "abc", "", true)
        {
            StandardOutputAccounting = stdoutAccounting,
            StandardErrorAccounting = stderrAccounting
        };
        var result = await h.Manager.ExecuteAsync(id, ["echo", "abc"], CancellationToken.None);
        Assert.Equal("abc", result.StandardOutput);
        Assert.True(result.OutputTruncated);
        Assert.Same(stdoutAccounting, result.StandardOutputAccounting);
        Assert.Same(stderrAccounting, result.StandardErrorAccounting);
    }

    [Fact]
    public async Task InconsistentOwnerAccountingIsRecomputedAtManagerBoundary()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, "0123456789", "", false)
        {
            StandardOutputAccounting = new ExecStreamAccounting(10, 10, 0, 0, 1),
            StandardErrorAccounting = new ExecStreamAccounting(0, 0, 0, 0, 0)
        };
        var result = await h.Manager.ExecuteAsync(id, ["echo", "forged"], CancellationToken.None);
        Assert.Equal("0123456789", result.StandardOutput);
        Assert.False(result.OutputTruncated);
        Assert.Equal(10, result.StandardOutputAccounting!.ObservedBytes);
        Assert.Equal(10, result.StandardOutputAccounting.DeliveredBytes);
        Assert.False(result.StandardOutputAccounting.Truncated);
    }

    // --- One active sandbox: concurrent create allocates exactly one scope ---

    [Fact]
    public async Task ConcurrentCreateAllocatesOnlyOneScope()
    {
        var h = Harness();
        var create1 = h.Manager.CreateAsync(Config(), CancellationToken.None);
        var create2 = h.Manager.CreateAsync(Config(), CancellationToken.None);
        var result1 = await Record.ExceptionAsync(() => create1);
        var result2 = await Record.ExceptionAsync(() => create2);
        var exceptions = new[] { result1, result2 }.Where(e => e is not null).ToList();
        Assert.Single(exceptions); // exactly one create fails
        Assert.IsType<SandboxBusyException>(exceptions[0]);
        Assert.Single(h.Scopes.Scopes); // only one scope allocated
    }

    // --- Concurrent exec serializes; the second waits and never overwrites tracking ---

    [Fact]
    public async Task ConcurrentExecSerializesBehindTheFirst()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteTcs = new TaskCompletionSource<ExecResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var exec1 = h.Manager.ExecuteAsync(id, ["sleep", "60"], CancellationToken.None);
        await owner.Executed.WhenAsync(1); // exec1 dispatched
        var exec2 = h.Manager.ExecuteAsync(id, ["sleep", "60"], CancellationToken.None);
        // negative check: cannot flake into a failure
        await Task.Delay(50);
        Assert.Single(owner.ExecuteCalls); // exec2 is still waiting on the gate
        owner.ExecuteTcs.SetResult(new ExecResult(0, "", "", false)); // exec1 completes
        await exec1;
        await owner.Executed.WhenAsync(2); // exec2 now dispatches
        await exec2;
    }

    // --- Kill is a separate control lane: it bypasses the exec gate ---

    [Fact]
    public async Task KillBypassesBlockedExecGate()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteTcs = new TaskCompletionSource<ExecResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var exec = h.Manager.ExecuteAsync(id, ["sleep", "60"], CancellationToken.None);
        await owner.Executed.WhenAsync(1); // exec holds the gate
        // Kill must not wait behind the blocked exec; it signals the exact owner.
        var kill = h.Manager.KillAsync(id, CancellationToken.None);
        await owner.Killed.WhenAsync(1);
        Assert.Equal(["container-1"], owner.KillCalls);
        owner.ExecuteTcs.TrySetResult(new ExecResult(0, "", "", false));
        await exec;
        await kill;
    }

    // --- Kill prevents storage release until the native kill actually completes ---

    [Fact]
    public async Task KillPreventsStorageReleaseUntilNativeCompletion()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.KillTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var kill = h.Manager.KillAsync(id, CancellationToken.None);
        await owner.Killed.WhenAsync(1); // native kill in flight
        var storage = h.Scopes.Scopes[0].Storage;
        var dispose = h.Manager.DisposeAsync().AsTask(); // drains the in-flight kill before releasing
        // negative check: cannot flake into a failure
        await Task.Delay(50);
        Assert.False(storage.Disposed); // storage not released while the native kill is in flight
        owner.KillTcs.SetResult(); // native kill completes
        await dispose;
        Assert.True(storage.Disposed); // storage released after the kill completes
    }

    // --- Kill during execution cancels the workload and signals the exact owner ---

    [Fact]
    public async Task KillDuringExecutionCancelsWorkloadAndSignalsOwner()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteWaitsForCancellation = true;
        var execute = h.Manager.ExecuteAsync(id, ["sleep", "60"], CancellationToken.None);
        await owner.Executed.WhenAsync(1);
        await h.Manager.KillAsync(id, CancellationToken.None);
        var error = await Record.ExceptionAsync(async () => await execute);
        Assert.True(error is OperationCanceledException);
        Assert.Equal(["container-1"], owner.KillCalls);
        // The owner returns only with the proof that the container ended. The session around it never reports an end.
        Assert.Equal(SessionState.Running, owner.ObservedState);
        Assert.Equal(SandboxState.Stopped, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);

        // A second stop has nothing to do and does not turn a stopped sandbox back into one that is stopping.
        await h.Manager.KillAsync(id, CancellationToken.None);
        Assert.Equal(["container-1"], owner.KillCalls);
        Assert.Equal(SandboxState.Stopped, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);
    }

    [Fact]
    public async Task ASandboxIsStoppingUntilItsStopIsProvenAndStaysSoAfterAFailedStop()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.KillTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var kill = h.Manager.KillAsync(id, CancellationToken.None);
        await owner.Killed.WhenAsync(1);
        Assert.Equal(SandboxState.Stopping, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);
        owner.KillTcs.SetException(new IOException("not confirmed"));
        await Assert.ThrowsAsync<IOException>(() => kill);
        Assert.Equal(SandboxState.Stopping, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);

        owner.KillTcs = null;
        await h.Manager.KillAsync(id, CancellationToken.None);
        Assert.Equal(2, owner.KillCalls.Count);
        Assert.Equal(SandboxState.Stopped, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);
    }

    // --- Create-after-disposal cannot register a live owner ---

    [Fact]
    public async Task CreateAfterDisposalCannotRegisterLiveOwner()
    {
        var h = Harness();
        await h.Manager.CreateAsync(Config(), CancellationToken.None);
        await h.Manager.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.Single(h.Scopes.Scopes); // no new scope allocated after disposal
    }

    // --- Exact release order and no duplicate deletion ---

    [Fact]
    public async Task DestroyReleasesInOrderWithoutDuplicateDeletion()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        await h.Manager.DestroyAsync(id, CancellationToken.None);
        // The lease (owner) releases before the scope (storage), network, and consent.
        // owner, storage, network, create-consent, destroy-consent — exact order, no duplicates.
        Assert.Equal(["owner", "storage", "network", "auth", "auth"], h.ReleaseOrder);
        var owner = h.Scopes.Scopes[0].Owner;
        Assert.Equal(1, owner.DisposeCalls); // no duplicate owner deletion
        Assert.Single(owner.DestroyCalls); // native delete dispatched exactly once
        Assert.True(owner.Disposed);
        Assert.True(h.Scopes.Scopes[0].Storage.Disposed);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None)); // removed after cleanup
    }

    [Fact]
    public async Task DestroyDoesNotRedispatchAfterProvenDeletion()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        await h.Manager.DestroyAsync(id, CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        Assert.Single(owner.DestroyCalls); // proven deletion is never redispatched
    }

    // --- Repeated disposal after a failed release is retriable ---

    [Fact]
    public async Task DisposeAfterFailureIsRetriable()
    {
        var h = Harness();
        await h.Manager.CreateAsync(Config(), CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        owner.DisposeThrows = true;
        // The first disposal fails and propagates the fixed error; the record stays releasable.
        await Assert.ThrowsAsync<SessionOwnerException>(() => h.Manager.DisposeAsync().AsTask());
        Assert.Equal(1, owner.DisposeCalls);
        Assert.True(Assert.Single(h.Network.Leases).Disposed);
        owner.DisposeThrows = false;
        // The retry completes the release without a duplicate successful sublease release.
        await h.Manager.DisposeAsync();
        Assert.Equal(2, owner.DisposeCalls);
        Assert.True(owner.Disposed);
        Assert.Equal(1, Assert.Single(h.Network.Leases).DisposeCalls);
    }

    [Fact]
    public async Task DisposeStillReleasesNetworkWhenScopeDisposalFails()
    {
        var h = Harness();
        await h.Manager.CreateAsync(Config(), CancellationToken.None);
        var fakes = Assert.Single(h.Scopes.Scopes);
        fakes.Storage.DisposeThrows = true;

        await Assert.ThrowsAsync<IOException>(
            () => h.Manager.DisposeAsync().AsTask());

        Assert.True(fakes.Owner.Disposed);
        Assert.True(Assert.Single(h.Network.Leases).Disposed);
        fakes.Storage.DisposeThrows = false;
        await h.Manager.DisposeAsync();
        Assert.True(fakes.Storage.Disposed);
        Assert.Equal(1, Assert.Single(h.Network.Leases).DisposeCalls);
    }

    // --- Kill and Dispose release owners and storage but never delete disk ---

    [Fact]
    public async Task KillAndDisposeNeverDeleteDisk()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        await h.Manager.KillAsync(id, CancellationToken.None);
        Assert.Empty(owner.DestroyCalls); // Kill signals, never deletes
        Assert.False(h.Scopes.Scopes[0].Storage.Disposed); // Kill does not release storage
        await h.Manager.DisposeAsync();
        Assert.Empty(owner.DestroyCalls); // Dispose releases, never deletes
        Assert.True(h.Scopes.Scopes[0].Storage.Disposed); // storage released on disposal
    }

    // --- No dispatch on denied / stale consent, network refusal, or unavailable meter ---

    [Fact]
    public async Task CreateRefusesWithoutConsentBeforeAnyNativeWork()
    {
        var h = Harness();
        h.Authorizer.Refuse = true;
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes); // no scope allocated
        Assert.Empty(h.Network.Policies); // network not enforced after consent refusal
        Assert.Empty(h.Failures.Events);
    }

    [Fact]
    public async Task CreateRefusesNullConsentLease()
    {
        var h = Harness();
        h.Authorizer.ReturnNull = true;
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes); // null lease is a refusal, not success
    }

    [Fact]
    public async Task CreateRefusesWithoutNetworkEnforcementBeforeAnyNativeWork()
    {
        var h = Harness();
        h.Network.Refuse = true;
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(() => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes); // no scope allocated after network refusal
    }

    [Fact]
    public async Task CreateRefusesUnenforceablePolicyBeforeConsentOrAllocation()
    {
        var h = Harness();
        h.Network.Incapable = true;
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(() => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.Empty(h.Authorizer.Operations);
        Assert.Empty(h.Network.Policies);
        Assert.Empty(h.Scopes.Scopes);
    }

    [Fact]
    public async Task CreateRefusesNullNetworkLease()
    {
        var h = Harness();
        h.Network.ReturnNull = true;
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(() => h.Manager.CreateAsync(Config(), CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes); // null lease is a refusal, not success
    }

    [Fact]
    public async Task ExecuteRefusesWithoutConsentAndDispatchesNothing()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        h.Authorizer.Refuse = true;
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            h.Manager.ExecuteAsync(id, ["echo", "hi"], CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    // The Agent Sandboxes page, the guide and the integration page say that creating a sandbox, running a command in it and
    // destroying it need the person's approval, and that listing sandboxes doesn't. This is what the four tools do.
    [Fact]
    public async Task CreateExecuteAndDestroyAskForApprovalAndListingNeverDoes()
    {
        var h = Harness();
        var tools = new SandboxMcpTools(h.Manager);
        async Task<JsonElement> CallAsync(string tool, string arguments)
        {
            using var document = JsonDocument.Parse(arguments);
            var result = await tools.CallAsync(tool, document.RootElement, CancellationToken.None);
            Assert.NotEqual(true, result.IsError);
            return result.StructuredContent!.Value.Clone();
        }

        var id = (await CallAsync("create_sandbox", """{"image":"nginx"}""")).GetProperty("sandbox_id").GetGuid();
        Assert.Equal([SandboxOperation.Create], h.Authorizer.Operations);
        await CallAsync("exec_command", $$"""{"sandbox_id":"{{id}}","command":["echo","hi"]}""");
        Assert.Equal([SandboxOperation.Create, SandboxOperation.Execute], h.Authorizer.Operations);

        var owner = h.Scopes.Scopes[0].Owner;
        var nativeCalls = owner.CreateContainerCalls.Count + owner.ExecuteCalls.Count + owner.KillCalls.Count +
            owner.DestroyCalls.Count;
        var listed = await CallAsync("list_sandboxes", "{}");

        Assert.Equal(id, Assert.Single(listed.GetProperty("sandboxes").EnumerateArray()).GetProperty("sandbox_id").GetGuid());
        Assert.Equal([SandboxOperation.Create, SandboxOperation.Execute], h.Authorizer.Operations);
        Assert.Single(h.Scopes.Scopes);
        Assert.Equal(nativeCalls, owner.CreateContainerCalls.Count + owner.ExecuteCalls.Count + owner.KillCalls.Count +
            owner.DestroyCalls.Count);

        await CallAsync("destroy_sandbox", $$"""{"sandbox_id":"{{id}}"}""");
        Assert.Equal([SandboxOperation.Create, SandboxOperation.Execute, SandboxOperation.Destroy], h.Authorizer.Operations);
    }

    [Fact]
    public async Task ExecuteRefusesWhenTokenUsageUnavailable()
    {
        var h = Harness();
        h.Meter.Usage = 0;
        var id = (await h.Manager.CreateAsync(Config(budget: 100), CancellationToken.None)).Id;
        h.Meter.Usage = null; // unavailable, never zero
        await Assert.ThrowsAsync<SandboxTokenBudgetException>(() =>
            h.Manager.ExecuteAsync(id, ["echo", "hi"], CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    [Fact]
    public async Task ExecuteRefusesWhenTokenUsageRegresses()
    {
        var h = Harness();
        h.Meter.Usage = 50;
        var id = (await h.Manager.CreateAsync(Config(budget: 100), CancellationToken.None)).Id;
        await h.Manager.ExecuteAsync(id, ["echo", "one"], CancellationToken.None); // records 50
        h.Meter.Usage = 40; // regresses below the observed 50
        await Assert.ThrowsAsync<SandboxTokenBudgetException>(() =>
            h.Manager.ExecuteAsync(id, ["echo", "two"], CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteRefusesWhenTokenBudgetExceededAndClosesAdmission()
    {
        var h = Harness();
        h.Meter.Usage = 0;
        var id = (await h.Manager.CreateAsync(Config(budget: 100), CancellationToken.None)).Id;
        h.Meter.Usage = 100; // >= budget
        await Assert.ThrowsAsync<SandboxTokenBudgetException>(() =>
            h.Manager.ExecuteAsync(id, ["echo", "hi"], CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        // Reaching the budget closes admission and stops the sandbox.
        await h.Scopes.Scopes[0].Owner.Killed.WhenAsync(1);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            h.Manager.ExecuteAsync(id, ["echo", "again"], CancellationToken.None));
    }

    // --- Cumulative output budget (Slice 3) ---

    [Fact]
    public async Task CumulativeUsageAccumulatesAcrossExecs()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(cumulative: 100), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, new string('a', 30), "", false);
        await h.Manager.ExecuteAsync(id, ["one"], CancellationToken.None);
        owner.NextExecResult = new ExecResult(0, new string('b', 20), "", false);
        await h.Manager.ExecuteAsync(id, ["two"], CancellationToken.None);
        await h.Manager.ExecuteAsync(id, ["three"], CancellationToken.None);
        var limits = owner.ExecuteLimits.Select(l => l.OutputLimitBytes).ToArray();
        Assert.Equal(100, limits[0]);
        Assert.Equal(70, limits[1]);
        Assert.Equal(50, limits[2]);
    }

    [Fact]
    public async Task ActivitySourceReportsCumulativeOutputPerSandboxAndNullForUnknownIds()
    {
        var h = Harness();
        var activity = (ISandboxActivitySource)h.Manager;
        var id = (await h.Manager.CreateAsync(Config(cumulative: 100), CancellationToken.None)).Id;
        Assert.Equal(0, activity.GetOutputBytesUsed(id));

        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, "first", "", false);
        await h.Manager.ExecuteAsync(id, ["one"], CancellationToken.None);
        Assert.Equal(5, activity.GetOutputBytesUsed(id));
        Assert.Null(activity.GetOutputBytesUsed(Guid.NewGuid()));

        await h.Manager.DestroyAsync(id, CancellationToken.None);
        Assert.Null(activity.GetOutputBytesUsed(id));
        var other = (await h.Manager.CreateAsync(Config(cumulative: 100), CancellationToken.None)).Id;
        Assert.NotEqual(id, other);
        Assert.Equal(0, activity.GetOutputBytesUsed(other));
    }

    [Fact]
    public async Task ExhaustedBudgetRefusesBeforeConsentAndDispatch()
    {
        var h = Harness();
        h.Meter.Usage = 0;
        var id = (await h.Manager.CreateAsync(Config(budget: 1000, cumulative: 10), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, "0123456789", "", false);
        await h.Manager.ExecuteAsync(id, ["fill"], CancellationToken.None);
        var consentPrompts = h.Authorizer.Operations.Count;
        var tokenMeterCalls = h.Meter.Measured.Count;
        var dispatches = owner.ExecuteCalls.Count;
        await Assert.ThrowsAsync<SandboxOutputBudgetExhaustedException>(() =>
            h.Manager.ExecuteAsync(id, ["again"], CancellationToken.None));
        Assert.Equal(consentPrompts, h.Authorizer.Operations.Count);
        Assert.Equal(tokenMeterCalls, h.Meter.Measured.Count);
        Assert.Equal(dispatches, owner.ExecuteCalls.Count);
    }

    [Fact]
    public async Task ExhaustionDoesNotStopOrCloseSandbox()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(cumulative: 10), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, "0123456789", "", false);
        await h.Manager.ExecuteAsync(id, ["fill"], CancellationToken.None);
        await Assert.ThrowsAsync<SandboxOutputBudgetExhaustedException>(() =>
            h.Manager.ExecuteAsync(id, ["again"], CancellationToken.None));
        // Exhaustion refuses each exec without closing admission, so the refusal repeats rather than reporting busy.
        await Assert.ThrowsAsync<SandboxOutputBudgetExhaustedException>(() =>
            h.Manager.ExecuteAsync(id, ["again"], CancellationToken.None));
        var instance = Assert.Single(await h.Manager.ListAsync(CancellationToken.None));
        Assert.Equal(SandboxState.Running, instance.State);
        Assert.Empty(owner.KillCalls);
        await h.Manager.DestroyAsync(id, CancellationToken.None);
    }

    [Fact]
    public async Task SmallRemainderNarrowsAllowancePassedToOwner()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(cumulative: 100), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(0, new string('a', 90), "", false);
        await h.Manager.ExecuteAsync(id, ["first"], CancellationToken.None);
        owner.NextExecResult = new ExecResult(0, new string('b', 10), "", false);
        var second = await h.Manager.ExecuteAsync(id, ["second"], CancellationToken.None);
        Assert.Equal(10, owner.ExecuteLimits[1].OutputLimitBytes);
        Assert.Equal(new ExecOutputBudget(100, 100), second.OutputBudget);
        await Assert.ThrowsAsync<SandboxOutputBudgetExhaustedException>(() =>
            h.Manager.ExecuteAsync(id, ["third"], CancellationToken.None));
    }

    [Fact]
    public async Task ChargesOnlyDeliveredUtf8Bytes()
    {
        var h = Harness();
        var id = (await h.Manager.CreateAsync(Config(cumulative: 100), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        // "héllo" is 6 UTF-8 bytes and "ü" is 2, so 8 bytes are delivered and charged.
        owner.NextExecResult = new ExecResult(0, "héllo", "ü", false);
        var first = await h.Manager.ExecuteAsync(id, ["unicode"], CancellationToken.None);
        Assert.Equal(new ExecOutputBudget(100, 8), first.OutputBudget);
        owner.NextExecResult = new ExecResult(0, "x", "", false);
        await h.Manager.ExecuteAsync(id, ["next"], CancellationToken.None);
        Assert.Equal(92, owner.ExecuteLimits[1].OutputLimitBytes);
    }

    [Theory]
    [InlineData(0)] // command timeout
    [InlineData(1)] // caller cancellation
    [InlineData(2)] // unconfirmed stop
    public async Task TimeoutCancelAndUnconfirmedChargeNothing(int failure)
    {
        var h = Harness();
        using var caller = new CancellationTokenSource();
        var id = (await h.Manager.CreateAsync(Config(cumulative: 10), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = h.Manager.ExecuteAsync(id, ["blocked"], caller.Token);
        await owner.Executed.WhenAsync(1);
        if (failure == 2)
        {
            owner.ExecuteTcs.SetException(new SandboxExecutionUnconfirmedException("stop not confirmed"));
        }
        else
        {
            if (failure == 0)
                h.Clock.Advance(TimeSpan.FromSeconds(SandboxLimits.DefaultCommandTimeoutSeconds));
            else
                await caller.CancelAsync();
            Assert.False(execution.IsCompleted);
            // A late 500-byte success would exhaust the 10-byte cap if it were wrongly charged.
            owner.ExecuteTcs.SetResult(new(0, new string('x', 500), "", false));
        }

        if (failure == 0)
            await Assert.ThrowsAsync<TimeoutException>(() => execution);
        else if (failure == 1)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution);
        else
            await Assert.ThrowsAsync<SandboxExecutionUnconfirmedException>(() => execution);

        owner.NextExecResult = new ExecResult(0, "abc", "", false);
        var follow = await h.Manager.ExecuteAsync(id, ["after"], CancellationToken.None);
        Assert.Equal(10, owner.ExecuteLimits[^1].OutputLimitBytes);
        Assert.Equal(new ExecOutputBudget(10, 3), follow.OutputBudget);
    }

    [Fact]
    public async Task BudgetIsIsolatedPerSandbox()
    {
        var h = Harness();
        var exhausted = (await h.Manager.CreateAsync(Config(cumulative: 10), CancellationToken.None)).Id;
        var exhaustedOwner = h.Scopes.Scopes[0].Owner;
        exhaustedOwner.NextExecResult = new ExecResult(0, "0123456789", "", false);
        await h.Manager.ExecuteAsync(exhausted, ["fill"], CancellationToken.None);
        await Assert.ThrowsAsync<SandboxOutputBudgetExhaustedException>(() =>
            h.Manager.ExecuteAsync(exhausted, ["again"], CancellationToken.None));
        await h.Manager.DestroyAsync(exhausted, CancellationToken.None);

        var other = (await h.Manager.CreateAsync(Config(cumulative: 10), CancellationToken.None)).Id;
        var otherOwner = h.Scopes.Scopes[1].Owner;
        otherOwner.NextExecResult = new ExecResult(0, "abcd", "", false);
        var result = await h.Manager.ExecuteAsync(other, ["probe"], CancellationToken.None);
        Assert.Equal(new ExecOutputBudget(10, 4), result.OutputBudget);
        otherOwner.NextExecResult = new ExecResult(0, "x", "", false);
        await h.Manager.ExecuteAsync(other, ["next"], CancellationToken.None);
        Assert.Equal(6, otherOwner.ExecuteLimits[^1].OutputLimitBytes);
    }

    [Fact]
    public async Task TokenBudgetSemanticsUnchanged()
    {
        var h = Harness();
        h.Meter.Usage = 5;
        var unlimited = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        await h.Manager.ExecuteAsync(unlimited, ["plain"], CancellationToken.None);
        Assert.Empty(h.Meter.Measured);
        await h.Manager.DestroyAsync(unlimited, CancellationToken.None);

        var budgeted = (await h.Manager.CreateAsync(Config(budget: 100), CancellationToken.None)).Id;
        await h.Manager.ExecuteAsync(budgeted, ["metered"], CancellationToken.None);
        Assert.Equal(new[] { budgeted, budgeted }, h.Meter.Measured);
    }

    // --- Unicode argv and output bytes are preserved exactly ---

    [Fact]
    public async Task ExecutePreservesUnicodeArgvAndOutputBytes()
    {
        const string unicode = "héllo wörld ☃";
        const string unicodeErr = "err-ü";
        var h = Harness();
        h.Scopes.ConfigureOwner = o => o.NextExecResult = new ExecResult(0, unicode, unicodeErr, false);
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        var result = await h.Manager.ExecuteAsync(id, ["printf", unicode], CancellationToken.None);
        var (containerId, command) = Assert.Single(owner.ExecuteCalls);
        Assert.Equal("container-1", containerId);
        Assert.Equal(2, command.Length);
        Assert.Equal("printf", command[0]);
        Assert.Equal(unicode, command[1]);
        Assert.Equal(unicode, result.StandardOutput);
        Assert.Equal(unicodeErr, result.StandardError);
    }

    // --- Cancellation holds and then releases every lease; nothing is abandoned ---

    [Fact]
    public async Task CreateCancellationReleasesEveryLease()
    {
        var h = Harness();
        using var cts = new CancellationTokenSource();
        h.Scopes.ConfigureOwner = o => o.OnStart = () => cts.Cancel(); // cancel after dispatch, before the post-start read
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Manager.CreateAsync(Config(), cts.Token));
        var owner = h.Scopes.Scopes[0].Owner;
        Assert.True(owner.Disposed); // owner released, not abandoned
        Assert.True(h.Scopes.Scopes[0].Storage.Disposed); // storage released
        Assert.Empty(h.Failures.Events);
        Assert.True(Assert.Single(h.Network.Leases).Disposed);
        Assert.True(Assert.Single(h.Authorizer.Leases).Disposed);
    }

    // --- The exact retained container identity is used for every owner operation ---

    [Fact]
    public async Task OwnerReceivesExactContainerIdForEveryOperation()
    {
        var h = Harness();
        h.Scopes.ConfigureOwner = o => o.ContainerId = "exact-container-identity";
        var id = (await h.Manager.CreateAsync(Config(), CancellationToken.None)).Id;
        var owner = h.Scopes.Scopes[0].Owner;
        await h.Manager.ExecuteAsync(id, ["true"], CancellationToken.None);
        await h.Manager.KillAsync(id, CancellationToken.None);
        await h.Manager.DestroyAsync(id, CancellationToken.None);
        Assert.Equal("exact-container-identity", owner.ExecuteCalls[0].ContainerId);
        Assert.Equal("exact-container-identity", owner.KillCalls[0]);
        Assert.Equal("exact-container-identity", owner.DestroyCalls[0]);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None)); // removed after observed deletion
    }

    // --- List reads the cached App-owned registry only ---

    [Fact]
    public async Task ListReturnsCachedRegistryOnly()
    {
        var h = Harness();
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        var created = await h.Manager.CreateAsync(Config(), CancellationToken.None);
        var listed = await h.Manager.ListAsync(CancellationToken.None);
        var entry = Assert.Single(listed);
        Assert.Equal(created.Id, entry.Id);
        Assert.Equal(created.ContainerId, entry.ContainerId);
        Assert.Equal(SandboxState.Running, entry.State);
    }

    // --- Helpers ---

    // 128 args whose combined UTF-8 bytes are exactly 32768: the exact maximum.
    private static ImmutableArray<string> ExactMaxCommand()
    {
        var args = new string[128];
        args[0] = "a"; // 1 byte
        for (var i = 1; i <= 126; i++)
            args[i] = new string('a', 258); // 126 * 258 = 32508 bytes
        args[127] = new string('a', 259); // 259 bytes
        // 1 + 32508 + 259 = 32768 bytes exactly
        return args.ToImmutableArray();
    }

    // 128 args whose combined UTF-8 bytes exceed 32768 because of multibyte characters.
    private static ImmutableArray<string> MultibyteOverflowCommand()
    {
        var args = new string[128];
        args[0] = "a"; // 1 byte
        for (var i = 1; i <= 126; i++)
            args[i] = new string('\u00e9', 16384); // 126 * 32768 = 4128768 bytes (far over)
        args[127] = "b"; // 1 byte
        return args.ToImmutableArray();
    }

    // Only a hang guard: signals normally complete immediately, so this never decides a test outcome.
    private static readonly TimeSpan hangGuard = TimeSpan.FromSeconds(30);

    private sealed class CallSignal
    {
        private readonly object gate = new();
        private readonly List<(int Target, TaskCompletionSource Source)> waiters = [];
        private int count;

        public void Increment()
        {
            List<TaskCompletionSource> ready = [];
            lock (gate)
            {
                count++;
                for (var i = waiters.Count - 1; i >= 0; i--)
                    if (count >= waiters[i].Target)
                    {
                        ready.Add(waiters[i].Source);
                        waiters.RemoveAt(i);
                    }
            }
            foreach (var source in ready)
                source.TrySetResult();
        }

        public Task WhenAsync(int target)
        {
            lock (gate)
            {
                if (count >= target)
                    return Task.CompletedTask;
                var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                waiters.Add((target, source));
                return source.Task.WaitAsync(hangGuard);
            }
        }
    }

    // --- Harness ---

    private sealed class TestHarness
    {
        public TestHarness()
        {
            Clock = new FakeClock();
            Scopes = new FakeScopeFactory(ReleaseOrder);
            Authorizer = new FakeAuthorizer(ReleaseOrder, Clock);
            Network = new FakeNetworkEnforcer(ReleaseOrder);
            Meter = new FakeTokenMeter();
            Reclaimer = new FakeReclaimer();
            var services = new SandboxRuntimeServices(Authorizer, Network, Meter, Reclaimer);
            Manager = new WslcSandboxManager(Scopes, services, Clock, Failures);
        }

        public WslcSandboxManager Manager { get; }
        public FakeScopeFactory Scopes { get; }
        public FakeAuthorizer Authorizer { get; }
        public FakeNetworkEnforcer Network { get; }
        public FakeTokenMeter Meter { get; }
        public FakeReclaimer Reclaimer { get; }
        public FakeClock Clock { get; }
        public List<string> ReleaseOrder { get; } = [];
        public FakeFailureReporter Failures { get; } = new();
    }

    // --- Hand-written fakes (no packages) ---

    // A clock that supports scheduled timers: CreateTimer registers a callback with a due
    // time, and Advance moves the clock and fires any timers that are due.
    private sealed class FakeClock : TimeProvider
    {
        private readonly object timerLock = new();
        private readonly List<ScheduledTimer> timers = [];
        private readonly List<(DateTimeOffset Due, TaskCompletionSource Source)> armWaiters = [];
        public DateTimeOffset Now { get; set; } = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public int FiredTimers { get; private set; }

        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var handle = new Handle();
            List<TaskCompletionSource> armed = [];
            lock (timerLock)
            {
                var due = Now + dueTime;
                timers.Add(new ScheduledTimer(due, callback, state, handle));
                for (var i = armWaiters.Count - 1; i >= 0; i--)
                    if (armWaiters[i].Due == due)
                    {
                        armed.Add(armWaiters[i].Source);
                        armWaiters.RemoveAt(i);
                    }
            }
            foreach (var source in armed)
                source.TrySetResult();
            return handle;
        }

        // A background watcher computes its delay before arming the timer. Advancing in between
        // schedules the timer past the intended instant, so tests wait for the exact due time first.
        public Task WhenTimerArmedAsync(DateTimeOffset due)
        {
            lock (timerLock)
            {
                if (timers.Any(t => t.Due == due && !t.Handle.Disposed))
                    return Task.CompletedTask;
                var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                armWaiters.Add((due, source));
                return source.Task.WaitAsync(hangGuard);
            }
        }

        public void Advance(TimeSpan delta)
        {
            Now += delta;
            FireDue();
        }

        public void FireDue()
        {
            List<ScheduledTimer> due;
            lock (timerLock)
            {
                due = timers.Where(t => t.Due <= Now && !t.Handle.Disposed).ToList();
                timers.RemoveAll(t => t.Due <= Now && !t.Handle.Disposed);
            }
            foreach (var t in due)
            {
                FiredTimers++;
                t.Callback(t.State);
            }
        }

        private sealed record ScheduledTimer(DateTimeOffset Due, TimerCallback Callback, object? State, Handle Handle);

        private sealed class Handle : ITimer
        {
            public bool Disposed { get; private set; }
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public FakeSandboxOwner? Owner { get; set; }
        public string SessionName { get; set; } = "";
        public long SessionId { get; set; } = 1;
        public string ClientVersion { get; set; } = "3.0.4";
        public List<IReadOnlyList<string>> Arguments { get; } = [];
        public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Arguments.Add(arguments.ToArray());
            Assert.Equal(["info", "--format", "json"], arguments);
            var sessions = Owner is { Registered: true }
                ? $"[{{\"ID\":{SessionId},\"Name\":\"{SessionName}\"}}]" : "[]";
            var json = "{\"Client\":{\"Version\":\"" + ClientVersion + "\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}";
            return new CommandResult(0, json, "");
        }
    }

    private sealed class FakeStorage : ISessionStorage, ISessionStorageLease
    {
        private readonly List<string> releaseOrder;
        public FakeStorage(List<string> releaseOrder) => this.releaseOrder = releaseOrder;
        public string StoragePath => "private-storage";
        public RuntimeSession? ExpectedSession { get; private set; }
        public bool Disposed { get; private set; }
        public bool DisposeThrows { get; set; }
        public int CreateCalls { get; private set; }
        public void MarkReady(RuntimeSession session) => ExpectedSession = session;
        public void Rebind(RuntimeSession session) => ExpectedSession = session;
        public ISessionStorageLease CreateNew(SessionCreationRequest request) { CreateCalls++; return this; }
        public ISessionStorageLease OpenExisting(SessionCreationRequest request) => throw new NotSupportedException();
        public void Dispose()
        {
            if (DisposeThrows)
                throw new IOException("private scope disposal failure");
            if (Disposed)
                return;
            Disposed = true;
            releaseOrder.Add("storage");
        }
    }

    private sealed class FakeSandboxOwnerFactory : ISessionOwnerFactory
    {
        public required FakeSandboxOwner Owner { get; init; }
        public FakeRunner? Runner { get; set; }
        public ISessionOwner Create(SessionCreationRequest request, string storagePath)
        {
            Runner?.SessionName = request.Name;
            return Owner;
        }
    }

    private sealed class FakeScopeFactory : ISandboxOwnerScopeFactory
    {
        private readonly List<string> releaseOrder;
        public FakeScopeFactory(List<string> releaseOrder) => this.releaseOrder = releaseOrder;
        public sealed class ScopeFakes
        {
            public required FakeSandboxOwner Owner { get; init; }
            public required FakeStorage Storage { get; init; }
            public required FakeRunner Runner { get; init; }
            public required OwnedSessionService Scope { get; init; }
        }
        public Action<FakeSandboxOwner>? ConfigureOwner { get; set; }
        public string ClientVersion { get; set; } = "3.0.4";
        public List<ScopeFakes> Scopes { get; } = [];
        public OwnedSessionService CreateScope(Guid sandboxId)
        {
            var owner = new FakeSandboxOwner(releaseOrder);
            ConfigureOwner?.Invoke(owner);
            var runner = new FakeRunner
            {
                Owner = owner, ClientVersion = ClientVersion
            };
            var storage = new FakeStorage(releaseOrder);
            var factory = new FakeSandboxOwnerFactory { Owner = owner, Runner = runner };
            var scope = new OwnedSessionService(storage, factory, new WslcClient(runner), requireReviewedClient: true);
            Scopes.Add(new ScopeFakes { Owner = owner, Storage = storage, Runner = runner, Scope = scope });
            return scope;
        }
    }

    private sealed class FakeSandboxOwner : ISandboxSessionOwner, ISandboxEgressOwner
    {
        private readonly List<string> releaseOrder;
        public FakeSandboxOwner(List<string> releaseOrder) => this.releaseOrder = releaseOrder;
        public event Action? Terminated;
        public bool Registered { get; set; }
        public bool Disposed { get; private set; }
        public int DisposeCalls { get; private set; }
        public bool DisposeThrows { get; set; }
        public SessionState ObservedState { get; set; } = SessionState.Running;
        public string ContainerId { get; set; } = "container-1";
        public Exception? CreateContainerFailure { get; set; }
        public Exception? EgressCreateFailure { get; set; }
        public bool CreateWaitsForCancellation { get; set; }
        public TaskCompletionSource<string>? EgressCreateResult { get; set; }
        public List<string> CreateContainerCalls { get; } = [];
        public List<SandboxEgressLease> EgressCreateLeases { get; } = [];
        public CallSignal CreateCalled { get; } = new();
        public List<(string ContainerId, ImmutableArray<string> Command)> ExecuteCalls { get; } = [];
        public List<SandboxLimits> ExecuteLimits { get; } = [];
        public List<string> KillCalls { get; } = [];
        public CallSignal Executed { get; } = new();
        public CallSignal Killed { get; } = new();
        public List<string> DestroyCalls { get; } = [];
        public ExecResult? NextExecResult { get; set; }
        public Action? OnStart { get; set; }
        public bool ExecuteWaitsForCancellation { get; set; }
        public TaskCompletionSource<ExecResult>? ExecuteTcs { get; set; }
        public bool ExecuteTcsConsumed { get; private set; }
        public TaskCompletionSource? KillTcs { get; set; }
        public Action? OnKill { get; set; }
        public Action<CancellationToken>? OnExecute { get; set; }
        public bool KillThrows { get; set; }

        public void Start() { Registered = true; OnStart?.Invoke(); }
        public SessionState ObserveState() => ObservedState;
        public void Terminate() => Terminated?.Invoke();
        public void Dispose()
        {
            DisposeCalls++;
            if (DisposeThrows)
                throw new IOException("Dispose failed");
            if (Disposed)
                return;
            Disposed = true;
            releaseOrder.Add("owner");
        }

        public Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token)
        {
            CreateContainerCalls.Add(config.Image);
            CreateCalled.Increment();
            if (CreateWaitsForCancellation)
                return WaitForCreateCancellationAsync(token);
            return CreateContainerFailure is { } failure
                ? Task.FromException<string>(failure)
                : Task.FromResult(ContainerId);
        }

        private async Task<string> WaitForCreateCancellationAsync(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return ContainerId;
        }

        public Task<string> CreateContainerAsync(
            SandboxConfig config,
            SandboxEgressLease egress,
            CancellationToken token)
        {
            CreateContainerCalls.Add(config.Image);
            EgressCreateLeases.Add(egress);
            CreateCalled.Increment();
            if (EgressCreateFailure is { } failure)
                return Task.FromException<string>(failure);
            return EgressCreateResult?.Task.WaitAsync(token) ?? Task.FromResult(ContainerId);
        }

        public Task AttachEgressAsync(
            string exactContainerId,
            SandboxEgressLease egress,
            CancellationToken token) =>
            throw new NotSupportedException();

        public Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command, SandboxLimits limits, CancellationToken token)
        {
            ExecuteCalls.Add((exactContainerId, command));
            ExecuteLimits.Add(limits);
            Executed.Increment();
            OnExecute?.Invoke(token);
            if (ExecuteTcs is { } tcs && !ExecuteTcsConsumed)
            {
                ExecuteTcsConsumed = true;
                return tcs.Task;
            }
            if (ExecuteWaitsForCancellation)
                return Task.Run(async () =>
                {
                    await Task.Delay(Timeout.Infinite, token);
                    return new ExecResult(0, "", "", false);
                }, token);
            return Task.FromResult(NextExecResult ?? new ExecResult(0, "", "", false));
        }

        public Task KillAsync(string exactContainerId, CancellationToken token)
        {
            KillCalls.Add(exactContainerId);
            Killed.Increment();
            if (KillThrows)
                throw new IOException("private expiry failure");
            OnKill?.Invoke();
            return KillTcs?.Task ?? Task.CompletedTask;
        }

        public Task DestroyAsync(string exactContainerId, CancellationToken token)
        {
            DestroyCalls.Add(exactContainerId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuthLease : ISandboxAuthorizationLease
    {
        private readonly List<string> releaseOrder;
        public FakeAuthLease(List<string> releaseOrder) => this.releaseOrder = releaseOrder;
        public bool Disposed { get; private set; }
        public int DisposeCalls { get; private set; }
        public int FailuresRemaining { get; set; }
        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            if (FailuresRemaining-- > 0)
                throw new IOException("private auth failure");
            if (Disposed)
                return ValueTask.CompletedTask;
            Disposed = true;
            releaseOrder.Add("auth");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeAuthorizer : ISandboxAuthorizer
    {
        private readonly List<string> releaseOrder;
        private readonly FakeClock clock;
        public FakeAuthorizer(List<string> releaseOrder, FakeClock clock)
        {
            this.releaseOrder = releaseOrder;
            this.clock = clock;
        }
        public bool Refuse { get; set; }
        public bool ReturnNull { get; set; }
        public TimeSpan Delay { get; set; } = TimeSpan.Zero;
        public Func<SandboxOperation, Task>? BeforeGrant { get; set; }
        public List<SandboxOperation> Operations { get; } = [];
        public List<FakeAuthLease> Leases { get; } = [];
        public async Task<ISandboxAuthorizationLease?> AuthorizeAsync(SandboxOperation operation, SandboxConfig config, Guid id, ImmutableArray<string> argv, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Operations.Add(operation);
            if (BeforeGrant is not null)
                await BeforeGrant(operation);
            if (Delay > TimeSpan.Zero)
                clock.Advance(Delay);
            if (Refuse)
                throw new SandboxConsentRequiredException("Refused");
            if (ReturnNull)
                return null;
            var lease = new FakeAuthLease(releaseOrder);
            Leases.Add(lease);
            return lease;
        }
    }

    private sealed class FakeNetworkLease : ISandboxNetworkEnforcementLease
    {
        private readonly List<string> releaseOrder;
        public FakeNetworkLease(List<string> releaseOrder) => this.releaseOrder = releaseOrder;
        public bool Disposed { get; private set; }
        public int DisposeCalls { get; private set; }
        public int FailuresRemaining { get; set; }
        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            if (FailuresRemaining-- > 0)
                throw new IOException("private network failure");
            if (Disposed)
                return ValueTask.CompletedTask;
            Disposed = true;
            releaseOrder.Add("network");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class BlockingNetworkLease : ISandboxNetworkEnforcementLease
    {
        private int disposeCalls;
        public int DisposeCalls => Volatile.Read(ref disposeCalls);
        public TaskCompletionSource DisposeStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowDispose { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref disposeCalls);
            DisposeStarted.TrySetResult();
            await AllowDispose.Task.ConfigureAwait(false);
        }
    }

    private sealed class FakeNetworkEnforcer : ISandboxNetworkEnforcer
    {
        private readonly List<string> releaseOrder;
        public FakeNetworkEnforcer(List<string> releaseOrder) => this.releaseOrder = releaseOrder;
        public bool Refuse { get; set; }
        public bool ReturnNull { get; set; }
        public bool Incapable { get; set; }
        public bool CanEnforce(NetworkPolicy policy) => !Incapable;
        public Func<Task>? BeforeEnforce { get; set; }
        public List<NetworkPolicy> Policies { get; } = [];
        public List<FakeNetworkLease> Leases { get; } = [];
        public SandboxEgressLease? EgressLease { get; set; }
        public async Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Policies.Add(policy);
            if (BeforeEnforce is not null)
                await BeforeEnforce();
            if (Refuse)
                throw new SandboxCapabilityUnavailableException("Refused");
            if (ReturnNull)
                return null;
            if (EgressLease is not null)
                return EgressLease;
            var lease = new FakeNetworkLease(releaseOrder);
            Leases.Add(lease);
            return lease;
        }
    }

    private static SandboxEgressLease NewEgressLease() =>
        new(Config().NetworkPolicy, new EgressServices(
            new FailingResolver(),
            new FailingConnector(),
            new FailingLocalAddresses(),
            TimeProvider.System));

    private static object NewSandboxResources(ISandboxNetworkEnforcementLease lease)
    {
        var resourcesType = typeof(WslcSandboxManager).GetNestedType(
            "SandboxResources", BindingFlags.NonPublic)!;
        var resources = Activator.CreateInstance(
            resourcesType, nonPublic: true)!;
        resourcesType.GetProperty(
            "Network", BindingFlags.Instance | BindingFlags.Public)!.SetValue(
            resources, lease);
        return resources;
    }

    private static Task ReleaseNetworkAsync(object resources) =>
        (Task)resources.GetType().GetMethod(
            "ReleaseNetworkAsync", BindingFlags.Instance | BindingFlags.Public)!
            .Invoke(resources, null)!;

    private static void InvokeMethod(object target, string method, params object[] arguments) =>
        target.GetType().GetMethod(
            method,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(target, arguments);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private sealed class FailingResolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class FailingConnector : IEgressConnector
    {
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class FailingLocalAddresses : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() =>
            throw new NotSupportedException();
    }

    private sealed class FakeTokenMeter : ISandboxTokenMeter
    {
        public long? Usage { get; set; }
        public Func<Task>? BeforeMeasure { get; set; }
        public List<Guid> Measured { get; } = [];
        public async Task<long?> MeasureAsync(Guid id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Measured.Add(id);
            if (BeforeMeasure is not null)
                await BeforeMeasure();
            return Usage;
        }
    }

    private sealed class FakeReclaimer : ISandboxReclaimer
    {
        public ReclamationOutcome Outcome { get; set; } = new(false, null, ReclamationOutcome.CapabilityUnavailable);
        public List<Guid> Reclaimed { get; } = [];
        public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Reclaimed.Add(id);
            return Task.FromResult(Outcome);
        }

    }

    private sealed class FakeFailureReporter : ISandboxFailureReporter
    {
        public List<(SandboxFailureOperation Operation, int ErrorCode)> Events { get; } = [];
        public CallSignal Reported { get; } = new();
        public Action? OnReport { get; set; }
        public void Report(SandboxFailureOperation operation, int errorCode)
        {
            Events.Add((operation, errorCode));
            Reported.Increment();
            OnReport?.Invoke();
        }
    }
}
