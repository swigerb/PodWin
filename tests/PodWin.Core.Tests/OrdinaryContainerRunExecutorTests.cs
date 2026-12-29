using System.Collections.Immutable;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class OrdinaryContainerRunExecutorTests
{
    private const string digest = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string imageReference = "synthetic/run:latest";
    private static readonly OrdinaryContainerRunPlan plan =
        new(new(7, "owned"), imageReference, "sha256:" + digest, "run-264",
            ImmutableArray.Create("sh", "-c", "echo literal"), new("127.0.0.1", 8080, 80));

    [Fact]
    public async Task NotQualifiedRefusesBeforeNativeFactory()
    {
        var factories = 0;
        var result = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.NotQualified,
            () => { factories++; throw new InvalidOperationException(); },
            new AdvancingTimeProvider(), default);

        Assert.Equal(OrdinaryContainerRunOutcome.NotQualified, result.Outcome);
        Assert.Equal(0, factories);
    }

    [Fact]
    public void ProductionQualificationIsEnabled()
    {
        Assert.Equal(OrdinaryRunQualification.Qualified, OrdinaryRunRelease.Production);
    }

    [Theory]
    [InlineData("missing", OrdinaryContainerRunFailure.ImageMissing)]
    [InlineData("mixed-case", OrdinaryContainerRunFailure.ImageMissing)]
    [InlineData("digest", OrdinaryContainerRunFailure.ImageChanged)]
    [InlineData("duplicate", OrdinaryContainerRunFailure.ImageChanged)]
    public async Task ImageMustMatchExactlyWithoutMutationOrFallback(
        string scenario, OrdinaryContainerRunFailure failure)
    {
        var native = new FakeSession(scenario switch
        {
            "missing" => [new("other/run:latest", digest)],
            "mixed-case" => [new("Synthetic/Run:Latest", digest)],
            "digest" => [new(imageReference, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")],
            _ => [new(imageReference, digest), new(imageReference, digest)]
        });

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.ImageChanged, result.Outcome);
        Assert.Equal(failure, result.Failure);
        Assert.Equal(["capability", "list"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task ListImagesFailureIsARefusalNotAnImageChange()
    {
        var native = new FakeSession([new(imageReference, digest)])
        {
            OnList = () => throw new InvalidOperationException("private list text") { HResult = -2147467259 }
        };

        var result = await RunAsync(native);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Refused,
                OrdinaryContainerRunFailure.Unclassified,
                null, null, -2147467259) { FailedStep = OrdinaryContainerRunStep.ListImages },
            result);
        Assert.Equal(["capability", "list"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task UnavailableCapabilityReturnsRefusedWithoutMutation()
    {
        var native = new FakeSession([new(imageReference, digest)]) { Capability = false };

        var result = await RunAsync(native);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Refused,
                OrdinaryContainerRunFailure.CapabilityUnavailable,
                null, null, null),
            result);
        Assert.Equal(["capability"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task PreCanceledTokenNeverInvokesNative()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var factories = 0;

        var result = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified,
            () => { factories++; throw new InvalidOperationException(); },
            new AdvancingTimeProvider(), cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, result.Outcome);
        Assert.Equal(0, factories);
    }

    [Fact]
    public async Task CancellationAtLastPreDispatchCheckPreventsCreate()
    {
        using var cancellation = new CancellationTokenSource();
        var native = new FakeSession([new(imageReference, digest)])
        {
            OnList = cancellation.Cancel
        };

        var result = await RunAsync(native, cancellationToken: cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, result.Outcome);
        Assert.Equal(["capability", "list"], native.Calls);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task CancellationAfterCreateStillStartsObservesAndReturnsResult()
    {
        using var cancellation = new CancellationTokenSource();
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = elapsed => elapsed >= TimeSpan.FromSeconds(1)
                ? new(OrdinaryNativeState.Exited, 0)
                : new(OrdinaryNativeState.Running, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container)
        {
            OnCreate = cancellation.Cancel
        };

        var result = await RunAsync(native, cancellationToken: cancellation.Token);

        Assert.Equal(OrdinaryContainerRunOutcome.ExitedQuickly, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["capability", "list", "create", "start", "observe", "observe", "observe", "observe"],
            native.Calls);
        Assert.Equal(1, native.CreateCalls);
        Assert.Equal(1, container.StartCalls);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task StartPortConflictReportsPartialOutcomeWithoutDelete()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            StartError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.PortConflict, unchecked((int)0x80070020))
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.CreatedStartFailed, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.PortConflict, result.Failure);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(unchecked((int)0x80070020), result.NativeHResult);
        Assert.Equal(OrdinaryContainerRunStep.Start, result.FailedStep);
        Assert.Equal(["capability", "list", "create", "start"], native.Calls);
        Assert.DoesNotContain("delete", native.Calls);
        Assert.DoesNotContain("stop", native.Calls);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task UnclassifiedCreateExceptionIsUnknownNotCreateFailed()
    {
        var native = new FakeSession([new(imageReference, digest)])
        {
            CreateError = new IOException("private native message")
        };

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.Unclassified, result.Failure);
        Assert.Equal(native.CreateError.HResult, result.NativeHResult);
        Assert.Null(result.ContainerId);
        Assert.DoesNotContain("private native message", result.ToString(), StringComparison.Ordinal);
        Assert.Equal(["capability", "list", "create"], native.Calls);
        Assert.Equal(1, native.CreateCalls);
    }

    [Fact]
    public async Task SessionLostDuringCreateIsUnknownAndNeverRetried()
    {
        var native = new FakeSession([new(imageReference, digest)])
        {
            CreateError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.SessionLost, unchecked((int)0x800706BA))
        };

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionLost, result.Failure);
        Assert.Equal(unchecked((int)0x800706BA), result.NativeHResult);
        Assert.Null(result.ContainerId);
        Assert.Equal(["capability", "list", "create"], native.Calls);
        Assert.Equal(1, native.CreateCalls);
    }

    [Fact]
    public async Task SessionLostDuringStartIsUnknownWithCreatedId()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            StartError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.SessionLost, unchecked((int)0x800706BA))
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionLost, result.Failure);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(1, native.CreateCalls);
        Assert.Equal(1, container.StartCalls);
        Assert.Equal(1, container.DisposeCalls);
        Assert.DoesNotContain("delete", native.Calls);
    }

    [Fact]
    public async Task ClassifiedCreateFailureReportsHResultWithoutNativeMessage()
    {
        var native = new FakeSession([new(imageReference, digest)])
        {
            CreateError = new OrdinaryRunNativeException(
                OrdinaryContainerRunFailure.NameConflict, unchecked((int)0x800700B7))
        };

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.CreateFailed, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.NameConflict, result.Failure);
        Assert.Equal(unchecked((int)0x800700B7), result.NativeHResult);
        Assert.Equal(OrdinaryContainerRunStep.Create, result.FailedStep);
        Assert.Equal(["capability", "list", "create"], native.Calls);
        Assert.Equal(1, native.CreateCalls);
    }

    [Fact]
    public async Task AFailureToWatchTheContainerNamesThatStep()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = _ => throw new IOException("private native message")
        };

        var result = await RunAsync(new FakeSession([new(imageReference, digest)], container));

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunStep.Observe, result.FailedStep);
        Assert.Equal(container.Id, result.ContainerId);
    }

    [Theory]
    [InlineData(OrdinaryNativeState.Running, OrdinaryContainerRunOutcome.Running)]
    [InlineData(OrdinaryNativeState.Created, OrdinaryContainerRunOutcome.Unknown)]
    [InlineData(OrdinaryNativeState.Deleted, OrdinaryContainerRunOutcome.Unknown)]
    [InlineData(OrdinaryNativeState.Unknown, OrdinaryContainerRunOutcome.Unknown)]
    public async Task ObservationAtBoundedDeadlineReportsFinalState(
        OrdinaryNativeState state, OrdinaryContainerRunOutcome outcome)
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = _ => new(state, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(
            new OrdinaryNativeCreateSpec(
                plan.ImageReference, plan.Name, plan.Command, plan.Port),
            native.CreatedSpec);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(TimeSpan.FromSeconds(2), native.Clock.Elapsed);
        Assert.Equal(8, container.ObserveCalls);
        Assert.Equal(1, native.CreateCalls);
        Assert.Equal(1, container.StartCalls);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task EveryPlannedPortReachesTheRouteInTheOrderOfTheForm()
    {
        var ports = ImmutableArray.Create(
            new OrdinaryRunPort("127.0.0.1", 8080, 80), new OrdinaryRunPort("127.0.0.1", 5432, 5432));
        var manyPorts = new OrdinaryContainerRunPlan(
            plan.Target, imageReference, "sha256:" + digest, "run-337", ImmutableArray<string>.Empty, ports);
        var native = new FakeSession([new(imageReference, digest)]);

        var result = await OrdinaryContainerRunExecutor.RunAsync(
            manyPorts, OrdinaryRunQualification.Qualified, () => native, native.Clock, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(ports, native.CreatedSpec!.Ports);
        Assert.Equal(ports[0], native.CreatedSpec.Port);
        Assert.Equal(OrdinaryRunRoute.Sdk, native.CreatedSpec.Route);
    }

    [Theory]
    [MemberData(nameof(DeadlineJumps))]
    public async Task ObservationClockJumpPastDeadlineCompletesWithCreatedId(TimeSpan jump)
    {
        var container = new FakeContainer(new AdvancingTimeProvider());
        var native = new FakeSession([new(imageReference, digest)], container);
        container.OnObserve = elapsed =>
        {
            if (elapsed >= TimeSpan.FromMilliseconds(1750))
                native.Clock.JumpOnFollowingRead(jump);
            return new(OrdinaryNativeState.Running, null);
        };

        var result = await RunAsync(native).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(8, container.ObserveCalls);
    }

    public static TheoryData<TimeSpan> DeadlineJumps => new(
    [
        TimeSpan.FromMilliseconds(260),
        TimeSpan.FromTicks(2_515_000),
        TimeSpan.FromSeconds(5)
    ]);

    [Fact]
    public async Task ExitAtOneSecondReturnsExitCode()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = elapsed => elapsed >= TimeSpan.FromSeconds(1)
                ? new(OrdinaryNativeState.Exited, 3)
                : new(OrdinaryNativeState.Running, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.ExitedQuickly,
                OrdinaryContainerRunFailure.None,
                container.Id, 3, null),
            result);
        Assert.Equal(TimeSpan.FromSeconds(1), native.Clock.Elapsed);
    }

    [Fact]
    public async Task AnExitWithoutACodeIsReportedAsAnExitAndNeverAsUnknown()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            OnObserve = elapsed => elapsed >= TimeSpan.FromMilliseconds(250)
                ? new(OrdinaryNativeState.Exited, null)
                : new(OrdinaryNativeState.Running, null)
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, container.Id, null, null),
            result);
    }

    [Fact]
    public async Task ObservationFailureIsUnknownAndDisposesHandle()
    {
        var container = new FakeContainer(new AdvancingTimeProvider())
        {
            ObserveError = new InvalidOperationException("private observation text")
        };
        var native = new FakeSession([new(imageReference, digest)], container);

        var result = await RunAsync(native);

        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.Unclassified, result.Failure);
        Assert.Equal(container.Id, result.ContainerId);
        Assert.Equal(1, container.DisposeCalls);
    }

    [Fact]
    public async Task EachSharedFolderIsCheckedAgainRightBeforeTheContainerIsCreated()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls);
        var mounts = new OrdinaryRunMount[]
        {
            new(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true),
            new(OrdinaryRunMountKind.Volume, "data", "/data", false),
            new(OrdinaryRunMountKind.WindowsFolder, @"C:\two", "/two", false)
        };

        var result = await RunAsync(native, runPlan: MountPlan(mounts), folders: folders);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(["capability", "list", @"check:C:\one", @"check:C:\two", "create", "start"], native.Calls.Take(6));
        Assert.Equal(mounts, native.CreatedSpec!.Mounts.ToArray());
    }

    [Theory]
    [InlineData(RunFolderProblem.Missing)]
    [InlineData(RunFolderProblem.Link)]
    [InlineData(RunFolderProblem.Protected)]
    [InlineData(RunFolderProblem.Unreadable)]
    public async Task AFolderThatChangedAfterTheReviewStopsTheRunBeforeAnythingIsCreated(RunFolderProblem problem)
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls, path => path == @"C:\two" ? problem : RunFolderProblem.None);

        var result = await RunAsync(native, runPlan: MountPlan(
            new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true),
            new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\two", "/two", true)), folders: folders);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.MountRefused, null, null, null),
            result);
        Assert.Equal(0, native.CreateCalls);
        Assert.DoesNotContain("create", native.Calls);
    }

    [Fact]
    public async Task AFolderThatNowResolvesToAnotherPathThanTheReviewShowedStopsTheRunBeforeAnythingIsCreated()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls, realPath: path => path == @"C:\two" ? @"C:\somewhere\else" : path);

        var result = await RunAsync(native, runPlan: MountPlan(
            new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true),
            new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\two", "/two", true)), folders: folders);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.MountRefused, null, null, null),
            result);
        Assert.Equal(0, native.CreateCalls);
        Assert.DoesNotContain("create", native.Calls);
    }

    [Fact]
    public async Task TheFoldersThatAreCreatedAreTheReviewedRealPathsAndNothingElse()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls);
        var mounts = new OrdinaryRunMount[]
        {
            new(OrdinaryRunMountKind.WindowsFolder, @"C:\Program Files\app", "/app", true)
        };

        var result = await RunAsync(native, runPlan: MountPlan(mounts), folders: folders);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(@"C:\Program Files\app", Assert.Single(native.CreatedSpec!.Mounts).Source);
        Assert.Contains(@"check:C:\Program Files\app", native.Calls);
    }

    [Fact]
    public async Task ASharedFolderWithNothingToCheckItIsNeverCreated()
    {
        var native = new FakeSession([new(imageReference, digest)]);

        var result = await RunAsync(native, runPlan: MountPlan(
            new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true)));

        Assert.Equal(OrdinaryContainerRunFailure.MountRefused, result.Failure);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task ACheckerThatThrowsRefusesTheRunLikeAFailedCheck()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls, _ => throw new IOException("private folder text"));

        var result = await RunAsync(native, runPlan: MountPlan(
            new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true)), folders: folders);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.MountRefused, result.Failure);
        Assert.Equal(0, native.CreateCalls);
    }

    [Fact]
    public async Task VolumesAndARunWithoutMountsNeedNoFolderCheck()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls);

        var volumes = await RunAsync(native, runPlan: MountPlan(
            new OrdinaryRunMount(OrdinaryRunMountKind.Volume, "data", "/data", false)), folders: folders);
        var none = await RunAsync(new FakeSession([new(imageReference, digest)]), folders: folders);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, volumes.Outcome);
        Assert.Equal(OrdinaryContainerRunOutcome.Running, none.Outcome);
        Assert.DoesNotContain(native.Calls, call => call.StartsWith("check:", StringComparison.Ordinal));
        Assert.Equal(1, native.CreateCalls);
    }

    // ---- the ports are asked about again right before the container is created ---------------------------------------------

    [Fact]
    public async Task APortThatIsNowInUseStopsTheRunBeforeAnythingIsCreated()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var ports = new RecordingPorts(native.Calls, new HostPortSnapshot([8081]));

        var result = await RunAsync(native, runPlan: PortPlan([8080, 8081]), ports: ports);

        Assert.Equal(
            new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.PortRefused, null, null, null),
            result);
        Assert.Equal(0, native.CreateCalls);
        Assert.DoesNotContain("create", native.Calls);
    }

    [Fact]
    public async Task APortThatWindowsNowReservesStopsTheRunBeforeAnythingIsCreated()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var ports = new RecordingPorts(
            native.Calls, new HostPortSnapshot([], port => port == 8081 ? HostPortState.Reserved : HostPortState.Free));

        var result = await RunAsync(native, runPlan: PortPlan([8080, 8081]), ports: ports);

        Assert.Equal(OrdinaryContainerRunOutcome.Refused, result.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.PortRefused, result.Failure);
        Assert.Equal(0, native.CreateCalls);
    }

    [Theory]
    [InlineData("unreadable")]
    [InlineData("unknown")]
    [InlineData("throws")]
    public async Task APortThatCannotBeCheckedNowDoesNotStopTheRunBecauseItWasNotKnownToBeTakenAtTheReviewEither(string how)
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var ports = how switch
        {
            "unreadable" => new RecordingPorts(native.Calls, HostPortSnapshot.Unknown),
            "unknown" => new RecordingPorts(native.Calls, new HostPortSnapshot([], _ => HostPortState.Unknown)),
            _ => new RecordingPorts(native.Calls, failure: new InvalidOperationException("the table broke"))
        };

        var result = await RunAsync(native, runPlan: PortPlan([8080]), ports: ports);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(1, native.CreateCalls);
        Assert.Contains("ports", native.Calls);
    }

    [Fact]
    public async Task ThePortsAreAskedAboutAfterTheFoldersAndRightBeforeTheCreate()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls);
        var ports = new RecordingPorts(native.Calls);
        var reviewed = PortPlan([8080], new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true));

        var result = await RunAsync(native, runPlan: reviewed, folders: folders, ports: ports);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.Equal(["capability", "list", @"check:C:\one", "ports", "create"], native.Calls.Take(5));
    }

    [Fact]
    public async Task AFolderThatStopsTheRunIsDecidedBeforeThePortsAreRead()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var folders = new RecordingFolders(native.Calls, _ => RunFolderProblem.Missing);
        var ports = new RecordingPorts(native.Calls);
        var reviewed = PortPlan([8080], new OrdinaryRunMount(OrdinaryRunMountKind.WindowsFolder, @"C:\one", "/one", true));

        var result = await RunAsync(native, runPlan: reviewed, folders: folders, ports: ports);

        Assert.Equal(OrdinaryContainerRunFailure.MountRefused, result.Failure);
        Assert.DoesNotContain("ports", native.Calls);
    }

    [Fact]
    public async Task ARunWithoutPublishedPortsNeverReadsThePorts()
    {
        var native = new FakeSession([new(imageReference, digest)]);
        var ports = new RecordingPorts(native.Calls, new HostPortSnapshot([8080]));

        var result = await RunAsync(native, runPlan: PortPlan([]), ports: ports);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.DoesNotContain("ports", native.Calls);
    }

    private static OrdinaryContainerRunPlan PortPlan(int[] hostPorts, params OrdinaryRunMount[] mounts) =>
        new(new(7, "owned"), imageReference, "sha256:" + digest, "run-337", ImmutableArray<string>.Empty,
            [.. hostPorts.Select(port => new OrdinaryRunPort("127.0.0.1", port, 80))], mounts: [.. mounts]);

    private sealed class RecordingPorts(
        List<string> calls, HostPortSnapshot? snapshot = null, Exception? failure = null) : IHostPortReader
    {
        public HostPortSnapshot Read()
        {
            calls.Add("ports");
            return failure is null ? snapshot ?? new HostPortSnapshot([]) : throw failure;
        }
    }

    private static OrdinaryContainerRunPlan MountPlan(params OrdinaryRunMount[] mounts) =>
        new(new(7, "owned"), imageReference, "sha256:" + digest, "run-337", ImmutableArray<string>.Empty,
            ImmutableArray<OrdinaryRunPort>.Empty, mounts: [.. mounts]);

    private sealed class RecordingFolders(
        List<string> calls,
        Func<string, RunFolderProblem>? answer = null,
        Func<string, string>? realPath = null) : IRunFolderChecker
    {
        public RunFolderCheck Check(string path)
        {
            calls.Add("check:" + path);
            var problem = answer?.Invoke(path) ?? RunFolderProblem.None;
            return problem == RunFolderProblem.None && realPath is not null
                ? RunFolderCheck.Shareable(realPath(path))
                : RunFormFixtures.FolderAnswer(problem, path);
        }
    }

    private static Task<OrdinaryContainerRunResult> RunAsync(
        FakeSession native,
        TimeProvider? timeProvider = null,
        OrdinaryContainerRunPlan? runPlan = null,
        IRunFolderChecker? folders = null,
        IHostPortReader? ports = null,
        CancellationToken cancellationToken = default) =>
        OrdinaryContainerRunExecutor.RunAsync(
            runPlan ?? plan,
            OrdinaryRunQualification.Qualified,
            () => native,
            timeProvider ?? native.Clock,
            cancellationToken,
            folders,
            ports);

    private sealed class FakeSession(
        IReadOnlyList<OrdinaryNativeImage> images,
        FakeContainer? container = null) : IOrdinaryRunNativeSession
    {
        public AdvancingTimeProvider Clock { get; } = new();
        public FakeContainer Container { get; } = container ?? new(new AdvancingTimeProvider());
        public bool Capability { get; set; } = true;
        public int CreateCalls { get; private set; }
        public OrdinaryNativeCreateSpec? CreatedSpec { get; private set; }
        public Exception? CreateError { get; set; }
        public Action? OnList { get; set; }
        public Action? OnCreate { get; set; }
        public List<string> Calls { get; } = [];

        public bool IsCapabilityAvailable()
        {
            Calls.Add("capability");
            return Capability;
        }

        public IReadOnlyList<OrdinaryNativeImage> ListImages()
        {
            Calls.Add("list");
            OnList?.Invoke();
            return images;
        }

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
        {
            Calls.Add("create");
            CreateCalls++;
            CreatedSpec = spec;
            OnCreate?.Invoke();
            if (CreateError is not null)
                throw CreateError;
            Container.Attach(Calls);
            Container.Attach(Clock);
            return Container;
        }
    }

    private sealed class FakeContainer(AdvancingTimeProvider clock) : IOrdinaryRunNativeContainer
    {
        private List<string>? calls;
        private AdvancingTimeProvider clock = clock;
        private TimeSpan? startedAt;
        public string Id => "created-264";
        public int StartCalls { get; private set; }
        public int ObserveCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public Exception? StartError { get; set; }
        public Exception? ObserveError { get; set; }
        public Func<TimeSpan, OrdinaryNativeObservation>? OnObserve { get; set; }

        public void Attach(List<string> value) => calls = value;
        public void Attach(AdvancingTimeProvider value) => clock = value;

        public void Start()
        {
            calls?.Add("start");
            StartCalls++;
            startedAt = clock.Elapsed;
            if (StartError is not null)
                throw StartError;
        }

        public OrdinaryNativeObservation Observe()
        {
            calls?.Add("observe");
            ObserveCalls++;
            if (ObserveError is not null)
                throw ObserveError;
            return OnObserve?.Invoke(clock.Elapsed - (startedAt ?? TimeSpan.Zero))
                ?? new(OrdinaryNativeState.Running, null);
        }

        public void Dispose() => DisposeCalls++;
    }

    private sealed class AdvancingTimeProvider : TimeProvider
    {
        private long timestamp;
        private TimeSpan? pendingJump;
        private int readsBeforeJump;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp()
        {
            var current = Volatile.Read(ref timestamp);
            var jump = pendingJump;
            if (jump is not null && readsBeforeJump-- == 0)
            {
                Interlocked.Add(ref timestamp, jump.Value.Ticks);
                pendingJump = null;
                current += jump.Value.Ticks;
            }
            return current;
        }
        public override DateTimeOffset GetUtcNow() =>
            DateTimeOffset.UnixEpoch + TimeSpan.FromTicks(GetTimestamp());
        public TimeSpan Elapsed => TimeSpan.FromTicks(GetTimestamp());
        public void JumpOnFollowingRead(TimeSpan duration)
        {
            pendingJump = duration;
            readsBeforeJump = 1;
        }

        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new AdvancingTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        private void Advance(TimeSpan duration) =>
            Interlocked.Add(ref timestamp, duration.Ticks);

        private sealed class AdvancingTimer(
            AdvancingTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            private int disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                if (dueTime == Timeout.InfiniteTimeSpan)
                    return true;
                owner.Advance(dueTime);
                ThreadPool.QueueUserWorkItem(_ => callback(state));
                return true;
            }

            public void Dispose() => Interlocked.Exchange(ref disposed, 1);
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
