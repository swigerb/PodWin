using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using PodWin.Core.Contracts;

namespace PodWin.Core.Egress;

internal sealed class SandboxEgressTunnel : IDisposable
{
    private readonly object lifecycleSync = new();
    private readonly ISandboxRelayProcess process;
    private readonly EgressServices services;
    private readonly Func<EgressShutdownReason, Task> shutdown;
    private readonly Action changed;
    private readonly CancellationTokenSource stop = new();
    private readonly CancellationToken stopToken;
    private readonly TaskCompletionSource<int> exited =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<RelayFrame> frames =
        Channel.CreateBounded<RelayFrame>(
            new BoundedChannelOptions(64)
            {
                SingleReader = true,
                SingleWriter = false
            });
    private readonly ConcurrentDictionary<uint, Task> pumps = [];
    private readonly NetworkPolicy policy;
    private readonly byte variant;
    private Stream input = Stream.Null;
    private Stream output = Stream.Null;
    private Stream error = Stream.Null;
    private EgressBroker? broker;
    private Task? reader;
    private Task? writer;
    private Task? drain;
    private Task? timer;
    private Task? startRead;
    private Task? startWrite;
    private Func<uint, CancellationToken, Task<int>>? shutdownKill;
    private int shutdownAllowKill;
    private int startInFlight;
    private int processStarted;
    private int active;
    private int stopped;
    private int killStarted;
    private int inputDisposed;
    private int outputDisposed;
    private int errorDisposed;
    private int processDisposed;
    private int exitCode;
    private int writerPending;
    private int errorCode;
    private long lastWrite;
    private long pid;
    private long errorBytes;

    public SandboxEgressTunnel(
        NetworkPolicy policy,
        EgressServices services,
        ISandboxRelayProcess process,
        byte variant,
        ushort port,
        Func<EgressShutdownReason, Task> shutdown,
        Action changed)
    {
        this.policy = policy;
        this.services = services;
        this.process = process;
        this.variant = variant;
        Port = port;
        this.shutdown = shutdown;
        this.changed = changed;
        stopToken = stop.Token;
        process.Exited += OnProcessExited;
    }

    public ushort Port { get; }

    public uint RelayPid =>
        (uint)Volatile.Read(ref pid);

    public EgressBroker? Broker =>
        broker;

    public int? ErrorCode =>
        Volatile.Read(ref errorCode) == 0
            ? null
            : errorCode;

    public int PendingLoopCount =>
        Loops().Count(task => task is not null && !task.IsCompleted);

