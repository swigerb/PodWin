using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using PodWin.Core.Contracts;
namespace PodWin.Core.Egress;

internal sealed record EgressOpenResult(RelayReason Reason, Stream? Destination);
internal sealed class EgressBroker : IDisposable
{
    private NetworkPolicy policy;
    private readonly EgressServices services;
    private long remainingBytes;
    private readonly SemaphoreSlim dnsGate = new(EgressLimits.MaxConcurrentDnsLookups);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<uint, EgressStream?> streams = [];
    private readonly long[] counts = new long[6];
    private readonly Dictionary<(uint Stream, RelayFrameType Type), RelayFrame> outbound = [];
    private readonly Queue<(uint Stream, RelayFrameType Type)> outboundOrder = [];
    private readonly HashSet<uint> canceledStreams = [];
    private readonly Channel<bool> controlAvailable = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true
        });
    private readonly object sync = new();
    private uint highestOpen;
    private double tokens = EgressLimits.OpenRateBurst;
    private long rateTimestamp;
    private bool active;
    private bool disposed;
    private DateTimeOffset localRefresh;
    private int failure;
    private int limitReported;
    private HashSet<IPAddress> localAddresses = [];
    public EgressBroker(NetworkPolicy policy, EgressServices services, bool active = true,
        long byteBudget = EgressLimits.ByteBudget)
    {
        this.policy = policy;
        this.services = services;
        this.active = active;
        remainingBytes = byteBudget;
        rateTimestamp = services.Time.GetTimestamp();
    }
    public SandboxNetworkCounts Counts => new(Read(0), Read(1), Read(2), Read(3), Read(4), Read(5));
    public void SetPolicy(NetworkPolicy value) => Volatile.Write(ref policy, value);
    public SandboxEgressFailure Failure => (SandboxEgressFailure)Volatile.Read(ref failure);
    public bool ByteBudgetExhausted => Volatile.Read(ref remainingBytes) <= 0;
    public void SetActive(bool value)
    {
        lock (sync)
        {
            active = !disposed && value;
        }
    }
    public int PendingInputBytes(uint stream)
    {
        lock (sync)
            return streams.TryGetValue(stream, out EgressStream? value) &&
                value is not null
                ? Math.Max(0, (int)RelayProtocol.InitialWindow - value.ReceiveWindow)
                : 0;
    }
    public async Task<EgressOpenResult> OpenAsync(RelayFrame frame, CancellationToken token = default)
    {
        try
        {
            RelayProtocol.Encode(frame);
            if (frame.Type != RelayFrameType.Open)
                throw new RelayProtocolException(RelayViolation.InvalidOpen);
            return await OpenCoreAsync(frame, token).ConfigureAwait(false);
        }
        catch (RelayProtocolException)
        {
            ProtocolViolation();
            throw;
        }
    }
    private async Task<EgressOpenResult> OpenCoreAsync(RelayFrame frame, CancellationToken token)
    {
        RelayReason early;
        lock (sync)
        {
            if (frame.Stream <= highestOpen)
                throw new RelayProtocolException(RelayViolation.InvalidOpen);
            highestOpen = frame.Stream;
            early = Begin(frame.Stream);
        }
        if (early != RelayReason.Ok)
            return Reject(frame.Stream, early);
        try
        {
            var (port, raw) = RelayProtocol.DecodeOpen(frame.Payload.Span);
            if (port != 443)
                return Reject(frame.Stream, RelayReason.PortNotAllowed);
            string host = raw.ToLowerInvariant();
            if (host.EndsWith('.'))
                host = host[..^1];
            if (IPAddress.TryParse(host, out _))
                return Reject(frame.Stream, RelayReason.IpLiteral);
            if (!NetworkPolicy.TryNormalizeEntry(host, out var entry) || NetworkPolicy.IsWildcard(entry))
                return Reject(frame.Stream, RelayReason.InvalidName);
            if (!Volatile.Read(ref policy).Allows(entry))
                return Reject(frame.Stream, RelayReason.NotAllowed);
            IReadOnlyList<IPAddress>? addresses =
                await ResolveAsync(entry + ".", token).ConfigureAwait(false);
            if (addresses is not { Count: > 0 })
                return Reject(frame.Stream, OpenFailure(RelayReason.ResolveFailed));
            HashSet<IPAddress>? local;
            try
            {
                local = LocalAddresses();
            }
            catch
            {
                local = null;
            }
            if (local is null || addresses.Any(a =>
                !EgressAddressPolicy.IsPublic(a) || local.Any(l => Same(a, l))))
                return Reject(frame.Stream, RelayReason.NonPublicAddress);
            Stream? destination = await ConnectAsync(addresses, token).ConfigureAwait(false);
            if (destination is null)
                return Reject(frame.Stream, OpenFailure(RelayReason.ConnectFailed));
            if (!TryAdmit(frame.Stream, entry, destination))
            {
                destination.Dispose();
                return Reject(frame.Stream, RelayReason.RelayShutdown);
            }
            return new(RelayReason.Ok, destination);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            lock (sync)
            {
                streams.Remove(frame.Stream);
                canceledStreams.Remove(frame.Stream);
            }
            throw;
        }
        catch (RelayProtocolException)
        {
            ProtocolViolation();
            throw;
        }
    }
    private bool TryAdmit(uint stream, string host, Stream destination)
    {
        lock (sync)
        {
            if (disposed || !active || canceledStreams.Contains(stream) ||
                !streams.TryGetValue(stream, out EgressStream? opening) || opening is not null)
            {
                streams.Remove(stream);
                return false;
            }
            streams[stream] = new(destination, host, services.Time.GetTimestamp());
            return true;
        }
    }
    private RelayReason OpenFailure(RelayReason normal)
    {
        lock (sync)
            return disposed || !active ? RelayReason.RelayShutdown : normal;
    }
    private RelayReason Begin(uint stream)
    {
        if (!active || disposed)
            return RelayReason.RelayShutdown;
        if (ByteBudgetExhausted)
        {
            ReportLimit();
            return RelayReason.ByteLimit;
        }
        double elapsed = services.Time.GetElapsedTime(rateTimestamp).TotalSeconds;
        rateTimestamp = services.Time.GetTimestamp();
        tokens = Math.Min(EgressLimits.OpenRateBurst,
            tokens + Math.Max(0, elapsed) * EgressLimits.OpenRatePerSecond);
        if (streams.Values.Count(value => value is null || !value.Closed) >=
                EgressLimits.MaxConcurrentStreams ||
            tokens < 1)
            return RelayReason.StreamLimit;
        tokens--;
        streams.Add(stream, null);
        return RelayReason.Ok;
    }
    private async Task<IReadOnlyList<IPAddress>?> ResolveAsync(string host, CancellationToken token)
    {
        using var timer = new CancellationTokenSource(EgressLimits.DnsTimeout, services.Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timer.Token, lifetime.Token);
        bool entered = false;
        Task<IReadOnlyList<IPAddress>>? pending = null;
        try
        {
            await dnsGate.WaitAsync(linked.Token).ConfigureAwait(false);
            entered = true;
            pending = services.Resolver.ResolveAsync(host, linked.Token);
            return await pending.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            Observe(pending);
            return null;
        }
        finally
        {
            if (entered)
                dnsGate.Release();
        }
    }
    private async Task<Stream?> ConnectAsync(IReadOnlyList<IPAddress> addresses, CancellationToken token)
    {
        long started = services.Time.GetTimestamp();
        foreach (IPAddress address in addresses)
        {
            TimeSpan remaining =
                EgressLimits.ConnectTotalTimeout -
                services.Time.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
                break;
            using var timer = new CancellationTokenSource(
                remaining < EgressLimits.ConnectTimeout ? remaining : EgressLimits.ConnectTimeout, services.Time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timer.Token, lifetime.Token);
            Task<Stream>? pending = null;
            try
            {
                pending = services.Connector.ConnectAsync(
                    new IPEndPoint(address, 443),
                    linked.Token);
                Stream? stream = await pending.WaitAsync(linked.Token).ConfigureAwait(false);
                if (stream is not null)
                    return stream;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                DisposeWhenCompleted(pending);
                throw;
            }
            catch
            {
                DisposeWhenCompleted(pending);
                if (lifetime.IsCancellationRequested)
                    break;
            }
        }
        return null;
    }
    private static void Observe(Task? task)
    {
        if (task is null)
            return;
        if (task.IsCompleted)
        {
            _ = task.Exception;
            return;
        }
        _ = task.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }
    private static void DisposeWhenCompleted(Task<Stream>? task)
    {
        if (task is null)
            return;
        if (task.IsCompletedSuccessfully)
        {
            task.Result.Dispose();
            return;
        }
        Observe(task);
        _ = task.ContinueWith(static completed =>
        {
            if (completed.Status == TaskStatus.RanToCompletion)
                completed.Result.Dispose();
        }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
    private HashSet<IPAddress> LocalAddresses()
    {
        DateTimeOffset now = services.Time.GetUtcNow();
        lock (sync)
        {
            if (localRefresh == default || now - localRefresh >= EgressLimits.LocalAddressRefresh)
            {
                localAddresses = services.LocalAddresses
                    .GetLocalAddresses()
                    .ToHashSet();
                localRefresh = now;
            }
            return localAddresses;
        }
    }
    private static bool Same(IPAddress left, IPAddress right) =>
        (left.IsIPv4MappedToIPv6 ? left.MapToIPv4() : left).Equals(
            right.IsIPv4MappedToIPv6 ? right.MapToIPv4() : right);

    public async Task<IReadOnlyList<RelayFrame>> HandleFrameAsync(RelayFrame frame, CancellationToken token = default)
    {
        var results = new List<RelayFrame>();
        try
        {
            RelayProtocol.Encode(frame);
            if (frame.Type == RelayFrameType.Open)
            {
                Task<EgressOpenResult> opening = OpenAsync(frame, token);
                if (opening.IsFaulted)
                    await opening.ConfigureAwait(false);
                _ = PublishOpenResultAsync(frame, opening, token);
                return results;
            }
            results.AddRange(await HandleNonOpenAsync(frame, token).ConfigureAwait(false));
            DrainOutbound(results);
            return results;
        }
        catch (RelayProtocolException)
        {
            ProtocolViolation();
            throw;
        }
    }
    private async Task PublishOpenResultAsync(RelayFrame frame, Task<EgressOpenResult> opening,
        CancellationToken token)
    {
        try
        {
            EgressOpenResult opened = await opening.ConfigureAwait(false);
            lock (sync)
            {
                bool publish = !disposed && active && canceledStreams.Remove(frame.Stream) == false;
                if (publish && opened.Reason == RelayReason.Ok &&
                    streams.TryGetValue(frame.Stream, out EgressStream? state) && state is not null)
                    state.OpenResultQueued = true;
                if (publish)
                    QueueControl(RelayProtocol.OpenResult(frame.Stream, opened.Reason));
            }
        }
        catch (OperationCanceledException) when (
            token.IsCancellationRequested ||
            lifetime.IsCancellationRequested)
        {
        }
        catch (RelayProtocolException)
        {
            ProtocolViolation();
        }
    }
    private async Task<IReadOnlyList<RelayFrame>> HandleNonOpenAsync(RelayFrame frame, CancellationToken token)
    {
        if (frame.Type == RelayFrameType.Data)
            return await HandleDataAsync(frame, token).ConfigureAwait(false);
        if (frame.Type == RelayFrameType.Window)
        {
            EgressStream? state = Existing(frame.Stream, true);
            uint increment = RelayProtocol.DecodeWindow(frame.Payload.Span);
            if (state is not null && !state.Closed)
                lock (sync)
                {
                    if ((long)state.SendWindow + increment > int.MaxValue)
                        throw new RelayProtocolException(RelayViolation.InvalidWindow);
                    state.SendWindow += (int)increment;
                    state.WindowAvailable.TrySetResult();
                    state.WindowAvailable = EgressStream.NewSignal();
                }
            return Array.Empty<RelayFrame>();
        }
        if (frame.Type is RelayFrameType.Close or RelayFrameType.Reset)
        {
            EgressStream? state = Existing(frame.Stream);
            if (state is null)
            {
                if (frame.Type == RelayFrameType.Reset)
                    lock (sync)
                        if (streams.TryGetValue(frame.Stream, out EgressStream? opening) && opening is null)
                            canceledStreams.Add(frame.Stream);
                return [];
            }
            if (state.Closed)
                return [];
            bool close;
            lock (sync)
            {
                if (!state.OpenResultQueued)
                    canceledStreams.Add(frame.Stream);
                if (frame.Type == RelayFrameType.Reset)
                    close = true;
                else if (state.RelayClosed)
                    throw new RelayProtocolException(RelayViolation.InvalidPayloadLength);
                else
                {
                    state.RelayClosed = true;
                    close = state.DestinationClosed;
                }
            }
            if (close)
                CloseState(state);
            return [];
        }
        if (frame.Type == RelayFrameType.Notice)
        {
            Count((RelayReason)frame.Payload.Span[0]);
            return [];
        }
        if (frame.Type == RelayFrameType.GoAway)
        {
            Interlocked.CompareExchange(
                ref failure,
                (int)SandboxEgressFailure.RelayExited,
                0);
            SetActive(false);
            return [];
        }
        throw new RelayProtocolException(RelayViolation.NonZeroConnectionStream);
    }
    private async Task<IReadOnlyList<RelayFrame>> HandleDataAsync(RelayFrame frame, CancellationToken token)
    {
        EgressStream? state = Existing(frame.Stream, true);
        if (Charge(frame.Payload.Length))
            return ResetForByteLimit();
        if (state is null || state.Closed || state.RelayClosed)
            return [];
        lock (sync)
        {
            if (state.ReceiveWindow < frame.Payload.Length)
                throw new RelayProtocolException(RelayViolation.InvalidPayloadLength);
            state.ReceiveWindow -= frame.Payload.Length;
            state.PendingInput += frame.Payload.Length;
            state.LastActivity = services.Time.GetTimestamp();
        }
        byte[] bytes = frame.Payload.ToArray();
        if (state.Hello == TlsClientHelloStatus.Valid)
        {
            if (!state.Closed && state.Writes.Writer.TryWrite(bytes))
                return [];
            RelayFrame? reset = state.Closed ? null :
                ResetStream(frame.Stream, state, RelayReason.DestinationError);
            return reset is null ? [] : [reset];
        }
        if (state.HelloBytes.Count + bytes.Length > EgressLimits.MaximumClientHelloBytes)
        {
            AddCount(2);
            RelayFrame? reset = state.Closed
                ? null
                : ResetStream(frame.Stream, state, RelayReason.NotTls);
            return reset is null ? [] : [reset];
        }
        state.HelloBytes.AddRange(bytes);
        var inspected = TlsClientHelloInspector.Inspect(
            CollectionsMarshal.AsSpan(state.HelloBytes));
        if (inspected.Status == TlsClientHelloStatus.NeedMoreData)
            return [];
        if (inspected.Status != TlsClientHelloStatus.Valid ||
            !string.Equals(inspected.ServerName, state.Host, StringComparison.OrdinalIgnoreCase))
        {
            AddCount(2);
            RelayReason reason = inspected.Status == TlsClientHelloStatus.EchRefused
                ? RelayReason.EchRefused
                : inspected.Status == TlsClientHelloStatus.Valid
                    ? RelayReason.SniMismatch
                    : RelayReason.NotTls;
            RelayFrame? reset = state.Closed ? null :
                ResetStream(frame.Stream, state, reason);
            return reset is null ? [] : [reset];
        }
        int length = state.HelloBytes.Count;
        try
        {
            await state.Destination.WriteAsync(state.HelloBytes.ToArray(), token).ConfigureAwait(false);
            state.Hello = TlsClientHelloStatus.Valid;
            state.HelloBytes.Clear();
            AddCount(0);
            Grant(frame.Stream, state, length);
            state.Ready.TrySetResult();
            state.Pump = PumpWritesAsync(frame.Stream, state);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            RelayFrame? reset = state.Closed
                ? null
                : ResetStream(frame.Stream, state, RelayReason.DestinationError);
            return reset is null ? [] : [reset];
        }
        return [];
    }
    public async Task<RelayFrame?> ReadDestinationAsync(uint id, CancellationToken token = default)
    {
        EgressStream? state = Existing(id);
        if (state is null || state.Closed)
            return null;
        await state.Ready.Task.WaitAsync(token).ConfigureAwait(false);
        if (state.Closed)
            return null;
        while (true)
        {
            Task? wait = null;
            int available;
            lock (sync)
            {
                if (state.Closed)
                    return null;
                available = state.SendWindow;
                if (available == 0)
                    wait = state.WindowAvailable.Task;
            }
            if (available != 0)
                break;
            await wait!.WaitAsync(token).ConfigureAwait(false);
        }
        int count;
        lock (sync)
            count = Math.Min(state.SendWindow, RelayProtocol.MaximumPayloadLength);
        byte[] bytes = new byte[count];
        try
        {
            count = await state.Destination.ReadAsync(bytes, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return state.Closed ? null :
            ResetStream(id, state, RelayReason.DestinationError);
        }
        if (count == 0)
        {
            if (state.DestinationClosed)
                return null;
            state.DestinationClosed = true;
            if (state.RelayClosed)
                CloseState(state);
            return RelayProtocol.Close(id);
        }
        if (Charge(count))
        {
            List<RelayFrame> resets = ResetForByteLimit();
            foreach (RelayFrame reset in resets)
                if (reset.Stream != id)
                    QueueControl(reset);
            return resets.FirstOrDefault(frame => frame.Stream == id);
        }
        if (state.Closed)
            return null;
        lock (sync)
        {
            state.SendWindow -= count;
            state.LastActivity = services.Time.GetTimestamp();
        }
        return RelayProtocol.Data(id, bytes.AsMemory(0, count));
    }
    public IReadOnlyList<RelayFrame> CheckTimeouts(bool queueControls = false)
    {
        var results = new List<RelayFrame>();
        EgressStream?[] states;
        uint[] ids;
        lock (sync)
        {
            ids = streams.Keys.ToArray();
            states = ids.Select(id => streams[id]).ToArray();
        }
        for (int index = 0; index < ids.Length; index++)
        {
            EgressStream? state = states[index];
            if (state is null || state.Closed)
                continue;
            TimeSpan helloElapsed = services.Time.GetElapsedTime(state.ClientHelloStarted);
            TimeSpan idleElapsed = services.Time.GetElapsedTime(state.LastActivity);
            RelayReason? reason = state.Hello != TlsClientHelloStatus.Valid &&
                helloElapsed >= EgressLimits.ClientHelloTimeout ? RelayReason.NotTls :
                idleElapsed >= EgressLimits.IdleTimeout ? RelayReason.IdleTimeout : null;
            if (reason is not null)
            {
                if (reason == RelayReason.NotTls)
                    AddCount(2);
                if (!state.Closed && ResetStream(ids[index], state, reason.Value) is { } reset)
                    results.Add(reset);
            }
        }
        if (queueControls)
        {
            foreach (RelayFrame frame in results)
            {
                QueueControl(frame);
            }

            return [];
        }

        DrainOutbound(results);
        return results;
    }
    private async Task PumpWritesAsync(uint id, EgressStream state)
    {
        try
        {
            await foreach (byte[] bytes in state.Writes.Reader.ReadAllAsync(state.Stop.Token))
            {
                await state.Destination.WriteAsync(bytes, state.Stop.Token).ConfigureAwait(false);
                Grant(id, state, bytes.Length);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!state.Closed && ResetStream(id, state, RelayReason.DestinationError) is { } reset)
                QueueControl(reset);
        }
    }
    private void Grant(uint id, EgressStream state, int length)
    {
        int credit;
        lock (sync)
        {
            if (state.Closed)
                return;
            state.PendingInput -= length;
            state.Credit += length;
            credit = state.Credit;
            if (credit < 32_768 && state.Writes.Reader.TryPeek(out _))
                return;
            state.ReceiveWindow += credit;
            state.Credit = 0;
            state.LastActivity = services.Time.GetTimestamp();
        }
        if (credit != 0)
            QueueControl(RelayProtocol.Window(id, (uint)credit));
    }
    private EgressStream? Existing(uint id, bool rejectOpening = false)
    {
        lock (sync)
        {
            if (id > highestOpen)
                throw new RelayProtocolException(RelayViolation.InvalidPayloadLength);
            if (!streams.TryGetValue(id, out EgressStream? state))
                return null;
            if (rejectOpening && state is null)
                throw new RelayProtocolException(RelayViolation.InvalidPayloadLength);
            return state;
        }
    }
    private bool Charge(int length)
    {
        while (true)
        {
            long before = Volatile.Read(ref remainingBytes);
            long after = before <= length ? 0 : before - length;
            if (Interlocked.CompareExchange(ref remainingBytes, after, before) == before)
            {
                if (after == 0)
                    ReportLimit();
                return after == 0;
            }
        }
    }
    private List<RelayFrame> ResetForByteLimit()
    {
        var results = new List<RelayFrame>();
        (uint Id, EgressStream State)[] values;
        lock (sync)
            values = streams
                .Where(pair => pair.Value is { Closed: false })
                .Select(pair => (pair.Key, pair.Value!))
                .ToArray();
        foreach ((uint id, EgressStream state) in values)
        {
            if (ResetStream(id, state, RelayReason.ByteLimit) is { } reset)
                results.Add(reset);
        }
        return results;
    }
    private RelayFrame? ResetStream(uint id, EgressStream state, RelayReason reason)
    {
        return CloseState(state) ? RelayProtocol.Reset(id, reason) : null;
    }
    private bool CloseState(EgressStream state)
    {
        lock (sync)
        {
            if (state.Closed)
                return false;
            state.Closed = true;
            uint id = streams.FirstOrDefault(pair => ReferenceEquals(pair.Value, state)).Key;
            streams.Remove(id);
            state.HelloBytes.Clear();
            state.Ready.TrySetResult();
            state.WindowAvailable.TrySetResult();
        }
        state.Dispose();
        return true;
    }
    public async Task<IReadOnlyList<RelayFrame>> ReadControlFramesAsync(
        CancellationToken token = default)
    {
        while (true)
        {
            await controlAvailable.Reader.ReadAsync(token).ConfigureAwait(false);
            IReadOnlyList<RelayFrame> frames = TakePendingFrames();
            if (frames.Count != 0)
                return frames;
        }
    }
    internal void QueueControl(RelayFrame frame)
    {
        lock (sync)
        {
            if (disposed)
                return;
            var key = (frame.Stream, frame.Type);
            if (frame.Type == RelayFrameType.Reset)
            {
                foreach (var stale in outbound.Keys.Where(value =>
                    value.Stream == frame.Stream && value.Type != RelayFrameType.Reset).ToArray())
                    outbound.Remove(stale);
            }
            if (outbound.TryGetValue(key, out RelayFrame? previous))
            {
                if (frame.Type != RelayFrameType.Window)
                    return;
                outbound[key] = RelayProtocol.Window(frame.Stream,
                    RelayProtocol.DecodeWindow(previous.Payload.Span) +
                    RelayProtocol.DecodeWindow(frame.Payload.Span));
                return;
            }
            outbound.Add(key, frame);
            outboundOrder.Enqueue(key);
        }
        controlAvailable.Writer.TryWrite(true);
    }
    private void DrainOutbound(List<RelayFrame> results)
    {
        lock (sync)
        {
            while (outboundOrder.TryDequeue(out var key))
                if (outbound.Remove(key, out RelayFrame? frame))
                    results.Add(frame);
        }
    }
    public IReadOnlyList<RelayFrame> TakePendingFrames()
    {
        var frames = new List<RelayFrame>();
        DrainOutbound(frames);
        return frames;
    }
    private void AddCount(int index)
    {
        while (true)
        {
            long before = Volatile.Read(ref counts[index]);
            long after = before == long.MaxValue ? before : before + 1;
            if (Interlocked.CompareExchange(ref counts[index], after, before) == before)
                return;
        }
    }

    private EgressOpenResult Reject(uint stream, RelayReason reason)
    {
        lock (sync)
            streams.Remove(stream);
        Count(reason);
        return new(reason, null);
    }
    private void Count(RelayReason reason)
    {
        int index = reason switch
        {
            RelayReason.NotAllowed or RelayReason.IpLiteral or RelayReason.InvalidName => 1,
            RelayReason.PortNotAllowed or RelayReason.PlainHttp or RelayReason.BadRequest or
                RelayReason.SniMismatch or RelayReason.NotTls or RelayReason.EchRefused => 2,
            RelayReason.NonPublicAddress => 3,
            RelayReason.StreamLimit or RelayReason.ByteLimit => 4,
            RelayReason.ResolveFailed or RelayReason.ConnectFailed => 5,
            _ => -1
        };
        if (index < 0)
            return;
        while (true)
        {
            long before = Volatile.Read(ref counts[index]);
            long after = before == long.MaxValue ? before : before + 1;
            if (Interlocked.CompareExchange(ref counts[index], after, before) == before)
                return;
        }
    }
    private long Read(int index) => Volatile.Read(ref counts[index]);
    private void ProtocolViolation()
    {
        lock (sync)
            active = false;
        if (Interlocked.Exchange(ref failure, (int)SandboxEgressFailure.ProtocolViolation) == 0)
            Report(SandboxNetworkEvent.ProtocolViolation);
    }
    private void ReportLimit()
    {
        if (Interlocked.Exchange(ref limitReported, 1) == 0)
            Report(SandboxNetworkEvent.LimitReached);
    }
    private void Report(SandboxNetworkEvent value)
    {
        try
        {
            services.Reporter?.Report(value, null);
        }
        catch
        {
        }
    }
    public void Dispose()
    {
        EgressStream?[] states;
        lock (sync)
        {
            if (disposed)
                return;
            disposed = true;
            active = false;
            states = streams.Values.ToArray();
            streams.Clear();
            canceledStreams.Clear();
            outbound.Clear();
            outboundOrder.Clear();
        }
        lifetime.Cancel();
        controlAvailable.Writer.TryComplete();
        foreach (EgressStream? state in states)
            if (state is not null)
            {
                state.Closed = true;
                state.Ready.TrySetResult();
                state.WindowAvailable.TrySetResult();
                state.Dispose();
            }
    }

    private sealed class EgressStream(Stream destination, string host, long lastActivity) : IDisposable
    {
        public Stream Destination { get; } = destination;
        public string Host { get; } = host;
        public TlsClientHelloStatus Hello = TlsClientHelloStatus.NeedMoreData;
        public List<byte> HelloBytes { get; } = [];
        public Channel<byte[]> Writes { get; } =
            Channel.CreateUnbounded<byte[]>();
        public CancellationTokenSource Stop { get; } = new();
        public TaskCompletionSource WindowAvailable { get; set; } = NewSignal();
        public TaskCompletionSource Ready { get; } = NewSignal();
        public Task? Pump;
        public int ReceiveWindow = (int)RelayProtocol.InitialWindow;
        public int SendWindow = (int)RelayProtocol.InitialWindow;
        public int PendingInput;
        public int Credit;
        public bool RelayClosed;
        public bool DestinationClosed;
        public bool Closed;
        public bool OpenResultQueued;
        public long LastActivity { get; set; } = lastActivity;
        public long ClientHelloStarted { get; } = lastActivity;
        public static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Dispose()
        {
            Stop.Cancel();
            Writes.Writer.TryComplete();
            Destination.Dispose();
            Stop.Dispose();
        }
    }
}
