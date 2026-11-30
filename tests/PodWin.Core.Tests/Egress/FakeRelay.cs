using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

internal enum FakeRelayReadMode
{
    Complete,
    Fragmenting
}

internal sealed class FakeRelay : IAsyncDisposable
{
    private readonly DuplexMemoryStream host;
    private readonly DuplexMemoryStream relay;
    private readonly FragmentingReadStream output;
    private bool exited;

    public FakeRelay(
        FakeRelayReadMode readMode = FakeRelayReadMode.Complete,
        IReadOnlyList<int>? fragmentLengths = null)
    {
        (host, relay) = DuplexMemoryStream.CreatePair();
        output = new(host,
            readMode is FakeRelayReadMode.Fragmenting,
            fragmentLengths ?? [1, 3, 2, 7, 5, 4]);
    }

    public event Action<int>? Exited;
    public Stream Input => host;
    public Stream Output => output;
    public int ReadCount => output.ReadCount;
    public int ZeroReadCount => output.ZeroReadCount;
    public int SmallestRead => output.SmallestRead;

    public async Task SendAsync(RelayFrame frame, CancellationToken token = default) =>
        await SendAsync(RelayProtocol.Encode(frame), token).ConfigureAwait(false);

    public async Task SendAsync(
        ReadOnlyMemory<byte> bytes, CancellationToken token = default)
    {
        await relay.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    public void Exit(int exitCode = 0, bool holdOutputOpen = false)
    {
        if (exited)
            return;
        exited = true;
        if (!holdOutputOpen)
            relay.CompleteWrites();
        Exited?.Invoke(exitCode);
    }

    public async ValueTask DisposeAsync()
    {
        relay.CompleteWrites();
        await relay.DisposeAsync().ConfigureAwait(false);
        await output.DisposeAsync().ConfigureAwait(false);
        await host.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class FragmentingReadStream : Stream
    {
        private readonly Stream inner;
        private readonly bool fragment;
        private readonly IReadOnlyList<int> lengths;
        private int index;

        public FragmentingReadStream(
            Stream inner, bool fragment, IReadOnlyList<int> lengths)
        {
            this.inner = inner;
            this.fragment = fragment;
            this.lengths = lengths;
            if (this.fragment && (this.lengths.Count == 0 || this.lengths.Any(length => length <= 0)))
                throw new ArgumentException("Fragment lengths must be positive.", nameof(lengths));
        }

        public int ReadCount { get; private set; }
        public int ZeroReadCount { get; private set; }
        public int SmallestRead { get; private set; } = int.MaxValue;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int count = buffer.Length;
            if (fragment && count != 0)
            {
                count = Math.Min(count, lengths[index % lengths.Count]);
                index++;
            }
            int read = await inner.ReadAsync(buffer[..count], cancellationToken).ConfigureAwait(false);
            ReadCount++;
            if (read == 0)
                ZeroReadCount++;
            else
                SmallestRead = Math.Min(SmallestRead, read);
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
        protected override void Dispose(bool disposing) => base.Dispose(disposing);
    }
}
