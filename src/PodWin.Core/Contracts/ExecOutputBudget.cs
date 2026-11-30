namespace PodWin.Core.Contracts;

// Cumulative per-sandbox output budget after one command. Counts only; never content.
public sealed record ExecOutputBudget
{
    public ExecOutputBudget(long limitBytes, long usedBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limitBytes, 1L);
        ArgumentOutOfRangeException.ThrowIfNegative(usedBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(usedBytes, limitBytes);
        LimitBytes = limitBytes;
        UsedBytes = usedBytes;
    }

    public long LimitBytes { get; }

    // Cumulative delivered bytes charged, including this call.
    public long UsedBytes { get; }

    public long RemainingBytes => LimitBytes - UsedBytes;
}