    public async Task StartAsync(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            stopToken.ThrowIfCancellationRequested();
            Volatile.Write(ref startInFlight, 1);
            try
            {
                process.Start();
                Volatile.Write(ref processStarted, 1);
                input = process.Input;
                output = process.Output;
                error = process.Error;
            }
            finally
            {
                Volatile.Write(ref startInFlight, 0);
                if (Volatile.Read(ref stopped) != 0)
                {
                    DisposeAfterStoppedStart();
                }
            }

            token.ThrowIfCancellationRequested();
            stopToken.ThrowIfCancellationRequested();
            drain = DrainAsync();
            using var timeout = new CancellationTokenSource(
                EgressLimits.RelayHelloTimeout,
                services.Time);
            using var linked =
                CancellationTokenSource.CreateLinkedTokenSource(
                    token,
                    timeout.Token);
            startWrite = new RelayFrameWriter(input).WriteAsync(
                RelayProtocol.Hello(1, 0, Port, 0),
                linked.Token);
            await startWrite.WaitAsync(linked.Token).ConfigureAwait(false);
            RelayFrame first =
                await StartFrameAsync(linked.Token).ConfigureAwait(false);
            if (first.Type == RelayFrameType.GoAway)
            {
                throw Unavailable(
                    (RelayReason)first.Payload.Span[0] ==
                        RelayReason.ListenFailed
                        ? SandboxEgressFailure.ListenFailed
                        : SandboxEgressFailure.ProtocolViolation);
            }

            (byte role, byte receivedVariant, ushort port, uint relayPid) =
                RelayProtocol.DecodeHello(first.Payload.Span);
            if (first.Type != RelayFrameType.Hello ||
                role != 2 ||
                receivedVariant != variant ||
                port != Port ||
                relayPid == 0)
            {
                throw Unavailable(
                    SandboxEgressFailure.ProtocolViolation);
            }

            Volatile.Write(ref pid, relayPid);
            TryStartKill();
            token.ThrowIfCancellationRequested();
            stopToken.ThrowIfCancellationRequested();
            var startedBroker = new EgressBroker(
                policy,
                services);
            lock (lifecycleSync)
            {
                if (Volatile.Read(ref stopped) != 0)
                {
                    startedBroker.Dispose();
                    throw new OperationCanceledException(
                        stopToken);
                }

                broker = startedBroker;
                Volatile.Write(ref active, 1);
            }

            reader = ReadAsync();
            writer = WriteAsync();
            timer = TimerAsync();
            token.ThrowIfCancellationRequested();
            stopToken.ThrowIfCancellationRequested();
        }
        catch (Exception) when (Volatile.Read(ref stopped) != 0)
        {
            throw new OperationCanceledException(stopToken);
        }
        catch (SandboxCapabilityUnavailableException)
        {
            throw;
        }
        catch (SandboxEgressUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException)
            when (!token.IsCancellationRequested)
        {
            throw Unavailable(SandboxEgressFailure.StartTimeout);
        }
        catch (RelayProtocolException)
        {
            throw Unavailable(
                SandboxEgressFailure.ProtocolViolation);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw Unavailable(SandboxEgressFailure.NoInterpreter);
        }
    }

    public void BeginShutdown(
        Func<uint, CancellationToken, Task<int>> kill,
        bool allowKill)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0)
        {
            return;
        }

        shutdownKill = kill;
        Volatile.Write(
            ref shutdownAllowKill,
            allowKill ? 1 : 0);
        try
        {
            stop.Cancel();
        }
        catch (Exception exception)
        {
            Remember(exception);
        }

        EgressBroker? currentBroker;
        lock (lifecycleSync)
        {
            Volatile.Write(ref active, 0);
            currentBroker = broker;
        }

        try
        {
            currentBroker?.Dispose();
        }
        catch (Exception exception)
        {
            Remember(exception);
        }

        DisposeInput();
        TryStartKill();
    }

    public async Task CompleteShutdownAsync(bool confirmExit)
    {
        if (confirmExit &&
            Volatile.Read(ref processStarted) != 0 &&
            !exited.Task.IsCompleted)
        {
            using var timeout = new CancellationTokenSource(
                EgressLimits.ExitConfirmationTimeout,
                services.Time);
            try
            {
                await exited.Task
                    .WaitAsync(timeout.Token)
                    .ConfigureAwait(false);
            }
            catch
            {
            }
        }

        DisposeProcess();
        try
        {
            stop.Dispose();
        }
        catch (Exception exception)
        {
            Remember(exception);
        }

        if (!confirmExit)
        {
            return;
        }

        Task[] loops = Loops()
            .OfType<Task>()
            .ToArray();
        if (loops.Length == 0)
        {
            return;
        }

        using var drainTimeout = new CancellationTokenSource(
            EgressLimits.LoopDrainTimeout,
            services.Time);
        try
        {
            await Task.WhenAll(loops)
                .WaitAsync(drainTimeout.Token)
                .ConfigureAwait(false);
        }
        catch
        {
        }
    }

    public async Task AbortAsync(
        Func<uint, CancellationToken, Task<int>> kill)
    {
        BeginShutdown(kill, true);
        await CompleteShutdownAsync(true).ConfigureAwait(false);
    }

    private async Task<RelayFrame> StartFrameAsync(
        CancellationToken token)
    {
        byte[] header = new byte[RelayProtocol.HeaderLength];
        if (await ExactAsync(header, token).ConfigureAwait(false) == 0)
        {
            throw Unavailable(
                exited.Task.IsCompleted &&
                Volatile.Read(ref exitCode) is 126 or 127
                    ? SandboxEgressFailure.NoInterpreter
                    : SandboxEgressFailure.StartTimeout);
        }

        if (header[0] is not 1 and not 9)
        {
            throw Unavailable(
                SandboxEgressFailure.NoInterpreter);
        }

        int length;
        try
        {
            length = RelayProtocol.PayloadLength(header);
        }
        catch (RelayProtocolException)
        {
            throw Unavailable(
                SandboxEgressFailure.ProtocolViolation);
        }

        byte[] payload = new byte[length];
        if (await ExactAsync(payload, token).ConfigureAwait(false) != length)
        {
            throw Unavailable(
                SandboxEgressFailure.StartTimeout);
        }

        try
        {
            return RelayProtocol.DecodeFrame(header, payload);
        }
        catch (RelayProtocolException)
        {
            throw Unavailable(
                SandboxEgressFailure.ProtocolViolation);
        }
    }

    private async Task<int> ExactAsync(
        Memory<byte> bytes,
        CancellationToken token)
    {
        int offset = 0;
        while (offset < bytes.Length)
        {
            Task<int> read = output
                .ReadAsync(bytes[offset..], token)
                .AsTask();
            startRead = read;
            Task completed = await Task
                .WhenAny(read, exited.Task)
                .WaitAsync(token)
                .ConfigureAwait(false);
            if (completed == exited.Task && !read.IsCompleted)
            {
                throw Unavailable(
                    Volatile.Read(ref exitCode) is 126 or 127
                        ? SandboxEgressFailure.NoInterpreter
                        : SandboxEgressFailure.StartTimeout);
            }

            int count = await read.ConfigureAwait(false);
            if (count == 0)
            {
                return offset;
            }

            offset += count;
        }

        return offset;
    }

    private async Task ReadAsync()
    {
        var source = new RelayFrameReader(output);
        try
        {
            while (true)
            {
                RelayFrame? frame =
                    await source.ReadAsync(stopToken).ConfigureAwait(false);
                if (frame is null)
                {
                    _ = shutdown(EgressShutdownReason.StdoutEnded);
                    return;
                }

                if (frame.Type == RelayFrameType.Hello)
                {
                    throw new RelayProtocolException(
                        RelayViolation.InvalidHello);
                }

                if (frame.Type == RelayFrameType.GoAway)
                {
                    _ = shutdown(EgressShutdownReason.RelayExited);
                    return;
                }

                IReadOnlyList<RelayFrame> replies =
                    await broker!
                        .HandleFrameAsync(frame, stopToken)
                        .ConfigureAwait(false);
                foreach (RelayFrame reply in replies)
                {
                    broker.QueueControl(reply);
                }

                changed();
            }
        }
        catch (OperationCanceledException)
            when (stopToken.IsCancellationRequested)
        {
        }
        catch (RelayProtocolException exception)
            when (exception.Violation == RelayViolation.Truncated)
        {
            Remember(exception);
            _ = shutdown(EgressShutdownReason.StdoutEnded);
        }
        catch (RelayProtocolException exception)
        {
            Remember(exception);
            _ = shutdown(EgressShutdownReason.ProtocolViolation);
        }
        catch (Exception exception)
        {
            Remember(exception);
            _ = shutdown(EgressShutdownReason.StreamFault);
        }
    }

    private async Task WriteAsync()
    {
        var target = new RelayFrameWriter(input);
        Task<IReadOnlyList<RelayFrame>> controls =
            broker!.ReadControlFramesAsync(stopToken);
        Task<bool> data =
            frames.Reader.WaitToReadAsync(stopToken).AsTask();
        try
        {
            while (true)
            {
                Task ready = await Task
                    .WhenAny(controls, data)
                    .WaitAsync(stopToken)
                    .ConfigureAwait(false);
                if (ready == controls)
                {
                    foreach (RelayFrame frame in
                        await controls.ConfigureAwait(false))
                    {
                        await SendAsync(target, frame).ConfigureAwait(false);
                    }

                    controls =
                        broker.ReadControlFramesAsync(stopToken);
                }
                else if (!await data.ConfigureAwait(false))
                {
                    return;
                }
                else if (frames.Reader.TryRead(out RelayFrame? frame))
                {
                    await SendAsync(target, frame).ConfigureAwait(false);
                    data = frames.Reader
                        .WaitToReadAsync(stopToken)
                        .AsTask();
                }
            }
        }
        catch (OperationCanceledException)
            when (stopToken.IsCancellationRequested)
        {
        }
        catch (ChannelClosedException)
        {
        }
        catch (Exception exception)
        {
            Remember(exception);
            _ = shutdown(EgressShutdownReason.StreamFault);
        }
    }

    private async Task SendAsync(
        RelayFrameWriter target,
        RelayFrame frame)
    {
        Volatile.Write(ref writerPending, 1);
        lastWrite = services.Time.GetTimestamp();
        await target
            .WriteAsync(frame, stopToken)
            .ConfigureAwait(false);
        Volatile.Write(ref writerPending, 0);
        lastWrite = services.Time.GetTimestamp();
        if (frame.Type == RelayFrameType.OpenResult &&
            frame.Payload.Span[0] == (byte)RelayReason.Ok)
        {
            StartPump(frame.Stream);
        }
    }

    private void StartPump(uint id)
    {
        var completed = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        if (pumps.TryAdd(id, completed.Task))
        {
            _ = PumpAsync(id, completed);
        }
    }

    private async Task PumpAsync(
        uint id,
        TaskCompletionSource completed)
    {
        try
        {
            while (!stopToken.IsCancellationRequested)
            {
                RelayFrame? frame = await broker!
                    .ReadDestinationAsync(id, stopToken)
                    .ConfigureAwait(false);
                if (frame is null)
                {
                    return;
                }

                await frames.Writer
                    .WriteAsync(frame, stopToken)
                    .ConfigureAwait(false);
                if (frame.Type is
                    RelayFrameType.Close or
                    RelayFrameType.Reset)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
            when (stopToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Remember(exception);
            _ = shutdown(EgressShutdownReason.StreamFault);
        }
        finally
        {
            pumps.TryRemove(id, out _);
            completed.TrySetResult();
        }
    }

    private async Task TimerAsync()
    {
        try
        {
            while (!stopToken.IsCancellationRequested)
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(1),
                    services.Time,
                    stopToken).ConfigureAwait(false);
                if (Volatile.Read(ref writerPending) != 0 &&
                    services.Time.GetElapsedTime(lastWrite) >=
                        EgressLimits.PipeStallTimeout)
                {
                    _ = shutdown(EgressShutdownReason.RelayStalled);
                    return;
                }

                broker!.CheckTimeouts(queueControls: true);
                changed();
            }
        }
        catch (OperationCanceledException)
            when (stopToken.IsCancellationRequested)
        {
        }
    }

    private async Task DrainAsync()
    {
        byte[] buffer = new byte[1024];
        try
        {
            while (true)
            {
                int count = await error
                    .ReadAsync(buffer, stopToken)
                    .ConfigureAwait(false);
                if (count == 0)
                {
                    return;
                }

                errorBytes += count;
            }
        }
        catch (OperationCanceledException)
            when (stopToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Remember(exception);
            if (Volatile.Read(ref active) != 0)
            {
                _ = shutdown(EgressShutdownReason.StreamFault);
            }
        }
    }

    private Task?[] Loops() =>
    [
        reader,
        writer,
        drain,
        timer,
        startRead,
        startWrite,
        ..pumps.Values
    ];

    private void DisposeProcess()
    {
        DisposeOutput();
        DisposeError();
        if (Volatile.Read(ref startInFlight) != 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref processDisposed, 1) == 0)
        {
            Dispose(process);
        }
    }

    private void DisposeAfterStoppedStart()
    {
        DisposeInput();
        TryStartKill();
        DisposeProcess();
    }

    private void DisposeInput()
    {
        if (ReferenceEquals(input, Stream.Null) ||
            Interlocked.Exchange(ref inputDisposed, 1) != 0)
        {
            return;
        }

        Dispose(input);
    }

    private void DisposeOutput()
    {
        if (ReferenceEquals(output, Stream.Null) ||
            Interlocked.Exchange(ref outputDisposed, 1) != 0)
        {
            return;
        }

        Dispose(output);
    }

    private void DisposeError()
    {
        if (ReferenceEquals(error, Stream.Null) ||
            Interlocked.Exchange(ref errorDisposed, 1) != 0)
        {
            return;
        }

        Dispose(error);
    }

    private void TryStartKill()
    {
        uint id = RelayPid;
        if (Volatile.Read(ref stopped) == 0 ||
            Volatile.Read(ref shutdownAllowKill) == 0 ||
            id == 0 ||
            exited.Task.IsCompleted ||
            shutdownKill is not { } kill ||
            Interlocked.Exchange(ref killStarted, 1) != 0)
        {
            return;
        }

        try
        {
            _ = RunKillAsync(kill, id);
        }
        catch (Exception exception)
        {
            Remember(exception);
        }
    }

    private async Task RunKillAsync(
        Func<uint, CancellationToken, Task<int>> kill,
        uint id)
    {
        using var timeout = new CancellationTokenSource(
            TimeSpan.FromTicks(
                checked(
                    SandboxCommandRunner.ControlProcessTimeout.Ticks *
                    3)),
            services.Time);
        using var linked =
            CancellationTokenSource.CreateLinkedTokenSource(
                timeout.Token);
        try
        {
            await kill(id, linked.Token)
                .WaitAsync(linked.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Remember(exception);
        }
    }

    public void Dispose()
    {
        BeginShutdown(RefuseKill, false);
        DisposeProcess();
        try
        {
            stop.Dispose();
        }
        catch (Exception exception)
        {
            Remember(exception);
        }
    }

    private void OnProcessExited(int code)
    {
        Volatile.Write(ref exitCode, code);
        exited.TrySetResult(code);
        if (Volatile.Read(ref active) != 0)
        {
            _ = shutdown(EgressShutdownReason.RelayExited);
        }
    }

    private void Dispose(IDisposable value)
    {
        try
        {
            value.Dispose();
        }
        catch (Exception exception)
        {
            Remember(exception);
        }
    }

    private void Remember(Exception exception) =>
        Interlocked.CompareExchange(
            ref errorCode,
            exception.HResult,
            0);

    private static Task<int> RefuseKill(
        uint pid,
        CancellationToken token) =>
        Task.FromException<int>(
            new NotSupportedException());

    private static SandboxEgressUnavailableException Unavailable(
        SandboxEgressFailure failure) =>
        new(failure);
}
