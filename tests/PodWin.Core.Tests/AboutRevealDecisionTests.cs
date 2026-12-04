using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AboutRevealDecisionTests
{
    [Fact]
    public void StableRevealedTargetStops()
    {
        Assert.False(AboutRevealDecision.ShouldContinue(
            TimeSpan.FromMilliseconds(500),
            revealed: true,
            AboutRevealDecision.RequiredStableChecks,
            userCancelled: false));
    }

    [Fact]
    public void RevealedTargetContinuesUntilStableChecksAreComplete()
    {
        Assert.True(AboutRevealDecision.ShouldContinue(
            TimeSpan.FromMilliseconds(500),
            revealed: true,
            AboutRevealDecision.RequiredStableChecks - 1,
            userCancelled: false));
    }

    [Fact]
    public void UserCancellationPermanentlyStopsTheReveal()
    {
        Assert.False(AboutRevealDecision.ShouldContinue(
            TimeSpan.FromMilliseconds(1), revealed: false, stableChecks: 0, userCancelled: true));
    }

    [Fact]
    public void WallClockBoundStopsAnUnsettledReveal()
    {
        Assert.False(AboutRevealDecision.ShouldContinue(
            AboutRevealDecision.MaximumDuration,
            revealed: false,
            stableChecks: 0,
            userCancelled: false));
    }

    [Fact]
    public void AlreadyVisibleTargetDoesNotRequestAViewChange()
    {
        Assert.False(AboutRevealDecision.TryGetScrollTarget(
            requestedOffset: null, currentOffset: 42, out _));
    }

    [Fact]
    public void MatchingOffsetDoesNotRequestAViewChange()
    {
        Assert.False(AboutRevealDecision.TryGetScrollTarget(42.1, 42, out _));
    }

    [Fact]
    public void SettledNonTickDoesNotAdvanceStableChecks()
    {
        Assert.Equal(2, AboutRevealDecision.NextStableChecks(2, settled: true, timerTick: false));
    }

    [Fact]
    public void SettledTickAdvancesStableChecksByOne()
    {
        Assert.Equal(3, AboutRevealDecision.NextStableChecks(2, settled: true, timerTick: true));
    }

    [Fact]
    public void UnsettledObservationResetsStableChecksToOne()
    {
        Assert.Equal(1, AboutRevealDecision.NextStableChecks(3, settled: false, timerTick: true));
    }

    [Fact]
    public void DeadlineProvidesOneBestEffortTargetForAnUnrevealedScroll()
    {
        Assert.True(AboutRevealDecision.TryGetDeadlineScrollTarget(
            AboutRevealDecision.MaximumDuration,
            requestedOffset: 240,
            currentOffset: 80,
            out var target));
        Assert.Equal(240, target);
    }

    [Fact]
    public void DeadlineDoesNotRequestAnotherScrollForARevealedTarget()
    {
        Assert.False(AboutRevealDecision.TryGetDeadlineScrollTarget(
            AboutRevealDecision.MaximumDuration,
            requestedOffset: null,
            currentOffset: 80,
            out var target));
        Assert.Equal(80, target);
    }

    [Fact]
    public void UnexpiredRevealDoesNotRequestADeadlineScroll()
    {
        Assert.False(AboutRevealDecision.TryGetDeadlineScrollTarget(
            AboutRevealDecision.MaximumDuration - TimeSpan.FromMilliseconds(1),
            requestedOffset: 240,
            currentOffset: 80,
            out var target));
        Assert.Equal(80, target);
    }
}
