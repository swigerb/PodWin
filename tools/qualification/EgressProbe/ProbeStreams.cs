using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.Qualification.EgressProbe;

internal sealed class ProbeOperationException(string operation, Exception innerException)
    : IOException($"Probe operation '{operation}' failed.", innerException)
{
    public string Operation { get; } = operation;

    public static ProbeOperationException? Find(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is ProbeOperationException operation)
                return operation;
        return null;
    }

    public static Exception Root(Exception exception)
    {
        ProbeOperationException? operation = Find(exception);
        return operation?.InnerException ?? exception;
    }
}

internal interface IProbeReader : IDisposable
{
    string Operation { get; }
    Task<int> ReadAsync(Memory<byte> destination, CancellationToken token);
}

internal interface IProbeWriter : IDisposable
{
    string WriteOperation { get; }
    string FlushOperation { get; }
    Task WriteAsync(ReadOnlyMemory<byte> source, CancellationToken token);
    Task FlushAsync(CancellationToken token);
}

internal sealed class ManagedProbeReader : IProbeReader
{
    private readonly IInputStream stream;
    private readonly Stream adapted;

    public ManagedProbeReader(IInputStream stream, string operation)
    {
        this.stream = stream;
        Operation = operation;
        try
        {
            adapted = stream.AsStreamForRead(0);
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException(operation, ex);
        }
    }

    public string Operation { get; }

    public async Task<int> ReadAsync(Memory<byte> destination, CancellationToken token)
    {
        try
        {
            return await adapted.ReadAsync(destination, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException(Operation, ex);
        }
    }

    public void Dispose()
    {
        adapted.Dispose();
        stream.Dispose();
    }
}

internal sealed class ManagedProbeWriter : IProbeWriter
{
    private readonly IOutputStream stream;
    private readonly Stream adapted;

    public ManagedProbeWriter(IOutputStream stream)
    {
        this.stream = stream;
        try
        {
            adapted = stream.AsStreamForWrite(0);
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException(WriteOperation, ex);
        }
    }

    public string WriteOperation => "stdin.write";
    public string FlushOperation => "stdin.flush";

