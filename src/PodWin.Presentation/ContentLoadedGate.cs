namespace PodWin.Presentation;

/// <summary>
/// A dialog starts to load its data only after its content has loaded. A status line treats the text that it finds
/// when it loads as old news, so a load that sets "Ready" before the line has loaded would never be heard. The
/// platform raises <c>ContentDialog.Opened</c> when the popup opens and the content's <c>Loaded</c> event on the next
/// frame, but nothing here depends on that order: the gate is created with the dialog, so it sees the event whenever it
/// comes, and a wait that starts after it returns at once. A content that never loads must not leave the dialog empty,
/// so the wait has a limit.
/// </summary>
public sealed class ContentLoadedGate
{
    /// <summary>Long enough for the next frame on a slow machine, short enough that nobody waits for it.</summary>
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromSeconds(2);

    private readonly TaskCompletionSource loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TimeSpan limit;
    private readonly TimeProvider clock;

    public ContentLoadedGate(TimeSpan? limit = null, TimeProvider? clock = null)
    {
        this.limit = limit ?? DefaultLimit;
        this.clock = clock ?? TimeProvider.System;
    }

    public bool IsLoaded => loaded.Task.IsCompleted;

    /// <summary>The content loaded. The wait continues on a later turn of the dispatcher, after every line has loaded.</summary>
    public void Loaded() => loaded.TrySetResult();

    /// <summary>Returns when the content has loaded or the limit has passed, and throws when the token is canceled.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!loaded.Task.IsCompleted)
        {
            using var expiry = new CancellationTokenSource(limit, clock);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, expiry.Token);
            try
            {
                await loaded.Task.WaitAsync(either.Token);
            }
            catch (OperationCanceledException) when (expiry.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // The limit passed: load the data anyway.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }
}
