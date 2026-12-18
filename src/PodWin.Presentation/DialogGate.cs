namespace PodWin.Presentation;

internal sealed class DialogGate
{
    private static readonly TimeSpan defaultWaitForExitTimeout = TimeSpan.FromSeconds(1);
    private int active;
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

    public bool TryEnter() => Interlocked.CompareExchange(ref active, 1, 0) == 0;

    public void Exit() => Volatile.Write(ref active, 0);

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