    public async Task WriteAsync(ReadOnlyMemory<byte> source, CancellationToken token)
    {
        try
        {
            await adapted.WriteAsync(source, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException(WriteOperation, ex);
        }
    }

    public async Task FlushAsync(CancellationToken token)
    {
        try
        {
            await adapted.FlushAsync(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException(FlushOperation, ex);
        }
    }

    public void Dispose()
    {
        adapted.Dispose();
        stream.Dispose();
    }
}

internal sealed class RawProbeReader(
    IInputStream stream,
    InputStreamOptions options,
    string operation) : IProbeReader
{
    public string Operation { get; } = operation;

    public async Task<int> ReadAsync(Memory<byte> destination, CancellationToken token)
    {
        try
        {
            var buffer = new Windows.Storage.Streams.Buffer((uint)destination.Length);
            IBuffer read = await stream.ReadAsync(
                buffer, (uint)destination.Length, options).AsTask(token).ConfigureAwait(false);
            byte[] bytes = read.ToArray();
            bytes.CopyTo(destination);
            return bytes.Length;
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException(Operation, ex);
        }
    }

    public void Dispose() => stream.Dispose();
}

internal sealed class RawProbeWriter(IOutputStream stream) : IProbeWriter
{
    public string WriteOperation => "stdin.write";
    public string FlushOperation => "stdin.flush";

    public async Task WriteAsync(ReadOnlyMemory<byte> source, CancellationToken token)
    {
        try
        {
            byte[] bytes = source.ToArray();
            int offset = 0;
            while (offset < bytes.Length)
            {
                IBuffer remaining = bytes.AsBuffer(offset, bytes.Length - offset);
                uint written = await stream.WriteAsync(remaining).AsTask(token).ConfigureAwait(false);
                if (written == 0)
                    throw new IOException("The output stream stopped accepting bytes.");
                offset += checked((int)written);
            }
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException(WriteOperation, ex);
        }
    }

    public async Task FlushAsync(CancellationToken token)
    {
        try
        {
            await stream.FlushAsync().AsTask(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not ProbeOperationException)
        {
            throw new ProbeOperationException(FlushOperation, ex);
        }
    }

    public void Dispose() => stream.Dispose();
}

internal sealed class ProbePipes : IAsyncDisposable
{
    private bool disposed;
    private bool standardInputDisposed;
    private bool standardOutputDisposed;

    public required IProbeReader StandardOutput { get; init; }
    public required IProbeReader StandardError { get; init; }
    public required IProbeWriter StandardInput { get; init; }

    public static ProbePipes Create(
        StreamAdapter adapter, IOutputStream input, IInputStream output, IInputStream error)
    {
        return adapter switch
        {
            StreamAdapter.Managed => new ProbePipes
            {
                StandardInput = new ManagedProbeWriter(input),
                StandardOutput = new ManagedProbeReader(output, "stdout.read"),
                StandardError = new ManagedProbeReader(error, "stderr.read")
            },
            StreamAdapter.Raw => new ProbePipes
            {
                StandardInput = new RawProbeWriter(input),
                StandardOutput = new RawProbeReader(
                    output, InputStreamOptions.Partial, "stdout.read"),
                StandardError = new RawProbeReader(
                    error, InputStreamOptions.Partial, "stderr.read")
            },
            StreamAdapter.Exact => new ProbePipes
            {
                StandardInput = new RawProbeWriter(input),
                StandardOutput = new RawProbeReader(
                    output, InputStreamOptions.None, "stdout.read"),
                StandardError = new RawProbeReader(
                    error, InputStreamOptions.None, "stderr.read")
            },
            _ => throw new ArgumentOutOfRangeException(nameof(adapter))
        };
    }

    public void DisposeStandardInput()
    {
        if (standardInputDisposed)
            return;
        standardInputDisposed = true;
        StandardInput.Dispose();
    }

    public void DisposeStandardOutput()
    {
        if (standardOutputDisposed)
            return;
        standardOutputDisposed = true;
        StandardOutput.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        if (disposed)
            return ValueTask.CompletedTask;
        disposed = true;
        try { DisposeStandardInput(); } catch { }
        try { DisposeStandardOutput(); } catch { }
        try { StandardError.Dispose(); } catch { }
        return ValueTask.CompletedTask;
    }
}

internal static class StreamAccessProbe
{
    public static Dictionary<string, object?> TryGet(
        string operation, Func<IDisposable> get)
    {
        try
        {
            get().Dispose();
            return new() { ["result"] = "ok", ["operation"] = operation };
        }
        catch (Exception ex)
        {
            Exception root = ProbeOperationException.Root(ex);
            return new()
            {
                ["result"] = "exception",
                ["operation"] = operation,
                ["error"] = EvidenceSanitizer.SanitizeCurrent(root.GetType().Name),
                ["hresult"] = root.HResult
            };
        }
    }

    public static (
        Dictionary<string, object?> Input,
        Dictionary<string, object?> Output,
        Dictionary<string, object?> Error) BeforeStart(SdkProcess process) =>
    (
        TryGet("stdin.open", () => process.GetInputStream()),
        TryGet(
            "stdout.open",
            () => process.GetOutputStream(
                Microsoft.WSL.Containers.ProcessOutputHandle.StandardOutput)),
        TryGet(
            "stderr.open",
            () => process.GetOutputStream(
                Microsoft.WSL.Containers.ProcessOutputHandle.StandardError))
    );

    public static (
        Dictionary<string, object?> Input,
        Dictionary<string, object?> Output,
        Dictionary<string, object?> Error) AfterStart(SdkProcess process) =>
        BeforeStart(process);
}
