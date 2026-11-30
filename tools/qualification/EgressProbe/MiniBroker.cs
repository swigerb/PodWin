using System.Globalization;
using System.Security.Cryptography;
using Microsoft.WSL.Containers;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.Qualification.EgressProbe;

internal sealed class MiniBroker : IAsyncDisposable
{
    private readonly Container container;
    private readonly ProbeProcess process;
    private readonly ProbePipes pipes;
    private readonly ushort port;
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly string marker;
    private readonly List<int> frameReadCounts = [];
    private int smallestReadChunkBytes = int.MaxValue;
    private long echoedBytes;
    private bool disposed;
    private Task stderrDrain = Task.CompletedTask;

    public string Marker => marker;
    public ushort Port => port;
    public Task<int> Exited => process.Exited;
    public IReadOnlyList<int> FrameReadCounts => frameReadCounts;
    public int SmallestReadChunkBytes =>
        smallestReadChunkBytes == int.MaxValue ? 0 : smallestReadChunkBytes;
    public long EchoedBytes => echoedBytes;

    private MiniBroker(
        Container container, ProbeProcess process, ProbePipes pipes, ushort port, string marker)
    {
        this.container = container;
        this.process = process;
        this.pipes = pipes;
        this.port = port;
        this.marker = marker;
    }

