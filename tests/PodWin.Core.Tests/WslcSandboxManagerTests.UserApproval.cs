using System.Collections.Immutable;
using System.Text;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public sealed partial class WslcSandboxManagerTests
{
    [Fact]
    public async Task HumanApprovalDoesNotWidenOrdinaryAgentAdmission()
    {
        var h = Harness();
        var config = Config();
        var approval = SandboxUserApproval.ForCreate(config);
        var created = await ((ISandboxUserOperations)h.Manager).CreateAsync(approval, CancellationToken.None);
        Assert.Equal(created.Id, approval.Id);
        h.Authorizer.Refuse = true;

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            h.Manager.ExecuteAsync(created.Id, ["echo", "agent"], CancellationToken.None));
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);

        await ((ISandboxUserOperations)h.Manager).ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["echo", "human"]),
            CancellationToken.None);
        var dispatched = Assert.Single(h.Scopes.Scopes[0].Owner.ExecuteCalls).Command;
        Assert.Equal("echo", dispatched[0]);
        Assert.Equal("human", dispatched[1]);
        Assert.Equal([SandboxOperation.Execute], h.Authorizer.Operations);
    }

    [Fact]
    public async Task WrongApprovalOperationAndCreateReplayDispatchNothing()
    {
        var h = Harness();
        var config = Config();
        var wrongOperation = SandboxUserApproval.ForDestroy(config, Guid.NewGuid());

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            ((ISandboxUserOperations)h.Manager).CreateAsync(wrongOperation, CancellationToken.None));

        Assert.False(wrongOperation.IsConsumed);
        Assert.Empty(h.Scopes.Scopes);
        Assert.Empty(h.Network.Policies);

        var create = SandboxUserApproval.ForCreate(config);
        await ((ISandboxUserOperations)h.Manager).CreateAsync(create, CancellationToken.None);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            ((ISandboxUserOperations)h.Manager).CreateAsync(create, CancellationToken.None));
        Assert.Single(h.Scopes.Scopes);
    }

    [Theory]
    [InlineData("config")]
    [InlineData("target")]
    [InlineData("argv")]
    [InlineData("operation")]
    public async Task ExecuteApprovalBindingMismatchDispatchesNothing(string mismatch)
    {
        var h = Harness();
        var config = Config();
        var created = await ((ISandboxUserOperations)h.Manager).CreateAsync(
            SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var command = ImmutableArray.Create("echo", "human");
        var approval = SandboxUserApproval.ForExecute(config, created.Id, command);
        var actualConfig = mismatch == "config" ? Config() : config;
        var actualTarget = mismatch == "target" ? Guid.NewGuid() : created.Id;
        var actualCommand = mismatch == "argv" ? ImmutableArray.Create("echo", "agent") : command;
        var actualOperation = mismatch == "operation" ? SandboxOperation.Destroy : SandboxOperation.Execute;

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
        {
            approval.Consume(actualOperation, actualConfig, actualTarget, actualCommand, CancellationToken.None);
            return Task.CompletedTask;
        });

        Assert.False(approval.IsConsumed);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    [Fact]
    public async Task HumanExecuteRejectsDistinctValueEqualConfigBeforeDispatch()
    {
        var h = Harness();
        var liveConfig = Config();
        var substitute = liveConfig with { };
        Assert.Equal(liveConfig, substitute);
        Assert.NotSame(liveConfig, substitute);
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(liveConfig), CancellationToken.None);
        var mismatched = SandboxUserApproval.ForExecute(
            substitute, created.Id, ["echo", "human"]);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            user.ExecuteAsync(mismatched, CancellationToken.None));

        Assert.False(mismatched.IsConsumed);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);
        Assert.Single(h.Scopes.Scopes);
        Assert.False(h.Scopes.Scopes[0].Owner.Disposed);
        Assert.False(h.Scopes.Scopes[0].Storage.Disposed);
        Assert.Single(await h.Manager.ListAsync(CancellationToken.None));

        await user.ExecuteAsync(
            SandboxUserApproval.ForExecute(liveConfig, created.Id, ["echo", "human"]),
            CancellationToken.None);
        Assert.Single(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    [Fact]
    public async Task HumanDestroyRejectsDistinctValueEqualConfigWithoutSideEffects()
    {
        var h = Harness();
        var liveConfig = Config();
        var substitute = liveConfig with { };
        Assert.Equal(liveConfig, substitute);
        Assert.NotSame(liveConfig, substitute);
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(liveConfig), CancellationToken.None);
        var mismatched = SandboxUserApproval.ForDestroy(substitute, created.Id);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            user.DestroyAsync(mismatched, CancellationToken.None));

        Assert.False(mismatched.IsConsumed);
        Assert.Empty(h.Scopes.Scopes[0].Owner.DestroyCalls);
        Assert.Single(h.Scopes.Scopes);
        Assert.False(h.Scopes.Scopes[0].Owner.Disposed);
        Assert.False(h.Scopes.Scopes[0].Storage.Disposed);
        Assert.Single(await h.Manager.ListAsync(CancellationToken.None));

        await user.DestroyAsync(
            SandboxUserApproval.ForDestroy(liveConfig, created.Id), CancellationToken.None);
        Assert.Single(h.Scopes.Scopes[0].Owner.DestroyCalls);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }

    [Fact]
    public void DirectCreateConsumeWithPreCanceledTokenDoesNotConsumeOrBindId()
    {
        var approval = SandboxUserApproval.ForCreate(Config());
        var id = Guid.NewGuid();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            approval.Consume(SandboxOperation.Create, approval.Config, id, [], canceled.Token));

        Assert.False(approval.IsConsumed);
        Assert.Null(approval.Id);

        approval.Consume(SandboxOperation.Create, approval.Config, id, [], CancellationToken.None);
        Assert.True(approval.IsConsumed);
        Assert.Equal(id, approval.Id);
    }

    [Fact]
    public void DirectExecuteConsumeWithPreCanceledTokenDoesNotConsume()
    {
        var config = Config();
        var id = Guid.NewGuid();
        var argv = ImmutableArray.Create("echo", "human");
        var approval = SandboxUserApproval.ForExecute(config, id, argv);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            approval.Consume(SandboxOperation.Execute, config, id, argv, canceled.Token));

        Assert.False(approval.IsConsumed);
        approval.Consume(SandboxOperation.Execute, config, id, argv, CancellationToken.None);
        Assert.True(approval.IsConsumed);
        Assert.Equal(id, approval.Id);
    }

    [Fact]
    public async Task DestroyApprovalBindingMismatchAndReplayDispatchNothing()
    {
        var h = Harness();
        var config = Config();
        var created = await ((ISandboxUserOperations)h.Manager).CreateAsync(
            SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var user = (ISandboxUserOperations)h.Manager;
        var wrongTarget = SandboxUserApproval.ForDestroy(config, Guid.NewGuid());

        await Assert.ThrowsAsync<SandboxNotFoundException>(() =>
            user.DestroyAsync(wrongTarget, CancellationToken.None));
        Assert.False(wrongTarget.IsConsumed);
        Assert.Empty(h.Scopes.Scopes[0].Owner.DestroyCalls);

        var destroy = SandboxUserApproval.ForDestroy(config, created.Id);
        await user.DestroyAsync(destroy, CancellationToken.None);
        await Assert.ThrowsAsync<SandboxNotFoundException>(() =>
            user.DestroyAsync(destroy, CancellationToken.None));
        Assert.Single(h.Scopes.Scopes[0].Owner.DestroyCalls);
    }

    [Fact]
    public async Task ExecuteApprovalReplayIsRejectedBeforeDispatch()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var approval = SandboxUserApproval.ForExecute(config, created.Id, ["echo", "once"]);

        await user.ExecuteAsync(approval, CancellationToken.None);
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            user.ExecuteAsync(approval, CancellationToken.None));

        Assert.True(approval.IsConsumed);
        Assert.Single(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    [Fact]
    public async Task ApprovalConsumptionIsAtomicExactlyOnce()
    {
        var approval = SandboxUserApproval.ForExecute(Config(), Guid.NewGuid(), ["echo", "once"]);
        var start = new ManualResetEventSlim();
        var attempts = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            start.Wait();
            try
            {
                approval.Consume(SandboxOperation.Execute, approval.Config, approval.Id!.Value,
                    approval.Argv, CancellationToken.None);
                return true;
            }
            catch (SandboxConsentRequiredException)
            {
                return false;
            }
        })).ToArray();

        start.Set();
        Assert.Equal(1, (await Task.WhenAll(attempts)).Count(success => success));
        Assert.True(approval.IsConsumed);
    }

    [Fact]
    public async Task PreCanceledCreateDoesNotConsumeOrMutate()
    {
        var h = Harness();
        var approval = SandboxUserApproval.ForCreate(Config());
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ((ISandboxUserOperations)h.Manager).CreateAsync(approval, canceled.Token));

        Assert.False(approval.IsConsumed);
        Assert.Empty(h.Scopes.Scopes);
        Assert.Empty(h.Network.Policies);
        await ((ISandboxUserOperations)h.Manager).CreateAsync(approval, CancellationToken.None);
        Assert.Single(h.Scopes.Scopes);
    }

    [Fact]
    public async Task PreCanceledExecuteDoesNotConsumeOrDispatchAndApprovalRemainsUsable()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var approval = SandboxUserApproval.ForExecute(config, created.Id, ["echo", "human"]);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            user.ExecuteAsync(approval, canceled.Token));
        Assert.False(approval.IsConsumed);
        Assert.Empty(h.Scopes.Scopes[0].Owner.ExecuteCalls);

        await user.ExecuteAsync(approval, CancellationToken.None);
        Assert.Single(h.Scopes.Scopes[0].Owner.ExecuteCalls);
    }

    [Fact]
    public async Task PreCanceledDestroyDoesNotConsumeOrDispatchAndApprovalRemainsUsable()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var approval = SandboxUserApproval.ForDestroy(config, created.Id);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            user.DestroyAsync(approval, canceled.Token));
        Assert.False(approval.IsConsumed);
        Assert.Empty(h.Scopes.Scopes[0].Owner.DestroyCalls);

        await user.DestroyAsync(approval, CancellationToken.None);
        Assert.Single(h.Scopes.Scopes[0].Owner.DestroyCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingHumanCreatesRetainOneGlobalSlot(bool reverse)
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var first = SandboxUserApproval.ForCreate(config);
        var second = SandboxUserApproval.ForCreate(config);
        var ordered = reverse ? new[] { second, first } : new[] { first, second };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Network.BeforeEnforce = () =>
        {
            entered.TrySetResult();
            return release.Task;
        };

        var initial = user.CreateAsync(ordered[0], CancellationToken.None);
        await entered.Task.WaitAsync(hangGuard);
        var competing = user.CreateAsync(ordered[1], CancellationToken.None);
        release.SetResult();
        var attempts = new[] { initial, competing };
        var failures = (await Task.WhenAll(attempts.Select(task => Record.ExceptionAsync(() => task))))
            .Where(e => e is not null).ToList();

        Assert.Single(failures);
        Assert.IsType<SandboxBusyException>(Assert.Single(failures));
        Assert.Single(h.Scopes.Scopes);
        Assert.Equal(1, attempts.Count(t => t.IsCompletedSuccessfully));
        Assert.True(ordered[0].IsConsumed);
        Assert.False(ordered[1].IsConsumed);
    }

    [Fact]
    public async Task FailedHumanCleanupKeepsSlotUntilCorrectlyApprovedDestroy()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        owner.DisposeThrows = true;

        await Assert.ThrowsAsync<SessionOwnerException>(() =>
            user.DestroyAsync(SandboxUserApproval.ForDestroy(config, created.Id), CancellationToken.None));
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None));
        Assert.Single(h.Scopes.Scopes);
        Assert.Single(owner.DestroyCalls);

        var wrongDestroy = SandboxUserApproval.ForDestroy(config, Guid.NewGuid());
        await Assert.ThrowsAsync<SandboxNotFoundException>(() =>
            user.DestroyAsync(wrongDestroy, CancellationToken.None));
        Assert.False(wrongDestroy.IsConsumed);
        Assert.Single(owner.DestroyCalls);

        owner.DisposeThrows = false;
        await user.DestroyAsync(SandboxUserApproval.ForDestroy(config, created.Id), CancellationToken.None);
        await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        Assert.Equal(2, h.Scopes.Scopes.Count);
        Assert.Single(owner.DestroyCalls);
    }

    [Fact]
    public async Task HumanExecutePreservesNonzeroExitAndOwnership()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        owner.NextExecResult = new ExecResult(23, "failed", "diagnostic", false);

        var result = await user.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["false"]), CancellationToken.None);

        Assert.Equal(23, result.ExitCode);
        Assert.Equal("failed", result.StandardOutput);
        Assert.Equal("diagnostic", result.StandardError);
        Assert.False(owner.Disposed);
        Assert.False(h.Scopes.Scopes[0].Storage.Disposed);
        Assert.Single(owner.CreateContainerCalls);
    }

    [Fact]
    public async Task HumanExecuteEnforcesRawOutputBudget()
    {
        var h = Harness();
        var config = Config(outputLimit: 128, cumulative: 128);
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        h.Scopes.Scopes[0].Owner.NextExecResult =
            new ExecResult(0, new string('o', 500), new string('e', 500), false);

        var result = await user.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["noisy"]), CancellationToken.None);

        Assert.True(result.OutputTruncated);
        Assert.NotNull(result.StandardOutputAccounting);
        Assert.NotNull(result.StandardErrorAccounting);
        Assert.Equal(128, Encoding.UTF8.GetByteCount(result.StandardOutput)
            + Encoding.UTF8.GetByteCount(result.StandardError));
        Assert.Equal(new ExecOutputBudget(128, 128), result.OutputBudget);
        await Assert.ThrowsAsync<SandboxOutputBudgetExhaustedException>(() =>
            user.ExecuteAsync(SandboxUserApproval.ForExecute(config, created.Id, ["again"]),
                CancellationToken.None));
    }

    [Fact]
    public async Task HumanExecutePreservesCommandTimeout()
    {
        var h = Harness();
        var config = Config(ttl: 30);
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteWaitsForCancellation = true;

        var execution = user.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["blocked"]), CancellationToken.None);
        await owner.Executed.WhenAsync(1);
        h.Clock.Advance(TimeSpan.FromSeconds(config.Limits.CommandTimeoutSeconds));

        await Assert.ThrowsAsync<TimeoutException>(() => execution.WaitAsync(hangGuard));
        Assert.Single(owner.ExecuteCalls);
        Assert.False(owner.Disposed);
        Assert.False(h.Scopes.Scopes[0].Storage.Disposed);
    }
}
