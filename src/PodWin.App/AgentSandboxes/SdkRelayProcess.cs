using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.WSL.Containers;
using PodWin.Core;
using Windows.Storage.Streams;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.App.AgentSandboxes;

internal sealed class SdkRelayProcess : ISandboxRelayProcess
{
    private readonly SdkProcess process;
    private readonly ProcessExitHandler exitHandler;
    private Stream? input;
    private Stream? output;
    private Stream? error;
    private int exited;
    private int disposed;

    public SdkRelayProcess(SdkProcess process)
    {
        this.process = process;
        exitHandler = code =>
        {
            if (Interlocked.Exchange(ref exited, 1) == 0)
            {
                Exited?.Invoke(code);
            }
        };
        process.Exited += exitHandler;
    }

    public event Action<int>? Exited;

    public Stream Input =>
        input ??
        throw new InvalidOperationException(
            "The relay process has not started.");

    public Stream Output =>
        output ??
        throw new InvalidOperationException(
            "The relay process has not started.");

    public Stream Error =>
        error ??
        throw new InvalidOperationException(
            "The relay process has not started.");

    public void Start()
    {
        process.Start();
        try
        {
            input = new SdkRelayOutputStream(
                process.GetInputStream());
            output = new SdkRelayInputStream(
                process.GetOutputStream(
                    ProcessOutputHandle.StandardOutput));
            error = new SdkRelayInputStream(
                process.GetOutputStream(
                    ProcessOutputHandle.StandardError));
        }
        catch
        {
            input?.Dispose();
            output?.Dispose();
            error?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        process.Exited -= exitHandler;
        Exited = null;
        input?.Dispose();
        output?.Dispose();
        error?.Dispose();
        process.Dispose();
    }
}

internal sealed class SdkRelayInputStream(
    IInputStream stream) : Stream
{
    private int disposed;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;

    public override long Length =>
        throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken token = default)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        IBuffer read = await stream
            .ReadAsync(
                new Windows.Storage.Streams.Buffer(
                    (uint)buffer.Length),
                (uint)buffer.Length,
                InputStreamOptions.None)
            .AsTask(token)
            .ConfigureAwait(false);
        byte[] bytes = read.ToArray();
        bytes.CopyTo(buffer);
        return bytes.Length;
    }

    public override void Flush()
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing &&
            Interlocked.Exchange(ref disposed, 1) == 0)
        {
            stream.Dispose();
        }

        base.Dispose(disposing);
    }

    public override int Read(
        byte[] buffer,
        int offset,
        int count) =>
        throw new NotSupportedException();

    public override long Seek(
        long offset,
        SeekOrigin origin) =>
        throw new NotSupportedException();

    public override void SetLength(long value) =>
        throw new NotSupportedException();

    public override void Write(
        byte[] buffer,
        int offset,
        int count) =>
        throw new NotSupportedException();
}

internal sealed class SdkRelayOutputStream(
    IOutputStream stream) : Stream
{
    private int disposed;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;

    public override long Length =>
        throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken token = default)
    {
        byte[] bytes = buffer.ToArray();
        for (int offset = 0; offset < bytes.Length;)
        {
            uint count = await stream
                .WriteAsync(
                    bytes.AsBuffer(
                        offset,
                        bytes.Length - offset))
                .AsTask(token)
                .ConfigureAwait(false);
            if (count == 0)
            {
                throw new IOException(
                    "The relay stream stopped accepting bytes.");
            }

            offset += checked((int)count);
        }

        await FlushAsync(token).ConfigureAwait(false);
    }

    public override Task FlushAsync(
        CancellationToken token) =>
        stream.FlushAsync().AsTask(token);

    public override void Flush()
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing &&
            Interlocked.Exchange(ref disposed, 1) == 0)
        {
            stream.Dispose();
        }

        base.Dispose(disposing);
    }

    public override void Write(
        byte[] buffer,
        int offset,
        int count) =>
        throw new NotSupportedException();

    public override int Read(
        byte[] buffer,
        int offset,
        int count) =>
        throw new NotSupportedException();

    public override long Seek(
        long offset,
        SeekOrigin origin) =>
        throw new NotSupportedException();

    public override void SetLength(long value) =>
        throw new NotSupportedException();
}
