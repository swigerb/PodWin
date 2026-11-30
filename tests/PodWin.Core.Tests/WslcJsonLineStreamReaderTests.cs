using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class WslcJsonLineStreamReaderTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public async Task StatsSampleLinesAreReadUntilCleanProcessExit()
    {
        using var reader = new StringReader(Fixture("stats-samples.json"));
        var items = await ReadAll(WslcJsonLineStreamReader.ReadStatsAsync(reader, Task.FromResult(0)));

        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Null(item.Diagnostic));
        Assert.Equal(["synthetic-a", "synthetic-b"], items.Select(item => item.Value!.ID));
    }

    [Fact]
    public async Task EventSampleLinesAreReadWithTheirTypesAndLineNumbers()
    {
        using var reader = new StringReader(Fixture("events.json"));
        var items = await ReadAll(WslcJsonLineStreamReader.ReadEventsAsync(reader, Task.FromResult(0)));

        Assert.Equal(["container", "image", "network", "volume", "future-kind"],
            items.Select(item => item.Value!.Type));
        Assert.Equal([1L, 2L, 3L, 4L, 5L], items.Select(item => item.LineNumber));
    }

    [Fact]
    public async Task MalformedLineProducesDiagnosticAndDoesNotStopLaterRecords()
    {
        var records = Fixture("events.json").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var reader = new StringReader($"{records[0]}\n{{invalid}}\n{records[1]}");
        var items = await ReadAll(WslcJsonLineStreamReader.ReadEventsAsync(reader, Task.FromResult(0)));

        Assert.Equal("container", items[0].Value!.Type);
        var diagnostic = Assert.IsType<WslcJsonLineDiagnostic>(items[1].Diagnostic);
        Assert.Equal((2L, WslcJsonLineDiagnosticKind.MalformedRecord),
            (diagnostic.LineNumber, diagnostic.Kind));
        Assert.Equal("image", items[2].Value!.Type);
    }

    [Fact]
    public async Task DiagnosticLimitFailsInsteadOfSilentlyDroppingFurtherMalformedLines()
    {
        using var reader = new StringReader("bad\nbad\n");
        await using var stream = WslcJsonLineStreamReader.ReadEventsAsync(
            reader, Task.FromResult(0), new WslcJsonLineReaderOptions { MaxDiagnostics = 1 })
            .GetAsyncEnumerator();

        Assert.True(await stream.MoveNextAsync());
        Assert.NotNull(stream.Current.Diagnostic);
        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(
            () => stream.MoveNextAsync().AsTask());
        Assert.Equal(WslcJsonLineStreamFailureKind.DiagnosticLimitExceeded, error.Kind);
        Assert.Equal(2, error.LineNumber);
    }

    [Fact]
    public async Task OversizedLineFailsWithTypedFailure()
    {
        using var reader = new StringReader(new string('x', 65));
        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(() =>
            ReadAll(WslcJsonLineStreamReader.ReadEventsAsync(
                reader, Task.FromResult(0), new WslcJsonLineReaderOptions { MaxLineLength = 64 })));

        Assert.Equal(WslcJsonLineStreamFailureKind.LineTooLong, error.Kind);
        Assert.Equal(1, error.LineNumber);
    }

    [Fact]
    public async Task TotalUtf8ByteLimitFailsWithTypedFailure()
    {
        using var reader = new StringReader("éé");
        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(() =>
            ReadAll(WslcJsonLineStreamReader.ReadEventsAsync(
                reader, Task.FromResult(0), new WslcJsonLineReaderOptions { MaxTotalBytes = 3 })));

        Assert.Equal(WslcJsonLineStreamFailureKind.TotalBytesExceeded, error.Kind);
    }

    [Fact]
    public async Task NonzeroExitFailsAfterRecordsAreProvisional()
    {
        using var reader = new StringReader(Fixture("stats-samples.json").Split('\n')[0]);
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var stream = WslcJsonLineStreamReader.ReadStatsAsync(reader, exit.Task).GetAsyncEnumerator();

        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("synthetic-a", stream.Current.Value!.ID);
        var pending = stream.MoveNextAsync().AsTask();
        Assert.False(pending.IsCompleted);
        exit.SetResult(7);
        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(() => pending);

        Assert.Equal(WslcJsonLineStreamFailureKind.ProcessFailed, error.Kind);
        Assert.Equal(7, error.ExitCode);
    }

    [Fact]
    public async Task FaultedProcessExitIsAnAbnormalEnd()
    {
        using var reader = new StringReader("");
        var exit = Task.FromException<int>(new IOException("process wait failed"));

        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(() =>
            ReadAll(WslcJsonLineStreamReader.ReadEventsAsync(reader, exit)));

        Assert.Equal(WslcJsonLineStreamFailureKind.ProcessExitedAbnormally, error.Kind);
    }

    [Fact]
    public async Task CancellationDuringReadPropagatesAsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var reader = new BlockingReader();
        await using var stream = WslcJsonLineStreamReader.ReadEventsAsync(
            reader, Task.FromResult(0), cancellationToken: cancellation.Token).GetAsyncEnumerator();
        var pending = stream.MoveNextAsync().AsTask();

        await reader.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task CancellationWhileWaitingForProcessExitPropagatesAsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var reader = new StringReader("");
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var stream = WslcJsonLineStreamReader.ReadEventsAsync(
            reader, exit.Task, cancellationToken: cancellation.Token).GetAsyncEnumerator();
        var pending = stream.MoveNextAsync().AsTask();

        Assert.False(pending.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private static async Task<List<WslcJsonLineStreamItem<T>>> ReadAll<T>(
        IAsyncEnumerable<WslcJsonLineStreamItem<T>> stream) where T : class
    {
        List<WslcJsonLineStreamItem<T>> items = [];
        await foreach (var item in stream)
            items.Add(item);
        return items;
    }

    private sealed class BlockingReader : TextReader
    {
        public TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(
            Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            Entered.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
