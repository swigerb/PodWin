using System.Runtime.CompilerServices;
using System.Text;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ContainerLogStreamTests
{
    [Fact]
    public async Task EvictionRetainsStableIdentitiesStreamsAndVisibleLoss()
    {
        var buffer = new ContainerLogBuffer(2, 4);
        await using var view = new ContainerLogSubscription(new Chunks(
            Chunk("first\n"), Chunk("second\n", LogOutput.StandardError), Chunk("end\n")), buffer);
        await view.Completion;
        var snapshot = buffer.Snapshot();
        Assert.Equal(1, snapshot.DroppedLines);
        Assert.Equal(2, snapshot.TruncatedLines);
        Assert.Equal([2L, 3L], snapshot.Lines.Select(line => line.Id));
        Assert.Equal(["seco", "end"], snapshot.Lines.Select(line => line.Text));
        Assert.Equal(LogOutput.StandardError, snapshot.Lines[0].Stream);
        Assert.True(snapshot.Lines[0].IsTruncated);
        Assert.False(snapshot.Lines[1].IsTruncated);
        Assert.Equal(snapshot.Lines, buffer.Snapshot().Lines);
    }

    [Fact]
    public async Task EveryByteBoundaryPreservesUnicodeAndStripsSplitVtSequences()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(
            "\x1b[31mA\U0001f600\u4e16\x1b[0m\x1b]title\aB\x1bPprivate\x1b\\C\x1b(B\r\nlast");
        var chunks = bytes.Select(value => new LogChunk(LogOutput.StandardOutput, new byte[] { value })).ToArray();
        var buffer = new ContainerLogBuffer();
        await using var view = new ContainerLogSubscription(new Chunks(chunks), buffer);
        await view.Completion;
        Assert.Equal(["A\U0001f600\u4e16BC", "last"], buffer.Snapshot().Lines.Select(line => line.Text));
    }

    [Fact]
    public async Task DecodersAndEscapeStatesAreIndependentAcrossStreams()
    {
        var buffer = new ContainerLogBuffer();
        await using var view = new ContainerLogSubscription(new Chunks(
            new(LogOutput.StandardOutput, new byte[] { 0xe2 }),
            Chunk("\x1b[", LogOutput.StandardError),
            new(LogOutput.StandardOutput, new byte[] { 0x82, 0xac, 10 }),
            Chunk("31merror\n", LogOutput.StandardError)), buffer);
        await view.Completion;
        Assert.Equal(["\u20ac", "error"], buffer.Snapshot().Lines.Select(line => line.Text));
        Assert.Equal([LogOutput.StandardOutput, LogOutput.StandardError],
            buffer.Snapshot().Lines.Select(line => line.Stream));
    }

    [Fact]
    public async Task LongUnterminatedLineIsBoundedWithoutSplittingSurrogatePairs()
    {
        var buffer = new ContainerLogBuffer(1, 2);
        await using var view = new ContainerLogSubscription(new Chunks(
            Chunk("a\U0001f600"), Chunk(new string('x', 4000)), Chunk("\n")), buffer);
        await view.Completion;
        var line = Assert.Single(buffer.Snapshot().Lines);
        Assert.Equal("a", line.Text);
        Assert.True(line.IsTruncated);
        Assert.Equal(1, buffer.Snapshot().TruncatedLines);
    }

    [Fact]
    public async Task DisposalCancelsBlockedFollowAndDisposesEnumeratorExactlyOnce()
    {
        var source = new FollowingSource();
        var view = new ContainerLogSubscription(source, new());
        await source.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await view.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await view.DisposeAsync();
        Assert.Equal(1, source.Disposals);
        Assert.True(view.Completion.IsCanceled);
        Assert.Equal("partial", Assert.Single(view.Buffer.Snapshot().Lines).Text);
    }

    [Fact]
    public async Task AppExitTokenStopsFollowWithoutNavigation()
    {
        using var exit = new CancellationTokenSource();
        var source = new FollowingSource();
        await using var view = new ContainerLogSubscription(source, new(), exit.Token);
        await source.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await exit.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => view.Completion);
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task OwnerLossIsAFailureNotEmptySuccessOrReconnect()
    {
        var source = new FollowingSource(fail: true);
        var view = new ContainerLogSubscription(source, new());
        await Assert.ThrowsAsync<IOException>(() => view.Completion);
        await Assert.ThrowsAsync<IOException>(() => view.DisposeAsync().AsTask());
        Assert.Equal(1, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.Equal("partial", Assert.Single(view.Buffer.Snapshot().Lines).Text);
    }

    [Fact]
    public async Task FastProducerEvictsWithoutAccumulatingAQueue()
    {
        var buffer = new ContainerLogBuffer(3, 10);
        await using var view = new ContainerLogSubscription(new Chunks(
            Enumerable.Repeat(Chunk("line\n"), 10_000).ToArray()), buffer);
        await view.Completion;
        Assert.Equal(9997, buffer.Snapshot().DroppedLines);
        Assert.Equal([9998L, 9999L, 10000L], buffer.Snapshot().Lines.Select(line => line.Id));
    }

    [Fact]
    public async Task InvalidChunkFailsExplicitly()
    {
        var view = new ContainerLogSubscription(new Chunks(new LogChunk(LogOutput.StandardOutput, new byte[4097])), new());
        await Assert.ThrowsAsync<InvalidDataException>(() => view.Completion);
        await Assert.ThrowsAsync<InvalidDataException>(() => view.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task PreCanceledSubscriptionNeverStartsSource()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var source = new FollowingSource();
        await using var view = new ContainerLogSubscription(source, new(), canceled.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => view.Completion);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task IncompleteUtf8IsReplacedAndIncompleteEscapeIsSuppressed()
    {
        var buffer = new ContainerLogBuffer();
        await using var view = new ContainerLogSubscription(new Chunks(
            Chunk("kept\x1b]unfinished", LogOutput.StandardError),
            new(LogOutput.StandardOutput, new byte[] { 0xe2 })), buffer);
        await view.Completion;
        Assert.Equal(["\ufffd", "kept"], buffer.Snapshot().Lines.Select(line => line.Text));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    public void InvalidBufferLimitsFailClosed(int capacity, int lineLimit) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContainerLogBuffer(capacity, lineLimit));

    [Fact]
    public void FollowArgumentsUseExactSessionAndTextFlags()
    {
        Assert.Equal(["--session", "Dev & Test", "container", "logs", "--tail", "0", "--follow",
            "--since", "2026-11-05T05:30:00.0000000Z", "abc"],
            ContainerLogArguments.Build(new(1, "Dev & Test"), "abc",
                new(true, 0, new DateTimeOffset(2026, 11, 5, 0, 30, 0, TimeSpan.FromHours(-5)), false)));
    }

    [Theory]
    [InlineData("--default", "abc", 1, 1)]
    [InlineData("test", "--follow", 1, 1)]
    [InlineData("test\n", "abc", 1, 1)]
    [InlineData("test", "abc\0", 1, 1)]
    [InlineData("test", "", 1, 1)]
    [InlineData("test", "abc", -1, 1)]
    [InlineData("test", "abc", 1, -1)]
    public void InvalidArgumentsFailClosed(string session, string target, int id, int tail) =>
        Assert.ThrowsAny<ArgumentException>(() => ContainerLogArguments.Build(new(id, session), target, new(Tail: tail)));

    private static LogChunk Chunk(string text, LogOutput stream = LogOutput.StandardOutput) =>
        new(stream, Encoding.UTF8.GetBytes(text));

    private sealed class Chunks(params LogChunk[] chunks) : IContainerLogSource
    {
        public async IAsyncEnumerable<LogChunk> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            foreach (var chunk in chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return chunk;
            }
        }
    }

    private sealed class FollowingSource(bool fail = false) : IContainerLogSource
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads, Disposals;
        public async IAsyncEnumerable<LogChunk> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Reads++;
            try
            {
                yield return Chunk("partial");
                Waiting.TrySetResult();
                if (fail) throw new IOException("Owner lost.");
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            finally { Disposals++; }
        }
    }
}
