using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

// A person lets go of the stopped sandbox of their own trial, so that the one sandbox slot is free for the next trial. It does for
// that one sandbox what closing PodWin does for every sandbox, and it deletes nothing.
public sealed partial class WslcSandboxManagerTests
{
    // A sandbox that a person's trial created and that was stopped, as the Stop of the trial does it.
    private static async Task<(SandboxInstance Created, SandboxConfig Config)> StoppedTrialSandboxAsync(
        TestHarness h, int ttl = 1800)
    {
        var config = Config(ttl: ttl);
        var created = await ((ISandboxUserOperations)h.Manager).CreateAsync(
            SandboxUserApproval.ForCreate(config), CancellationToken.None);
        await h.Clock.WhenTimerArmedAsync(created.ExpiresAt);
        await h.Manager.KillAsync(created.Id, CancellationToken.None);
        return (created, config);
    }

    [Fact]
    public async Task ReleasingTheStoppedSandboxOfATrialFreesTheSlotDeletesNothingAndEndsItsLifetime()
    {
        var h = Harness();
        var (created, config) = await StoppedTrialSandboxAsync(h, ttl: 10);
        var fakes = h.Scopes.Scopes[0];
        var user = (ISandboxUserOperations)h.Manager;
        var changes = 0;
        h.Manager.Changed += (_, _) => changes++;
        var release = SandboxUserApproval.ForRelease(config, created.Id);

        await user.ReleaseAsync(release, CancellationToken.None);

        Assert.True(release.IsConsumed);
        // What closing PodWin does for the sandbox: its owner and its storage are let go of. Nothing is deleted.
        Assert.Empty(fakes.Owner.DestroyCalls);
        Assert.True(fakes.Owner.Disposed);
        Assert.True(fakes.Storage.Disposed);
        Assert.Equal(1, Assert.Single(h.Network.Leases).DisposeCalls);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        Assert.Equal(1, changes);
        // The release is the person's own action: no agent authorizer was asked beyond the stop.
        Assert.Equal([SandboxOperation.Kill], h.Authorizer.Operations);
        // The lifetime ended with it: its deadline is cancelled, so it never fires for a sandbox that is gone.
        h.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, h.Clock.FiredTimers);
        Assert.Single(fakes.Owner.KillCalls);
        Assert.Empty(h.Failures.Events);
        // The slot is free again.
        var next = await user.CreateAsync(SandboxUserApproval.ForCreate(Config()), CancellationToken.None);
        Assert.NotEqual(created.Id, next.Id);
        Assert.Equal(2, h.Scopes.Scopes.Count);
        await Assert.ThrowsAsync<SandboxNotFoundException>(() => h.Manager.KillAsync(created.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ASandboxThatStillRunsIsNeverLetGoOf()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var release = SandboxUserApproval.ForRelease(config, created.Id);

        await Assert.ThrowsAsync<SandboxBusyException>(() => user.ReleaseAsync(release, CancellationToken.None));

        Assert.False(release.IsConsumed);
        var fakes = h.Scopes.Scopes[0];
        Assert.False(fakes.Owner.Disposed);
        Assert.False(fakes.Storage.Disposed);
        Assert.Equal(SandboxState.Running, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).State);
        // It still takes commands.
        await user.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["echo", "still"]), CancellationToken.None);
        Assert.Single(fakes.Owner.ExecuteCalls);
    }

    [Fact]
    public async Task ASandboxThatAnAgentMadeIsNeverLetGoOfEvenWhenItStopped()
    {
        var h = Harness();
        var config = Config();
        var created = await h.Manager.CreateAsync(config, CancellationToken.None);
        await h.Manager.KillAsync(created.Id, CancellationToken.None);
        var release = SandboxUserApproval.ForRelease(config, created.Id);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            ((ISandboxUserOperations)h.Manager).ReleaseAsync(release, CancellationToken.None));

        Assert.False(release.IsConsumed);
        Assert.False(h.Scopes.Scopes[0].Owner.Disposed);
        Assert.Equal(created.Id, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).Id);
    }

    [Fact]
    public async Task AReleaseApprovalThatDoesNotMatchTheSandboxReleasesNothingAndIsNotConsumed()
    {
        var h = Harness();
        var (created, config) = await StoppedTrialSandboxAsync(h);
        var user = (ISandboxUserOperations)h.Manager;
        var otherSandbox = SandboxUserApproval.ForRelease(config, Guid.NewGuid());
        var otherConfig = SandboxUserApproval.ForRelease(config with { }, created.Id);
        var otherOperation = SandboxUserApproval.ForDestroy(config, created.Id);

        await Assert.ThrowsAsync<SandboxNotFoundException>(() => user.ReleaseAsync(otherSandbox, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => user.ReleaseAsync(otherConfig, CancellationToken.None));
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => user.ReleaseAsync(otherOperation, CancellationToken.None));

        Assert.False(otherSandbox.IsConsumed);
        Assert.False(otherConfig.IsConsumed);
        Assert.False(otherOperation.IsConsumed);
        Assert.False(h.Scopes.Scopes[0].Owner.Disposed);
        Assert.Single(await h.Manager.ListAsync(CancellationToken.None));

        // The approval that matches still works, once.
        var release = SandboxUserApproval.ForRelease(config, created.Id);
        await user.ReleaseAsync(release, CancellationToken.None);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        await Assert.ThrowsAsync<SandboxNotFoundException>(() => user.ReleaseAsync(release, CancellationToken.None));
    }

    // A command that was started before the stop and still runs holds the sandbox: the release is refused until it ends, and then
    // the same sandbox can be let go of.
    [Fact]
    public async Task ASandboxWhoseCommandStillRunsIsRefusedUntilTheCommandEnds()
    {
        var h = Harness();
        var config = Config();
        var user = (ISandboxUserOperations)h.Manager;
        var created = await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        var owner = h.Scopes.Scopes[0].Owner;
        owner.ExecuteTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = user.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["blocked"]), CancellationToken.None);
        await owner.Executed.WhenAsync(1);
        await h.Manager.KillAsync(created.Id, CancellationToken.None);
        var early = SandboxUserApproval.ForRelease(config, created.Id);

        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            user.ReleaseAsync(early, CancellationToken.None).WaitAsync(hangGuard));

        Assert.False(early.IsConsumed);
        Assert.False(owner.Disposed);
        Assert.False(execution.IsCompleted);
        owner.ExecuteTcs.SetResult(new(0, "", "", false));
        await Record.ExceptionAsync(() => execution.WaitAsync(hangGuard));

        await user.ReleaseAsync(SandboxUserApproval.ForRelease(config, created.Id), CancellationToken.None);
        Assert.True(owner.Disposed);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }

    // As a destroy that failed: the sandbox stays listed and the slot stays held, nothing else may use the sandbox, and nothing was
    // deleted. A later release finishes it, and so does closing PodWin.
    [Fact]
    public async Task AFailedReleaseKeepsTheSandboxHeldAndALaterReleaseFinishesIt()
    {
        var h = Harness();
        var (created, config) = await StoppedTrialSandboxAsync(h);
        var fakes = h.Scopes.Scopes[0];
        var user = (ISandboxUserOperations)h.Manager;
        fakes.Owner.DisposeThrows = true;
        var failed = SandboxUserApproval.ForRelease(config, created.Id);

        await Assert.ThrowsAsync<SessionOwnerException>(() => user.ReleaseAsync(failed, CancellationToken.None));

        Assert.True(failed.IsConsumed);
        Assert.Empty(fakes.Owner.DestroyCalls);
        Assert.False(fakes.Owner.Disposed);
        Assert.Equal(created.Id, Assert.Single(await h.Manager.ListAsync(CancellationToken.None)).Id);
        await Assert.ThrowsAsync<SandboxBusyException>(() =>
            user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None));
        await Assert.ThrowsAsync<SandboxBusyException>(() => user.ExecuteAsync(
            SandboxUserApproval.ForExecute(config, created.Id, ["echo"]), CancellationToken.None));
        Assert.Single(h.Scopes.Scopes);

        fakes.Owner.DisposeThrows = false;
        await user.ReleaseAsync(SandboxUserApproval.ForRelease(config, created.Id), CancellationToken.None);

        Assert.True(fakes.Owner.Disposed);
        Assert.True(fakes.Storage.Disposed);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
        Assert.Empty(fakes.Owner.DestroyCalls);
        await user.CreateAsync(SandboxUserApproval.ForCreate(config), CancellationToken.None);
        Assert.Equal(2, h.Scopes.Scopes.Count);
    }

    [Fact]
    public async Task ClosingPodWinFinishesAReleaseThatFailed()
    {
        var h = Harness();
        var (created, config) = await StoppedTrialSandboxAsync(h);
        var fakes = h.Scopes.Scopes[0];
        fakes.Owner.DisposeThrows = true;
        await Assert.ThrowsAsync<SessionOwnerException>(() => ((ISandboxUserOperations)h.Manager).ReleaseAsync(
            SandboxUserApproval.ForRelease(config, created.Id), CancellationToken.None));
        Assert.False(fakes.Owner.Disposed);

        fakes.Owner.DisposeThrows = false;
        await h.Manager.DisposeAsync();

        Assert.True(fakes.Owner.Disposed);
        Assert.True(fakes.Storage.Disposed);
        Assert.Empty(fakes.Owner.DestroyCalls);
    }
}
