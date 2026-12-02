using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RetainedSessionProbeCoordinatorTests
{
    [Fact]
    public async Task CancellationReappliesStatusWhileWindowRemainsOpen()
    {
        using var cancellation = new CancellationTokenSource();
        var applications = 0;
        var coordinator = new RetainedSessionProbeCoordinator(
            _ =>
            {
                cancellation.Cancel();
                return Task.FromCanceled<RetainedSessionProbeOutcome>(cancellation.Token);
            },
            () => applications++,
            () => false,
            action =>
            {
                action();
                return true;
            },
            () => true);

        await coordinator.RefreshAsync(cancellation.Token);

        Assert.False(coordinator.IsInFlight);
        Assert.False(coordinator.Exhausted);
        Assert.Equal(2, applications);
    }

    [Fact]
    public async Task CancellationDoesNotApplyStatusAfterClose()
    {
        using var cancellation = new CancellationTokenSource();
        var applications = 0;
        var closing = false;
        var coordinator = new RetainedSessionProbeCoordinator(
            _ =>
            {
                cancellation.Cancel();
                closing = true;
                return Task.FromCanceled<RetainedSessionProbeOutcome>(cancellation.Token);
            },
            () => applications++,
            () => closing,
            action =>
            {
                action();
                return true;
            },
            () => true);

        await coordinator.RefreshAsync(cancellation.Token);

        Assert.False(coordinator.IsInFlight);
        Assert.Equal(1, applications);
    }

    [Fact]
    public async Task PostCompletionProbeGuardPreventsStaleStateReplacement()
    {
        var outcomes = new Queue<RetainedSessionProbeOutcome>(
        [
            new(RetainedSessionProbeResult.Reusable, null),
            new(RetainedSessionProbeResult.None, null)
        ]);
        var blockCompletion = false;
        var calls = 0;
        var coordinator = new RetainedSessionProbeCoordinator(
            _ =>
            {
                if (calls++ == 1)
                    blockCompletion = true;
                return Task.FromResult(outcomes.Dequeue());
            },
            () => { },
            () => false,
            action =>
            {
                action();
                return true;
            },
            () => !blockCompletion);

        await coordinator.RefreshAsync(CancellationToken.None);
        Assert.Equal(RetainedSessionProbeResult.Reusable, coordinator.State);

        await coordinator.RefreshAsync(CancellationToken.None);

        Assert.Equal(RetainedSessionProbeResult.Reusable, coordinator.State);
    }

    [Fact]
    public async Task CoordinatorRetriesUnknownBeforeApplyingTerminalOutcome()
    {
        var outcomes = new Queue<RetainedSessionProbeOutcome>(
        [
            new(RetainedSessionProbeResult.Unknown, "transient.json"),
            new(RetainedSessionProbeResult.Reusable, null)
        ]);
        var probes = 0;
        var coordinator = new RetainedSessionProbeCoordinator(
            _ =>
            {
                probes++;
                return Task.FromResult(outcomes.Dequeue());
            },
            () => { },
            () => false,
            action =>
            {
                action();
                return true;
            },
            () => true);

        await coordinator.RefreshAsync(CancellationToken.None);

        Assert.Equal(2, probes);
        Assert.Equal(RetainedSessionProbeResult.Reusable, coordinator.State);
        Assert.False(coordinator.Exhausted);
        Assert.Null(coordinator.RepairPath);
    }

    [Fact]
    public async Task UnknownOutcomeSetsFailureAndRepairPathWithoutReplacingLastKnownState()
    {
        var outcomes = new Queue<RetainedSessionProbeOutcome>(
        [
            new(RetainedSessionProbeResult.Reusable, "ignored.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json")
        ]);
        var coordinator = new RetainedSessionProbeCoordinator(
            _ => Task.FromResult(outcomes.Dequeue()),
            () => { },
            () => false,
            action =>
            {
                action();
                return true;
            },
            () => true);

        await coordinator.RefreshAsync(CancellationToken.None);
        await coordinator.RefreshAsync(CancellationToken.None);

        Assert.Equal(RetainedSessionProbeResult.Reusable, coordinator.State);
        Assert.True(coordinator.Exhausted);
        Assert.Equal("repair.json", coordinator.RepairPath);
        Assert.False(coordinator.IsInFlight);
    }

    [Fact]
    public async Task BusyGuardPreventsReentrantProbe()
    {
        var completion = new TaskCompletionSource<RetainedSessionProbeOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var probes = 0;
        var coordinator = new RetainedSessionProbeCoordinator(
            _ =>
            {
                probes++;
                return completion.Task;
            },
            () => { },
            () => false,
            action =>
            {
                action();
                return true;
            },
            () => true);

        var first = coordinator.RefreshAsync(CancellationToken.None);
        await coordinator.RefreshAsync(CancellationToken.None);

        Assert.Equal(1, probes);
        completion.SetResult(new(RetainedSessionProbeResult.None, null));
        await first;
    }

    [Fact]
    public async Task KnownOutcomeClearsFailureAndRepairPath()
    {
        var outcomes = new Queue<RetainedSessionProbeOutcome>(
        [
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.Unknown, "repair.json"),
            new(RetainedSessionProbeResult.None, null)
        ]);
        var coordinator = new RetainedSessionProbeCoordinator(
            _ => Task.FromResult(outcomes.Dequeue()),
            () => { },
            () => false,
            action =>
            {
                action();
                return true;
            },
            () => true);

        await coordinator.RefreshAsync(CancellationToken.None);
        await coordinator.RefreshAsync(CancellationToken.None);

        Assert.Equal(RetainedSessionProbeResult.None, coordinator.State);
        Assert.False(coordinator.Exhausted);
        Assert.Null(coordinator.RepairPath);
    }
}
