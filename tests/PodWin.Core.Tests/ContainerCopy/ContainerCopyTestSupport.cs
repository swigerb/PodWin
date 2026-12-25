using System.Runtime.Versioning;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>A folder under the temp folder that a test owns. It is removed with everything in it.</summary>
internal sealed class CopyTestFolder : IDisposable
{
    public CopyTestFolder()
    {
        Root = Path.Combine(Path.GetTempPath(), "podwin-copy-tests-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Root);
        Target = Path.Combine(Root, "target");
        Directory.CreateDirectory(Target);
    }

    public string Root { get; }

    /// <summary>The folder that a copy writes into.</summary>
    public string Target { get; }

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>Every file and folder below the path with its size, so that a test can prove that nothing changed.</summary>
    public static IReadOnlyList<string> Snapshot(string path) =>
        Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories)
            .OrderBy(entry => entry, StringComparer.Ordinal)
            .Select(entry => Directory.Exists(entry)
                ? Path.GetRelativePath(path, entry) + "\\"
                : Path.GetRelativePath(path, entry) + ":" + new FileInfo(entry).Length + ":" +
                    File.GetLastWriteTimeUtc(entry).Ticks + ":" + File.ReadAllText(entry))
            .ToArray();

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// Stands in for <c>wslc</c>. It feeds a TAR to the output callback, or reads the file that it is given as its input the way
/// WSLc does and says how much it has taken. A test says how much it takes, and can act in the middle of the copy.
/// </summary>
internal sealed class FakeCopyProcess : IContainerCopyProcess
{
    private const int pieceBytes = 65_536;

    public List<IReadOnlyList<string>> Calls { get; } = [];

    public Func<Stream> Output { get; set; } = () => new MemoryStream();

    public int ExitCode { get; set; }

    public ContainerCopyProcessFailure Failure { get; set; }

    /// <summary>The process says that it stopped reading before the end of the file, as the real one does when it took a part of it.</summary>
    public bool InputEndsEarly { get; set; }

    /// <summary>How many bytes of its input the process takes before it stops. Null takes all of it.</summary>
    public long? TakeBytes { get; set; }

    /// <summary>Runs after the process has taken what it takes, for a test that must act in the middle of the copy, for example cancel.</summary>
    public Func<Task>? AfterTaking { get; set; }

    /// <summary>The process does not end by itself after it has taken its bytes. It ends with the cancel, like a process that is stuck.</summary>
    public bool WaitsForCancel { get; set; }

    /// <summary>What the process took of its input, as the bytes of the TAR.</summary>
    public byte[] Input { get; private set; } = [];

    /// <summary>The numbers that the process told as the bytes that it had taken, in order.</summary>
    public List<long> Taken { get; } = [];

    /// <summary>Runs on the process's thread after the streams are done, for a test that must act in the middle.</summary>
    public Func<Task>? AfterStreams { get; set; }

    public async Task<ContainerCopyProcessResult> RunAsync(
        IReadOnlyList<string> arguments, ContainerCopyStreams streams, CancellationToken cancellationToken)
    {
        Calls.Add(arguments);
        if (streams.ReadOutput is { } read)
        {
            await using var output = Output();
            await read(output, cancellationToken);
        }

        if (streams.Input is { } input)
            await TakeAsync(input, cancellationToken);

        if (AfterStreams is { } after)
            await after();
        return new ContainerCopyProcessResult(ExitCode, Failure, InputEndsEarly);
    }

    // Reads the file from its start, piece by piece, and tells after each piece how much it has taken. The real process tells
    // it once more after it has ended or was stopped, and so does this one.
    private async Task TakeAsync(ContainerCopyInput input, CancellationToken cancellationToken)
    {
        var length = Math.Min(TakeBytes ?? input.Length, input.Length);
        var bytes = new byte[length];
        long taken = 0;
        Tell(input, 0);
        try
        {
            while (taken < length)
            {
                var count = RandomAccess.Read(input.File, bytes.AsSpan((int)taken, (int)Math.Min(pieceBytes, length - taken)), taken);
                if (count == 0)
                    break;
                taken += count;
                Tell(input, taken);
            }

            Input = bytes[..(int)taken];
            if (AfterTaking is { } after)
                await after();
            if (WaitsForCancel)
                await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        finally
        {
            Tell(input, taken);
        }
    }

    private void Tell(ContainerCopyInput input, long taken)
    {
        Taken.Add(taken);
        input.Taken(taken);
    }
}

/// <summary>A stream that cancels a token once it has been given some bytes, like a person pressing Cancel mid-copy.</summary>
internal sealed class CancelingSink(CancellationTokenSource cancellation, long afterBytes) : Stream
{
    private long written;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => written;
    public override long Position
    {
        get => written;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        written += buffer.Length;
        if (written >= afterBytes)
            cancellation.Cancel();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>Delivers some bytes and then waits until the read is canceled, like a container that stops sending.</summary>
internal sealed class StallingStream(byte[] first, Action? delivered = null) : Stream
{
    private int position;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (position < first.Length)
        {
            var count = Math.Min(buffer.Length, first.Length - position);
            first.AsMemory(position, count).CopyTo(buffer);
            position += count;
            if (position == first.Length)
                delivered?.Invoke();
            return count;
        }

        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Reports to a callback on the thread of the caller, so that a test sees each report before the copy goes on.</summary>
internal sealed class SynchronousProgress(Action<ContainerCopyProgress> report) : IProgress<ContainerCopyProgress>
{
    public void Report(ContainerCopyProgress value) => report(value);
}

/// <summary>A stream that is full after some bytes, the way a disk is.</summary>
internal sealed class FullDiskStream(Stream inner, long capacity) : Stream
{
    private long written;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => written;
    public override long Position
    {
        get => written;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (written + buffer.Length > capacity)
            throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        inner.Write(buffer);
        written += buffer.Length;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush() => inner.Flush();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }
}

[SupportedOSPlatform("windows")]
internal static class CopyTestSession
{
    public static RuntimeSession Session { get; } = new(4, "podwin-test");

    public static string ContainerId { get; } = new('a', 64);

    public static RuntimeCapabilityContext Capabilities { get; } = new(
        "3.1.0", "3.1.0", "3.1.0", 26100, RuntimeArchitecture.X64, RuntimeChannel.Store);

    public static ContainerDownloadRequest Download(string target, string linuxPath, ContainerCopyLimits? limits = null) =>
        new(Session, ContainerId, linuxPath, target, limits ?? Small, Capabilities);

    /// <summary>Real limits, except that a test machine with a nearly full disk can still run the tests.</summary>
    public static ContainerCopyLimits Small { get; } = new() { MinFreeBytes = 0 };
}
