using PodWin.Core;
using PodWin.Presentation;
using System.Diagnostics.CodeAnalysis;

namespace PodWin.App;

// Not IDisposable: the provider owns this lifetime, not the other way around. Owner work is never time-boxed.
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "The async-only semaphore has no wait handle and must remain usable by concurrent/repeated shutdown callers.")]
public sealed class AppServiceLifetime(IAsyncDisposable services, SessionShutdownCoordinator shutdown,
    Func<CancellationToken, Task>? closeSandboxes = null, LocalDiagnostics? diagnostics = null,
    TimeSpan? serviceDisposalBound = null)
{
    internal static readonly TimeSpan DefaultServiceDisposalBound = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim sandboxGate = new(1, 1);
    private readonly TimeSpan disposalBound = serviceDisposalBound ?? DefaultServiceDisposalBound;
    private Task? disposal;
    private bool sandboxesClosed;
    private volatile bool ownerPhaseCompleted;

    internal bool OwnerPhaseCompleted => ownerPhaseCompleted;

    internal async Task CloseSandboxesAsync(CancellationToken token)
    {
        await sandboxGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (sandboxesClosed)
                return;
            if (closeSandboxes is not null)
                await closeSandboxes(token).ConfigureAwait(false);
            sandboxesClosed = true;
            diagnostics?.Record(DiagnosticEvent.ShutdownSandboxesClosed);
        }
        finally { sandboxGate.Release(); }
    }

    internal async Task ShutdownAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken,
        SessionCreationRequest? confirmedUnknownRequest = null)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (disposal is null)
            {
                // Consent/owner release can fail and be retried before DI marks itself disposed.
                await CloseSandboxesAsync(cancellationToken).ConfigureAwait(false);
                await shutdown.ShutdownAsync(confirmedTarget, cancellationToken, confirmedUnknownRequest).ConfigureAwait(false);
                ownerPhaseCompleted = true;
                diagnostics?.Record(DiagnosticEvent.ShutdownOwnerPhaseCompleted);
                disposal = DisposeServicesAsync();
            }
            await AwaitDisposalAsync().ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    // Exit thread. Without a completed owner phase, disposal releases the owner and is never time-boxed.
    internal async Task<bool> DisposeAfterExitAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            disposal ??= DisposeServicesAsync();
            return await AwaitDisposalAsync().ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private async Task<bool> AwaitDisposalAsync()
    {
        var pending = disposal!;
        if (!ownerPhaseCompleted || pending.IsCompleted)
        {
            await pending.ConfigureAwait(false);
            return true;
        }
        try
        {
            await pending.WaitAsync(disposalBound).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            diagnostics?.Record(DiagnosticEvent.ShutdownServicesTimedOut);
            return false;
        }
    }

    private async Task DisposeServicesAsync()
    {
        await CloseSandboxesAsync(CancellationToken.None).ConfigureAwait(false);
        await services.DisposeAsync().ConfigureAwait(false);
        diagnostics?.Record(DiagnosticEvent.ShutdownServicesDisposed);
    }
}
