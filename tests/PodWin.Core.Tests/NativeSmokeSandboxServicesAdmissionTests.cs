using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeSandboxServicesAdmissionTests
{
    [Fact]
    public async Task HumanCreatePreventsAgentCreateAndExecute()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.ExecuteAsync(
                NativeSmokeRuntime.AgentOperationExistingId,
                NativeSmokeRuntime.AgentOperationArgv, CancellationToken.None));

        Assert.Equal(1, authorizer.Calls);
        Assert.NotEqual(Guid.Empty, created.Id);
    }

    [Fact]
    public async Task AgentCreatePreventsHumanCreate()
    {
        var services = Services(operationConsent: true, out _, out _);

        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            ((ISandboxUserOperations)services).CreateAsync(
                CreateApproval(), CancellationToken.None));
    }

    [Fact]
    public async Task AgentAuthorizerRunsBeforeAnySlotClaim()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        authorizer.Granted = false;

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));
        Assert.Equal(1, authorizer.Calls);

        var created = await ((ISandboxUserOperations)services).CreateAsync(
            CreateApproval(), CancellationToken.None);
        Assert.NotEqual(Guid.Empty, created.Id);
    }

    [Fact]
    public async Task HumanExecuteRequiresOwnershipOfLiveHandle()
    {
        var services = Services(operationConsent: true, out _, out _);
        var config = TrialConfig();
        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);

        var approval = SandboxUserApproval.ForExecute(config,
            NativeSmokeRuntime.AgentOperationExistingId, NativeSmokeRuntime.AgentOperationArgv);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            ((ISandboxUserOperations)services).ExecuteAsync(approval, CancellationToken.None));
    }

    [Fact]
    public async Task HumanDestroyRefusesAgentOwnedSlotAndConsume()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);

        var approval = SandboxUserApproval.ForDestroy(
            TrialConfig(), NativeSmokeRuntime.AgentOperationCreateId);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.DestroyAsync(approval, CancellationToken.None));

        Assert.False(approval.IsConsumed);
        Assert.Equal(1, authorizer.Calls);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            human.CreateAsync(CreateApproval(), CancellationToken.None));
    }

    [Fact]
    public async Task HumanDestroyRefusesMismatchedHandleWithoutConsumeOrRelease()
    {
        var services = Services(operationConsent: true, out _, out _);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);

        var mismatched = SandboxUserApproval.ForDestroy(
            TrialConfig(), Guid.NewGuid());

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.DestroyAsync(mismatched, CancellationToken.None));

        Assert.False(mismatched.IsConsumed);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));

        await human.DestroyAsync(
            SandboxUserApproval.ForDestroy(TrialConfig(), created.Id), CancellationToken.None);
        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);
    }

    [Fact]
    public async Task AgentDestroyWhileHumanOwnsSlotThrowsAndKeepsHumanSlot()
    {
        var services = Services(operationConsent: true, out _, out _);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.DestroyAsync(
                NativeSmokeRuntime.AgentOperationExistingId, CancellationToken.None));

        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);
        await human.DestroyAsync(
            SandboxUserApproval.ForDestroy(TrialConfig(), created.Id), CancellationToken.None);
    }

    [Fact]
    public async Task AgentDestroyDoesNotReleaseHumanSlotClaimedDuringAuthorization()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        authorizer.OnAuthorizeAsync = async () =>
            await human.CreateAsync(CreateApproval(), CancellationToken.None);

        await services.DestroyAsync(
            NativeSmokeRuntime.AgentOperationExistingId, CancellationToken.None);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));
        Assert.Contains(await services.ListAsync(CancellationToken.None),
            item => item.ContainerId == new string('f', 64));
    }

    [Fact]
    public async Task HumanExecuteRefusesMismatchedLiveHandleWithoutConsumeOrDispatch()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        var mismatched = SandboxUserApproval.ForExecute(
            TrialConfig(), Guid.NewGuid(), NativeSmokeRuntime.AgentOperationArgv);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.ExecuteAsync(mismatched, CancellationToken.None));

        Assert.False(mismatched.IsConsumed);
        Assert.Equal(0, services.HumanExecuteDispatches);
        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);
        Assert.Equal(1, services.HumanExecuteDispatches);
    }

    [Fact]
    public async Task HumanKillKeepsSlotAndApprovalLifetimeUntilMatchingDestroy()
    {
        var services = Services(operationConsent: true, out _, out _);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        var destroy = SandboxUserApproval.ForDestroy(TrialConfig(), created.Id);

        await services.KillAsync(created.Id, CancellationToken.None);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));
        var execute = SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            human.ExecuteAsync(execute, CancellationToken.None));
        Assert.False(execute.IsConsumed);
        Assert.Equal(0, services.HumanExecuteDispatches);

        await human.DestroyAsync(destroy, CancellationToken.None);
        Assert.True(destroy.IsConsumed);
        var agent = await services.CreateAsync(
            NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);
        Assert.Equal(NativeSmokeRuntime.AgentOperationCreateId, agent.Id);
    }

    [Fact]
    public async Task DeniedHumanKillLeavesSandboxExecutable()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        authorizer.Granted = false;

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            services.KillAsync(created.Id, CancellationToken.None));
        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);

        Assert.Equal(1, authorizer.Calls);
        Assert.Equal(1, services.HumanExecuteDispatches);
        Assert.Equal(SandboxState.Running,
            (await services.ListAsync(CancellationToken.None)).Single(item => item.Id == created.Id).State);
    }

    [Fact]
    public async Task CanceledHumanKillLeavesSandboxExecutable()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            services.KillAsync(created.Id, new CancellationToken(canceled: true)));
        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);

        Assert.Equal(0, authorizer.Calls);
        Assert.Equal(1, services.HumanExecuteDispatches);
    }

    [Fact]
    public async Task KillDoesNotStopAReplacementHumanSandbox()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var original = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        SandboxInstance? replacement = null;
        authorizer.OnAuthorizeAsync = async () =>
        {
            await human.DestroyAsync(
                SandboxUserApproval.ForDestroy(TrialConfig(), original.Id), CancellationToken.None);
            replacement = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        };

        await Assert.ThrowsAsync<SandboxNotFoundException>(() =>
            services.KillAsync(original.Id, CancellationToken.None));

        Assert.NotNull(replacement);
        Assert.Equal(SandboxState.Running,
            (await services.ListAsync(CancellationToken.None)).Single(item => item.Id == replacement.Id).State);
        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), replacement.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);
    }

    [Fact]
    public async Task KillAfterDestroyDuringAuthorizationIsNotANullReference()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        authorizer.OnAuthorizeAsync = () => human.DestroyAsync(
            SandboxUserApproval.ForDestroy(TrialConfig(), created.Id), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<SandboxNotFoundException>(() =>
            services.KillAsync(created.Id, CancellationToken.None));

        Assert.Contains(created.Id.ToString(), exception.Message);
        Assert.DoesNotContain(await services.ListAsync(CancellationToken.None),
            item => item.Id == created.Id);
    }

    [Fact]
    public async Task AgentKillLeavesHumanSandboxRunningAndExecutable()
    {
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesKillArgument]);
        var authorizer = new RecordingAuthorizer { Granted = true };
        var services = new NativeSmokeSandboxServices(
            new AgentSandboxSession(), () => authorizer, runtime);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);

        await services.KillAsync(
            NativeSmokeRuntime.AgentSandboxKillSuccessId, CancellationToken.None);

        Assert.Contains($"agent:sandbox:stop:{NativeSmokeRuntime.AgentSandboxKillSuccessId:D}", runtime.Trace);
        Assert.Equal(0, authorizer.Calls);
        Assert.Equal(SandboxState.Running,
            (await services.ListAsync(CancellationToken.None)).Single(item => item.Id == created.Id).State);
        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);
        Assert.Equal(1, services.HumanExecuteDispatches);
    }

    [Fact]
    public async Task HumanKillIsObservableUntilDestroy()
    {
        var services = Services(operationConsent: true, out _, out _);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);

        var running = (await services.ListAsync(CancellationToken.None)).Single(item => item.Id == created.Id);
        Assert.Equal(created.Id, running.Id);
        Assert.Equal(SandboxState.Running, running.State);

        await services.KillAsync(created.Id, CancellationToken.None);

        var stopped = (await services.ListAsync(CancellationToken.None)).Single(item => item.Id == created.Id);
        Assert.Equal(created.Id, stopped.Id);
        // As on a real PC: the stop returns with the proof that the container ended, and the sandbox still holds the slot.
        Assert.Equal(SandboxState.Stopped, stopped.State);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            ((ISandboxUserOperations)services).CreateAsync(CreateApproval(), CancellationToken.None));

        await human.DestroyAsync(
            SandboxUserApproval.ForDestroy(TrialConfig(), created.Id), CancellationToken.None);
        Assert.DoesNotContain(await services.ListAsync(CancellationToken.None), item => item.Id == created.Id);
    }

    // Like the manager: a person lets go of the stopped sandbox of their trial and nothing is deleted. A sandbox that runs, an
    // approval of another operation or of another sandbox, and an agent's sandbox are refused and consume nothing. No agent
    // authorizer is asked: the release is the person's own action.
    [Fact]
    public async Task HumanReleaseFreesTheSlotOfAStoppedSandboxAndRefusesAnythingElse()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        var whileRunning = SandboxUserApproval.ForRelease(TrialConfig(), created.Id);

        await Assert.ThrowsAsync<SandboxBusyException>(() => human.ReleaseAsync(whileRunning, CancellationToken.None));
        Assert.False(whileRunning.IsConsumed);

        await services.KillAsync(created.Id, CancellationToken.None);
        var askedBeforeRelease = authorizer.Calls;
        var otherSandbox = SandboxUserApproval.ForRelease(TrialConfig(), Guid.NewGuid());
        var otherOperation = SandboxUserApproval.ForDestroy(TrialConfig(), created.Id);
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.ReleaseAsync(otherSandbox, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.ReleaseAsync(otherOperation, CancellationToken.None));
        Assert.False(otherSandbox.IsConsumed);
        Assert.False(otherOperation.IsConsumed);
        Assert.Contains(await services.ListAsync(CancellationToken.None), item => item.Id == created.Id);

        var release = SandboxUserApproval.ForRelease(TrialConfig(), created.Id);
        await human.ReleaseAsync(release, CancellationToken.None);

        Assert.True(release.IsConsumed);
        Assert.DoesNotContain(await services.ListAsync(CancellationToken.None), item => item.Id == created.Id);
        Assert.Equal(askedBeforeRelease, authorizer.Calls);
        // The approval is spent, and there is nothing left to let go of.
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.ReleaseAsync(SandboxUserApproval.ForRelease(TrialConfig(), created.Id), CancellationToken.None));
        var next = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        Assert.NotEqual(created.Id, next.Id);
    }

    [Fact]
    public async Task HumanReleaseNeverFreesTheSlotOfAnAgent()
    {
        var services = Services(operationConsent: true, out _, out _);
        var human = (ISandboxUserOperations)services;
        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);
        var approval = SandboxUserApproval.ForRelease(TrialConfig(), NativeSmokeRuntime.AgentOperationCreateId);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            human.ReleaseAsync(approval, CancellationToken.None));

        Assert.False(approval.IsConsumed);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            human.CreateAsync(CreateApproval(), CancellationToken.None));
    }

    [Fact]
    public async Task HumanAndAgentRoutesShareSlotButKeepSeparateAuthorization()
    {
        var services = Services(operationConsent: true, out var session, out var authorizer);
        var human = (ISandboxUserOperations)services;
        var humanCreate = CreateApproval();

        var created = await human.CreateAsync(humanCreate, CancellationToken.None);

        Assert.True(humanCreate.IsConsumed);
        Assert.Equal(0, authorizer.Calls);
        Assert.False(session.IsEnabled);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None));
        Assert.Equal(1, authorizer.Calls);

        await human.DestroyAsync(
            SandboxUserApproval.ForDestroy(TrialConfig(), created.Id), CancellationToken.None);
        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);
        Assert.Equal(2, authorizer.Calls);
    }

    [Fact]
    public async Task DisposalIsIdempotentAndDoesNotRegisterANewServiceLifetime()
    {
        var services = Services(operationConsent: false, out var session, out _);

        await services.DisposeAsync();
        await services.DisposeAsync();

        Assert.False(session.IsEnabled);
        var nativeSmokeServices = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        Assert.Equal(1, Regex.Count(nativeSmokeServices,
            @"AddSingleton<NativeSmokeSandboxServices>\s*\(", RegexOptions.CultureInvariant));
    }

    [Fact]
    public async Task FailedHumanCreateReleasesSlotForAgentAdmission()
    {
        var services = Services(operationConsent: true, out _, out var authorizer);
        var mismatched = SandboxUserApproval.ForExecute(
            TrialConfig(), Guid.NewGuid(), NativeSmokeRuntime.AgentOperationArgv);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            ((ISandboxUserOperations)services).CreateAsync(mismatched, CancellationToken.None));

        await services.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, CancellationToken.None);
        Assert.Equal(1, authorizer.Calls);
    }

    [Fact]
    public async Task HumanPathNeverEnablesOrConsultsAgentListenerAuthorization()
    {
        var services = Services(operationConsent: false, out var session, out var authorizer);
        var human = (ISandboxUserOperations)services;

        var created = await human.CreateAsync(CreateApproval(), CancellationToken.None);
        await human.ExecuteAsync(SandboxUserApproval.ForExecute(
            TrialConfig(), created.Id, NativeSmokeRuntime.AgentOperationArgv), CancellationToken.None);

        Assert.False(session.IsEnabled);
        Assert.False(services.IsEnabled);
        Assert.Equal(0, authorizer.Calls);
    }

    private static NativeSmokeSandboxServices Services(
        bool operationConsent, out AgentSandboxSession session, out RecordingAuthorizer authorizer)
    {
        var runtime = operationConsent
            ? NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentOperationConsentArgument])
            : new NativeSmokeRuntime();
        authorizer = new RecordingAuthorizer { Granted = true };
        session = new AgentSandboxSession();
        var boundAuthorizer = authorizer;
        return new NativeSmokeSandboxServices(session, () => boundAuthorizer, runtime);
    }

    private static SandboxUserApproval CreateApproval() =>
        SandboxUserApproval.ForCreate(TrialConfig());

    private static SandboxConfig TrialConfig() =>
        new("registry.example/trial:latest", new NetworkPolicy([]), new SandboxLimits());

    private sealed class RecordingAuthorizer : ISandboxAuthorizer
    {
        public bool Granted { get; set; }
        public int Calls { get; private set; }
        public Func<Task>? OnAuthorizeAsync { get; set; }
        public async Task<ISandboxAuthorizationLease?> AuthorizeAsync(
            SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token)
        {
            Calls++;
            var hook = OnAuthorizeAsync;
            OnAuthorizeAsync = null;
            if (hook is not null)
                await hook();
            return Granted ? new Lease() : null;
        }
        private sealed class Lease : ISandboxAuthorizationLease
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
