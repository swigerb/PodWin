using PodWin.Core;

namespace PodWin.Presentation;

public sealed class RetainedSessionProbeCoordinator
{
    private readonly Func<CancellationToken, Task<RetainedSessionProbeOutcome>> probe;
    private readonly Action applyStatus;
    private readonly Func<bool> isClosing;
    private readonly Func<Action, bool> dispatch;
    private readonly Func<bool> shouldProbe;
    private int probeInFlight;

    public RetainedSessionProbeCoordinator(
        Func<CancellationToken, Task<RetainedSessionProbeOutcome>> probe,
        Action applyStatus,
        Func<bool> isClosing,
        Func<Action, bool> dispatch,
        Func<bool> shouldProbe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(applyStatus);
        ArgumentNullException.ThrowIfNull(isClosing);
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(shouldProbe);
        this.probe = probe;
        this.applyStatus = applyStatus;
        this.isClosing = isClosing;
        this.dispatch = dispatch;
        this.shouldProbe = shouldProbe;
    }

    public RetainedSessionProbeResult State { get; private set; } =
        RetainedSessionProbeResult.Unknown;
    public bool IsInFlight { get; private set; } = true;
    public bool Exhausted { get; private set; }
    public string? RepairPath { get; private set; }

    /// <summary>
    /// Counts the reads that finished and were applied. A caller that needs a read that started after some moment
    /// compares this before and after, because a refresh that finds a read already running does nothing.
    /// </summary>
    public int Completed { get; private set; }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (isClosing() || !shouldProbe() ||
            Interlocked.CompareExchange(ref probeInFlight, 1, 0) != 0)
            return;

        IsInFlight = true;
        Exhausted = false;
        RepairPath = null;
        applyStatus();
        try
        {
            RetainedSessionProbeOutcome outcome;
            try
            {
                outcome = await RetainedSessionProbePolicy
                    .ProbeWithBackoffAsync(probe, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                IsInFlight = false;
                if (RetainedSessionProbePolicy.ShouldApplyStatusAfterCancellation(isClosing()))
                    dispatch(applyStatus);
                return;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and
                not AccessViolationException and not StackOverflowException)
            {
                outcome = new(RetainedSessionProbeResult.Unknown, null);
            }

            if (isClosing() || !dispatch(() =>
            {
                if (isClosing())
                    return;
                IsInFlight = false;
                Exhausted = outcome.State == RetainedSessionProbeResult.Unknown;
                RepairPath = outcome.State == RetainedSessionProbeResult.Unknown
                    ? outcome.RepairPath
                    : null;
                if (!shouldProbe())
                {
                    applyStatus();
                    return;
                }
                State = RetainedSessionProbePolicy.KeepLastOnUnknown(State, outcome.State);
                Completed++;
                applyStatus();
            }))
            {
                return;
            }
        }
        finally
        {
            Volatile.Write(ref probeInFlight, 0);
        }
    }
}
