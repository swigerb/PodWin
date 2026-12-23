using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;
using static PodWin.App.NativeSmokeRuntime;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeOwnedSessionTests
{
    [Fact]
    public void NativeSmokeTerminationTimeoutMatchesTheCoreDefault()
    {
        Assert.Equal(
            OwnedSessionService.DefaultTerminationConfirmationTimeout,
            NativeSmokeRuntime.OwnedSessionTerminationConfirmationTimeout);
    }

    private static readonly RuntimeSession owned = new(70, "PodWin");

    [Fact]
    public async Task ConsentedJourneyCreatesChecksAndStopsOnlyTheSyntheticSession()
    {
        var (fake, service, flow) = Compose(OwnedSessionArgument);
        var confirmations = new List<SessionLaunchConfirmation>();
        Task<bool> Accept(SessionLaunchConfirmation confirmation, CancellationToken _)
        {
            confirmations.Add(confirmation);
            return Task.FromResult(true);
        }

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await flow.CreateAsync(OwnedRequest, Accept, default));
        Assert.Equal(owned, flow.Target);
        Assert.Equal(SessionState.Unknown, flow.State);
        const string created = "info,storage:create,owner:create,owner:start,info,storage:ready:70";
        Assert.Equal(created, fake.Trace);

        Assert.Equal(SessionLaunchFlowState.Running, await flow.ObserveAsync(Accept, default));
        Assert.Equal(SessionState.Running, flow.State);
        const string running = created + ",info,owned:containers,owned:images,info";
        Assert.Equal(running, fake.Trace);
        Assert.Equal(0, fake.InventoryReads);

        Assert.Equal(SessionLaunchFlowState.Stopped, await flow.TerminateAsync(Accept, default));
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Equal(running + ",owner:terminate", fake.Trace);
        Assert.Equal(new[] { new RuntimeSession(69, "UI smoke") }, await SessionsAsync(fake));
        Assert.Equal(
            new (SessionLaunchAction, SessionCreationRequest?, RuntimeSession?)[]
            {
                (SessionLaunchAction.Create, OwnedRequest, null), (SessionLaunchAction.Observe, null, owned),
                (SessionLaunchAction.Terminate, null, owned)
            },
            confirmations.Select(c => (c.Action, c.Request, c.Target)));

        await service.DisposeAsync();
        Assert.EndsWith(",owner:terminate,info,owner:release,storage:release", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LateTerminationWaitsForTheBackgroundEventAndCheckStateNeedsNoDispatch()
    {
        var lateTerminationGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new NativeSmokeRuntime(
            ownedScenario: NativeSmokeOwnedScenario.LateTermination,
            lateTerminationDelayOverride: TimeSpan.FromMilliseconds(500),
            lateTerminationGateOverride: lateTerminationGate);
        await using var service = new OwnedSessionService(fake, fake, new WslcClient(fake))
        {
            TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(20)
        };
        var previousSynchronizationContext = SynchronizationContext.Current;
        var dispatchContext = new ImmediateSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(dispatchContext);
        var flow = new SessionLaunchFlowViewModel(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
            LocalizationTests.English, PodWinChannelCapabilities.Direct);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await flow.CreateAsync(OwnedRequest, Answer(true), default));
        Assert.Equal(SessionLaunchFlowState.Running, await flow.ObserveAsync(Answer(true), default));
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        flow.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(flow.FlowState) &&
                flow.FlowState == SessionLaunchFlowState.Stopped)
                stopped.TrySetResult();
        };

        try
        {
            Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, await flow.TerminateAsync(Answer(true), default));
            Assert.Equal(SessionState.Unknown, flow.State);
            Assert.Equal(LocalizationTests.English.GetString("SessionLaunchOutcomeUnknown"), flow.StatusText);
            Assert.NotNull(flow.RecoveryText);
            var trace = fake.Trace;
            var dispatchesBeforeLateEvent = dispatchContext.PostCount;

            lateTerminationGate.TrySetResult();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(dispatchesBeforeLateEvent + 1, dispatchContext.PostCount);
            Assert.Equal(SessionState.Stopped, flow.State);
            Assert.Equal(LocalizationTests.English.GetString("OwnedSessionStateStopped"), flow.StatusText);
            Assert.Null(flow.RecoveryText);
            Assert.Equal(trace, fake.Trace);

            Assert.Equal(SessionLaunchFlowState.Stopped, await flow.ObserveAsync(Answer(true), default));
            Assert.Equal(trace, fake.Trace);
            Assert.Equal(0, fake.InventoryReads);
        }
        finally
        {
            lateTerminationGate.TrySetResult();
            SynchronizationContext.SetSynchronizationContext(previousSynchronizationContext);
        }
    }

    private sealed class ImmediateSynchronizationContext : SynchronizationContext
    {
        private int postCount;
        public int PostCount => Volatile.Read(ref postCount);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref postCount);
            d(state);
        }
    }

    [Fact]
    public async Task DeclinedOrCanceledActionsDispatchNothing()
    {
        var (fake, _, flow) = Compose(OwnedSessionArgument);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await flow.CreateAsync(OwnedRequest, Answer(false), default));
        Assert.Null(flow.Target);
        Assert.Equal("", fake.Trace);

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await flow.CreateAsync(OwnedRequest, Answer(true), default));
        var created = fake.Trace;
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await flow.TerminateAsync(Answer(false), default));
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await flow.ObserveAsync(Answer(false), default));
        Assert.Equal(SessionLaunchFlowState.Canceled, await flow.ObserveAsync(Answer(true), new(true)));
        Assert.Equal(created, fake.Trace);
        Assert.Equal(owned, flow.Target);
        Assert.Contains(owned, await SessionsAsync(fake));
    }

    [Fact]
    public async Task CreateAwaitingConsentUsesHonestStatusBeforeDispatch()
    {
        var (fake, service, flow) = Compose(OwnedSessionArgument);
        await using var disposable = service;
        var consent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = flow.CreateAsync(OwnedRequest, (_, _) => consent.Task, default);

        Assert.True(flow.IsAwaitingConsent);
        Assert.Equal(SessionLaunchFlowState.AwaitingConsent, flow.FlowState);
        Assert.Equal(
            "Waiting for your confirmation. Nothing has started.",
            flow.StatusText);
        Assert.Empty(fake.Trace);

        consent.SetResult(false);
        Assert.Equal(SessionLaunchFlowState.ConsentDeclined, await pending);
        Assert.False(flow.IsAwaitingConsent);
        Assert.Empty(fake.Trace);
    }

    [Fact]
    public async Task StartFailureIsReportedAsUnknownWithoutAHeldTarget()
    {
        var (fake, service, flow) = Compose(OwnedStartFailureArgument);
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, await flow.CreateAsync(OwnedRequest, Answer(true), default));
        // The start failed after PodWin took its storage, so PodWin holds the attempt until it closes, and the text
        // says what to do.
        Assert.Equal(
            "PodWin could not confirm the outcome. The session state is unknown. " +
            "PodWin still holds this attempt. Close PodWin, then open it again.", flow.StatusText);
        Assert.StartsWith("PodWin does not assume the session is running or stopped.", flow.RecoveryText);
        Assert.True(service.HoldsUnfinishedAttempt);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Null(flow.Target);
        Assert.Equal("info,storage:create,owner:create,owner:start-fail", fake.Trace);

        var asked = false;
        Assert.Equal(SessionLaunchFlowState.Failed, await flow.ObserveAsync((_, _) => Task.FromResult(asked = true), default));
        Assert.False(asked);
        Assert.DoesNotContain(await SessionsAsync(fake), session => session.Name == "PodWin");
    }

    [Fact]
    public async Task TheFakeStorageKeepsTheFolderLockedWhileAnAttemptIsHeldAndUnusableAfterItIsReleased()
    {
        var (fake, service, flow) = Compose(OwnedStartFailureArgument);
        Assert.Equal(RetainedSessionProbeResult.None, fake.ProbeRetainedSession(OwnedRequest));
        Assert.Null(fake.ReadRetainedSessionRequest());

        await flow.CreateAsync(OwnedRequest, Answer(true), default);

        // Real storage can't open its record while PodWin holds the lease. A fake that answered None here let the
        // check lift the hold, and a second Create then failed with "Session unavailable".
        Assert.Equal(RetainedSessionProbeResult.Unknown, fake.ProbeRetainedSession(OwnedRequest));
        Assert.Throws<IOException>(() => fake.ReadRetainedSessionRequest());

        await service.DisposeAsync();

        // The attempt never became ready, so what it left can't be reused.
        Assert.Equal(RetainedSessionProbeResult.Unusable, fake.ProbeRetainedSession(OwnedRequest));
        Assert.Equal(OwnedRequest, fake.ReadRetainedSessionRequest());
    }

    [Fact]
    public async Task OwnedNetworkReadNeedsAConfirmedRunningOwnerAndItsOwnConsent()
    {
        var (fake, service, flow) = Compose(OwnedSessionArgument);
        var networks = new NetworksViewModel(LocalizationTests.English, new OwnedNetworkReader(service));
        var context = new RuntimeCapabilityContext("3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var asked = new List<RuntimeSession>();
        string[] ownedNetworks = ["--session", "PodWin", "network", "list", "--no-trunc", "--format", "json"];

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await flow.CreateAsync(OwnedRequest, Answer(true), default));
        networks.UpdateAvailability();
        Assert.False(networks.CanRead);
        Assert.Equal(SessionLaunchFlowState.Running, await flow.ObserveAsync(Answer(true), default));
        networks.UpdateAvailability();
        Assert.True(networks.CanRead);
        var running = fake.Trace;

        await networks.RefreshAsync(context, new NetworkConsent(asked, false), default);
        Assert.Equal(running, fake.Trace);
        Assert.Empty(networks.Items);
        Assert.Equal("Network read canceled. No current network inventory is available.", networks.Status);

        await networks.RefreshAsync(context, new NetworkConsent(asked, true), default);
        Assert.Equal(running + ",owned:networks,owned:network-inspect", fake.Trace);
        Assert.Equal(new[] { owned, owned }, asked);
        var row = Assert.Single(networks.Items, item => item.Id == OwnedNetworkId);
        Assert.Equal(("podwin-smoke", OwnedNetworkId, "bridge / local"), (row.Name, row.Id, row.Kind));
        var deletable = Assert.Single(networks.Items, item => item.Id == OwnedDeletableNetworkId);
        Assert.Equal(("podwin-empty", OwnedDeletableNetworkId, "bridge / local"),
            (deletable.Name, deletable.Id, deletable.Kind));
        Assert.Empty(deletable.Endpoints);
        Assert.Collection(row.Endpoints,
            endpoint => Assert.Equal(("smoke-endpoint", OwnedNetworkEndpointContainerId),
                (endpoint.Name, endpoint.Id)),
            endpoint => Assert.Equal(("missing-endpoint", OwnedNetworkMissingContainerId),
                (endpoint.Name, endpoint.Id)));
        Assert.All(row.Endpoints, endpoint => Assert.False(endpoint.CanViewContainer));
        Assert.Equal(OwnedNetworkId[..12], row.ShortId);
        Assert.StartsWith("Snapshot · 2 of 2 networks · ", networks.Status, StringComparison.Ordinal);
        Assert.Equal(0, fake.InventoryReads);
        Assert.Equal(0, fake.NetworkMutations);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
            ["--session", "PodWin", "network", "inspect", "--format", "json", "podwin-smoke"], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
            ["--session", "UI smoke", .. ownedNetworks[2..]], default));

        Assert.Equal(SessionLaunchFlowState.Stopped, await flow.TerminateAsync(Answer(true), default));
        networks.UpdateAvailability();
        Assert.False(networks.CanRead);
        Assert.Empty(networks.Items);
        var stopped = fake.Trace;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(ownedNetworks, default));
        Assert.Equal(stopped, fake.Trace);
        Assert.Equal(0, fake.NetworkMutations);
    }

    [Fact]
    public async Task SyntheticOwnedNetworkRemovalIsRecordedOnlyWhenDispatched()
    {
        var (fake, service, flow) = Compose(OwnedSessionArgument);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation,
            await flow.CreateAsync(OwnedRequest, Answer(true), default));
        Assert.Equal(SessionLaunchFlowState.Running,
            await flow.ObserveAsync(Answer(true), default));
        var before = fake.Trace;

        var capabilities = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        string[] removeArguments =
            ["--session", "PodWin", "network", "remove", OwnedDeletableNetworkId];
        Assert.Equal(removeArguments,
            NetworkMutationCommandBuilder.BuildRemove(owned, OwnedDeletableNetworkId, capabilities));
        Assert.Equal(0, fake.NetworkMutations);

        var unregistered = new NativeSmokeRuntime(ownedScenario: NativeSmokeOwnedScenario.Succeed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unregistered.RunAsync(removeArguments, default));
        Assert.Equal(0, unregistered.NetworkMutations);

        await fake.RunAsync(removeArguments, default);

        Assert.Equal(1, fake.NetworkMutations);
        Assert.Equal(before + ",owned:network-remove", fake.Trace);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task ConnectedOwnedNetworkRefreshUsesMutationInventoryAndDisablesDeleteForEndpoints()
    {
        var (fake, service, flow) = Compose(OwnedSessionArgument);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation,
            await flow.CreateAsync(OwnedRequest, Answer(true), default));
        Assert.Equal(SessionLaunchFlowState.Running,
            await flow.ObserveAsync(Answer(true), default));
        var connection = new ConnectionService(
            new WslcClient(fake), new ConnectionConsent(), fake);
        await connection.ConnectAsync(owned, default);
        var networks = new NetworksViewModel(
            LocalizationTests.English, new OwnedNetworkReader(service), () => true);
        networks.SetSessionConnected(owned);
        networks.UpdateAvailability();
        var context = new RuntimeCapabilityContext(
            "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

        await networks.RefreshAsync(
            context, new NetworkConsent([], true), connection.ReadNetworkInventoryAsync, default);

        var row = Assert.Single(networks.Items, item => item.Id == OwnedNetworkId);
        Assert.False(row.CanDelete);
        Assert.NotEmpty(row.DeleteUnavailableReason);
        var deletable = Assert.Single(networks.Items, item => item.Id == OwnedDeletableNetworkId);
        Assert.True(deletable.CanDelete, deletable.DeleteUnavailableReason + "; " + fake.Trace);
        Assert.Empty(deletable.DeleteUnavailableReason);
        Assert.Equal(0, fake.NetworkMutations);
        Assert.EndsWith(
            ",gate:Inventory,info,owned:containers,owned:images" +
            ",gate:NetworkInspect,info,owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect",
            fake.Trace, StringComparison.Ordinal);
        await service.DisposeAsync();
    }

    [Fact]
    public async Task ScenariosAreOptInExclusiveAndAcceptOnlyTheShippedRequestAndLease()
    {
        Assert.Equal(new SessionCreationRequest("PodWin", 2, 2048), OwnedRequest);
        var composition = SourceTree.Read(@"src\PodWin.App\AppServices.Sessions.cs");
        Assert.Contains(
            "provider.GetRequiredService<PodWinChannelCapabilities>().LegacyOwnedSessionRequest",
            composition,
            StringComparison.Ordinal);
        string[] ownedArguments = [OwnedSessionArgument, OwnedStartFailureArgument, LateTerminationArgument];
        for (var first = 0; first < ownedArguments.Length; first++)
            for (var second = first + 1; second < ownedArguments.Length; second++)
                Assert.Throws<ArgumentException>(() =>
                    FromArguments([ownedArguments[first], ownedArguments[second]]));

        var retry = FromArguments([PrerequisiteRetryArgument]);
        Assert.Throws<NotSupportedException>(() => retry.CreateNew(OwnedRequest));
        Assert.Throws<NotSupportedException>(() => retry.Create(OwnedRequest, OwnedStoragePath));
        Assert.True((await retry.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
        Assert.False((await retry.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
        Assert.True((await FromArguments([]).CheckAsync(RuntimeOperation.Discover, default)).IsReady);

        foreach (var argument in ownedArguments)
        {
            var fake = FromArguments([argument]);
            Assert.Throws<InvalidOperationException>(() => fake.CreateNew(OwnedRequest with { MemorySizeInMB = 4096 }));
            Assert.Throws<InvalidOperationException>(() => fake.Create(OwnedRequest, OwnedStoragePath));
            using var lease = fake.CreateNew(OwnedRequest);
            Assert.Equal(OwnedStoragePath, lease.StoragePath);
            Assert.Throws<InvalidOperationException>(() => fake.CreateNew(OwnedRequest));
            Assert.Throws<InvalidOperationException>(() => fake.Create(OwnedRequest, @"C:\PodWin\Sessions\PodWin"));
            Assert.Throws<InvalidOperationException>(() => fake.Create(OwnedRequest with { CpuCount = 4 }, OwnedStoragePath));
            Assert.Throws<NotSupportedException>(() => fake.OpenExisting(OwnedRequest));
            await Assert.ThrowsAsync<InvalidOperationException>(() => fake.RunAsync(
                ["--session", "PodWin", "image", "list", "--all", "--no-trunc", "--format", "json"], default));
            Assert.Equal("storage:create", fake.Trace);
        }
    }

    [Theory]
    [InlineData(SessionSwitchArgument)]
    [InlineData(SessionSwitchConnectFailureArgument)]
    public void SessionSwitchFixturesAcceptTheOwnedRequestAndRunAlone(string argument)
    {
        var fake = FromArguments([argument]);
        using var lease = fake.CreateNew(OwnedRequest);
        Assert.Equal(OwnedStoragePath, lease.StoragePath);
        Assert.Equal("storage:create", fake.Trace);

        foreach (var other in new[] { OwnedSessionArgument, EmptyPickerArgument, RetainedReusableArgument })
        {
            Assert.Throws<ArgumentException>(() => FromArguments([argument, other]));
            Assert.Throws<ArgumentException>(() => FromArguments([other, argument]));
        }
        Assert.Throws<ArgumentException>(() =>
            FromArguments([SessionSwitchArgument, SessionSwitchConnectFailureArgument]));
    }

    [Fact]
    public async Task TheSwitchJourneyLeavesTheTraceTheHarnessExpectsAndStopsNothing()
    {
        var (fake, service, flow) = Compose(SessionSwitchArgument);
        await using var disposable = service;
        var connection = new ConnectionService(new WslcClient(fake), new ConnectionConsent(), fake);

        // The person is connected to the external session first.
        await connection.ConnectAsync(new RuntimeSession(69, "UI smoke"), default);
        const string connected = "gate:Inventory,info,containers,images";
        Assert.Equal(connected, fake.Trace);

        // Create the PodWin session and check that it runs, while that connection is still open.
        flow.AuthorizeConsolidatedConnect();
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await flow.CreateAsync(OwnedRequest, Answer(true), default));
        Assert.Equal(SessionState.Running, flow.State);
        const string checkedSession = connected +
            ",info,storage:create,owner:create,owner:start,info,storage:ready:70" +
            ",info,owned:containers,owned:images,info";
        Assert.Equal(checkedSession, fake.Trace);

        // Only then does PodWin close its own connection and connect to the PodWin session.
        connection.Disconnect();
        Assert.Equal(checkedSession, fake.Trace);
        await connection.ConnectAsync(owned, default);
        const string switched = checkedSession + ",gate:Inventory,info,owned:containers,owned:images";
        Assert.Equal(switched, fake.Trace);
        Assert.Equal(2, fake.InventoryReads);
        Assert.DoesNotContain("terminate", fake.Trace, StringComparison.Ordinal);

        // The journey then goes back to the external session and switches to the PodWin session that already runs.
        // The external reads never start failing, and the switch to a running session adds only its own connection.
        connection.Disconnect();
        await connection.ConnectAsync(new RuntimeSession(69, "UI smoke"), default);
        const string connectedAgain = switched + ",gate:Inventory,info,containers,images";
        Assert.Equal(connectedAgain, fake.Trace);
        connection.Disconnect();
        await connection.ConnectAsync(owned, default);
        Assert.Equal(connectedAgain + ",gate:Inventory,info,owned:containers,owned:images", fake.Trace);
        Assert.Equal(4, fake.InventoryReads);
        Assert.DoesNotContain("terminate", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheConnectFailureFixtureFailsOnlyTheSecondReadOfTheContainersOnce()
    {
        var (fake, service, flow) = Compose(SessionSwitchConnectFailureArgument);
        await using var disposable = service;
        var connection = new ConnectionService(new WslcClient(fake), new ConnectionConsent(), fake);

        // The check is the first read, so creating and checking the session succeed.
        flow.AuthorizeConsolidatedConnect();
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, await flow.CreateAsync(OwnedRequest, Answer(true), default));
        Assert.Equal(SessionState.Running, flow.State);
        Assert.DoesNotContain("-fail", fake.Trace, StringComparison.Ordinal);
        var checkedSession = fake.Trace;

        // The connection is the second read. It fails before the images are read.
        await Assert.ThrowsAsync<WslcCommandException>(() => connection.ConnectAsync(owned, default));
        Assert.Equal(checkedSession + ",gate:Inventory,info,owned:containers-fail", fake.Trace);

        // Asking again works, so the person can recover with the one action that connects again.
        Assert.NotNull(await connection.ConnectAsync(owned, default));
        Assert.Equal(
            checkedSession + ",gate:Inventory,info,owned:containers-fail" +
            ",gate:Inventory,info,owned:containers,owned:images",
            fake.Trace);
    }

    [Fact]
    public async Task NewerWslcSmokeArgumentUsesTheNewerClientVersion()
    {
        var fake = FromArguments([NewerWslcArgument]);

        var result = await fake.RunAsync(["info", "--format", "json"], default);
        var environment = WslcJson.ParseEnvironment(result.StandardOutput);

        Assert.Equal("3.1.1", environment.ClientVersion);
        Assert.True(RuntimeCapabilities.IsNewerThanTested(environment.ClientVersion));
        Assert.True(environment.MeetsBaseline);
        Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
        Assert.Throws<ArgumentException>(() =>
            FromArguments([NewerWslcArgument, PrerequisiteRetryArgument]));
    }

    private static (NativeSmokeRuntime Fake, OwnedSessionService Service, SessionLaunchFlowViewModel Flow) Compose(
        string argument)
    {
        var fake = FromArguments([argument]);
        var service = new OwnedSessionService(fake, fake, new WslcClient(fake));
        return (fake, service, new SessionLaunchFlowViewModel(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
            LocalizationTests.English, PodWinChannelCapabilities.Direct));
    }

    private static Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> Answer(bool accept) =>
        (_, _) => Task.FromResult(accept);

    private static async Task<IReadOnlyList<RuntimeSession>> SessionsAsync(NativeSmokeRuntime fake) =>
        (await new WslcClient(fake).DiscoverAsync(default)).Sessions;

    private sealed class NetworkConsent(List<RuntimeSession> asked, bool accept) : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken)
        {
            asked.Add(target);
            return Task.FromResult(accept);
        }
    }

    private sealed class ConnectionConsent : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(
            RuntimeSession session, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