    public static async Task<MiniBroker> StartAsync(
        Container container, string variant, StreamAdapter adapter, TimeSpan timeout, CancellationToken token)
    {
        ushort port = (ushort)RandomNumberGenerator.GetInt32(20_000, 60_000);
        string scriptName = variant switch
        {
            "python" => "relay.py",
            "perl" => "relay.pl",
            _ => throw new ArgumentException("The relay variant must be python or perl.", nameof(variant))
        };
        string marker = ProbeProcesses.NewHelperMarker();
        string[] command = variant == "python"
            ? ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.Read(scriptName, marker), "pwrp1",
                port.ToString(CultureInfo.InvariantCulture)]
            : ["perl", "-e", ProbeScripts.Read(scriptName, marker), "--", "pwrp1",
                port.ToString(CultureInfo.InvariantCulture)];
        SdkProcess native = ProbeProcesses.CreateStream(container, command);
        var process = new ProbeProcess(native);
        ProbePipes? pipes = null;
        Task? stderrDrain = null;
        try
        {
            process.Start();
            pipes = ProbeStreamHelpers.Open(native, adapter);
            var broker = new MiniBroker(container, process, pipes, port, marker);
            stderrDrain = broker.DrainStderrAsync(token);
            broker.stderrDrain = stderrDrain;
            await broker.SendAsync(PwrpFrameCodec.Hello(1, 0, port), token).ConfigureAwait(false);
            PwrpFrame hello = await broker.ReadFrameAsync(timeout, token).ConfigureAwait(false);
            broker.ValidateRelayHello(hello, variant);
            return broker;
        }
        catch (Exception ex)
        {
            await ProbeStreamHelpers.StopHelperAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (stderrDrain is not null)
            {
                try
                {
                    await stderrDrain.WaitAsync(
                        TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
            }
            if (pipes is not null)
                await pipes.DisposeAsync().ConfigureAwait(false);
            process.Dispose();
            throw new MiniBrokerStartupException(
                ex,
                process.Exited.IsCompleted,
                process.Exited.IsCompletedSuccessfully ? process.Exited.Result : null);
        }
    }

    public async Task<MiniBrokerRoundTrip> EchoOneStreamAsync(
        Func<Task<EventProcessResult>> clientFactory, int expectedBytes, CancellationToken token)
    {
        Task<EventProcessResult> client = clientFactory();
        uint stream = 0;
        uint sendWindow = PwrpFrameCodec.InitialWindow;
        bool relayClosed = false;
        bool hostClosed = false;
        echoedBytes = 0;
        bool openSeen = false;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        while (ProbeDecisions.ShouldReadRelayFrame(
                   relayClosed, hostClosed, client.IsCompleted))
        {
            PwrpFrame frame = await ReadFrameAsync(
                !client.IsCompleted ? TimeSpan.FromSeconds(60) : TimeSpan.FromSeconds(10),
                token).ConfigureAwait(false);
            switch (frame.Type)
            {
                case PwrpFrameType.Open:
                    if (openSeen || frame.Stream <= stream)
                        throw new PwrpProtocolException("The relay reused or reordered an OPEN stream.");
                    var open = PwrpFrameCodec.DecodeOpen(frame.Payload.Span);
                    if (open.Port != 443 || !string.Equals(open.Host, "example.test", StringComparison.Ordinal))
                        throw new PwrpProtocolException("The relay opened an unexpected destination.");
                    stream = frame.Stream;
                    openSeen = true;
                    await SendAsync(PwrpFrameCodec.OpenResult(stream, 0), token).ConfigureAwait(false);
                    break;
                case PwrpFrameType.Data:
                    if (!openSeen || frame.Stream != stream)
                        throw new PwrpProtocolException("The relay sent DATA for an unknown stream.");
                    ReadOnlyMemory<byte> data = frame.Payload;
                    while (data.Length > 0)
                    {
                        int count = (int)Math.Min(data.Length, sendWindow);
                        if (count == 0)
                            throw new PwrpProtocolException("The broker send window was exhausted before WINDOW.");
                        ReadOnlyMemory<byte> chunk = data[..count];
                        hash.AppendData(chunk.Span);
                        echoedBytes += chunk.Length;
                        await SendAsync(PwrpFrameCodec.Data(stream, chunk), token).ConfigureAwait(false);
                        await SendAsync(PwrpFrameCodec.Window(stream, (uint)chunk.Length), token).ConfigureAwait(false);
                        sendWindow -= (uint)count;
                        data = data[count..];
                    }
                    break;
                case PwrpFrameType.Window:
                    sendWindow = checked(sendWindow + PwrpFrameCodec.DecodeWindow(frame.Payload.Span));
                    if (sendWindow > int.MaxValue)
                        throw new PwrpProtocolException("The relay granted an excessive broker window.");
                    break;
                case PwrpFrameType.Close:
                    relayClosed = true;
                    if (!hostClosed)
                    {
                        await SendAsync(PwrpFrameCodec.Close(stream), token).ConfigureAwait(false);
                        hostClosed = true;
                    }
                    break;
                default:
                    throw new PwrpProtocolException($"Unexpected PWRP frame {frame.Type}.");
            }
        }

        EventProcessResult result = await client.ConfigureAwait(false);
        return new MiniBrokerRoundTrip(
            result.ExitCode == 0 && echoedBytes == expectedBytes,
            result.ExitCode,
            result.TimedOut,
            echoedBytes,
            Convert.ToHexStringLower(hash.GetHashAndReset()),
            result.StandardOutput,
            result.StandardError);
    }

    public async Task<bool> WaitForViolationAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                await ReadFrameAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            }
        }
        catch (PwrpProtocolException)
        {
            return true;
        }
        catch (ProbeOperationException ex) when (ex.InnerException is TimeoutException)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    public async Task SendAsync(PwrpFrame frame, CancellationToken token)
    {
        byte[] bytes = PwrpFrameCodec.Encode(frame);
        await writeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await ProbeStreamHelpers.WriteAndFlushAsync(
                pipes.StandardInput, bytes, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        }
        finally
        {
            writeGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        await ProbeStreamHelpers.StopHelperAsync(
            container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        try { await stderrDrain.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { }
        await pipes.DisposeAsync().ConfigureAwait(false);
        process.Dispose();
        writeGate.Dispose();
    }

    private async Task<PwrpFrame> ReadFrameAsync(TimeSpan timeout, CancellationToken token)
    {
        if (stderrDrain.IsFaulted)
            await stderrDrain.ConfigureAwait(false);
        PwrpFrame frame;
        try
        {
            frame = await PwrpExactFrameReader.ReadAsync(
                (destination, readToken) => ProbeStreamHelpers.ReadAsync(
                    pipes.StandardOutput, destination, timeout, readToken),
                token,
                observation =>
                {
                    frameReadCounts.Add(observation.ReadCount);
                    smallestReadChunkBytes = Math.Min(
                        smallestReadChunkBytes, observation.SmallestChunkBytes);
                }).ConfigureAwait(false);
        }
        catch (EndOfStreamException ex)
        {
            throw new ProbeOperationException("stdout.read", ex);
        }
        if (stderrDrain.IsFaulted)
            await stderrDrain.ConfigureAwait(false);
        return frame;
    }

    private async Task DrainStderrAsync(CancellationToken token)
    {
        await PwrpExactReadLoop.DrainUntilEofAsync(
            (buffer, readToken) => PwrpExactReadLoop.ReadStderrAsync(
                (destination, cancellation) =>
                    pipes.StandardError.ReadAsync(destination, cancellation),
                buffer,
                readToken),
            1024,
            token).ConfigureAwait(false);
    }

    private void ValidateRelayHello(PwrpFrame frame, string variant)
    {
        byte expectedVariant = variant == "python" ? (byte)1 : (byte)2;
        PwrpFrame expected = PwrpFrameCodec.Hello(2, expectedVariant, port);
        if (frame.Type != PwrpFrameType.Hello || frame.Stream != 0 ||
            !frame.Payload.Span.SequenceEqual(expected.Payload.Span))
            throw new PwrpProtocolException("The relay HELLO did not match the assigned port and variant.");
    }

}

internal sealed record MiniBrokerRoundTrip(
    bool Success, int ClientExitCode, bool ClientTimedOut, long BrokerEchoBytes, string BrokerSha256,
    byte[] ClientOutput, byte[] ClientError);

internal sealed class MiniBrokerStartupException(
    Exception innerException, bool relayExited, int? relayExitCode)
    : Exception(innerException.Message, innerException)
{
    public bool RelayExited { get; } = relayExited;
    public int? RelayExitCode { get; } = relayExitCode;
}
