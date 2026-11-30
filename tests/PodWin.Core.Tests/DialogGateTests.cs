using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DialogGateTests
{
    [Fact]
    public void RefusesASecondDialogUntilTheCurrentDialogReleasesTheGate()
    {
        var gate = new DialogGate();

        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());

        gate.Exit();

        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task WaitForExitAcquiresAVisuallyClosedDialogAfterAsyncCleanup()
    {
        var gate = new DialogGate();
        Assert.True(gate.TryEnter());

        var waiting = gate.WaitForExitAsync(CancellationToken.None);
        await Task.Yield();
        Assert.False(waiting.IsCompleted);

        gate.Exit();

        Assert.True(await waiting.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task OwnedPresentationWaitsForThePreviousDialogToFinishCleanup()
    {
        var gate = new DialogGate();
        var dialog = new FakeDialog();
        var constructed = 0;
        var shown = false;
        Assert.True(gate.TryEnter());

        var presenting = gate.ShowOwnedAsync(
            () =>
            {
                constructed++;
                return dialog;
            },
            _ =>
            {
                shown = true;
                return Task.CompletedTask;
            },
            CancellationToken.None);
        await Task.Delay(25);
        Assert.False(presenting.IsCompleted);
        Assert.Equal(0, constructed);
        Assert.False(shown);

        gate.Exit();

        Assert.True(await presenting.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(1, constructed);
        Assert.True(shown);
        Assert.Equal(1, dialog.DisposeCount);
    }

    [Fact]
    public async Task RejectedAndCanceledRequestsDoNotConstructResourceOwners()
    {
        var gate = new DialogGate();
        var constructed = 0;
        using var cancellation = new CancellationTokenSource();
        Assert.True(gate.TryEnter());

        var admitted = await gate.ShowOwnedAsync(
            () => { constructed++; return new FakeDialog(); }, _ => Task.CompletedTask, CancellationToken.None);
        Assert.False(admitted);
        Assert.Equal(0, constructed);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gate.ShowOwnedAsync(() => { constructed++; return new FakeDialog(); },
                _ => Task.CompletedTask, cancellation.Token));
        Assert.Equal(0, constructed);
        gate.Exit();
    }

    [Fact]
    public async Task SuccessfulPresentationDisposesTheAdmittedDialog()
    {
        var gate = new DialogGate();
        var dialog = new FakeDialog();
        var shown = false;

        Assert.True(await gate.ShowOwnedAsync(() => dialog, value =>
        {
            Assert.Same(dialog, value);
            shown = true;
            return Task.CompletedTask;
        }, CancellationToken.None));

        Assert.True(shown);
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task FailedPresentationAwaitsCleanupBeforeReleasingAdmission()
    {
        var gate = new DialogGate();
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new FakeDialog(async () => { cleanupStarted.SetResult(); await finishCleanup.Task; });
        var failure = new InvalidOperationException("presentation failed");
        var presenting = gate.ShowOwnedAsync(() => dialog, _ => Task.FromException(failure), CancellationToken.None);

        await cleanupStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(presenting.IsCompleted);
        Assert.False(gate.TryEnter());
        finishCleanup.SetResult();
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => presenting));
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task CompletedPresentationCleansUpAndReleasesEvenWhenDisposalFails()
    {
        var gate = new DialogGate();
        var failure = new IOException("cleanup failed");
        var dialog = new FakeDialog(() => Task.FromException(failure));

        var actual = await Assert.ThrowsAsync<IOException>(() =>
            gate.ShowOwnedAsync(() => dialog, _ => Task.CompletedTask, CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public async Task CancellationAfterConstructionDisposesWithoutPresenting()
    {
        var gate = new DialogGate();
        using var cancellation = new CancellationTokenSource();
        var dialog = new FakeDialog();
        var shown = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gate.ShowOwnedAsync(
            () => { cancellation.Cancel(); return dialog; },
            _ => { shown = true; return Task.CompletedTask; }, cancellation.Token));

        Assert.False(shown);
        Assert.Equal(1, dialog.DisposeCount);
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    private sealed class FakeDialog(Func<Task>? dispose = null) : IAsyncDisposable
    {
        public int DisposeCount { get; private set; }

        public async ValueTask DisposeAsync()
        {
            DisposeCount++;
            if (dispose is not null)
                await dispose();
        }
    }
}
