namespace PodWin.Presentation;

public static class AboutRevealDecision
{
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromMilliseconds(1500);
    public const int RequiredStableChecks = 3;

    public static bool ShouldContinue(
        TimeSpan elapsed,
        bool revealed,
        int stableChecks,
        bool userCancelled)
    {
        return !userCancelled &&
            elapsed < MaximumDuration &&
            (!revealed || stableChecks < RequiredStableChecks);
    }

    public static bool TryGetScrollTarget(
        double? requestedOffset,
        double currentOffset,
        out double target)
    {
        target = requestedOffset ?? currentOffset;
        return requestedOffset is { } offset && Math.Abs(offset - currentOffset) >= 0.5;
    }

    public static int NextStableChecks(int current, bool settled, bool timerTick)
    {
        return settled
            ? current + (timerTick ? 1 : 0)
            : 1;
    }

    public static bool TryGetDeadlineScrollTarget(
        TimeSpan elapsed,
        double? requestedOffset,
        double currentOffset,
        out double target)
    {
        if (elapsed < MaximumDuration)
        {
            target = currentOffset;
            return false;
        }

        return TryGetScrollTarget(requestedOffset, currentOffset, out target);
    }

    public static bool ShouldScrollAtDeadline(
        TimeSpan elapsed,
        double? requestedOffset,
        double currentOffset)
    {
        return TryGetDeadlineScrollTarget(elapsed, requestedOffset, currentOffset, out _);
    }
}
