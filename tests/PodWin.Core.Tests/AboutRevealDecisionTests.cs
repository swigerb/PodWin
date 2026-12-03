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
    public void DeadlineRequestsOneBestEffortScrollForAnUnrevealedTarget()
    {
        Assert.True(AboutRevealDecision.ShouldScrollAtDeadline(
            AboutRevealDecision.MaximumDuration,
            requestedOffset: 240,
            currentOffset: 80));
    }

    [Fact]
    public void DeadlineDoesNotRequestAnotherScrollForARevealedTarget()
    {
        Assert.False(AboutRevealDecision.ShouldScrollAtDeadline(
            AboutRevealDecision.MaximumDuration,
            requestedOffset: null,
            currentOffset: 80));
    }

    [Fact]
    public void UnexpiredRevealDoesNotRequestADeadlineScroll()
    {
        Assert.False(AboutRevealDecision.ShouldScrollAtDeadline(
            AboutRevealDecision.MaximumDuration - TimeSpan.FromMilliseconds(1),
            requestedOffset: 240,
            currentOffset: 80));
    }
}
