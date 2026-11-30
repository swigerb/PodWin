namespace PodWin.Core.Contracts;

// Byte accounting for one output stream of one command. Counts only; never content.
public sealed record ExecStreamAccounting
{
    public ExecStreamAccounting(long observedBytes, int headBytes, int tailBytes, int markerBytes, int deliveredBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(observedBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(headBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(tailBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(markerBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(deliveredBytes);
        long retained = (long)headBytes + tailBytes;
        if (retained > observedBytes)
            throw new ArgumentOutOfRangeException(nameof(headBytes), "Head plus tail cannot exceed observed bytes.");
        if (deliveredBytes > retained + markerBytes)
            throw new ArgumentOutOfRangeException(nameof(deliveredBytes), "Delivered bytes cannot exceed retained plus marker bytes.");
        if (markerBytes > 0 && retained >= observedBytes)
            throw new ArgumentOutOfRangeException(nameof(markerBytes), "A marker requires omitted bytes.");
        ObservedBytes = observedBytes;
        HeadBytes = headBytes;
        TailBytes = tailBytes;
        MarkerBytes = markerBytes;
        DeliveredBytes = deliveredBytes;
    }

    // Raw bytes received from the process before the collector sealed.
    public long ObservedBytes { get; }

    // Raw bytes kept from the start.
    public int HeadBytes { get; }

    // Raw bytes kept from the end.
    public int TailBytes { get; }

    // 0 or SandboxOutputComposer.MarkerBytes.
    public int MarkerBytes { get; }

    // UTF-8 byte count of the emitted stream string (what is charged).
    public int DeliveredBytes { get; }

    public int RetainedBytes => HeadBytes + TailBytes;

    public long OmittedBytes => ObservedBytes - RetainedBytes;

    public bool Truncated => OmittedBytes > 0;
}
