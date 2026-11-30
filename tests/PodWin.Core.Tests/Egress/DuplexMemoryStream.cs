using System.Buffers;
using System.IO.Pipelines;

namespace PodWin.Core.Tests.Egress;

internal sealed class DuplexMemoryStream : Stream
{
    private readonly PipeReader reader;
    private readonly PipeWriter writer;
    private bool readCompleted;
    private bool writeCompleted;

    private DuplexMemoryStream(PipeReader reader, PipeWriter writer)
    {
        this.reader = reader;
        this.writer = writer;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public static (DuplexMemoryStream Host, DuplexMemoryStream Relay) CreatePair()
    {
        var hostToRelay = new Pipe();
        var relayToHost = new Pipe();
        return (
            new(relayToHost.Reader, hostToRelay.Writer),
            new(hostToRelay.Reader, relayToHost.Writer));
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            ReadResult result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            ReadOnlySequence<byte> source = result.Buffer;
            int count = (int)Math.Min(buffer.Length, source.Length);
            if (count != 0)
            {
                source.Slice(0, count).CopyTo(buffer.Span);
                reader.AdvanceTo(source.GetPosition(count));
                return count;
            }

            reader.AdvanceTo(source.Start, source.End);
            if (result.IsCompleted)
                return 0;
        }
    }

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        FlushResult result = await writer.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (result.IsCanceled)
            throw new OperationCanceledException(cancellationToken);
        if (result.IsCompleted)
            throw new IOException("The duplex stream peer has ended.");
    }

    public override void Flush() { }
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public void CompleteWrites()
    {
        if (writeCompleted)
            return;
        writeCompleted = true;
        writer.Complete();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CompleteWrites();
            CompleteReads();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!writeCompleted)
        {
            writeCompleted = true;
            await writer.CompleteAsync().ConfigureAwait(false);
        }
        if (!readCompleted)
        {
            readCompleted = true;
            await reader.CompleteAsync().ConfigureAwait(false);
        }
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private void CompleteReads()
    {
        if (readCompleted)
            return;
        readCompleted = true;
        reader.Complete();
    }
}
