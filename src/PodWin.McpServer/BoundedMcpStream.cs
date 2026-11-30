using System.Text;
using System.Text.Json;

namespace PodWin.McpServer;

// Validate a complete, bounded UTF-8 frame before the SDK's unbounded ReadLineAsync
// sees it. Invalid/truncated frames explicitly refuse the transport, with no dispatch.
public sealed class BoundedMcpStream(Stream inner, int frameLimit, bool validateRequests) : Stream
{
    public const int RequestLimit = 65536;
    // At most 1 MiB output, duplicated as structured JSON and escaped JSON text:
    // worst-case control characters need <14 MiB including the MCP envelope.
    public const int ResponseLimit = 16 * 1024 * 1024;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private readonly byte[] readBuffer = new byte[4096];
    private readonly MemoryStream frame = new();
    private byte[] ready = [];
    private int readyOffset;
    private int buffered;
    private int bufferOffset;
    private int written;
    public bool Refused { get; private set; }
    internal Action<JsonElement>? FrameObserver { get; init; }

    public static void ValidateJson(ReadOnlySpan<byte> utf8, int limit)
    {
        if (utf8.Length > limit)
            throw new IOException("MCP frame refused.");
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = 16 });
        var objects = new Stack<HashSet<string>>();
        try
        {
            _ = strictUtf8.GetCharCount(utf8);
            while (reader.Read())
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        objects.Push(new(StringComparer.Ordinal));
                        break;
                    case JsonTokenType.EndObject:
                        objects.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        if (!objects.Peek().Add(reader.GetString()!))
                            throw new IOException("MCP frame refused.");
                        break;
                    case JsonTokenType.String:
                        _ = reader.GetString();
                        break;
                }
            if (reader.BytesConsumed != utf8.Length || utf8.IsEmpty)
                throw new IOException("MCP frame refused.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or DecoderFallbackException)
        {
            throw new IOException("MCP frame refused.");
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
            return 0;
        while (readyOffset == ready.Length)
        {
            ready = [];
            readyOffset = 0;
            if (bufferOffset == buffered)
            {
                buffered = await inner.ReadAsync(readBuffer, cancellationToken).ConfigureAwait(false);
                bufferOffset = 0;
                if (buffered == 0)
                {
                    if (frame.Length != 0)
                        throw Refuse();
                    return 0;
                }
            }
            while (bufferOffset < buffered)
            {
                var next = readBuffer[bufferOffset++];
                if (next == (byte)'\n')
                {
                    if (validateRequests)
                    {
                        try { ValidateJson(frame.GetBuffer().AsSpan(0, checked((int)frame.Length)), frameLimit); }
                        catch (IOException) { Refused = true; throw; }
                    }
                    ObserveFrame();
                    frame.WriteByte(next);
                    ready = frame.ToArray();
                    frame.SetLength(0);
                    break;
                }
                if (frame.Length == frameLimit)
                    throw Refuse();
                frame.WriteByte(next);
            }
        }
        var count = Math.Min(buffer.Length, ready.Length - readyOffset);
        ready.AsMemory(readyOffset, count).CopyTo(buffer);
        readyOffset += count;
        return count;
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        CheckWrite(buffer.Span);
        await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    private void CheckWrite(ReadOnlySpan<byte> buffer)
    {
        foreach (var item in buffer)
        {
            if (item == (byte)'\n')
            {
                ObserveFrame();
                frame.SetLength(0);
                written = 0;
            }
            else if (++written > frameLimit)
                throw Refuse();
            else if (FrameObserver is not null)
                frame.WriteByte(item);
        }

    }

    private void ObserveFrame()
    {
        if (FrameObserver is null)
            return;
        try
        {
            using var json = JsonDocument.Parse(frame.GetBuffer().AsMemory(0, checked((int)frame.Length)));
            FrameObserver(json.RootElement);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            throw Refuse();
        }
    }

    private IOException Refuse()
    {
        Refused = true;
        return new IOException("MCP transport refused.");
    }

    public override bool CanRead => inner.CanRead;
    public override bool CanWrite => inner.CanWrite;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("MCP requires async I/O.");
    public override void Write(byte[] buffer, int offset, int count)
    {
        CheckWrite(buffer.AsSpan(offset, count));
        inner.Write(buffer, offset, count);
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            frame.Dispose();
        base.Dispose(disposing);
    }
}
