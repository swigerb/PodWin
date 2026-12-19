using System.Text;

namespace PodWin.Core;

public enum LogOutput { StandardOutput, StandardError }
public sealed record LogLine(long Id, LogOutput Stream, string Text, bool IsTruncated);
public sealed record LogSnapshot(IReadOnlyList<LogLine> Lines, long DroppedLines, long TruncatedLines);
public readonly record struct LogChunk(LogOutput Stream, ReadOnlyMemory<byte> Bytes);

/// <summary>
/// Supplies at most 4096 UTF-8 bytes per chunk, valid until the next MoveNext.
/// Implementations must honor cancellation, release their operation when enumeration is
/// disposed, surface owner loss as a failure, and never reconnect implicitly.
/// </summary>
public interface IContainerLogSource
{
    IAsyncEnumerable<LogChunk> ReadAsync(CancellationToken cancellationToken);
}

public sealed class ContainerLogBuffer
{
    private readonly object gate = new();
    private readonly Queue<LogLine> lines = new();
    private readonly int capacity;
    private long nextId, dropped, truncated;

    public ContainerLogBuffer(int capacity = 2000, int lineLimit = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lineLimit);
        this.capacity = capacity;
        LineLimit = lineLimit;
    }

    public int LineLimit { get; }
    public LogSnapshot Snapshot()
    {
        lock (gate) return new(lines.ToArray(), dropped, truncated);
    }

    internal void Append(LogOutput stream, string text, bool isTruncated)
    {
        lock (gate)
        {
            if (lines.Count == capacity) { lines.Dequeue(); dropped++; }
            if (isTruncated) truncated++;
            lines.Enqueue(new(++nextId, stream, text, isTruncated));
        }
    }
}

/// <summary>One view-local subscription; Completion preserves source failures. No persistence.</summary>
public sealed class ContainerLogSubscription : IAsyncDisposable
{
    private static readonly TimeSpan drainTimeout = TimeSpan.FromMilliseconds(250);
    private readonly CancellationTokenSource stop;
    private readonly TimeProvider timeProvider;
    private readonly object disposalGate = new();
    private Task? disposal;
    public ContainerLogBuffer Buffer { get; }
    public Task Completion { get; }

    public ContainerLogSubscription(IContainerLogSource source, ContainerLogBuffer buffer,
        CancellationToken cancellationToken = default)
        : this(source, buffer, TimeProvider.System, cancellationToken)
    {
    }

    internal ContainerLogSubscription(
        IContainerLogSource source,
        ContainerLogBuffer buffer,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(timeProvider);
        Buffer = buffer;
        this.timeProvider = timeProvider;
        stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Completion = ReadAsync(source, stop.Token);
    }

    private async Task ReadAsync(IContainerLogSource source, CancellationToken token)
    {
        var stdout = new LineDecoder(Buffer, LogOutput.StandardOutput);
        var stderr = new LineDecoder(Buffer, LogOutput.StandardError);
        try
        {
            token.ThrowIfCancellationRequested();
            // Pull-based consumption adds no unbounded producer queue.
            await foreach (var chunk in source.ReadAsync(token).WithCancellation(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                if (chunk.Bytes.Length > 4096 || !Enum.IsDefined(chunk.Stream))
                    throw new InvalidDataException("Invalid log chunk contract.");
                (chunk.Stream == LogOutput.StandardOutput ? stdout : stderr).Feed(chunk.Bytes.Span);
                // Yield even when a fake or buffered producer completes synchronously.
                await Task.Yield();
            }
            token.ThrowIfCancellationRequested();
        }
        finally { stdout.Finish(); stderr.Finish(); }
    }

    public ValueTask DisposeAsync()
    {
        lock (disposalGate) return new(disposal ??= StopCoreAsync(drain: false));
    }

    public Task StopAsync()
    {
        lock (disposalGate) return disposal ??= StopCoreAsync(drain: true);
    }

    private async Task StopCoreAsync(bool drain)
    {
        if (drain && !Completion.IsCompleted)
        {
            try { await Completion.WaitAsync(drainTimeout, timeProvider).ConfigureAwait(false); }
            catch (TimeoutException) { }
            catch (Exception) when (Completion.IsCompleted) { }
        }
        await stop.CancelAsync().ConfigureAwait(false);
        try { await Completion.ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { stop.Dispose(); }
    }

    private sealed class LineDecoder(ContainerLogBuffer buffer, LogOutput stream)
    {
        private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        private readonly char[] characters = new char[4098];
        private readonly StringBuilder line = new();
        private bool truncated, afterCarriageReturn;
        private EscapeState escape;
        private enum EscapeState { Text, Escape, Intermediate, Csi, String, StringEscape }

        public void Feed(ReadOnlySpan<byte> bytes, bool flush = false)
        {
            int count = decoder.GetChars(bytes, characters, flush);
            foreach (char value in characters.AsSpan(0, count))
            {
                if (StripEscape(value)) continue;
                if (value == '\n' && afterCarriageReturn) { afterCarriageReturn = false; continue; }
                afterCarriageReturn = value == '\r';
                if (value is '\r' or '\n') { Emit(); continue; }
                if (char.IsControl(value) && value != '\t') continue;
                if (line.Length < buffer.LineLimit) line.Append(value);
                else truncated = true;
            }
        }

        private bool StripEscape(char value)
        {
            if (value == '\x1b')
            {
                escape = escape is EscapeState.String or EscapeState.StringEscape
                    ? EscapeState.StringEscape : EscapeState.Escape;
                return true;
            }
            if (escape == EscapeState.StringEscape)
            {
                escape = value == '\\' ? EscapeState.Text : EscapeState.String;
                return true;
            }
            if (escape == EscapeState.String)
            {
                if (value is '\a' or '\u009c') escape = EscapeState.Text;
                return true;
            }
            if (value is '\u009b' or '\u009d' or '\u0090' or '\u0098' or '\u009e' or '\u009f')
            {
                escape = value == '\u009b' ? EscapeState.Csi : EscapeState.String;
                return true;
            }
            if (escape == EscapeState.Escape)
            {
                escape = value switch
                {
                    '[' => EscapeState.Csi,
                    ']' or 'P' or 'X' or '^' or '_' => EscapeState.String,
                    >= '\x20' and <= '\x2f' => EscapeState.Intermediate,
                    _ => EscapeState.Text
                };
                return true;
            }
            if (escape is EscapeState.Csi or EscapeState.Intermediate)
            {
                if (value >= (escape == EscapeState.Csi ? '\x40' : '\x30') && value <= '\x7e')
                    escape = EscapeState.Text;
                return true;
            }
            return false;
        }

        private void Emit()
        {
            if (line.Length > 0 && char.IsHighSurrogate(line[^1]))
            {
                line.Length--;
                truncated = true;
            }
            buffer.Append(stream, line.ToString(), truncated);
            line.Clear();
            truncated = false;
        }

        public void Finish()
        {
            Feed([], flush: true);
            if (line.Length > 0 || truncated) Emit();
        }
    }
}
