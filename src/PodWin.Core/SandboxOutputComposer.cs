using System.Text;
using PodWin.Core.Contracts;

namespace PodWin.Core;

// Raw capture of one stream: bytes observed plus the kept head and tail.
public sealed class OutputCapture(long observedBytes, ReadOnlyMemory<byte> head, ReadOnlyMemory<byte> tail)
{
    public long ObservedBytes { get; } = observedBytes;
    public ReadOnlyMemory<byte> Head { get; } = head;
    public ReadOnlyMemory<byte> Tail { get; } = tail;
}

// Composes the bounded, jointly capped stdout/stderr text with head/tail and byte accounting.
public static class SandboxOutputComposer
{
    public const string MarkerText = "\n[podwin: output truncated]\n";
    public const int MarkerBytes = 28;
    private const int stderrReserveDivisor = 4;
    private const int tailDivisor = 4;

    private static readonly Encoding decoder = CreateDecoder();

    private static Encoding CreateDecoder()
    {
        var encoding = (Encoding)new UTF8Encoding(false, false).Clone();
        encoding.DecoderFallback = new DecoderReplacementFallback("?");
        return encoding;
    }

    public static int TailCapacity(int allowanceBytes) =>
        Math.Max(0, (allowanceBytes - MarkerBytes) / tailDivisor);

    public static ExecResult Compose(int exitCode, OutputCapture stdout, OutputCapture stderr, int allowanceBytes)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentOutOfRangeException.ThrowIfLessThan(allowanceBytes, 1);

        var (allocOut, allocErr) = Allocate(stdout.ObservedBytes, stderr.ObservedBytes, allowanceBytes);
        var (outText, outAcc) = ComposeStream(stdout, allocOut);
        var (errText, errAcc) = ComposeStream(stderr, allocErr);
        return new ExecResult(exitCode, outText, errText, outAcc.Truncated || errAcc.Truncated)
        {
            StandardOutputAccounting = outAcc,
            StandardErrorAccounting = errAcc,
        };
    }

    // Composes from already-materialized text (manager boundary); observed equals the encoded byte length.
    public static ExecResult Compose(int exitCode, string stdout, string stderr, int allowanceBytes)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentOutOfRangeException.ThrowIfLessThan(allowanceBytes, 1);
        return Compose(exitCode, Capture(stdout, allowanceBytes), Capture(stderr, allowanceBytes), allowanceBytes);
    }

    private static OutputCapture Capture(string text, int allowanceBytes)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int head = Math.Min(bytes.Length, allowanceBytes);
        int tail = Math.Min(bytes.Length, TailCapacity(allowanceBytes));
        return new OutputCapture(bytes.Length, bytes.AsMemory(0, head), bytes.AsMemory(bytes.Length - tail, tail));
    }

    internal static (int Stdout, int Stderr) Allocate(long stdoutObserved, long stderrObserved, int allowanceBytes)
    {
        if (stdoutObserved + stderrObserved <= allowanceBytes)
            return ((int)stdoutObserved, (int)stderrObserved);

        int reserveErr = allowanceBytes / stderrReserveDivisor;
        int reserveOut = allowanceBytes - reserveErr;
        long allocOut = Math.Min(stdoutObserved, reserveOut);
        long allocErr = Math.Min(stderrObserved, reserveErr);

        long left = allowanceBytes - allocOut - allocErr;
        allocOut += Math.Min(left, stdoutObserved - allocOut);
        left = allowanceBytes - allocOut - allocErr;
        allocErr += Math.Min(left, stderrObserved - allocErr);
        return ((int)allocOut, (int)allocErr);
    }

    private static (string Text, ExecStreamAccounting Accounting) ComposeStream(OutputCapture capture, int allocation)
    {
        long observed = capture.ObservedBytes;
        ReadOnlySpan<byte> head = capture.Head.Span;
        ReadOnlySpan<byte> tail = capture.Tail.Span;

        if (allocation == observed)
        {
            if (head.Length < allocation)
                throw new ArgumentException("Capture head is shorter than its allocation.", nameof(capture));
            return Build(observed, head[..allocation], default, 0);
        }

        if (allocation <= MarkerBytes)
        {
            if (head.Length < allocation)
                throw new ArgumentException("Capture head is shorter than its allocation.", nameof(capture));
            var headOnly = head[..allocation];
            return Build(observed, headOnly[..Utf8Boundary.TrimTrailingPartial(headOnly)], default, 0);
        }

        int content = allocation - MarkerBytes;
        int tailWanted = content / tailDivisor;
        int headWanted = content - tailWanted;
        if (head.Length < headWanted || tail.Length < tailWanted)
            throw new ArgumentException("Capture is shorter than its allocation.", nameof(capture));

        var keptHead = head[..headWanted];
        keptHead = keptHead[..Utf8Boundary.TrimTrailingPartial(keptHead)];
        var keptTail = tail[^tailWanted..];
        keptTail = keptTail[Utf8Boundary.SkipLeadingContinuation(keptTail)..];
        return Build(observed, keptHead, keptTail, MarkerBytes);
    }

    private static (string Text, ExecStreamAccounting Accounting) Build(
        long observed, ReadOnlySpan<byte> head, ReadOnlySpan<byte> tail, int markerBytes)
    {
        string text = decoder.GetString(head) + (markerBytes > 0 ? MarkerText : string.Empty) + decoder.GetString(tail);
        var accounting = new ExecStreamAccounting(
            observed, head.Length, tail.Length, markerBytes, Encoding.UTF8.GetByteCount(text));
        return (text, accounting);
    }
}
