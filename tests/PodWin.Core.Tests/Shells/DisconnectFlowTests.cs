using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// What Disconnect does with its answer (#338): only a yes closes the connection. Cancel, Esc, an error and a window that
// closes while the question is open all leave PodWin connected.
public sealed class DisconnectFlowTests
{
    private sealed class Connection
    {
        public bool IsConnected { get; private set; } = true;

        public int Disconnects { get; private set; }

        public void Disconnect()
        {
            IsConnected = false;
            Disconnects++;
        }
    }

    // Runs a posted callback at once, on the thread that posts it, as the context of the window would: with itself as the
    // current context.
    private sealed class InlineContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                callback(state);
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }

    [Fact]
    public void WithNothingToAskItDisconnectsAtOnce()
    {
        var connection = new Connection();

        var pending = DisconnectFlow.RunAsync(null, connection.Disconnect);

        Assert.True(pending.IsCompletedSuccessfully);
        Assert.False(connection.IsConnected);
        Assert.Equal(1, connection.Disconnects);
    }

    [Fact]
    public async Task AYesDisconnectsOnceAndOnlyAfterTheAnswer()
    {
        var connection = new Connection();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = DisconnectFlow.RunAsync(answer.Task, connection.Disconnect);

        Assert.False(pending.IsCompleted);
        Assert.True(connection.IsConnected);
        answer.SetResult(true);
        await pending;
        Assert.False(connection.IsConnected);
        Assert.Equal(1, connection.Disconnects);
    }

    [Fact]
    public async Task CancelKeepsPodWinConnected()
    {
        var connection = new Connection();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = DisconnectFlow.RunAsync(answer.Task, connection.Disconnect);
        answer.SetResult(false);
        await pending;

        Assert.True(pending.IsCompletedSuccessfully);
        Assert.True(connection.IsConnected);
        Assert.Equal(0, connection.Disconnects);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerThatWasAlreadyGivenIsCarriedOutWithoutWaiting(bool yes)
    {
        var connection = new Connection();

        var pending = DisconnectFlow.RunAsync(Task.FromResult(yes), connection.Disconnect);

        Assert.True(pending.IsCompletedSuccessfully);
        await pending;
        Assert.Equal(yes ? 1 : 0, connection.Disconnects);
    }

    [Fact]
    public async Task AQuestionThatFailsOrIsCanceledByAClosingWindowLeavesPodWinConnectedAndTellsTheCaller()
    {
        var connection = new Connection();
        var canceled = new TaskCompletionSource<bool>();
        canceled.SetCanceled();
        var failed = new TaskCompletionSource<bool>();
        failed.SetException(new InvalidOperationException("the dialog could not be shown"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DisconnectFlow.RunAsync(canceled.Task, connection.Disconnect));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DisconnectFlow.RunAsync(failed.Task, connection.Disconnect));

        Assert.True(connection.IsConnected);
        Assert.Equal(0, connection.Disconnects);
    }

    [Fact]
    public void AYesDisconnectsWhereTheQuestionWasAskedAndNotOnTheThreadThatAnsweredIt()
    {
        var window = new InlineContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(window);
        try
        {
            SynchronizationContext? ranUnder = null;
            using var done = new ManualResetEventSlim();
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = DisconnectFlow.RunAsync(answer.Task, () =>
            {
                ranUnder = SynchronizationContext.Current;
                done.Set();
            });

            answer.SetResult(true);

            Assert.True(done.Wait(TimeSpan.FromSeconds(10)));
            Assert.Same(window, ranUnder);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
