using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class OwnedSessionTests
{
    private static SessionCreationRequest Request => new("PodWin Direct & exact", 1, 1024);

    public static TheoryData<bool, string, SessionLaunchFailureKind, string> LaunchFailures
    {
        get
        {
            var data = new TheoryData<bool, string, SessionLaunchFailureKind, string>();
            foreach (var reconnect in new[] { false, true })
            {
                data.Add(reconnect, "consent", SessionLaunchFailureKind.ConsentRequired,
                    "Confirm these exact session settings before creating or reconnecting.");
                data.Add(reconnect, "busy", SessionLaunchFailureKind.Busy,
                    "Another session operation is in progress.");
                data.Add(reconnect, "invalid", SessionLaunchFailureKind.InvalidRequest,
                    "The session settings are invalid.");
                data.Add(reconnect, "storage", SessionLaunchFailureKind.StorageUnavailable,
                    string.Empty);
                data.Add(reconnect, "owner", SessionLaunchFailureKind.OutcomeUnknown,
                    "The session operation outcome is unknown. Check the session before retrying.");
                data.Add(reconnect, "cancel-after-start", SessionLaunchFailureKind.OutcomeUnknown,
                    "The session operation outcome is unknown. Check the session before retrying.");
                data.Add(reconnect, "canceled", SessionLaunchFailureKind.Canceled,
                    "The operation was canceled before it started.");
                data.Add(reconnect, "collision", SessionLaunchFailureKind.Failed,
                    "The session could not be created or reconnected.");
                data.Add(reconnect, "generic", SessionLaunchFailureKind.Failed,
                    "The session could not be created or reconnected.");
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(LaunchFailures))]
    public async Task LaunchCoordinatorFailureContract(
        bool reconnect, string failure, SessionLaunchFailureKind kind, string message)
    {
        if (failure == "busy")
        {
            await AssertLaunchBusyAsync(reconnect, kind, message);
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var storage = new Storage();
        if (reconnect && failure is "owner" or "cancel-after-start" or "collision")
            await PrepareRetainedStorageAsync(storage);
        var factory = new Factory
        {
            Error = failure == "owner" ? new IOException(@"SDK failed at C:\secret\owner") : null
        };
        factory.Owner.Registered = reconnect && storage.ExpectedSession is not null;
        factory.Discovery.OnRun = _ => failure switch
        {
            "invalid" => throw new ArgumentException(@"Invalid settings at C:\secret\settings"),
            "generic" => throw new InvalidOperationException(@"Discovery failed at C:\secret\name"),
            _ => null
        };
        factory.Discovery.Collision = failure == "collision";
        if (reconnect && failure == "collision")
            factory.Discovery.SessionId++;
        if (failure == "storage")
        {
            storage.CreateError = new Win32Exception(5, @"Storage failed at C:\secret\storage");
            storage.OpenError = storage.CreateError;
        }
        if (failure == "cancel-after-start")
            factory.Owner.OnStart = cancellation.Cancel;
        if (failure == "canceled")
            cancellation.Cancel();
        var creates = storage.Calls;
        var opens = storage.OpenCalls;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var launch = new SessionLaunchCoordinator(service);
        var confirmation = failure == "consent" ? Request with { CpuCount = 2 } : Request;

        var outcome = reconnect
            ? await launch.ReconnectAsync(Request, confirmation, cancellation.Token)
            : await launch.CreateAsync(Request, confirmation, cancellation.Token);

        Assert.Equal(kind, outcome.FailureKind);
        Assert.Equal(message, outcome.Message);
        Assert.Null(outcome.Target);
        // A name that another program's session holds is a known cause, so the card can say it and offer Check again.
        if (failure == "collision")
            Assert.Equal(WslcSdkFailure.SessionNameInUse, outcome.SdkFailure);
        var dispatches = failure is not ("consent" or "canceled");
        var ownerCalls = failure is "owner" or "cancel-after-start";
        var storageCalls = failure == "storage" || ownerCalls || (reconnect && failure == "collision");
        Assert.Equal(dispatches ? 1 : 0, factory.Discovery.Calls);
        Assert.Equal(creates + (storageCalls && !reconnect ? 1 : 0), storage.Calls);
        Assert.Equal(opens + (storageCalls && reconnect ? 1 : 0), storage.OpenCalls);
        Assert.Equal(ownerCalls, factory.Settings is not null);
        if (failure == "cancel-after-start")
            Assert.Equal(["start"], factory.Owner.Calls);
        else
            Assert.Empty(factory.Owner.Calls);
    }

    [Theory]
    [InlineData(false, "missing")]
    [InlineData(false, "ready")]
    [InlineData(false, "cli")]
    [InlineData(true, "identity")]
    [InlineData(true, "cli")]
    public async Task LaunchCoordinatorPostStartFailuresRetainOwnerAndRefuseRetry(bool reconnect, string failure)
    {
        var storage = new Storage();
        if (reconnect)
            await PrepareRetainedStorageAsync(storage);
        var factory = new Factory();
        factory.Owner.Registered = reconnect;
        factory.Discovery.Missing = failure == "missing";
        storage.OnReady = failure == "ready"
            ? () => throw new IOException(@"MarkReady failed at C:\secret\storage") : null;
        factory.Owner.OnStart = () =>
        {
            if (failure == "identity")
                factory.Discovery.SessionId++;
        };
        factory.Discovery.OnRun = _ => factory.Discovery.Calls == 2 && failure == "cli"
            ? new CommandResult(7, "", @"Post-start info failed at C:\secret\runtime") : null;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var launch = new SessionLaunchCoordinator(service);
        var outcome = reconnect
            ? await launch.ReconnectAsync(Request, Request, default)
            : await launch.CreateAsync(Request, Request, default);

        Assert.Equal(SessionLaunchFailureKind.OutcomeUnknown, outcome.FailureKind);
        Assert.Equal("The session operation outcome is unknown. Check the session before retrying.", outcome.Message);
        Assert.Null(outcome.Target);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
        Assert.NotEqual(SessionState.Running, service.Lifecycle?.State);
        var calls = factory.Discovery.Calls;
        var retry = reconnect
            ? await launch.ReconnectAsync(Request, Request, default)
            : await launch.CreateAsync(Request, Request, default);
        Assert.Equal(SessionLaunchFailureKind.Failed, retry.FailureKind);
        Assert.Equal("The session could not be created or reconnected.", retry.Message);
        Assert.Null(retry.Target);
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaunchCoordinatorNeverObservesRunningOwnerAfterLaunch(bool reconnect)
    {
        var storage = new Storage();
        if (reconnect)
            await PrepareRetainedStorageAsync(storage);
        var factory = new Factory();
        factory.Owner.Registered = reconnect;
        factory.Owner.ObservedState = SessionState.Running;
        var observations = 0;
        factory.Owner.OnObserve = () => observations++;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var launch = new SessionLaunchCoordinator(service);
        var outcome = reconnect
            ? await launch.ReconnectAsync(Request, Request, default)
            : await launch.CreateAsync(Request, Request, default);
        Assert.Equal(SessionLaunchFailureKind.None, outcome.FailureKind);
        Assert.Equal(new RuntimeSession(29, Request.Name), outcome.Target);
        Assert.Equal("Session setup completed. State remains unknown until a consented observation succeeds.", outcome.Message);
        Assert.Equal(SessionState.Unknown, service.Lifecycle?.State);
        Assert.Equal(0, observations);
        Assert.Equal(2, factory.Discovery.Calls);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    private static async Task PrepareRetainedStorageAsync(Storage storage)
    {
        var creator = new Factory();
        await using var original = new OwnedSessionService(storage, creator, new(creator.Discovery));
        await original.CreateAsync(Request, Request, default);
    }

    private static async Task AssertLaunchBusyAsync(bool reconnect, SessionLaunchFailureKind kind, string message)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new Storage();
        var factory = new Factory();
        factory.Discovery.OnRunAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var launch = new SessionLaunchCoordinator(service);
        var first = launch.CreateAsync(Request, Request, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var outcome = reconnect
                ? await launch.ReconnectAsync(Request, Request, default)
                : await launch.CreateAsync(Request, Request, default);
            Assert.Equal(kind, outcome.FailureKind);
            Assert.Equal(message, outcome.Message);
            Assert.Null(outcome.Target);
            Assert.Equal(1, factory.Discovery.Calls);
            Assert.Equal(0, storage.Calls);
            Assert.Equal(0, storage.OpenCalls);
            Assert.Null(factory.Settings);
            Assert.Empty(factory.Owner.Calls);
        }
        finally { release.TrySetResult(); }
        Assert.True((await first).Succeeded);
    }

    [Fact]
    public async Task ObservationFlowNativeSmokeCannotReachARealRead()
    {
        var runtime = PodWin.App.NativeSmokeRuntime.Instance;
        await using var service = new OwnedSessionService(runtime, runtime, new(runtime));
        var flow = new SessionObservationFlow(service, new(service));
        var reads = runtime.InventoryReads;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            flow.ObserveAsync(new(69, "UI smoke"), true, default));
        Assert.Equal(reads, runtime.InventoryReads);
        Assert.Null(flow.Target);
        Assert.Equal(SessionState.Unknown, flow.State);
    }

    [Fact]
    public async Task LaunchCoordinatorConstructionAndConsentRefusalDoNotDispatch()
    {
        var storage = new Storage();
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var launch = new SessionLaunchCoordinator(service);
        var changed = Request with { CpuCount = 2 };

        var create = await launch.CreateAsync(Request, changed, CancellationToken.None);
        var reconnect = await launch.ReconnectAsync(Request, changed, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.ConsentRequired, create.FailureKind);
        Assert.Equal(SessionLaunchFailureKind.ConsentRequired, reconnect.FailureKind);
        Assert.Equal("Confirm these exact session settings before creating or reconnecting.", create.Message);
        Assert.Equal("Confirm these exact session settings before creating or reconnecting.", reconnect.Message);
        Assert.Null(create.Target);
        Assert.Null(reconnect.Target);
        Assert.Equal(0, storage.Calls);
        Assert.Equal(0, storage.OpenCalls);
        Assert.Equal(0, factory.Discovery.Calls);
        Assert.Empty(factory.Owner.Calls);
        Assert.Null(service.Lifecycle);
    }

    [Fact]
    public async Task LaunchCoordinatorCreateSucceedsWithUnknownState()
    {
        var storage = new Storage();
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var outcome = await new SessionLaunchCoordinator(service)
            .CreateAsync(Request, Request, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(SessionLaunchFailureKind.None, outcome.FailureKind);
        Assert.Equal(new RuntimeSession(29, Request.Name), outcome.Target);
        Assert.Equal(SessionState.Unknown, service.Lifecycle?.State);
        Assert.Equal("Session setup completed. State remains unknown until a consented observation succeeds.", outcome.Message);
        Assert.Equal(["start"], factory.Owner.Calls);
        var calls = factory.Discovery.Calls;
        await using (var helper = await service.AcquireHelperLeaseAsync(outcome.Target, CancellationToken.None))
            await Assert.ThrowsAsync<InvalidOperationException>(() => helper.ReadInventoryAsync(CancellationToken.None));
        Assert.Equal(calls, factory.Discovery.Calls);
    }

    [Fact]
    public async Task LaunchCoordinatorReconnectSucceedsWithUnknownState()
    {
        var storage = new Storage();
        var creator = new Factory();
        await using (var original = new OwnedSessionService(storage, creator, new(creator.Discovery)))
            await original.CreateAsync(Request, Request, CancellationToken.None);

        var reconnectFactory = new Factory();
        reconnectFactory.Owner.Registered = true;
        await using var service = new OwnedSessionService(
            storage, reconnectFactory, new(reconnectFactory.Discovery));
        var outcome = await new SessionLaunchCoordinator(service)
            .ReconnectAsync(Request, Request, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(new RuntimeSession(29, Request.Name), outcome.Target);
        Assert.Equal("Session setup completed. State remains unknown until a consented observation succeeds.", outcome.Message);
        Assert.Equal(SessionState.Unknown, service.Lifecycle?.State);
        Assert.Equal(1, storage.OpenCalls);
        Assert.Equal(["start"], reconnectFactory.Owner.Calls);
        var calls = reconnectFactory.Discovery.Calls;
        await using (var helper = await service.AcquireHelperLeaseAsync(outcome.Target, CancellationToken.None))
            await Assert.ThrowsAsync<InvalidOperationException>(() => helper.ReadInventoryAsync(CancellationToken.None));
        Assert.Equal(calls, reconnectFactory.Discovery.Calls);
    }

    [Fact]
    public async Task LaunchCoordinatorMapsFailuresToSanitizedOutcomes()
    {
        var secretPath = @"C:\private\session-record.json";
        var factory = new Factory { Error = new IOException($"owner failed at {secretPath}") };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var outcome = await new SessionLaunchCoordinator(service)
            .CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.OutcomeUnknown, outcome.FailureKind);
        Assert.Null(outcome.Target);
        Assert.DoesNotContain(secretPath, outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("owner failed", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-storage", outcome.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaunchCoordinatorMapsUnusableRetainedStorageForCreateAndReconnect(bool reconnect)
    {
        var error = new IOException(@"Invalid record at C:\private\owner-v2.json");
        var storage = new Storage
        {
            CreateError = error,
            OpenError = error,
            ProbeResult = RetainedSessionProbeResult.Unusable
        };
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var coordinator = new SessionLaunchCoordinator(service);
        var outcome = reconnect
            ? await coordinator.ReconnectAsync(Request, Request, CancellationToken.None)
            : await coordinator.CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.RetainedSessionUnusable, outcome.FailureKind);
        Assert.Empty(outcome.Message);
        Assert.Empty(factory.Owner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryProcessFailureIsNotMappedAsStorageFailure(bool reconnect)
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Discovery.OnRunAsync = _ =>
            throw new Win32Exception(2, @"Process launch failed at C:\private\wslc.exe");
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var coordinator = new SessionLaunchCoordinator(service);

        var outcome = reconnect
            ? await coordinator.ReconnectAsync(Request, Request, CancellationToken.None)
            : await coordinator.CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.Failed, outcome.FailureKind);
        Assert.Equal("The session could not be created or reconnected.", outcome.Message);
        Assert.Equal(0, storage.Calls);
        Assert.Equal(0, storage.OpenCalls);
    }

    [Fact]
    public async Task LaunchCoordinatorReportsAnUnresolvedStorageLocationWithoutStartingRuntime()
    {
        const string message =
            "The Windows user profile path needed for retained Store session storage could not be resolved.";
        var storage = new Storage { CreateError = new SessionStorageUnavailableException(message) };
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var outcome = await new SessionLaunchCoordinator(service)
            .CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.StorageUnavailable, outcome.FailureKind);
        Assert.Equal(message, outcome.Message);
        Assert.Empty(factory.Owner.Calls);
    }

    [Fact]
    public async Task FailedCreateWithEmptyPrivateRootSurfacesSpecificOperationAndSanitizedLaunchOutcome()
    {
        const string message =
            "The empty private session root must be removed before creating a session.";
        var storage = new Storage
        {
            CreateError = new IOException("failed create"),
            ProbeResult = RetainedSessionProbeResult.EmptyPrivateRoot
        };
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var exception = await Assert.ThrowsAsync<SessionStorageOperationException>(
            () => service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.Equal(message, exception.Message);
        Assert.Empty(factory.Owner.Calls);

        var launchStorage = new Storage
        {
            CreateError = new IOException("failed create"),
            ProbeResult = RetainedSessionProbeResult.EmptyPrivateRoot
        };
        var launchFactory = new Factory();
        await using var launchService = new OwnedSessionService(
            launchStorage, launchFactory, new(launchFactory.Discovery));
        var outcome = await new SessionLaunchCoordinator(launchService)
            .CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.StorageUnavailable, outcome.FailureKind);
        Assert.Empty(outcome.Message);
        Assert.DoesNotContain(message, outcome.Message, StringComparison.Ordinal);
        Assert.Empty(launchFactory.Owner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaunchCoordinatorPreservesStorageAccessRepairForCreateAndReconnect(bool reconnect)
    {
        var message = string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(
                "SessionStoragePrivateRootUnavailable")),
            @"%LOCALAPPDATA%\PodWin.Sessions.Direct\owner-v2.json");
        var storage = new Storage
        {
            CreateError = new SessionStorageUnavailableException(message),
            OpenError = new SessionStorageUnavailableException(message)
        };
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var coordinator = new SessionLaunchCoordinator(service);

        var outcome = reconnect
            ? await coordinator.ReconnectAsync(Request, Request, CancellationToken.None)
            : await coordinator.CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.StorageUnavailable, outcome.FailureKind);
        Assert.Equal(message, outcome.Message);
        Assert.Empty(factory.Owner.Calls);
    }

    [Fact]
    public async Task LaunchCoordinatorMapsRetainedCreateCollisionToActionableFailure()
    {
        var message = LocalizationTests.English.GetString("SessionStorageRetainedSessionExists");
        var storage = new Storage
        {
            CreateError = new RetainedSessionStorageExistsException(message)
        };
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var outcome = await new SessionLaunchCoordinator(service)
            .CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(SessionLaunchFailureKind.RetainedSessionExists, outcome.FailureKind);
        Assert.Equal(message, outcome.Message);
        Assert.Equal(1, storage.Calls);
        Assert.Empty(factory.Owner.Calls);
    }

    [Fact]
    public async Task LaunchCoordinatorMapsOverlappingOperationToBusy()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Discovery.OnRunAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var launch = new SessionLaunchCoordinator(service);
        var first = launch.CreateAsync(Request, Request, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var overlapping = await launch.CreateAsync(Request, Request, CancellationToken.None);
            Assert.Equal(SessionLaunchFailureKind.Busy, overlapping.FailureKind);
            Assert.Equal("Another session operation is in progress.", overlapping.Message);
        }
        finally { release.TrySetResult(); }

        Assert.True((await first).Succeeded);
    }

    [Fact]
    public async Task LaunchCoordinatorCancellationAfterStartReportsUnknownOutcome()
    {
        using var cancellation = new CancellationTokenSource();
        var storage = new Storage { OnReady = cancellation.Cancel };
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var outcome = await new SessionLaunchCoordinator(service)
            .CreateAsync(Request, Request, cancellation.Token);

        Assert.Equal(SessionLaunchFailureKind.OutcomeUnknown, outcome.FailureKind);
        Assert.Null(outcome.Target);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.Null(service.Lifecycle);
        Assert.DoesNotContain("private-storage", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObservationFlowConstructionNeverReadsOrStarts()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Null(flow.Target);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(0, factory.Discovery.Calls);
        Assert.Empty(factory.Owner.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            flow.ObserveAsync(new(29, Request.Name), true, default));
        Assert.Equal(0, factory.Discovery.Calls);

        var lifecycle = await service.CreateAsync(Request, Request, default);
        var calls = factory.Discovery.Calls;
        flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(lifecycle.Target, flow.Target);
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData(false, 29, "PodWin Direct & exact")]
    [InlineData(true, 29, null)]
    [InlineData(true, 30, "PodWin Direct & exact")]
    [InlineData(true, 29, "podwin direct & exact")]
    [InlineData(true, 29, "default")]
    public async Task ObservationFlowRefusesMissingOrWrongConsentWithoutRead(bool consent, long id, string? name)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        var calls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            flow.ObserveAsync(name is null ? null : new(id, name), consent, default));
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(["start"], factory.Owner.Calls);

        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        var commands = factory.Discovery.Arguments.Skip(calls).ToArray();
        Assert.Equal(4, commands.Length);
        Assert.Equal(["info", "--format", "json"], commands[0]);
        Assert.Equal(["--session", Request.Name, "container", "list", "--all", "--no-trunc", "--format", "json"], commands[1]);
        Assert.Equal(["--session", Request.Name, "image", "list", "--all", "--no-trunc", "--format", "json"], commands[2]);
        Assert.Equal(["info", "--format", "json"], commands[3]);
        Assert.Equal(SessionState.Running, flow.State);
        calls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() => flow.ObserveAsync(lifecycle.Target, false, default));
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(SessionState.Running, flow.State);
    }

    [Fact]
    public async Task ObservationFlowAdmittedCancellationDoesNotPublishLateSuccess()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] != "--session") return;
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        };
        var pending = flow.ObserveAsync(lifecycle.Target, true, cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SessionState.Unknown, flow.State);
            cancellation.Cancel();
        }
        finally { release.TrySetResult(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("malformed")]
    [InlineData("canceled")]
    [InlineData("replacement")]
    public async Task ObservationFlowPropagatesFailureAndDemotesLiveState(string failure)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        using var cancellation = new CancellationTokenSource();
        factory.Discovery.OnRun = arguments =>
        {
            if (arguments[0] != "--session") return null;
            if (failure == "canceled") cancellation.Cancel();
            if (failure == "replacement") factory.Discovery.SessionId++;
            return failure switch
            {
                "failure" => new CommandResult(7, "", "synthetic read failure"),
                "malformed" => new CommandResult(0, "{invalid", ""),
                _ => null
            };
        };
        var error = await Record.ExceptionAsync(() =>
            flow.ObserveAsync(lifecycle.Target, true, cancellation.Token));
        if (failure == "failure")
            Assert.Equal(7, Assert.IsType<WslcCommandException>(error).ExitCode);
        else if (failure == "malformed")
            Assert.IsAssignableFrom<System.Text.Json.JsonException>(error);
        else if (failure == "canceled")
            Assert.IsAssignableFrom<OperationCanceledException>(error);
        else
            Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
    }

    [Fact]
    public async Task ObservationFlowPreCanceledReadPreservesEvidenceWithoutDispatch()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        var calls = factory.Discovery.Calls;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            flow.ObserveAsync(lifecycle.Target, true, cancellation.Token));
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(SessionState.Running, flow.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObservationFlowTerminationWinsOverSuccessOrFailure(bool failRead)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        factory.Discovery.OnRun = arguments =>
        {
            if (arguments[0] != "--session") return null;
            factory.Owner.SignalTerminated();
            Assert.Equal(SessionState.Stopped, flow.State);
            return failRead ? new CommandResult(7, "", "synthetic read failure") : null;
        };
        if (failRead)
            await Assert.ThrowsAsync<WslcCommandException>(() => flow.ObserveAsync(lifecycle.Target, true, default));
        else
            Assert.Equal(SessionState.Stopped, await flow.ObserveAsync(lifecycle.Target, true, default));
        Assert.Equal(SessionState.Stopped, flow.State);
        var calls = factory.Discovery.Calls;
        Assert.Equal(SessionState.Stopped, await flow.ObserveAsync(lifecycle.Target, true, default));
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(SessionState.Stopped, flow.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NetworkReaderNeverConnectsUnknownOrStoppedOwner(bool stopped)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var reader = new OwnedNetworkReader(service);
        Assert.Null(reader.Target);
        var lifecycle = await service.CreateAsync(Request, Request, default);
        if (stopped)
            factory.Owner.SignalTerminated();
        await lifecycle.ObserveAsync(default);
        Assert.Null(reader.Target);
        var calls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(
            lifecycle.Target, new("3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct), default));
        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NetworkReaderInspectsEveryListedNetworkInOneLaunchAndFailsClosed(bool omitB)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        string[] ids = ["net-a", "net-b", "net-c"];
        factory.Discovery.OnRun = arguments =>
        {
            if (arguments[0] != "--session") return null;
            if (arguments[2] == "network" && arguments[3] == "list")
                return new(0, string.Join('\n', ids.Select(id =>
                    $$"""{"ID":"{{id}}","Name":"{{id[4..]}}","CreatedAt":"x","Driver":"bridge","Scope":"local","IPv4":"true","IPv6":"false","Internal":"false","Labels":""}""")), "");
            if (arguments[2] == "network" && arguments[3] == "inspect")
                return new(0, BatchInspectFakes.NetworkInspectArray([.. arguments.Skip(6)
                    .Where(id => !omitB || id != "net-b").Select(id => (id, id[4..]))]), "");
            return null;
        };
        var read = new OwnedNetworkReader(service).ReadAsync(
            lifecycle.Target, new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct),
            default);

        var inspects = factory.Discovery.Arguments
            .Where(call => call.Length > 3 && call[2] == "network" && call[3] == "inspect");
        if (omitB)
            await Assert.ThrowsAsync<FormatException>(() => read);
        else
            Assert.Equal(ids, (await read).Select(detail => detail.Id));
        Assert.Equal(ids, Assert.Single(inspects).Skip(6));
    }

    [Fact]
    public async Task ImagePullRejectsMissingOwnerAndUnprovenRunningStateWithoutDispatch()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var request = new ImagePullRequest("docker.io/library/alpine:latest");
        var progress = new Progress<ImagePullProgress>();
        var noOwner = await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
            service.PullImageAsync(request, request, new(29, Request.Name), progress, CancellationToken.None));
        Assert.Equal("Explicit consent for this exact image and owned environment is required.", noOwner.Message);
        Assert.Empty(factory.Owner.Calls);
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var error = await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
            service.PullImageAsync(request, request, lifecycle.Target, progress, CancellationToken.None));
        Assert.Equal("A confirmed running PodWin-owned environment is required. Pull will not create or start one.",
            error.Message);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
    }

    [Fact]
    public void DefaultOwnerObservationNeverReportsRunning()
    {
        ISessionOwner owner = new DefaultObservationOwner();

        Assert.Equal(SessionState.Unknown, owner.ObserveState());
    }

    [Fact]
    public async Task RunningRequiresPositiveObservationAfterSuccessfulStartAndExpiresOnUnknownOrFailure()
    {
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None);

        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));

        factory.Owner.ObservedState = SessionState.Unknown;
        Assert.Equal(SessionState.Unknown, await lifecycle.ObserveAsync(CancellationToken.None));

        factory.Owner.ObservedState = SessionState.Running;
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));

        var error = new IOException("synthetic observation failure");
        factory.Owner.OnObserve = () => throw error;
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() =>
            lifecycle.ObserveAsync(CancellationToken.None));

        Assert.Equal("observe", failure.Operation);
        Assert.Same(error, failure.InnerException);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        var discoveryCalls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.ReadInventoryAsync(CancellationToken.None));
        Assert.Equal(discoveryCalls, factory.Discovery.Calls);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyAFailedReadOfAHelperEndsTheProofThatTheSessionRuns(bool canceled)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, CancellationToken.None));
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        factory.Discovery.OnRunAsync = _ =>
        {
            if (canceled)
                cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
            throw new IOException("synthetic read failure");
        };

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => helper.ReadInventoryAsync(cancellation.Token));

        Assert.Equal(canceled, failure is OperationCanceledException);
        Assert.Equal(canceled ? SessionState.Running : SessionState.Unknown, lifecycle.State);
    }

    [Fact]
    public async Task FailedObservationDoesNotDispatchQueuedHelper()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var launch = new SessionLaunchCoordinator(service);
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None);
        var escapedReads = 0;
        const int attempts = 20_000;

        for (var iteration = 0; iteration < attempts; iteration++)
        {
            factory.Discovery.OnRunAsync = null;
            factory.Discovery.OnRun = null;
            Assert.Equal(SessionState.Running, await launch.ObserveAsync(lifecycle.Target, CancellationToken.None));
            factory.Discovery.Arguments.Clear();

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reads = 0;
            factory.Discovery.OnRunAsync = async arguments =>
            {
                if (arguments[0] == "--session" && Interlocked.Increment(ref reads) == 1)
                {
                    entered.TrySetResult();
                    await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }
            };
            factory.Discovery.OnRun = arguments =>
                arguments[0] == "--session" ? new CommandResult(7, "", "synthetic failure") : null;

            var observation = launch.ObserveAsync(lifecycle.Target, CancellationToken.None);
            Task<Inventory>? waitingHelper = null;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                waitingHelper = helper.ReadInventoryAsync(CancellationToken.None);
                Assert.False(waitingHelper.IsCompleted);
            }
            finally
            {
                release.TrySetResult();
            }

            var observationFailure = await Assert.ThrowsAsync<WslcCommandException>(() => observation);
            Assert.Equal(7, observationFailure.ExitCode);
            Assert.Contains("synthetic failure", observationFailure.Message);
            var helperFailure = await Record.ExceptionAsync(() => waitingHelper!);
            Assert.NotNull(helperFailure);
            if (reads > 1)
            {
                Assert.IsType<WslcCommandException>(helperFailure);
                escapedReads++;
            }
            else
            {
                var refused = Assert.IsType<InvalidOperationException>(helperFailure);
                Assert.Equal("The owned session must be confirmed running before reading.", refused.Message);
            }
            Assert.Equal(SessionState.Unknown, lifecycle.State);
        }

        Assert.True(escapedReads == 0,
            $"A queued helper dispatched runtime reads after failed observation in {escapedReads}/{attempts} interleavings.");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ObservationRejectedBeforeOwnerGateLeavesRunningStateAndEvidenceUntouched(
        bool helperHoldsGate, bool preCanceled)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var launch = new SessionLaunchCoordinator(service);
        Assert.Equal(SessionState.Running, await launch.ObserveAsync(lifecycle.Target, CancellationToken.None));
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var containerReads = 0;
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container" &&
                Interlocked.Increment(ref containerReads) == 1)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        };
        Task<Inventory>? inFlightHelper = null;
        if (helperHoldsGate)
        {
            inFlightHelper = helper.ReadInventoryAsync(CancellationToken.None);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        else
        {
            release.TrySetResult();
        }

        using var cancellation = new CancellationTokenSource();
        if (preCanceled)
            cancellation.Cancel();
        var commandsBeforeRejection = factory.Discovery.Arguments.Count;
        try
        {
            if (preCanceled)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    launch.ObserveAsync(lifecycle.Target, cancellation.Token));
            }
            else
            {
                var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    launch.ObserveAsync(lifecycle.Target, cancellation.Token));
                Assert.Equal("An owner operation is already in progress.", failure.Message);
            }
            Assert.Equal(commandsBeforeRejection, factory.Discovery.Arguments.Count);
            Assert.Equal(SessionState.Running, lifecycle.State);
        }
        finally
        {
            release.TrySetResult();
        }

        if (inFlightHelper is not null)
            await inFlightHelper.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SessionState.Running, lifecycle.State);
        var commandsBeforeNextRead = factory.Discovery.Arguments.Count;
        await helper.ReadInventoryAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(commandsBeforeNextRead + 2, factory.Discovery.Arguments.Count);
        Assert.Equal(SessionState.Running, lifecycle.State);
    }

    [Fact]
    public async Task AdmittedObservationReportsUnknownWhileReadIsInFlight()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var launch = new SessionLaunchCoordinator(service);
        Assert.Equal(SessionState.Running, await launch.ObserveAsync(lifecycle.Target, CancellationToken.None));

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        };
        var observation = launch.ObserveAsync(lifecycle.Target, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(SessionState.Unknown, lifecycle.State);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(SessionState.Running, await observation.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(SessionState.Running, lifecycle.State);
    }

    [Fact]
    public async Task ConsentedReadRequiresExactTargetAndValidatedStart()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var coordinator = new SessionLaunchCoordinator(service);
        var before = factory.Discovery.Calls;

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ObserveAsync(null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.ObserveAsync(lifecycle.Target with { Id = 30 }, default));
        Assert.Equal(before, factory.Discovery.Calls);
        Assert.Equal(SessionState.Unknown, lifecycle.State);

        Assert.Equal(SessionState.Running, await coordinator.ObserveAsync(lifecycle.Target, default));
        Assert.Equal(SessionState.Running, lifecycle.State);
        var commands = factory.Discovery.Arguments.Skip(before).ToArray();
        Assert.Equal(4, commands.Length);
        Assert.Equal(["info", "--format", "json"], commands[0]);
        Assert.Equal(["--session", Request.Name, "container", "list", "--all", "--no-trunc", "--format", "json"], commands[1]);
        Assert.Equal(["--session", Request.Name, "image", "list", "--all", "--no-trunc", "--format", "json"], commands[2]);
        Assert.Equal(["info", "--format", "json"], commands[3]);
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("malformed")]
    [InlineData("canceled")]
    [InlineData("replacement")]
    public async Task FailedConsentedReadInvalidatesPriorRunningEvidence(string failure)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var coordinator = new SessionLaunchCoordinator(service);
        Assert.Equal(SessionState.Running, await coordinator.ObserveAsync(lifecycle.Target, default));
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, default);
        using var cancellation = new CancellationTokenSource();
        factory.Discovery.OnRun = arguments =>
        {
            if (arguments[0] != "--session") return null;
            if (failure == "canceled") cancellation.Cancel();
            if (failure == "replacement") factory.Discovery.SessionId++;
            return failure switch
            {
                "failure" => new CommandResult(1, "", "synthetic failure"),
                "malformed" => new CommandResult(0, "{invalid", ""),
                _ => null
            };
        };
        if (failure == "canceled")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.ObserveAsync(lifecycle.Target, cancellation.Token));
        else if (failure == "failure")
            await Assert.ThrowsAsync<WslcCommandException>(() => coordinator.ObserveAsync(lifecycle.Target, cancellation.Token));
        else if (failure == "malformed")
            await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => coordinator.ObserveAsync(lifecycle.Target, cancellation.Token));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.ObserveAsync(lifecycle.Target, cancellation.Token));
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        var calls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.ReadInventoryAsync(default));
        Assert.Equal(calls, factory.Discovery.Calls);
    }

    [Fact]
    public async Task TerminationDuringReadCannotBeOverwrittenAndOwnerGateRemainsHeld()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var coordinator = new SessionLaunchCoordinator(service);
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task;
            }
        };
        var pending = coordinator.ObserveAsync(lifecycle.Target, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Assert.ThrowsAsync<SessionOperationBusyException>(() => service.AcquireHelperLeaseAsync(lifecycle.Target, default));
            factory.Owner.SignalTerminated();
            Assert.Equal(SessionState.Stopped, lifecycle.State);
        }
        finally { release.TrySetResult(); }
        Assert.Equal(SessionState.Stopped, await pending);
        Assert.Equal(SessionState.Stopped, lifecycle.State);
    }

    [Fact]
    public async Task AReadThatSkipsWhenBusyRefusesInsteadOfWaitingForAnOwnerOperation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var coordinator = new SessionLaunchCoordinator(service);
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, default);
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task;
            }
        };
        static async IAsyncEnumerable<WslcJsonLineStreamItem<ContainerStatsSample>> EmptyStream()
        {
            await Task.CompletedTask;
            yield break;
        }
        static async Task ReadAsync(OwnedSessionHelperLease helper)
        {
            await foreach (var _ in helper.ReadTelemetryAsync((started, token) => EmptyStream(), skipWhenBusy: true, default, default))
            {
            }
        }

        var pending = coordinator.ObserveAsync(lifecycle.Target, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // The owner gate is held by the observe, so a repeating read does not queue behind it.
            await Assert.ThrowsAsync<SessionOperationBusyException>(
                () => ReadAsync(helper).WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally { release.TrySetResult(); }
        await pending;

        await ReadAsync(helper);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HelperFullInventoryRechecksRunningBeforeEachCommand(bool terminate)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running, await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, default);
        var before = factory.Discovery.Arguments.Count;
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task;
            }
        };
        var pending = helper.ReadInventoryAsync(default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (terminate)
                factory.Owner.SignalTerminated();
        }
        finally { release.TrySetResult(); }

        if (terminate)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
            Assert.Equal(SessionState.Stopped, lifecycle.State);
            Assert.Equal(["container"], SentCommands(factory, before));
        }
        else
        {
            await pending;
            Assert.Equal(SessionState.Running, lifecycle.State);
            Assert.Equal(["container", "image"], SentCommands(factory, before));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConsentedObservationRechecksStoppedBeforeEachLaterCommand(bool terminate)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        var before = factory.Discovery.Arguments.Count;
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task;
            }
        };
        var pending = flow.ObserveAsync(lifecycle.Target, true, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (terminate)
                factory.Owner.SignalTerminated();
        }
        finally { release.TrySetResult(); }

        if (terminate)
        {
            Assert.Equal(SessionState.Stopped, await pending);
            Assert.Equal(["info", "container"], SentCommands(factory, before));
            var calls = factory.Discovery.Calls;
            Assert.Equal(SessionState.Stopped, await flow.ObserveAsync(lifecycle.Target, true, default));
            Assert.Equal(calls, factory.Discovery.Calls);
            Assert.Equal(SessionState.Stopped, flow.State);
        }
        else
        {
            Assert.Equal(SessionState.Running, await pending);
            Assert.Equal(["info", "container", "image", "info"], SentCommands(factory, before));
            Assert.Equal(SessionState.Running, flow.State);
        }
    }

    [Fact]
    public async Task ConsentedObservationLostDuringImageListNeverSendsTheFinalInfo()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var flow = new SessionObservationFlow(service, new(service));
        Assert.Equal(SessionState.Running, await flow.ObserveAsync(lifecycle.Target, true, default));
        var before = factory.Discovery.Arguments.Count;
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "image")
            {
                entered.TrySetResult();
                await release.Task;
            }
        };
        var pending = flow.ObserveAsync(lifecycle.Target, true, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            factory.Owner.SignalTerminated();
        }
        finally { release.TrySetResult(); }

        Assert.Equal(SessionState.Stopped, await pending);
        Assert.Equal(["info", "container", "image"], SentCommands(factory, before));
        Assert.Equal(SessionState.Stopped, flow.State);
        var calls = factory.Discovery.Calls;
        Assert.Equal(SessionState.Stopped, await flow.ObserveAsync(lifecycle.Target, true, default));
        Assert.Equal(calls, factory.Discovery.Calls);
    }

    private static string[] SentCommands(Factory factory, int before) =>
        factory.Discovery.Arguments.Skip(before)
            .Select(arguments => arguments[0] == "--session" ? arguments[2] : arguments[0]).ToArray();

    [Fact]
    public async Task FailedHelperReadInvalidatesRunningEvidence()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running, await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, default);
        factory.Discovery.OnRun = arguments => arguments[0] == "--session"
            ? new CommandResult(1, "", "synthetic failure") : null;

        await Assert.ThrowsAsync<WslcCommandException>(() => helper.ReadInventoryAsync(default));
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        var calls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() => helper.ReadInventoryAsync(default));
        Assert.Equal(calls, factory.Discovery.Calls);
    }

    [Fact]
    public async Task ValidatedRestartStillRequiresAConsentedRead()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        factory.Owner.SignalTerminated();
        Assert.Equal(SessionState.Unknown, await lifecycle.StartAsync(lifecycle.Target, default));
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Equal(SessionState.Running, await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
    }

    [Fact]
    public async Task CanceledCreationDuringStorageCommitDoesNotPublishLifecycle()
    {
        using var cancellation = new CancellationTokenSource();
        var storage = new Storage { OnReady = cancellation.Cancel };
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.CreateAsync(Request, Request, cancellation.Token));
        Assert.Null(service.Lifecycle);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("canceled")]
    [InlineData("mismatch")]
    public async Task RestartMustSucceedAndValidateRegistrationBeforePositiveObservation(string failure)
    {
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        factory.Owner.SignalTerminated();
        using var cancellation = new CancellationTokenSource();
        factory.Owner.OnStart = () =>
        {
            if (failure == "failed") throw new IOException("synthetic start failure");
            if (failure == "canceled") cancellation.Cancel();
            if (failure == "mismatch") factory.Discovery.SessionId++;
        };
        if (failure == "failed")
            await Assert.ThrowsAsync<SessionOwnerException>(() => lifecycle.StartAsync(lifecycle.Target, cancellation.Token));
        else if (failure == "canceled")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lifecycle.StartAsync(lifecycle.Target, cancellation.Token));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.StartAsync(lifecycle.Target, cancellation.Token));
        Assert.Equal(SessionState.Unknown, await lifecycle.ObserveAsync(default));
        var calls = factory.Discovery.Calls;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        Assert.Equal(calls, factory.Discovery.Calls);
    }

    [Fact]
    public async Task InFlightPullBlocksMutationUntilNativeCompletionSettles()
    {
        var pullEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pullCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        factory.Owner.OnPullAsync = async () =>
        {
            pullEntered.SetResult();
            await pullCompletion.Task;
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = shortTerminationConfirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);

        var request = new ImagePullRequest("alpine");
        await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
            service.PullImageAsync(request, request, lifecycle.Target,
                new Progress<ImagePullProgress>(), CancellationToken.None));
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));

        var pendingPull = service.PullImageAsync(request, request, lifecycle.Target,
            new Progress<ImagePullProgress>(), CancellationToken.None);
        try
        {
            await pullEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var blockedMutation = await Assert.ThrowsAsync<SessionOperationBusyException>(() =>
                lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
            Assert.Equal("An owner operation is already in progress.", blockedMutation.Message);
            Assert.Equal(["start", "pull"], factory.Owner.Calls);
        }
        finally
        {
            pullCompletion.TrySetResult();
            await pendingPull.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.Equal(SessionState.Unknown, await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(["start", "pull", "terminate"], factory.Owner.Calls);
    }

    [Fact]
    public async Task CanceledPullDispatchesNoRuntimeCommandAndHoldsTheOwnerUntilNativeSettlement()
    {
        var pullEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pullCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        factory.Owner.OnPullTokenAsync = async token =>
        {
            pullEntered.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException)
            {
                await pullCompletion.Task;
                throw;
            }
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = shortTerminationConfirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));

        using var cancellation = new CancellationTokenSource();
        var request = new ImagePullRequest("alpine");
        var pendingPull = service.PullImageAsync(request, request, lifecycle.Target,
            new Progress<ImagePullProgress>(), cancellation.Token);
        try
        {
            await pullEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            Assert.False(pendingPull.IsCompleted);

            var blockedMutation = await Assert.ThrowsAsync<SessionOperationBusyException>(() =>
                lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
            Assert.Equal("An owner operation is already in progress.", blockedMutation.Message);
            Assert.Equal(["start", "pull"], factory.Owner.Calls);
        }
        finally
        {
            pullCompletion.TrySetResult();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingPull.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(SessionState.Unknown, await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(["start", "pull", "terminate"], factory.Owner.Calls);
    }

    [Fact]
    public async Task HelperReadBusyRefusalIsTypedAndLeavesSessionUntouchedUntilRetry()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = shortTerminationConfirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None);
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        };

        var pendingRead = helper.ReadInventoryAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            await Assert.ThrowsAsync<SessionOperationBusyException>(() =>
                lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
            Assert.Equal(["start"], factory.Owner.Calls);
            Assert.Equal(SessionState.Running, lifecycle.State);
        }
        finally
        {
            release.TrySetResult();
        }

        await pendingRead.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SessionState.Running, lifecycle.State);
        Assert.Equal(SessionState.Unknown,
            await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(["start", "terminate"], factory.Owner.Calls);
    }

    [Fact]
    public async Task ShutdownWaitsForInFlightPullBeforeDisposingOwnerAndStorage()
    {
        var pullEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pullCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new Storage();
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        factory.Owner.OnPullAsync = async () =>
        {
            pullEntered.SetResult();
            await pullCompletion.Task;
        };
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));

        var request = new ImagePullRequest("alpine");
        var pendingPull = service.PullImageAsync(request, request, lifecycle.Target,
            new Progress<ImagePullProgress>(), CancellationToken.None);
        var shutdown = service.ShutdownAsync(lifecycle.Target, CancellationToken.None);
        try
        {
            await pullEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(shutdown.IsCompleted);
            Assert.False(factory.Owner.Disposed);
            Assert.False(storage.Disposed);
            Assert.Equal(["start", "pull"], factory.Owner.Calls);
        }
        finally
        {
            pullCompletion.TrySetResult();
            await pendingPull.WaitAsync(TimeSpan.FromSeconds(10));
            await shutdown.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task TerminationDuringPullStaysStoppedAfterThePullSettles()
    {
        var pullEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pullCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.ObservedState = SessionState.Running;
        factory.Owner.OnPullAsync = async () =>
        {
            pullEntered.SetResult();
            await pullCompletion.Task;
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Running, await lifecycle.ObserveAsync(CancellationToken.None));

        var request = new ImagePullRequest("alpine");
        var pendingPull = service.PullImageAsync(request, request, lifecycle.Target,
            new Progress<ImagePullProgress>(), CancellationToken.None);
        try
        {
            await pullEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            factory.Owner.SignalTerminated();
        }
        finally
        {
            pullCompletion.TrySetResult();
            await pendingPull.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(SessionState.Stopped, await lifecycle.ObserveAsync(CancellationToken.None));
        Assert.Equal(["start", "pull"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData("reference")]
    [InlineData("all-tags")]
    [InlineData("target")]
    [InlineData("missing-request")]
    [InlineData("missing-target")]
    public async Task ImagePullConsentMismatchIsNotMaskedByUnknownRunningState(string mismatch)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var request = new ImagePullRequest("docker.io/library/alpine:latest");
        ImagePullRequest? confirmedRequest = mismatch switch
        {
            "reference" => request with { Reference = "other" },
            "all-tags" => request with { AllTags = true },
            "missing-request" => null,
            _ => request
        };
        RuntimeSession? confirmedTarget = mismatch switch
        {
            "target" => lifecycle.Target with { Id = 30 },
            "missing-target" => null,
            _ => lifecycle.Target
        };

        var error = await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
            service.PullImageAsync(request, confirmedRequest, confirmedTarget,
                new Progress<ImagePullProgress>(), CancellationToken.None));

        Assert.Equal("Explicit consent for this exact image and owned environment is required.", error.Message);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
    }

    [Fact]
    public async Task ContainerRunCancellationAtGateEntryReturnsNotStartedWithoutOwnerCall()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var plan = RunPlan(lifecycle.Target);

        var result = await service.RunContainerAsync(
            plan, plan, lifecycle.Target, cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.None, result.Failure);
        Assert.Equal(0, factory.Owner.RunCalls);
    }

    [Fact]
    public async Task ContainerRunCancellationWinsWhenOwnerGateIsAlreadyHeld()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.OnRunAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task;
            return RunResult(OrdinaryContainerRunOutcome.Running);
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var plan = RunPlan(lifecycle.Target);
        var first = service.RunContainerAsync(plan, plan, lifecycle.Target, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var second = await service.RunContainerAsync(
                plan, plan, lifecycle.Target, cancellation.Token);
            Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, second.Outcome);
            Assert.Equal(OrdinaryContainerRunFailure.None, second.Failure);
            Assert.Equal(1, factory.Owner.RunCalls);
        }
        finally
        {
            release.TrySetResult();
        }
        await first;
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("null-target")]
    [InlineData("wrong-target")]
    public async Task ContainerRunRejectsStaleConfirmationWithoutOwnerCall(string refusal)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        var plan = RunPlan(lifecycle.Target);
        var confirmedPlan = refusal == "plan"
            ? new OrdinaryContainerRunPlan(
                lifecycle.Target, plan.ImageReference, plan.ImageId, "different", plan.Command, plan.Port)
            : plan;
        RuntimeSession? confirmedTarget = refusal switch
        {
            "null-target" => null,
            "wrong-target" => lifecycle.Target with { Id = 30 },
            _ => lifecycle.Target
        };

        var result = await service.RunContainerAsync(
            plan, confirmedPlan, confirmedTarget, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.StalePlan, result.Failure);
        Assert.Equal(0, factory.Owner.RunCalls);
    }

    [Fact]
    public async Task ContainerRunRejectsSwitchedOwnerWithoutOwnerCall()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var previous = lifecycle.Target with { Id = 30 };
        var plan = RunPlan(previous);

        var result = await service.RunContainerAsync(plan, plan, previous, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.StalePlan, result.Failure);
        Assert.Equal(0, factory.Owner.RunCalls);
    }

    [Fact]
    public async Task ContainerRunRejectsStoppedOwnerWithoutOwnerCall()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        factory.Owner.SignalTerminated();
        var plan = RunPlan(lifecycle.Target);

        var result = await service.RunContainerAsync(
            plan, plan, lifecycle.Target, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionUnavailable, result.Failure);
        Assert.Equal(0, factory.Owner.RunCalls);
    }

    [Fact]
    public async Task ContainerRunRejectsDisposedServiceWithoutOwnerCall()
    {
        var factory = new Factory();
        var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var plan = RunPlan(lifecycle.Target);
        await service.DisposeAsync();

        var result = await service.RunContainerAsync(
            plan, plan, lifecycle.Target, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionUnavailable, result.Failure);
        Assert.Equal(0, factory.Owner.RunCalls);
    }

    [Fact]
    public async Task ContainerRunRejectsOwnerWithoutRunCapability()
    {
        var factory = new NoRunFactory();
        await using var service = new OwnedSessionService(
            new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var plan = RunPlan(lifecycle.Target);

        var result = await service.RunContainerAsync(
            plan, plan, lifecycle.Target, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.CapabilityUnavailable, result.Failure);
        Assert.DoesNotContain("run", factory.Owner.Calls);
    }

    [Fact]
    public async Task ContainerRunReturnsOwnerResultWithoutObservingCancellationAfterCall()
    {
        using var cancellation = new CancellationTokenSource();
        var factory = new Factory();
        factory.Owner.OnRunAsync = _ =>
        {
            cancellation.Cancel();
            return Task.FromResult(RunResult(OrdinaryContainerRunOutcome.Running));
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var plan = RunPlan(lifecycle.Target);

        var result = await service.RunContainerAsync(
            plan, plan, lifecycle.Target, cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(1, factory.Owner.RunCalls);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.Running)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly)]
    public async Task TerminationDuringContainerRunDowngradesSuccessToSessionLost(
        OrdinaryContainerRunOutcome outcome)
    {
        var factory = new Factory();
        factory.Owner.OnRunAsync = _ =>
        {
            factory.Owner.SignalTerminated();
            return Task.FromResult(RunResult(outcome));
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var plan = RunPlan(lifecycle.Target);

        var result = await service.RunContainerAsync(
            plan, plan, lifecycle.Target, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionLost, result.Failure);
        Assert.Equal("created-264", result.ContainerId);
    }

    [Fact]
    public async Task ConcurrentContainerRunIsRefusedAsOwnerBusyAndFirstKeepsGate()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.OnRunAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task;
            return RunResult(OrdinaryContainerRunOutcome.Running);
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var plan = RunPlan(lifecycle.Target);
        var first = service.RunContainerAsync(plan, plan, lifecycle.Target, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var second = await service.RunContainerAsync(plan, plan, lifecycle.Target, default);
            Assert.Equal(OrdinaryContainerRunOutcome.Refused, second.Outcome);
            Assert.Equal(OrdinaryContainerRunFailure.OwnerBusy, second.Failure);
            Assert.Equal(1, factory.Owner.RunCalls);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(OrdinaryContainerRunOutcome.Running, (await first).Outcome);
        Assert.Equal(1, factory.Owner.RunCalls);
    }

    private static readonly string tagImageId = "sha256:" + new string('a', 64);

    [Fact]
    public async Task ImageTagOwnerIsGivenOnlyForTheRunningPodWinSession()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        Assert.Null(service.ImageTagOwnerFor(new RuntimeSession(29, Request.Name)));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        // The session is not known to run before an observation says so.
        Assert.Null(service.ImageTagOwnerFor(lifecycle.Target));
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));

        var owner = Assert.IsAssignableFrom<IImageTagOwner>(service.ImageTagOwnerFor(lifecycle.Target));

        Assert.Equal(lifecycle.Target, owner.Target);
        // Any other connection has no owner: not nothing, not another ID, not another name.
        Assert.Null(service.ImageTagOwnerFor(null));
        Assert.Null(service.ImageTagOwnerFor(lifecycle.Target with { Id = lifecycle.Target.Id + 1 }));
        Assert.Null(service.ImageTagOwnerFor(lifecycle.Target with { Name = "Other" }));
        factory.Owner.OffersTagRoute = false;
        Assert.Null(service.ImageTagOwnerFor(lifecycle.Target));
    }

    [Fact]
    public async Task AnOwnerWithoutASdkRouteGivesNoImageTagOwner()
    {
        var factory = new NoRunFactory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));

        Assert.Null(service.ImageTagOwnerFor(lifecycle.Target));
    }

    [Fact]
    public async Task TheImageTagOwnerSendsOnceWithTheExactNamesAndHoldsTheOwnerGateWhileTheCallIsInFlight()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.OnTagAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task;
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var owner = service.ImageTagOwnerFor(lifecycle.Target)!;

        var pending = owner.TagImageAsync(tagImageId, "example/web:local", default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // The SDK call is blocking, so the gate is held through it: nothing else reaches the owner meanwhile.
            var plan = RunPlan(lifecycle.Target);
            var other = await service.RunContainerAsync(plan, plan, lifecycle.Target, default);
            Assert.Equal(OrdinaryContainerRunFailure.OwnerBusy, other.Failure);
            Assert.Equal(0, factory.Owner.RunCalls);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(ImageMutationItemStatus.Succeeded, (await pending).Status);
        Assert.Equal([(lifecycle.Target, tagImageId, "example/web:local")], factory.Owner.Tags);
        // The gate is free again: the next send goes out.
        await owner.TagImageAsync(tagImageId, "example/web:other", default);
        Assert.Equal(2, factory.Owner.Tags.Count);
    }

    [Fact]
    public async Task TheImageTagOwnerSendsNothingWhenTheSessionStoppedAfterItWasMade()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var owner = service.ImageTagOwnerFor(lifecycle.Target)!;
        factory.Owner.SignalTerminated();

        var error = await Assert.ThrowsAsync<ImageTagNotSentException>(() =>
            owner.TagImageAsync(tagImageId, "example/web:local", default));

        Assert.Equal(ImageTagNotSentReasons.SessionGone, error.Reason);
        Assert.Empty(factory.Owner.Tags);
    }

    [Fact]
    public async Task TheImageTagOwnerSendsNothingAfterTheServiceIsDisposed()
    {
        var factory = new Factory();
        var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var owner = service.ImageTagOwnerFor(lifecycle.Target)!;
        await service.DisposeAsync();

        var error = await Assert.ThrowsAsync<ImageTagNotSentException>(() =>
            owner.TagImageAsync(tagImageId, "example/web:local", default));

        Assert.Equal(ImageTagNotSentReasons.SessionGone, error.Reason);
        Assert.Empty(factory.Owner.Tags);
        Assert.Null(service.ImageTagOwnerFor(lifecycle.Target));
    }

    [Fact]
    public async Task TheImageTagOwnerSendsNothingWhileAnotherOwnerOperationHoldsTheGate()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Factory();
        factory.Owner.OnRunAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task;
            return RunResult(OrdinaryContainerRunOutcome.Running);
        };
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var owner = service.ImageTagOwnerFor(lifecycle.Target)!;
        var plan = RunPlan(lifecycle.Target);
        var run = service.RunContainerAsync(plan, plan, lifecycle.Target, default);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var error = await Assert.ThrowsAsync<ImageTagNotSentException>(() =>
                owner.TagImageAsync(tagImageId, "example/web:local", default));

            Assert.Equal(ImageTagNotSentReasons.OwnerBusy, error.Reason);
            Assert.Empty(factory.Owner.Tags);
        }
        finally
        {
            release.TrySetResult();
        }
        await run;
    }

    [Fact]
    public async Task AnExceptionFromACallThatWentOutIsNotNotSentAndTheGateIsReleased()
    {
        var factory = new Factory();
        factory.Owner.TagFailureAfterSending = new IOException("The SDK call came back with an error after it went out.");
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var owner = service.ImageTagOwnerFor(lifecycle.Target)!;

        await Assert.ThrowsAsync<IOException>(() => owner.TagImageAsync(tagImageId, "example/web:local", default));

        Assert.Single(factory.Owner.Tags);
        factory.Owner.TagFailureAfterSending = null;
        Assert.Equal(ImageMutationItemStatus.Succeeded,
            (await owner.TagImageAsync(tagImageId, "example/web:local", default)).Status);
    }

    [Fact]
    public async Task ACancellationBeforeTheImageTagOwnerSendsSendsNothing()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        Assert.Equal(SessionState.Running,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, default));
        var owner = service.ImageTagOwnerFor(lifecycle.Target)!;
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            owner.TagImageAsync(tagImageId, "example/web:local", canceled.Token));

        Assert.Empty(factory.Owner.Tags);
    }

    [Theory]
    [InlineData("invalid-reference", "missing-request")]
    [InlineData("invalid-reference", "different-request")]
    [InlineData("invalid-reference", "missing-target")]
    [InlineData("invalid-reference", "different-target")]
    [InlineData("all-tags", "missing-request")]
    [InlineData("all-tags", "different-request")]
    [InlineData("all-tags", "missing-target")]
    [InlineData("all-tags", "different-target")]
    public async Task InvalidImagePullWithoutExactConsentIsRefusedBeforeValidation(
        string invalidKind, string consentDefect)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var request = invalidKind switch
        {
            "invalid-reference" => new ImagePullRequest("docker.io/library/not a valid reference"),
            "all-tags" => new ImagePullRequest("docker.io/library/alpine:latest", AllTags: true),
            _ => throw new ArgumentOutOfRangeException(nameof(invalidKind))
        };
        var confirmedRequest = consentDefect switch
        {
            "missing-request" => null,
            "different-request" => request with { Reference = "docker.io/library/busybox:latest", AllTags = false },
            _ => request
        };
        var confirmedTarget = consentDefect switch
        {
            "missing-target" => null,
            "different-target" => lifecycle.Target with { Id = lifecycle.Target.Id + 1 },
            _ => lifecycle.Target
        };

        var error = await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
            service.PullImageAsync(request, confirmedRequest, confirmedTarget,
                new Progress<ImagePullProgress>(), CancellationToken.None));

        Assert.Equal("Explicit consent for this exact image and owned environment is required.", error.Message);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Theory]
    [InlineData("invalid-reference")]
    [InlineData("all-tags")]
    public async Task ExactlyConsentedInvalidImagePullStillReportsValidationFailure(string invalidKind)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var request = invalidKind switch
        {
            "invalid-reference" => new ImagePullRequest("docker.io/library/not a valid reference"),
            "all-tags" => new ImagePullRequest("docker.io/library/alpine:latest", AllTags: true),
            _ => throw new ArgumentOutOfRangeException(nameof(invalidKind))
        };

        if (invalidKind == "invalid-reference")
        {
            var error = await Assert.ThrowsAsync<ArgumentException>(() =>
                service.PullImageAsync(request, request, lifecycle.Target,
                    new Progress<ImagePullProgress>(), CancellationToken.None));
            Assert.Equal(
                "Enter a repository with an optional tag or sha256 digest, without a URL scheme or credentials.",
                error.Message);
        }
        else
        {
            var error = await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
                service.PullImageAsync(request, request, lifecycle.Target,
                    new Progress<ImagePullProgress>(), CancellationToken.None));
            Assert.Equal("Pulling all tags is not supported by the qualified SDK. Pull a specific tag instead.",
                error.Message);
        }

        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Fact]
    public async Task ImagePullAndReconnectUseTheSameOwnerGateAsTermination()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new Storage();
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = shortTerminationConfirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        factory.Owner.OnTerminate = () => { entered.SetResult(); release.Wait(); };
        var pending = lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var request = new ImagePullRequest("alpine");
            var pullFailure = await Assert.ThrowsAsync<ImagePullRefusedException>(() =>
                service.PullImageAsync(request, request, lifecycle.Target,
                    new Progress<ImagePullProgress>(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
            var reconnectFailure = await Assert.ThrowsAsync<SessionOperationBusyException>(() =>
                service.ReconnectAsync(Request, Request, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

            Assert.Equal("An owner operation is already in progress.", pullFailure.Message);
            Assert.Equal(pullFailure.Message, reconnectFailure.Message);
            Assert.Equal(["start", "terminate"], factory.Owner.Calls);
            Assert.Equal(0, storage.OpenCalls);
        }
        finally
        {
            release.Set();
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task ImagePullCanceledBeforeAdmissionDoesNotDispatch()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var request = new ImagePullRequest("alpine");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.PullImageAsync(request, request, lifecycle.Target, new Progress<ImagePullProgress>(), canceled.Token));
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Fact]
    public async Task ProductionOrchestrationRetainsExactOwnerAndNeverInfersState()
    {
        var storage = new Storage();
        var factory = new Factory();
        var runner = factory.Discovery;
        await using var service = new OwnedSessionService(storage, factory, new(runner))
        {
            TerminationConfirmationTimeout = shortTerminationConfirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(new RuntimeSession(29, Request.Name), lifecycle.Target);
        Assert.Equal((Request, "private-storage"), factory.Settings);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
        Assert.Equal(SessionState.Unknown, await lifecycle.ObserveAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(SessionState.Unknown, await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(["start", "terminate"], factory.Owner.Calls);
        await service.DisposeAsync();
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
        Assert.Equal(2, runner.Calls);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
    }

    [Fact]
    public async Task TerminationSignalIsTheOnlyStoppedObservationThatAllowsExplicitRestart()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Unknown, await lifecycle.ObserveAsync(CancellationToken.None));

        factory.Owner.SignalTerminated();
        Assert.Equal(SessionState.Stopped, await lifecycle.ObserveAsync(CancellationToken.None));
        Assert.Equal(SessionState.Unknown, await lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(["start", "start"], factory.Owner.Calls);
    }

    [Fact]
    public async Task ReconnectUsesOnlyValidatedStorageAndExactRegistration()
    {
        var storage = new Storage();
        var created = new Factory();
        var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, CancellationToken.None);
        await original.ShutdownAsync(lifecycle.Target, CancellationToken.None);
        Assert.True(storage.Disposed);

        var reconnectFactory = new Factory();
        reconnectFactory.Owner.Registered = true;
        await using var reconnected = new OwnedSessionService(
            storage, reconnectFactory, new(reconnectFactory.Discovery));
        var recovered = await reconnected.ReconnectAsync(Request, Request, CancellationToken.None);

        Assert.Equal(lifecycle.Target, recovered.Target);
        Assert.Equal(SessionState.Unknown, recovered.State);
        Assert.Equal(SessionState.Unknown, await recovered.ObserveAsync(CancellationToken.None));
        Assert.Equal(1, storage.Calls);
        Assert.Equal(1, storage.OpenCalls);
        Assert.Equal((Request, "private-storage"), reconnectFactory.Settings);
        Assert.Equal(["start"], reconnectFactory.Owner.Calls);
        Assert.False(storage.Disposed);
        Assert.False(reconnectFactory.Owner.Disposed);
        await new SessionShutdownCoordinator(reconnected)
            .ShutdownAsync(recovered.Target, CancellationToken.None);
    }

    [Fact]
    public async Task ReconnectStartFailureIsSafeAndNeverReportsRunning()
    {
        var storage = new Storage();
        var created = new Factory();
        await using var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, CancellationToken.None);
        await original.ShutdownAsync(lifecycle.Target, CancellationToken.None);

        var factory = new Factory();
        factory.Owner.Registered = true;
        factory.Owner.ObservedState = SessionState.Running;
        var error = new IOException("synthetic reconnect start failure", unchecked((int)0x8123456A));
        factory.Owner.OnStart = () => throw error;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.ReconnectAsync(Request, Request, CancellationToken.None));

        Assert.Equal("reconnect", failure.Operation);
        Assert.Equal(error.HResult, failure.NativeHResult);
        Assert.Same(error, failure.InnerException);
        // The start was never validated, so no session counts as PodWin's. PodWin holds the attempt and nothing else.
        Assert.Null(service.Lifecycle);
        Assert.True(service.HoldsUnfinishedAttempt);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
    }

    [Fact]
    public async Task ReconnectRejectsPostStartRegistrationMismatchAndNeverReportsRunning()
    {
        var storage = new Storage();
        var created = new Factory();
        await using var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, CancellationToken.None);
        await original.ShutdownAsync(lifecycle.Target, CancellationToken.None);

        var factory = new Factory();
        factory.Owner.Registered = true;
        factory.Owner.ObservedState = SessionState.Running;
        factory.Owner.OnStart = () => factory.Discovery.SessionId++;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.ReconnectAsync(Request, Request, CancellationToken.None));

        Assert.Null(service.Lifecycle);
        Assert.True(service.HoldsUnfinishedAttempt);
        Assert.Equal(2, factory.Discovery.Calls);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
    }

    [Fact]
    public async Task ReconnectCanceledAfterDiscoveryCannotPromotePositiveObservation()
    {
        var storage = new Storage();
        var created = new Factory();
        await using var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, default);
        await original.ShutdownAsync(lifecycle.Target, default);
        using var cancellation = new CancellationTokenSource();
        var factory = new Factory();
        factory.Owner.Registered = true;
        factory.Owner.ObservedState = SessionState.Running;
        factory.Discovery.OnRun = arguments =>
        {
            if (factory.Discovery.Calls == 2) cancellation.Cancel();
            return null;
        };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ReconnectAsync(Request, Request, cancellation.Token));
        // The registration was read but not proven again before the cancel, so no session counts as PodWin's.
        Assert.Null(service.Lifecycle);
        Assert.True(service.HoldsUnfinishedAttempt);
    }

    [Fact]
    public async Task ReconnectCancellationAfterStorageOpenReleasesUnadoptedLease()
    {
        var storage = new Storage();
        var created = new Factory();
        await using var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, CancellationToken.None);
        await original.ShutdownAsync(lifecycle.Target, CancellationToken.None);

        using var cancellation = new CancellationTokenSource();
        storage.OnOpen = cancellation.Cancel;
        var factory = new Factory();
        factory.Owner.Registered = true;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ReconnectAsync(Request, Request, cancellation.Token));

        Assert.Equal(1, storage.OpenCalls);
        Assert.True(storage.Disposed);
        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
        Assert.Null(service.Lifecycle);
    }

    [Fact]
    public async Task ReconnectRejectsUnsupportedBaselineBeforeOpeningStorage()
    {
        var storage = new Storage();
        var created = new Factory();
        await using var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, CancellationToken.None);
        await original.ShutdownAsync(lifecycle.Target, CancellationToken.None);

        var factory = new Factory();
        factory.Owner.Registered = true;
        factory.Discovery.ClientVersion = "3.0.2";
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReconnectAsync(Request, Request, CancellationToken.None));

        Assert.Equal(1, factory.Discovery.Calls);
        Assert.Equal(0, storage.OpenCalls);
        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
    }

    [Fact]
    public async Task ReconnectRequiresExactConsentAndRejectsSameNameReplacement()
    {
        var storage = new Storage();
        var created = new Factory();
        var originalService = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await originalService.CreateAsync(Request, Request, CancellationToken.None);
        await originalService.ShutdownAsync(lifecycle.Target, CancellationToken.None);

        var factory = new Factory();
        factory.Owner.Registered = true;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReconnectAsync(Request, Request with { CpuCount = 2 }, CancellationToken.None));
        Assert.Equal(0, factory.Discovery.Calls);
        Assert.Equal(0, storage.OpenCalls);

        factory.Discovery.SessionId++;
        await Assert.ThrowsAsync<SessionNameInUseException>(() =>
            service.ReconnectAsync(Request, Request, CancellationToken.None));
        Assert.Equal(1, storage.OpenCalls);
        Assert.True(storage.Disposed);
        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
        Assert.False(service.HoldsUnfinishedAttempt);
    }

    private static CommandResult Info(params (long Id, string Name)[] sessions) => new(0,
        "{\"Client\":{\"Version\":\"3.0.4\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":[" +
        string.Join(",", sessions.Select(s => $"{{\"ID\":{s.Id},\"Name\":\"{s.Name}\"}}")) + "]}}", "");

    private static bool IsInfo(IReadOnlyList<string> arguments) => arguments.SequenceEqual(["info", "--format", "json"]);

    private static async Task<Storage> RetainedStorageAsync()
    {
        var storage = new Storage();
        var created = new Factory();
        await using var original = new OwnedSessionService(storage, created, new(created.Discovery));
        var lifecycle = await original.CreateAsync(Request, Request, CancellationToken.None);
        await original.ShutdownAsync(lifecycle.Target, CancellationToken.None);
        return storage;
    }

    [Fact]
    public async Task ReconnectOverRetainedDiskStartsOwnerRebindsLeaseAndTargetsNewSession()
    {
        var storage = await RetainedStorageAsync();
        var factory = new Factory();
        factory.Owner.OnStart = () => factory.Discovery.SessionId = 77;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var recovered = await service.ReconnectAsync(Request, Request, CancellationToken.None);

        var expected = new RuntimeSession(77, Request.Name);
        Assert.Equal(expected, recovered.Target);
        Assert.Same(recovered, service.Lifecycle);
        Assert.Equal([expected], storage.Rebinds);
        Assert.Equal(expected, storage.ExpectedSession);
        Assert.Equal(SessionState.Unknown, recovered.State);
        Assert.Equal((Request, "private-storage"), factory.Settings);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.False(storage.Disposed);
        Assert.False(factory.Owner.Disposed);
    }

    [Fact]
    public async Task ReconnectWithExactRegistrationDoesNotRebind()
    {
        var storage = await RetainedStorageAsync();
        var factory = new Factory();
        factory.Owner.Registered = true;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await service.ReconnectAsync(Request, Request, CancellationToken.None);
        Assert.Empty(storage.Rebinds);
    }

    [Theory]
    [InlineData(50, "podwin direct & EXACT", typeof(SessionNameInUseException))]
    [InlineData(29, "unrelated", typeof(InvalidOperationException))]
    public async Task ReconnectRefusesNameCollisionOrIdConflictBeforeStartWithoutCreatingOwner(
        long id, string name, Type expected)
    {
        var storage = await RetainedStorageAsync();
        var factory = new Factory();
        factory.Discovery.OnRun = arguments => IsInfo(arguments) ? Info((id, name)) : null;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        // Another program's session holds the name under another ID, which is a known cause. An ID that is registered
        // under another name is a conflict that PodWin can't name.
        var error = await Record.ExceptionAsync(() => service.ReconnectAsync(Request, Request, CancellationToken.None));
        Assert.IsType(expected, error);

        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
        Assert.Empty(storage.Rebinds);
        Assert.True(storage.Disposed);
        Assert.Null(service.Lifecycle);
        Assert.False(service.HoldsUnfinishedAttempt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconnectOverRetainedDiskFailsAfterStartWhenRegistrationMissingOrAmbiguous(bool ambiguous)
    {
        var storage = await RetainedStorageAsync();
        var factory = new Factory();
        factory.Discovery.OnRun = arguments => !IsInfo(arguments) ? null : !ambiguous || !factory.Owner.Registered
            ? Info() : Info((77, Request.Name), (78, Request.Name.ToUpperInvariant()));
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.ReconnectAsync(Request, Request, CancellationToken.None));

        Assert.Equal("reconnect", failure.Operation);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.Empty(storage.Rebinds);
        Assert.Null(service.Lifecycle);
        // The started owner stays held (like every other failure path here) until the service releases it.
        Assert.False(factory.Owner.Disposed);
        await service.DisposeAsync();
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
        Assert.Empty(storage.Rebinds);
    }

    [Fact]
    public async Task HelperLeaseRequiresExactConsentAndKeepsOwnerUntilDisposed()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.AcquireHelperLeaseAsync(
                new(lifecycle.Target.Id + 1, lifecycle.Target.Name), CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(10)));

        var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(lifecycle.Target, helper.Target);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.False(factory.Owner.Disposed);
        await helper.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await service.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(factory.Owner.Disposed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task HelperReadsRequireConfirmedRunningEvenAfterUnconfirmedTerminationOrRestart(
        bool terminate, bool restart)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = shortTerminationConfirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        await using var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None);
        if (terminate)
            Assert.Equal(SessionState.Unknown, await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        if (restart)
        {
            factory.Owner.SignalTerminated();
            Assert.Equal(SessionState.Stopped, await lifecycle.ObserveAsync(CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(() => helper.ReadInventoryAsync(CancellationToken.None));
            Assert.Equal(SessionState.Unknown, await lifecycle.StartAsync(lifecycle.Target, CancellationToken.None));
        }

        Assert.Equal(SessionState.Unknown, await lifecycle.ObserveAsync(CancellationToken.None));
        var calls = factory.Discovery.Calls;
        var ownerCalls = factory.Owner.Calls.ToArray();
        RuntimeCapabilityContext context = new(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        Func<Task>[] reads =
        [
            () => helper.ReadInventoryAsync(CancellationToken.None),
            () => helper.ReadLogsAsync(new("id", "name", "image", "running", "", ""), CancellationToken.None),
            () => helper.InspectContainerAsync("container", CancellationToken.None),
            () => helper.InspectImageAsync("image", CancellationToken.None),
            () => helper.ReadVolumesAsync(CancellationToken.None),
            () => helper.InspectVolumeAsync("volume", CancellationToken.None),
            () => helper.ReadNetworksAsync(context, CancellationToken.None),
            () => helper.InspectNetworkAsync("network", context, CancellationToken.None),
            () => helper.InspectNetworksAsync(["network"], context, CancellationToken.None)
        ];
        foreach (var read in reads)
            await Assert.ThrowsAsync<InvalidOperationException>(() => read().WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal(calls, factory.Discovery.Calls);
        Assert.Equal(ownerCalls, factory.Owner.Calls);
        Assert.False(factory.Owner.Disposed);
    }

    [Fact]
    public async Task DisposalDrainsForgottenHelperLeaseAndIsIdempotent()
    {
        var factory = new Factory();
        var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        await service.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(factory.Owner.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            helper.ReadInventoryAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
        await helper.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await service.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(factory.Owner.Disposed);
        Assert.Equal(1, factory.Owner.DisposeCalls);
    }

    [Fact]
    public async Task ShutdownReleasesOutstandingHelperLeaseBeforeOwner()
    {
        var factory = new Factory();
        var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        await new SessionShutdownCoordinator(service).ShutdownAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(factory.Owner.Disposed);
        await helper.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await new SessionShutdownCoordinator(service)
            .ShutdownAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(factory.Owner.Disposed);
    }

    [Fact]
    public async Task HelperLeaseReadAfterShutdownAdmissionIsRejected()
    {
        var factory = new Factory();
        var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        var callCount = factory.Discovery.Arguments.Count;
        await new SessionShutdownCoordinator(service).ShutdownAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            helper.ReadInventoryAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(callCount, factory.Discovery.Arguments.Count);
        await helper.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        await service.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ShutdownClosesAdmissionBeforeReleasingItsGate()
    {
        var storage = new Storage();
        var factory = new Factory();
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        await service.ShutdownAsync(null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));

        Assert.Equal(0, storage.Calls);
        Assert.Null(factory.Settings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposalDrainsActiveAndQueuedHelpersWithoutDeadlock(bool releasingHelper)
    {
        var factory = new Factory();
        var storage = new Storage();
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, default);
        factory.Owner.ObservedState = SessionState.Running;
        await lifecycle.ObserveAsync(default);
        var helper = await service.AcquireHelperLeaseAsync(lifecycle.Target, default);
        var queuedHelper = await service.AcquireHelperLeaseAsync(lifecycle.Target, default);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Discovery.OnRunAsync = async arguments =>
        {
            if (arguments[0] == "--session" && arguments[2] == "container")
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        };
        var read = helper.ReadInventoryAsync(default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var disposal = service.DisposeAsync().AsTask();
        var repeat = service.DisposeAsync().AsTask();
        // Queue after shutdown, while an active read still holds the owner gate.
        var queuedRead = queuedHelper.ReadInventoryAsync(default);
        var helperDisposal = releasingHelper ? helper.DisposeAsync().AsTask() : Task.CompletedTask;
        try
        {
            Assert.False(disposal.IsCompleted);
            Assert.False(repeat.IsCompleted);
            Assert.False(factory.Owner.Disposed);
            Assert.False(storage.Disposed);
        }
        finally { release.TrySetResult(); }
        await read.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.WhenAll(disposal, repeat, helperDisposal).WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => queuedRead);
        await queuedHelper.DisposeAsync();
        await helper.DisposeAsync();
        Assert.Equal(1, factory.Owner.DisposeCalls);
        Assert.True(storage.Disposed);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Fact]
    public async Task ShutdownRequiresExactTargetAndReleasesWithoutDeletingStorage()
    {
        var storage = new Storage();
        var factory = new Factory();
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var shutdown = new SessionShutdownCoordinator(service);
        await Assert.ThrowsAsync<InvalidOperationException>(() => shutdown.ShutdownAsync(null, CancellationToken.None));
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);

        await shutdown.ShutdownAsync(lifecycle.Target, CancellationToken.None);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Fact]
    public async Task ShutdownWithAMismatchedTargetIsRejectedAndDoesNotPoisonALaterCorrectShutdown()
    {
        var storage = new Storage();
        var factory = new Factory();
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var shutdown = new SessionShutdownCoordinator(service);
        RuntimeSession[] mismatches =
        [
            lifecycle.Target with { Name = lifecycle.Target.Name + "-other" },
            lifecycle.Target with { Id = lifecycle.Target.Id + 1 }
        ];
        foreach (var mismatched in mismatches)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => shutdown.ShutdownAsync(mismatched, CancellationToken.None));
            Assert.False(factory.Owner.Disposed);
            Assert.False(storage.Disposed);
        }

        await shutdown.ShutdownAsync(lifecycle.Target, CancellationToken.None);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
        Assert.Equal(["start"], factory.Owner.Calls);
    }

    [Fact]
    public async Task UnconfirmedOwnerQueryReturnsRetainedRequestAndRefusalsDoNotRelease()
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Owner.OnStart = () => throw new IOException("synthetic start failure");
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<SessionOwnerException>(() => service.CreateAsync(Request, Request, CancellationToken.None));

        // The query returns the retained request; Lifecycle remains null.
        Assert.Equal(Request, await service.GetUnconfirmedOwnerRequestAsync(CancellationToken.None));
        Assert.Null(service.Lifecycle);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
        var discoveryCalls = factory.Discovery.Calls;

        // Missing confirmation, changed name/CPU/memory, and a fabricated target each reject.
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ShutdownAsync(null, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ShutdownAsync(null, CancellationToken.None, Request with { Name = "other" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ShutdownAsync(null, CancellationToken.None, Request with { CpuCount = 2 }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ShutdownAsync(null, CancellationToken.None, Request with { MemorySizeInMB = 2048 }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ShutdownAsync(new RuntimeSession(999, "fabricated"), CancellationToken.None));

        // No rejection performs discovery, owner release, or lease release.
        Assert.Equal(discoveryCalls, factory.Discovery.Calls);
        Assert.Equal(0, factory.Owner.DisposeCalls);
        Assert.False(storage.Disposed);

        // A later exact confirmation succeeds.
        await service.ShutdownAsync(null, CancellationToken.None, Request);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task ExactUnknownOwnerConfirmationReleasesOnceAndIsIdempotent()
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Owner.OnStart = () => throw new IOException("synthetic start failure");
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<SessionOwnerException>(() => service.CreateAsync(Request, Request, CancellationToken.None));
        var discoveryCalls = factory.Discovery.Calls;

        // Exact unknown-owner confirmation releases owner and lease once.
        await service.ShutdownAsync(null, CancellationToken.None, Request);
        Assert.Equal(1, factory.Owner.DisposeCalls);
        Assert.True(storage.Disposed);
        Assert.DoesNotContain("terminate", factory.Owner.Calls);
        Assert.Equal(discoveryCalls, factory.Discovery.Calls);
        Assert.Null(await service.GetUnconfirmedOwnerRequestAsync(CancellationToken.None));

        // Repeated shutdown is idempotent.
        await service.ShutdownAsync(null, CancellationToken.None, Request);
        Assert.Equal(1, factory.Owner.DisposeCalls);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task CancellationBeforeShutdownAdmissionReleasesNothing()
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Owner.OnStart = () => throw new IOException("synthetic start failure");
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<SessionOwnerException>(() => service.CreateAsync(Request, Request, CancellationToken.None));
        var discoveryCalls = factory.Discovery.Calls;

        // Cancellation before shutdown admission releases nothing.
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ShutdownAsync(null, canceled.Token, Request));
        Assert.Equal(discoveryCalls, factory.Discovery.Calls);
        Assert.Equal(0, factory.Owner.DisposeCalls);
        Assert.False(storage.Disposed);

        // Subsequent exact consent works.
        await service.ShutdownAsync(null, CancellationToken.None, Request);
        Assert.Equal(1, factory.Owner.DisposeCalls);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task KnownTargetRefusesUnknownRequestConfirmation()
    {
        var storage = new Storage();
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);

        // With a known target, passing only unknown-request confirmation is refused.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ShutdownAsync(null, CancellationToken.None, Request));
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);

        // Ordinary exact-target shutdown still succeeds.
        await service.ShutdownAsync(lifecycle.Target, CancellationToken.None);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task OwnerDisposalFailureRetainsLeaseAndPermitsRetry()
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Owner.OnStart = () => throw new IOException("synthetic start failure");
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<SessionOwnerException>(() => service.CreateAsync(Request, Request, CancellationToken.None));

        // Owner disposal failure retains the lease and does not report success.
        factory.Owner.OnDispose = () => throw new IOException("synthetic release failure");
        await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.ShutdownAsync(null, CancellationToken.None, Request));
        Assert.Equal(1, factory.Owner.DisposeCalls);
        Assert.False(storage.Disposed);
        Assert.Equal(Request, await service.GetUnconfirmedOwnerRequestAsync(CancellationToken.None));

        // Successful retry using the same confirmation releases the lease.
        factory.Owner.OnDispose = null;
        await service.ShutdownAsync(null, CancellationToken.None, Request);
        Assert.Equal(2, factory.Owner.DisposeCalls);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task ConsentMismatchAndCanceledCreationDoNoWork()
    {
        var storage = new Storage();
        var factory = new Factory();
        var runner = new Runner();
        await using var service = new OwnedSessionService(storage, factory, new(runner));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(Request, Request with { MemorySizeInMB = 2048 }, CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(Request, Request, canceled.Token));
        Assert.Equal(0, runner.Calls);
        Assert.Equal(0, storage.Calls);
        Assert.Null(factory.Settings);
    }

    [Theory]
    [InlineData("default", 1, 1024)]
    [InlineData("--session", 1, 1024)]
    [InlineData("podwin", 0, 1024)]
    [InlineData("podwin", 1, 0)]
    public async Task InvalidCreationNeverDispatches(string name, uint cpu, uint memory)
    {
        var storage = new Storage();
        var runner = new Runner();
        await using var service = new OwnedSessionService(storage, new Factory(), new(runner));
        var request = new SessionCreationRequest(name, cpu, memory);
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(request, request, CancellationToken.None));
        Assert.Equal(0, runner.Calls);
        Assert.Equal(0, storage.Calls);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CollisionOrFailedDiscoveryDoesNotAcquireStorage(bool collision, bool fail)
    {
        var storage = new Storage();
        var factory = new Factory();
        var runner = new Runner { Collision = collision, Fail = fail };
        await using var service = new OwnedSessionService(storage, factory, new(runner));
        var error = await Record.ExceptionAsync(() => service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.NotNull(error);
        if (collision) Assert.IsType<SessionNameInUseException>(error);
        Assert.Equal(0, storage.Calls);
        Assert.Null(factory.Settings);
    }

    [Fact]
    public async Task SdkFailurePreservesNumericErrorAndLockUntilExitWithoutRetry()
    {
        var error = new IOException("synthetic", unchecked((int)0x81234567));
        var storage = new Storage();
        var factory = new Factory { Error = error };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.Equal("create", failure.Operation);
        Assert.Equal(error.HResult, failure.NativeHResult);
        Assert.Same(error, failure.InnerException);
        Assert.False(storage.Disposed);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.Equal(1, storage.Calls);
    }

    [Fact]
    public async Task MissingPostCreateRegistrationRetainsOwnerAndRejectsRecreation()
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Discovery.Missing = true;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.Null(service.Lifecycle);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedRegistrationNeverBindsAnotherRegistrationOrRetries(bool partiallyRegistered)
    {
        var storage = new Storage();
        var factory = new Factory();
        var error = new IOException("synthetic start failure", unchecked((int)0x81234569));
        factory.Owner.OnStart = () =>
        {
            factory.Discovery.Collision = true;
            factory.Owner.Registered = partiallyRegistered;
            throw error;
        };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.Equal("start", failure.Operation);
        Assert.Equal(error.HResult, failure.NativeHResult);
        Assert.Equal(1, factory.Discovery.Calls);
        Assert.Null(service.Lifecycle);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.Equal(1, storage.Calls);
    }

    [Fact]
    public async Task CancellationDuringCreationWaitsForOwnerAndDisposalWaitsForDispatch()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new Storage();
        var factory = new Factory();
        factory.Owner.OnStart = () => { entered.SetResult(); release.Wait(); };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        using var cancellation = new CancellationTokenSource();
        var pending = service.CreateAsync(Request, Request, cancellation.Token);
        await entered.Task;
        cancellation.Cancel();
        var disposal = service.DisposeAsync().AsTask();
        try
        {
            Assert.False(pending.IsCompleted);
            Assert.False(disposal.IsCompleted);
            Assert.False(storage.Disposed);
        }
        finally { release.Set(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await disposal;
        Assert.Null(service.Lifecycle);
        Assert.Equal(["start"], factory.Owner.Calls);
        Assert.Equal(1, factory.Discovery.Calls);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
    }

    [Fact]
    public async Task InFlightTerminationCannotReleaseOwnerOrPublishCanceledSuccess()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new Storage();
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        factory.Owner.OnTerminate = () => { entered.SetResult(); release.Wait(); };
        using var cancellation = new CancellationTokenSource();
        var pending = lifecycle.TerminateAsync(lifecycle.Target, cancellation.Token);
        await entered.Task;
        cancellation.Cancel();
        var disposal = service.DisposeAsync().AsTask();
        try
        {
            await Assert.ThrowsAsync<SessionOperationBusyException>(() =>
                lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
            Assert.False(disposal.IsCompleted);
            Assert.False(factory.Owner.Disposed);
            Assert.False(storage.Disposed);
        }
        finally { release.Set(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await disposal;
        Assert.Equal(SessionState.Unknown, lifecycle.State);
        Assert.Equal(["start", "terminate"], factory.Owner.Calls);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
    }

    private static readonly TimeSpan shortTerminationConfirmation = TimeSpan.FromMilliseconds(50);

    [Fact]
    public async Task TerminatedRaisedAfterTerminateReturnsConfirmedStopped()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromSeconds(5),
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        factory.Owner.OnTerminate = () => _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            factory.Owner.SignalTerminated();
        });

        var state = await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(SessionState.Stopped, state);
        Assert.Equal(["start", "terminate"], factory.Owner.Calls);
    }

    [Fact]
    public async Task UnconfirmedTerminationWaitsForConfirmationTimeoutThenReportsUnknown()
    {
        var factory = new Factory();
        var confirmation = TimeSpan.FromMilliseconds(100);
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = confirmation,
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);

        var clock = Stopwatch.StartNew();
        var state = await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        clock.Stop();

        Assert.Equal(SessionState.Unknown, state);
        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(80), $"Returned after {clock.Elapsed}.");
        Assert.Equal(["start", "terminate"], factory.Owner.Calls);
    }

    [Fact]
    public async Task SessionFlowDisplaysStoppedWhenTerminationIsConfirmedWithinWait()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromSeconds(1),
        };
        var flow = CreateFlow(service);
        await flow.CreateAsync(Request, accept, CancellationToken.None);
        factory.Owner.OnTerminate = factory.Owner.SignalTerminated;

        Assert.Equal(SessionLaunchFlowState.Stopped,
            await flow.TerminateAsync(accept, CancellationToken.None));
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Equal(LocalizationTests.English.GetString("OwnedSessionStateStopped"), flow.StatusText);
        Assert.Null(flow.RecoveryText);
        AssertStoppedProjection(flow);
    }

    [Fact]
    public async Task LateTerminationEventAutomaticallyDisplaysStoppedOnCapturedUiContext()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(20),
        };
        var ui = new QueuedContext();
        var flow = CreateFlow(service, ui);
        await flow.CreateAsync(Request, accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await flow.TerminateAsync(accept, CancellationToken.None));
        Assert.Equal(SessionState.Unknown, flow.State);
        var recovery = LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecovery");
        Assert.Equal(recovery, flow.RecoveryText);
        var changes = new List<(string? Name, bool OnUiContext)>();
        flow.PropertyChanged += (_, args) => changes.Add(
            (args.PropertyName, ReferenceEquals(SynchronizationContext.Current, ui)));

        await Task.Run(factory.Owner.SignalTerminated);

        Assert.True(SpinWait.SpinUntil(() => ui.Pending > 0, TimeSpan.FromSeconds(2)));
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, flow.FlowState);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(recovery, flow.RecoveryText);

        ui.Drain();

        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Equal(LocalizationTests.English.GetString("OwnedSessionStateStopped"), flow.StatusText);
        Assert.Null(flow.RecoveryText);
        AssertStoppedProjection(flow);
        Assert.Contains(changes, change => change.Name == nameof(flow.FlowState));
        Assert.Contains(changes, change => change.Name == nameof(flow.State));
        Assert.All(changes, change => Assert.True(change.OnUiContext, change.Name));
    }

    [Fact]
    public async Task CheckStateAfterLateTerminationUsesConfirmedStoppedWithoutDispatch()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(20),
        };
        var flow = CreateFlow(service);
        await flow.CreateAsync(Request, accept, CancellationToken.None);
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await flow.TerminateAsync(accept, CancellationToken.None));
        var recovery = LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecovery");
        Assert.Equal(recovery, flow.RecoveryText);

        factory.Owner.SignalTerminated();
        Assert.Equal(SessionState.Stopped, flow.State);
        var dispatched = factory.Discovery.Calls;

        Assert.Equal(SessionLaunchFlowState.ConsentDeclined,
            await flow.ObserveAsync((_, _) => Task.FromResult(false), CancellationToken.None));
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        Assert.Equal(SessionLaunchFlowState.Stopped,
            await flow.ObserveAsync(accept, CancellationToken.None));
        Assert.Equal(dispatched, factory.Discovery.Calls);
        Assert.Null(flow.RecoveryText);
        AssertStoppedProjection(flow);
    }

    [Fact]
    public async Task SessionLaunchCoordinatorReturnsLateStoppedWithoutDiscoveryOrRead()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(20),
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(SessionState.Unknown,
            await lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));

        factory.Owner.SignalTerminated();
        var dispatched = factory.Discovery.Calls;

        Assert.Equal(SessionState.Stopped,
            await new SessionLaunchCoordinator(service).ObserveAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal(dispatched, factory.Discovery.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopDuringLaunchDisplaysStoppedForTheConfirmedTarget(bool reconnect)
    {
        var storage = new Storage();
        if (reconnect)
            await PrepareRetainedStorageAsync(storage);
        var factory = new Factory();
        factory.Owner.OnStart = factory.Owner.SignalTerminated;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        using var flow = CreateFlow(service);

        var result = reconnect
            ? await flow.ReconnectAsync(Request, accept, CancellationToken.None)
            : await flow.CreateAsync(Request, accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.Stopped, result);
        Assert.Equal(new RuntimeSession(29, Request.Name), flow.Target);
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        Assert.Null(flow.RecoveryText);
        AssertStoppedProjection(flow);
    }

    [Fact]
    public async Task StopAfterFailedCheckStateReadRemainsStopped()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        using var flow = CreateFlow(service);
        await flow.CreateAsync(Request, accept, CancellationToken.None);
        factory.Discovery.OnRun = arguments =>
        {
            if (arguments.Count > 0 && arguments[0] == "--session")
            {
                factory.Owner.SignalTerminated();
                throw new IOException("synthetic read failure");
            }
            return null;
        };

        Assert.Equal(SessionLaunchFlowState.Stopped,
            await flow.ObserveAsync(accept, CancellationToken.None));
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        AssertStoppedProjection(flow);
    }

    [Fact]
    public async Task StopBetweenTerminationWaitTimeoutAndFlowResumeRemainsStopped()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(20),
        };
        var actions = new PausingTerminationActions(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)));
        using var flow = CreateFlow(actions);
        await flow.CreateAsync(Request, accept, CancellationToken.None);

        var pending = flow.TerminateAsync(accept, CancellationToken.None);
        await actions.TerminationReturned.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(pending.IsCompleted);
        factory.Owner.SignalTerminated();
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        actions.Resume();

        Assert.Equal(SessionLaunchFlowState.Stopped, await pending);
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        AssertStoppedProjection(flow);
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("cancel")]
    [InlineData("busy")]
    public async Task StopDuringPendingCheckConsentSurvivesNoOpResolution(string resolution)
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        using var flow = CreateFlow(service);
        await flow.CreateAsync(Request, accept, CancellationToken.None);
        var consent = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var pending = flow.ObserveAsync((_, _) => consent.Task, cancellation.Token);
        Assert.Equal(SessionLaunchFlowState.AwaitingConsent, flow.FlowState);

        factory.Owner.SignalTerminated();
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);

        if (resolution == "cancel")
            cancellation.Cancel();
        if (resolution == "busy")
        {
            Assert.Equal(SessionLaunchFlowState.Busy,
                await flow.ObserveAsync(accept, CancellationToken.None));
            Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        }
        consent.TrySetResult(resolution == "cancel");

        var expected = resolution == "cancel"
            ? SessionLaunchFlowState.Canceled
            : SessionLaunchFlowState.ConsentDeclined;
        Assert.Equal(expected, await pending);
        Assert.Equal(SessionLaunchFlowState.Stopped, flow.FlowState);
        Assert.Equal(SessionState.Stopped, flow.State);
        Assert.Null(flow.RecoveryText);
        AssertStoppedProjection(flow);
    }

    [Fact]
    public async Task DuplicateTerminationSignalsPublishStateChangedOnce()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        await service.CreateAsync(Request, Request, CancellationToken.None);
        var changes = new List<SessionState>();
        service.StateChanged += changes.Add;

        factory.Owner.SignalTerminated();
        factory.Owner.SignalTerminated();

        Assert.Equal([SessionState.Stopped], changes);
    }

    [Fact]
    public async Task DisposedFlowUnsubscribesAndIgnoresAQueuedStop()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery));
        var actions = new TrackingSessionLaunchFlowActions(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)));
        var ui = new QueuedContext();
        var flow = CreateFlow(actions, ui);
        await flow.CreateAsync(Request, accept, CancellationToken.None);
        Assert.Equal(1, actions.Subscriptions);

        await Task.Run(factory.Owner.SignalTerminated);
        Assert.True(SpinWait.SpinUntil(() => ui.Pending > 0, TimeSpan.FromSeconds(2)));
        flow.Dispose();
        Assert.Equal(0, actions.Subscriptions);

        ui.Drain();

        Assert.Equal(SessionLaunchFlowState.ReadyForObservation, flow.FlowState);
        Assert.Equal(SessionState.Unknown, flow.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateStopWithoutAConfirmedTargetKeepsUnknownRecoveryAndOwnerExitConsent(bool reconnect)
    {
        var storage = new Storage();
        if (reconnect)
            await PrepareRetainedStorageAsync(storage);
        var factory = new Factory
        {
            Owner =
            {
                OnStart = () => throw new IOException("synthetic start failure")
            }
        };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        using var flow = CreateFlow(service);

        var result = reconnect
            ? await flow.ReconnectAsync(Request, accept, CancellationToken.None)
            : await flow.CreateAsync(Request, accept, CancellationToken.None);

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, result);
        Assert.Null(flow.Target);
        Assert.Equal(SessionState.Unknown, flow.State);
        // The start failed after PodWin took its storage, so PodWin holds the attempt until it releases the owner.
        var held = LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecoveryHeld");
        Assert.True(service.HoldsUnfinishedAttempt);
        Assert.Equal(held, flow.RecoveryText);

        factory.Owner.SignalTerminated();

        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, flow.FlowState);
        Assert.Equal(SessionState.Unknown, flow.State);
        Assert.Equal(held, flow.RecoveryText);
        Assert.Equal(Request, await service.GetUnconfirmedOwnerRequestAsync(CancellationToken.None));

        await new SessionShutdownCoordinator(service)
            .ShutdownAsync(null, CancellationToken.None, Request);
        Assert.True(factory.Owner.Disposed);
        Assert.True(storage.Disposed);
        Assert.False(service.HoldsUnfinishedAttempt);
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, flow.FlowState);
        // PodWin let go of the attempt, so a check can answer again.
        Assert.Equal(LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecovery"), flow.RecoveryText);
    }

    [Fact]
    public async Task CheckStateAfterUnconfirmedTerminationUsesConsentedRead()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromMilliseconds(20),
        };
        var flow = CreateFlow(service);
        await flow.CreateAsync(Request, accept, CancellationToken.None);
        Assert.Equal(SessionLaunchFlowState.OutcomeUnknown,
            await flow.TerminateAsync(accept, CancellationToken.None));
        var recovery = LocalizationTests.English.GetString("SessionLaunchOutcomeUnknownRecovery");
        Assert.Equal(recovery, flow.RecoveryText);
        var dispatched = factory.Discovery.Calls;

        Assert.Equal(SessionLaunchFlowState.Running,
            await flow.ObserveAsync(accept, CancellationToken.None));

        Assert.True(factory.Discovery.Calls > dispatched);
        Assert.Contains(factory.Discovery.Arguments.Skip(dispatched),
            arguments => arguments.FirstOrDefault() == "--session");
        Assert.Equal(SessionState.Running, flow.State);
        Assert.Null(flow.RecoveryText);
    }

    [Fact]
    public async Task CancellationWhileAwaitingTerminationConfirmationThrowsAndKeepsOwner()
    {
        var factory = new Factory();
        await using var service = new OwnedSessionService(new Storage(), factory, new(factory.Discovery))
        {
            TerminationConfirmationTimeout = TimeSpan.FromSeconds(30),
        };
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        factory.Owner.OnTerminate = () => _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            cancellation.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            lifecycle.TerminateAsync(lifecycle.Target, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(factory.Owner.Disposed);

        factory.Owner.SignalTerminated();
        Assert.Equal(SessionState.Stopped, await lifecycle.ObserveAsync(CancellationToken.None));
        Assert.Equal(["start", "terminate"], factory.Owner.Calls);
    }

    [Fact]
    public async Task TerminationFailureRetainsOwnerStorageAndUnknownState()
    {
        var storage = new Storage();
        var factory = new Factory();
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        var lifecycle = await service.CreateAsync(Request, Request, CancellationToken.None);
        var error = new IOException("synthetic", unchecked((int)0x81234568));
        factory.Owner.OnTerminate = () => throw error;
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() =>
            lifecycle.TerminateAsync(lifecycle.Target, CancellationToken.None));
        Assert.Equal("terminate", failure.Operation);
        Assert.Equal(error.HResult, failure.NativeHResult);
        Assert.False(factory.Owner.Disposed);
        Assert.False(storage.Disposed);
        Assert.Equal(SessionState.Unknown, lifecycle.State);
    }

    [Theory]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.0.2", false)]
    public async Task SandboxScopeUsesTheSandboxClientReviewBeforeAllocatingAnything(string client, bool allowed)
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Discovery.ClientVersion = client;
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery), requireReviewedClient: true);
        if (allowed)
        {
            await service.CreateAsync(Request, Request, CancellationToken.None);
            Assert.Equal(1, storage.Calls);
            return;
        }
        var failure = await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));
        Assert.True(failure.IsPreStorageRefusal);
        Assert.Equal(["The installed runtime client is not reviewed for sandboxes."],
            failure.UnavailableReasons);
        Assert.Equal(0, storage.Calls);
        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
        Assert.Null(service.Lifecycle);
    }

    [Fact]
    public async Task UnqualifiedHostRefusesCreateBeforeAnyStorageIsTouched()
    {
        var storage = new Storage();
        var reasons = new[] { "This Windows build is not reviewed." };
        var factory = new Factory { CapabilityRefusal = new SessionCapabilityUnavailableException(reasons) };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var failure = await Assert.ThrowsAsync<SessionCapabilityUnavailableException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));

        Assert.Equal(reasons, failure.UnavailableReasons);
        Assert.IsNotAssignableFrom<IOException>(failure);
        Assert.IsNotAssignableFrom<SessionOwnerException>(failure);
        Assert.IsNotAssignableFrom<OperationCanceledException>(failure);
        Assert.Equal(0, storage.Calls);
        Assert.Equal(0, storage.OpenCalls);
        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
        Assert.Null(service.Lifecycle);
    }

    [Fact]
    public async Task CapabilityCheckRunsBeforeStorageAndQualifiedCreateIsUnchanged()
    {
        var storage = new Storage();
        var storageCallsAtCheck = -1;
        var factory = new Factory { OnEnsure = () => storageCallsAtCheck = storage.Calls };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        await service.CreateAsync(Request, Request, CancellationToken.None);

        Assert.Equal(1, factory.EnsureCalls);
        Assert.Equal(0, storageCallsAtCheck);
        Assert.Equal(1, storage.Calls);
        Assert.NotNull(factory.Settings);
    }

    [Fact]
    public async Task UnexpectedCapabilityProbeExceptionRefusesCreateBeforeStorageAndOwnerCreation()
    {
        var storage = new Storage();
        var probeFailure = new InvalidOperationException("synthetic probe failure");
        var factory = new Factory { CapabilityRefusal = probeFailure };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(Request, Request, CancellationToken.None));

        Assert.Same(probeFailure, failure);
        Assert.Equal(0, storage.Calls);
        Assert.Equal(0, storage.OpenCalls);
        Assert.Equal(1, factory.EnsureCalls);
        Assert.Null(factory.Settings);
        Assert.Empty(factory.Owner.Calls);
        Assert.Null(service.Lifecycle);
    }

    [Fact]
    public async Task CapabilityRefusalIsReportedAsNotQualifiedNeverAsAnUnknownOutcome()
    {
        var storage = new Storage();
        var factory = new Factory
        {
            CapabilityRefusal = new SessionCapabilityUnavailableException(["Unreviewed build."])
        };
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));

        var outcome = await new SessionLaunchCoordinator(service).CreateAsync(Request, Request, default);

        Assert.Equal(SessionLaunchFailureKind.CapabilityUnavailable, outcome.FailureKind);
        Assert.Contains("Nothing was started or kept", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, storage.Calls);
    }

    [Fact]
    public async Task DefaultOwnedSessionStillCreatesWithPatchFiveClient()
    {
        var storage = new Storage();
        var factory = new Factory();
        factory.Discovery.ClientVersion = "3.0.5";
        await using var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await service.CreateAsync(Request, Request, CancellationToken.None);
        Assert.Equal(1, storage.Calls);
        Assert.NotNull(factory.Settings);
    }

    [Fact]
    public async Task FailedOwnerReleaseDoesNotUnlockStorage()
    {
        var storage = new Storage();
        var factory = new Factory();
        var service = new OwnedSessionService(storage, factory, new(factory.Discovery));
        await service.CreateAsync(Request, Request, CancellationToken.None);
        var error = new IOException("synthetic release failure");
        factory.Owner.OnDispose = () => throw error;
        var failure = await Assert.ThrowsAsync<SessionOwnerException>(() => service.DisposeAsync().AsTask());
        Assert.Equal("release", failure.Operation);
        Assert.Same(error, failure.InnerException);
        Assert.False(storage.Disposed);
        var repeatedFailure = await Assert.ThrowsAsync<SessionOwnerException>(() => service.DisposeAsync().AsTask());
        Assert.Equal("release", repeatedFailure.Operation);
        Assert.Same(error, repeatedFailure.InnerException);
        Assert.False(storage.Disposed);
    }

    private sealed class Runner : ICommandRunner
    {
        public int Calls { get; private set; }
        public long SessionId { get; set; } = 29;
        public List<string[]> Arguments { get; } = [];
        public bool Collision { get; set; }
        public string ClientVersion { get; set; } = "3.0.4";
        public bool Fail { get; init; }
        public bool Missing { get; set; }
        public Owner? Owner { get; init; }
        public Func<IReadOnlyList<string>, CommandResult?>? OnRun { get; set; }
        public Func<IReadOnlyList<string>, Task>? OnRunAsync { get; set; }
        public async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            Arguments.Add(arguments.ToArray());
            if (Calls > 1)
                Assert.True(Owner?.Registered, "Identity discovery must follow successful owner registration.");
            if (OnRunAsync is not null)
                await OnRunAsync(arguments);
            token.ThrowIfCancellationRequested();
            if (OnRun?.Invoke(arguments) is { } result)
                return result;
            if (!arguments.SequenceEqual(["info", "--format", "json"]))
                return new CommandResult(0, "", "");
            var sessions = Collision || (Owner?.Registered == true && !Missing)
                ? $"[{{\"ID\":{SessionId},\"Name\":\"PodWin Direct & exact\"}}]" : "[]";
            var json = "{\"Client\":{\"Version\":\"" + ClientVersion +
                "\"},\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}";
            return new CommandResult(Fail ? 1 : 0, json, "");
        }
    }

    private sealed class Storage : ISessionStorage, ISessionStorageLease
    {
        public int Calls { get; private set; }
        public int OpenCalls { get; private set; }
        public bool Disposed { get; private set; }
        public string StoragePath => "private-storage";
        public RuntimeSession? ExpectedSession { get; private set; }
        public Action? OnOpen { get; set; }
        public Action? OnReady { get; set; }
        public Exception? OpenError { get; set; }
        public Exception? CreateError { get; set; }
        public RetainedSessionProbeResult ProbeResult { get; set; } = RetainedSessionProbeResult.None;
        private SessionCreationRequest? request;
        private bool leaseHeld;
        // Real storage can't answer while PodWin holds its lease: the ownership record is open without sharing.
        public RetainedSessionProbeResult ProbeRetainedSession(SessionCreationRequest request) =>
            leaseHeld ? RetainedSessionProbeResult.Unknown : ProbeResult;
        public ISessionStorageLease CreateNew(SessionCreationRequest request)
        {
            Calls++;
            if (CreateError is not null)
                throw CreateError;
            this.request = request;
            ExpectedSession = null;
            Disposed = false;
            leaseHeld = true;
            return this;
        }
        public ISessionStorageLease OpenExisting(SessionCreationRequest request)
        {
            OpenCalls++;
            if (OpenError is not null)
                throw OpenError;
            if (ExpectedSession is null || this.request != request)
                throw new IOException("No matching retained session exists.");
            Disposed = false;
            leaseHeld = true;
            OnOpen?.Invoke();
            return this;
        }
        public void MarkReady(RuntimeSession session)
        {
            if (request is null || session.Name != request.Name || session.Id < 0)
                throw new IOException("The fixture session does not match the retained request.");
            ExpectedSession = session;
            OnReady?.Invoke();
        }
        public List<RuntimeSession> Rebinds { get; } = [];
        public void Rebind(RuntimeSession session)
        {
            Rebinds.Add(session);
            ExpectedSession = session;
        }
        public void Dispose()
        {
            Disposed = true;
            leaseHeld = false;
        }
    }

    private sealed class Factory : ISessionOwnerFactory
    {
        public Owner Owner { get; } = new();
        public Runner Discovery { get; }
        public Factory() => Discovery = new() { Owner = Owner };
        public (SessionCreationRequest, string)? Settings { get; private set; }
        public Exception? Error { get; init; }
        public Action? OnCreate { get; init; }
        public Exception? CapabilityRefusal { get; init; }
        public Action? OnEnsure { get; init; }
        public int EnsureCalls { get; private set; }
        public void EnsureCreateCapability()
        {
            EnsureCalls++;
            OnEnsure?.Invoke();
            if (CapabilityRefusal is not null) throw CapabilityRefusal;
        }
        public ISessionOwner Create(SessionCreationRequest request, string path)
        {
            Settings = (request, path);
            OnCreate?.Invoke();
            if (Error is not null) throw Error;
            return Owner;
        }
    }

    private sealed class Owner : ISessionOwner, IImagePullOwner, IContainerRunOwner, IImageTagRoute
    {
        public event Action? Terminated;
        public bool Registered { get; set; }
        public List<string> Calls { get; } = [];
        public bool Disposed { get; private set; }
        public int DisposeCalls { get; private set; }
        public Action? OnStart { get; set; }
        public Action? OnTerminate { get; set; }
        public Action? OnDispose { get; set; }
        public Action? OnObserve { get; set; }
        public Func<Task>? OnPullAsync { get; set; }
        public Func<CancellationToken, Task>? OnPullTokenAsync { get; set; }
        public Func<CancellationToken, Task<OrdinaryContainerRunResult>>? OnRunAsync { get; set; }
        public int RunCalls { get; private set; }
        public bool OffersTagRoute { get; set; } = true;
        public List<(RuntimeSession Target, string ImageId, string Reference)> Tags { get; } = [];
        public Func<CancellationToken, Task>? OnTagAsync { get; set; }
        public Exception? TagFailureAfterSending { get; set; }
        public SessionState ObservedState { get; set; }
        public IImageTagOwner? CreateImageTagOwner(RuntimeSession target) =>
            OffersTagRoute ? new TagOwner(this, target) : null;
        private sealed class TagOwner(Owner owner, RuntimeSession target) : IImageTagOwner
        {
            public RuntimeSession Target => target;
            public async Task<ImageMutationPortResult> TagImageAsync(
                string exactImageId, string targetReference, CancellationToken token)
            {
                owner.Calls.Add("tag");
                owner.Tags.Add((target, exactImageId, targetReference));
                if (owner.OnTagAsync is not null)
                    await owner.OnTagAsync(token);
                if (owner.TagFailureAfterSending is not null)
                    throw owner.TagFailureAfterSending;
                return new(ImageMutationItemStatus.Succeeded);
            }
        }
        public void Start()
        {
            Calls.Add("start");
            OnStart?.Invoke();
            Registered = true;
        }
        public SessionState ObserveState() { OnObserve?.Invoke(); return ObservedState; }
        public void Terminate() { Calls.Add("terminate"); OnTerminate?.Invoke(); }
        public async Task PullImageAsync(
            ImagePullRequest request, IProgress<ImagePullProgress> progress, CancellationToken token)
        {
            Calls.Add("pull");
            if (OnPullAsync is not null)
                await OnPullAsync();
            if (OnPullTokenAsync is not null)
                await OnPullTokenAsync(token);
        }
        public async Task<OrdinaryContainerRunResult> RunContainerAsync(
            OrdinaryContainerRunPlan plan, CancellationToken token)
        {
            Calls.Add("run");
            RunCalls++;
            return OnRunAsync is null
                ? RunResult(OrdinaryContainerRunOutcome.Running)
                : await OnRunAsync(token);
        }
        public void Dispose() { DisposeCalls++; OnDispose?.Invoke(); Disposed = true; }
        public void SignalTerminated() => Terminated?.Invoke();
    }

    private static OrdinaryContainerRunPlan RunPlan(RuntimeSession target) =>
        new(target, "synthetic/run:latest",
            "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "run-264", [], null);

    private static OrdinaryContainerRunResult RunResult(OrdinaryContainerRunOutcome outcome) =>
        new(outcome, OrdinaryContainerRunFailure.None, "created-264",
            outcome == OrdinaryContainerRunOutcome.ExitedQuickly ? 3 : null, null);

    private sealed class NoRunFactory : ISessionOwnerFactory
    {
        public NoRunOwner Owner { get; } = new();
        public NoRunRunner Discovery { get; } = new();
        public ISessionOwner Create(SessionCreationRequest request, string storagePath)
        {
            Owner.Registered = true;
            Discovery.Registered = true;
            return Owner;
        }
    }

    private sealed class NoRunOwner : ISessionOwner
    {
        public event Action? Terminated
        {
            add { }
            remove { }
        }
        public bool Registered { get; set; }
        public List<string> Calls { get; } = [];
        public void Start() { Calls.Add("start"); Registered = true; }
        public void Terminate() => Calls.Add("terminate");
        public void Dispose() => Calls.Add("dispose");
    }

    private sealed class NoRunRunner : ICommandRunner
    {
        public bool Registered { get; set; }
        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!arguments.SequenceEqual(["info", "--format", "json"]))
                return Task.FromResult(new CommandResult(0, "", ""));
            var sessions = Registered
                ? "[{\"ID\":29,\"Name\":\"PodWin Direct & exact\"}]"
                : "[]";
            return Task.FromResult(new CommandResult(0,
                "{\"Client\":{\"Version\":\"3.0.4\"}," +
                "\"Server\":{\"SessionManagerVersion\":\"3.0.3\",\"Sessions\":" + sessions + "}}",
                ""));
        }
    }

    private static readonly Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> accept =
        (_, _) => Task.FromResult(true);

    private static SessionLaunchFlowViewModel CreateFlow(
        OwnedSessionService service, SynchronizationContext? context = null)
        => CreateFlow(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)), context);

    private static SessionLaunchFlowViewModel CreateFlow(
        ISessionLaunchFlowActions actions, SynchronizationContext? context = null)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            return new SessionLaunchFlowViewModel(
                actions, LocalizationTests.English, PodWinChannelCapabilities.Direct);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private sealed class PausingTerminationActions(ISessionLaunchFlowActions actions)
        : ISessionLaunchFlowActions
    {
        private readonly TaskCompletionSource resume = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public event Action<SessionState>? StateChanged
        {
            add => actions.StateChanged += value;
            remove => actions.StateChanged -= value;
        }

        public TaskCompletionSource TerminationReturned { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        public RuntimeSession? Target => actions.Target;
        public SessionState State => actions.State;
        public bool HoldsUnfinishedAttempt => actions.HoldsUnfinishedAttempt;

        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest request,
            SessionCreationRequest? confirmedRequest,
            CancellationToken cancellationToken) =>
            actions.CreateAsync(request, confirmedRequest, cancellationToken);

        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest request,
            SessionCreationRequest? confirmedRequest,
            CancellationToken cancellationToken) =>
            actions.ReconnectAsync(request, confirmedRequest, cancellationToken);

        public Task<SessionState> ObserveAsync(
            RuntimeSession? confirmedTarget, CancellationToken cancellationToken) =>
            actions.ObserveAsync(confirmedTarget, cancellationToken);

        public async Task<SessionState> TerminateAsync(
            RuntimeSession? confirmedTarget, CancellationToken cancellationToken)
        {
            var state = await actions.TerminateAsync(confirmedTarget, cancellationToken);
            TerminationReturned.TrySetResult();
            await resume.Task.WaitAsync(cancellationToken);
            return state;
        }

        public void Resume() => resume.TrySetResult();
    }

    private sealed class TrackingSessionLaunchFlowActions(ISessionLaunchFlowActions actions)
        : ISessionLaunchFlowActions
    {
        public int Subscriptions { get; private set; }

        public event Action<SessionState>? StateChanged
        {
            add
            {
                actions.StateChanged += value;
                Subscriptions++;
            }
            remove
            {
                actions.StateChanged -= value;
                Subscriptions--;
            }
        }

        public RuntimeSession? Target => actions.Target;
        public SessionState State => actions.State;
        public bool HoldsUnfinishedAttempt => actions.HoldsUnfinishedAttempt;
        public Task<SessionLaunchOutcome> CreateAsync(
            SessionCreationRequest request,
            SessionCreationRequest? confirmedRequest,
            CancellationToken cancellationToken) =>
            actions.CreateAsync(request, confirmedRequest, cancellationToken);
        public Task<SessionLaunchOutcome> ReconnectAsync(
            SessionCreationRequest request,
            SessionCreationRequest? confirmedRequest,
            CancellationToken cancellationToken) =>
            actions.ReconnectAsync(request, confirmedRequest, cancellationToken);
        public Task<SessionState> ObserveAsync(
            RuntimeSession? confirmedTarget, CancellationToken cancellationToken) =>
            actions.ObserveAsync(confirmedTarget, cancellationToken);
        public Task<SessionState> TerminateAsync(
            RuntimeSession? confirmedTarget, CancellationToken cancellationToken) =>
            actions.TerminateAsync(confirmedTarget, cancellationToken);
    }

    private static void AssertStoppedProjection(SessionLaunchFlowViewModel flow)
    {
        var input = new SessionStatusInput(
            ConnectedSessionName: null,
            ConnectedIsOwned: false,
            Inventory: ContainerInventoryState.Ready,
            SelectedSessionName: null,
            HasOwnedTarget: flow.Target is not null,
            OwnedState: flow.State,
            OwnedOperation: SessionStatusOperation.None,
            OwnedOutcomeUnknown: flow.FlowState == SessionLaunchFlowState.OutcomeUnknown,
            OwnedFlowFailed: flow.FlowState == SessionLaunchFlowState.Failed,
            DiscoveryInProgress: false,
            DiscoveryFailed: false,
            RuntimeReady: true,
            HasSuccessfulDiscovery: true,
            OwnedSessionsSupported: true);
        Assert.Equal(LocalizationTests.English.GetString("SessionStatusStopped"),
            SessionStatusViewModel.Calculate(input, LocalizationTests.English).Text);
        Assert.Equal(LocalizationTests.English.GetString("SessionFlyoutBadgeDetachedStopped"),
            SessionFlyoutState.Calculate(input, LocalizationTests.English).Badge.Text);
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> callbacks = [];

        public int Pending => callbacks.Count;

        public override void Post(SendOrPostCallback d, object? state) => callbacks.Enqueue((d, state));

        public void Drain()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (callbacks.TryDequeue(out var callback))
                    callback.Callback(callback.State);
            }
            finally { SetSynchronizationContext(previous); }
        }
    }

    private sealed class DefaultObservationOwner : ISessionOwner
    {
        public event Action? Terminated { add { } remove { } }
        public void Start() { }
        public void Terminate() { }
        public void Dispose() { }
    }
}
