namespace PodWin.Presentation;

internal sealed class DialogGate
{
    private static readonly TimeSpan defaultWaitForExitTimeout = TimeSpan.FromSeconds(1);
    private const long never = long.MinValue;
    private int active;
    private long exitedAt = never;
    private readonly TimeSpan waitForExitTimeout;
    private readonly TimeProvider timeProvider;

    public DialogGate() : this(defaultWaitForExitTimeout, TimeProvider.System)
    {
    }

    internal DialogGate(TimeSpan waitForExitTimeout)
        : this(waitForExitTimeout, TimeProvider.System)
    {
    }

    internal DialogGate(TimeSpan waitForExitTimeout, TimeProvider timeProvider)
    {
        this.waitForExitTimeout = waitForExitTimeout;
        this.timeProvider = timeProvider;
    }

    public bool IsActive => Volatile.Read(ref active) != 0;

    /// <summary>
    /// A dialog is open, or the last one closed less than <paramref name="grace"/> ago. A dialog that opens another one
    /// leaves a moment between them with none open, and a voice that waits for a dialog must not speak in it.
    /// </summary>
    public bool IsActiveWithin(TimeSpan grace)
    {
        if (IsActive)
            return true;
        var closedAt = Volatile.Read(ref exitedAt);
        return closedAt != never && timeProvider.GetElapsedTime(closedAt) < grace;
    }

    public bool TryEnter() => Interlocked.CompareExchange(ref active, 1, 0) == 0;

    public void Exit()
    {
        // The time is written first, so that a look between the two writes never finds an open gate with an old time.
        Volatile.Write(ref exitedAt, timeProvider.GetTimestamp());
        Volatile.Write(ref active, 0);
    }

    public async Task<bool> TryEnterAsync(CancellationToken cancellationToken)
    {
        if (TryEnter())
            return true;
        if (!await WaitForExitAsync(cancellationToken))
            return false;
        return TryEnter();
    }

    public async Task<bool> WaitForExitAsync(CancellationToken cancellationToken)
    {
        using var expiration = new CancellationTokenSource(waitForExitTimeout, timeProvider);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, expiration.Token);
        try
        {
            while (IsActive)
                await Task.Delay(TimeSpan.FromMilliseconds(10), timeProvider, timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<bool> ShowOwnedAsync<T>(
        Func<T> create, Func<T, Task> show, CancellationToken cancellationToken) where T : IAsyncDisposable
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!await TryEnterAsync(cancellationToken))
            return false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var dialog = create();
            cancellationToken.ThrowIfCancellationRequested();
            await show(dialog);
            return true;
        }
        finally
        {
            Exit();
        }
    }
}
