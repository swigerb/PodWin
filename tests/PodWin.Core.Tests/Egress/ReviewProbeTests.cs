// Reviewer probes for the #550 foundation pre-review (Ripley, 2026-11-26).
// Each probe asserts the spec behavior and failed at 9b3094e.
using System.Net;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class ReviewProbeTests
{
    [Fact]
    public async Task OpenPublishesWithoutBlockingTheFrameReader()
    {
        var gate = new TaskCompletionSource<Stream>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var broker = new EgressBroker(
            new NetworkPolicy(["example.test"]),
            new EgressServices(
                new OneResolver(),
                new GateConnector(gate),
                new NoLocal(),
                TimeProvider.System));
        Task<IReadOnlyList<RelayFrame>> controls =
            broker.ReadControlFramesAsync();

        IReadOnlyList<RelayFrame> immediate =
            await broker.HandleFrameAsync(
                RelayProtocol.Open(1, 443, "example.test"))
                .WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Empty(immediate);
        Assert.False(controls.IsCompleted);
        gate.SetResult(new Sink());
        RelayFrame result = Assert.Single(
            await controls.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(RelayFrameType.OpenResult, result.Type);
        Assert.Equal((byte)RelayReason.Ok, result.Payload.Span[0]);
    }

    [Fact]
    public async Task WindowCreditCanBeAwaited()
    {
        byte[] hello = Fixture("clienthello-tls13.hex");
        var destination = new WindowGateWrites();
        using var broker = new EgressBroker(
            new NetworkPolicy(["example.test"]),
            new EgressServices(
                new OneResolver(),
                new QueueConnector(destination),
                new NoLocal(),
                TimeProvider.System));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        await broker.HandleFrameAsync(
            RelayProtocol.Data(1, new byte[16_384]));
        await broker.HandleFrameAsync(
            RelayProtocol.Data(1, new byte[16_384]));
        Task<IReadOnlyList<RelayFrame>> controls =
            broker.ReadControlFramesAsync();

        destination.ReleaseSecond.TrySetResult();

        IReadOnlyList<RelayFrame> frames =
            await controls.WaitAsync(TimeSpan.FromSeconds(1));
        RelayFrame window = Assert.Single(
            frames,
            frame => frame.Type == RelayFrameType.Window);
        Assert.Equal(32_768u, RelayProtocol.DecodeWindow(window.Payload.Span));
    }

    [Fact]
    public async Task DestinationResetCanBeAwaited()
    {
        byte[] hello = Fixture("clienthello-tls13.hex");
        using var broker = new EgressBroker(
            new NetworkPolicy(["example.test"]),
            new EgressServices(
                new OneResolver(),
                new QueueConnector(new FailingWrites()),
                new NoLocal(),
                TimeProvider.System));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        Task<IReadOnlyList<RelayFrame>> controls =
            broker.ReadControlFramesAsync();

        await broker.HandleFrameAsync(
            RelayProtocol.Data(1, new byte[] { 1 }));

        RelayFrame reset = Assert.Single(
            await controls.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(RelayFrameType.Reset, reset.Type);
        Assert.Equal(
            (byte)RelayReason.DestinationError,
            reset.Payload.Span[0]);
    }

    [Fact] // Finding 2: the ClientHello wait is a total 10 s deadline, not an inactivity timer.
    public async Task ClientHelloDeadlineIsTotalNotInactivity()
    {
        byte[] hello = Fixture("clienthello-tls13.hex");
        var clock = new Clock();
        using var broker = Broker(clock, new Sink());
        Assert.Equal(RelayReason.Ok, (await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"))).Reason);
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello.AsMemory(0, 5).ToArray()));
        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.Empty(broker.CheckTimeouts());
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello.AsMemory(5, 1).ToArray()));
        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.Single(broker.CheckTimeouts()); // fails: empty
    }

    [Fact] // Finding 3: a byte limit hit on the destination path must RESET every stream.
    public async Task ByteLimitFromDestinationResetsEveryStream()
    {
        byte[] hello = Fixture("clienthello-tls13.hex");
        var connector = new QueueConnector(new Sink(new byte[4096]), new Sink(new byte[4096]));
        using var broker = new EgressBroker(new NetworkPolicy(["example.test"]),
            new EgressServices(new OneResolver(), connector, new NoLocal(), new Clock()),
            byteBudget: hello.Length * 2 + 100);
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.OpenAsync(RelayProtocol.Open(2, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        await broker.HandleFrameAsync(RelayProtocol.Data(2, hello));
        Assert.Equal(RelayFrameType.Reset, (await broker.ReadDestinationAsync(1))?.Type);
        Assert.Contains(broker.TakePendingFrames(),
            frame => frame.Type == RelayFrameType.Reset && frame.Stream == 2); // fails: []
    }

    [Fact] // Finding 4: a connect that completes after teardown must not leak a live destination.
    public async Task OpenCompletingAfterDisposeDisposesDestination()
    {
        var gate = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tracked = new Sink();
        var broker = new EgressBroker(new NetworkPolicy(["example.test"]),
            new EgressServices(new OneResolver(), new GateConnector(gate), new NoLocal(), TimeProvider.System));
        Task<EgressOpenResult> open = broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        broker.Dispose();
        gate.SetResult(tracked);
        EgressOpenResult result = await open;
        Assert.True(result.Reason != RelayReason.Ok || tracked.Disposed); // fails: Ok, not disposed
    }

    [Fact] // Finding 4: a resolve in flight at teardown must not throw ObjectDisposedException.
    public async Task ResolveCompletingAfterDisposeDoesNotThrow()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<IPAddress>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var broker = new EgressBroker(new NetworkPolicy(["example.test"]),
            new EgressServices(new GateResolver(gate), new QueueConnector(new Sink()), new NoLocal(), TimeProvider.System));
        Task<EgressOpenResult> open = broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        broker.Dispose();
        gate.SetResult([IPAddress.Parse("8.8.8.8")]);
        Assert.Null(await Record.ExceptionAsync(() => open)); // fails: ObjectDisposedException (SemaphoreSlim)
    }

    [Fact] // Finding 9: the receive window is what the host GRANTED, not what it wrote.
    public async Task HostWindowIsWhatItGrantedNotWhatItWrote()
    {
        byte[] hello = Fixture("clienthello-tls13.hex");
        var destination = new GatedWrites();
        using var broker = new EgressBroker(new NetworkPolicy(["example.test"]),
            new EgressServices(new OneResolver(), new QueueConnector(destination), new NoLocal(), TimeProvider.System));
        await broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Data(1, hello));
        var granted = new List<RelayFrame>();
        for (int i = 0; i < 8; i++)
            granted.AddRange(await broker.HandleFrameAsync(RelayProtocol.Data(1, new byte[16_384])));
        destination.ReleaseSecond.TrySetResult();
        await destination.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        granted.AddRange(broker.TakePendingFrames());
        Assert.DoesNotContain(granted, frame => frame.Type == RelayFrameType.Window);
        await Assert.ThrowsAsync<RelayProtocolException>(
            () => broker.HandleFrameAsync(RelayProtocol.Data(1, new byte[1]))); // fails: accepted
    }

    [Fact] // Finding 10: a relay RESET during OPEN must not later count as NotHttps.
    public async Task RelayResetWhileOpeningIsNotCountedAsNotTls()
    {
        var gate = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new Clock();
        using var broker = new EgressBroker(new NetworkPolicy(["example.test"]),
            new EgressServices(new OneResolver(), new GateConnector(gate), new NoLocal(), clock));
        Task<EgressOpenResult> open = broker.OpenAsync(RelayProtocol.Open(1, 443, "example.test"));
        await broker.HandleFrameAsync(RelayProtocol.Reset(1, RelayReason.RelayShutdown));
        gate.SetResult(new Sink());
        await open;
        clock.Advance(TimeSpan.FromSeconds(11));
        broker.CheckTimeouts();
        Assert.Equal(0, broker.Counts.NotHttps); // fails: 1
    }

    private static EgressBroker Broker(TimeProvider clock, Stream destination) =>
        new(new NetworkPolicy(["example.test"]),
            new EgressServices(new OneResolver(), new QueueConnector(destination), new NoLocal(), clock));

    private static byte[] Fixture(string name) =>
        Convert.FromHexString(string.Concat(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", name)).Where(c => !char.IsWhiteSpace(c))));

    private sealed class OneResolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("8.8.8.8")]);
    }

    private sealed class GateResolver(TaskCompletionSource<IReadOnlyList<IPAddress>> gate) : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken token) => gate.Task;
    }

    private sealed class NoLocal : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() => [];
    }

    private sealed class QueueConnector(params Stream[] streams) : IEgressConnector
    {
        private int next;
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token) =>
            Task.FromResult(streams[Math.Min(next++, streams.Length - 1)]);
    }

    private sealed class GateConnector(TaskCompletionSource<Stream> gate) : IEgressConnector
    {
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token) => gate.Task;
    }

    private class Sink(byte[]? input = null) : Stream
    {
        private readonly MemoryStream source = new(input ?? []);
        public bool Disposed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => source.ReadAsync(buffer, token);
        public override void Write(byte[] buffer, int offset, int count) { }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default) => ValueTask.CompletedTask;
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    // Write 1 passes, write 2 waits for ReleaseSecond, write 3+ blocks forever.
    private sealed class GatedWrites : Sink
    {
        private int writes;
        public TaskCompletionSource ReleaseSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            int number = Interlocked.Increment(ref writes);
            if (number == 2)
                await ReleaseSecond.Task.WaitAsync(token);
            else if (number > 2)
            {
                Blocked.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
        }
    }

    private sealed class WindowGateWrites : Sink
    {
        private int writes;
        public TaskCompletionSource ReleaseSecond { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken token = default)
        {
            if (Interlocked.Increment(ref writes) == 2)
            {
                await ReleaseSecond.Task.WaitAsync(token);
            }
        }
    }

    private sealed class FailingWrites : Sink
    {
        private int writes;

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken token = default)
        {
            if (Interlocked.Increment(ref writes) > 1)
                throw new IOException("destination write failed.");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Clock : TimeProvider
    {
        private long timestamp;
        private DateTimeOffset utc = DateTimeOffset.UnixEpoch;
        public override long GetTimestamp() => timestamp;
        public override DateTimeOffset GetUtcNow() => utc;
        public override long TimestampFrequency => 1_000_000_000;
        public void Advance(TimeSpan amount) { timestamp += (long)amount.TotalNanoseconds; utc += amount; }
    }
}
