using System.Text;

namespace PodWin.Core;

/// <summary>
/// Thread-safe collector that keeps the first <c>limitBytes</c> bytes (head) and a ring of the last
/// <see cref="SandboxOutputComposer.TailCapacity"/> bytes (tail), counting every observed byte.
/// <see cref="Seal"/> freezes the capture; later appends are ignored and uncounted.
/// </summary>
public sealed class BoundedOutputCollector(int limitBytes)
{
    private readonly int limit = RequirePositiveLimit(limitBytes);
    private readonly byte[] buffer = new byte[limitBytes];
    private readonly byte[] ring = new byte[SandboxOutputComposer.TailCapacity(limitBytes)];
    private readonly object gate = new();
    private int count;
    private int ringPos;
    private int ringCount;
    private long observed;
    private OutputCapture? sealedCapture;

    private static int RequirePositiveLimit(int limitBytes) =>
        limitBytes >= 1 ? limitBytes : throw new ArgumentOutOfRangeException(nameof(limitBytes));

    public bool Truncated
    {
        get { lock (gate) return observed > limit; }
    }

    public int ByteCount
    {
        get { lock (gate) return count; }
    }

    public long ObservedBytes
    {
        get { lock (gate) return observed; }
    }

    public void Append(ReadOnlySpan<byte> chunk)
    {
        lock (gate)
        {
            if (chunk.IsEmpty || sealedCapture is not null)
                return;
            observed += chunk.Length;
            int take = Math.Min(limit - count, chunk.Length);
            if (take > 0)
            {
                chunk.Slice(0, take).CopyTo(buffer.AsSpan(count, take));
                count += take;
            }
            if (ring.Length > 0)
            {
                var src = chunk.Length > ring.Length ? chunk[^ring.Length..] : chunk;
                int first = Math.Min(src.Length, ring.Length - ringPos);
                src[..first].CopyTo(ring.AsSpan(ringPos, first));
                src[first..].CopyTo(ring);
                ringPos = (ringPos + src.Length) % ring.Length;
                ringCount = Math.Min(ring.Length, ringCount + src.Length);
            }
        }
    }

    /// <summary>Freezes the collector and returns the captured head and tail. Idempotent.</summary>
    public OutputCapture Seal()
    {
        lock (gate)
        {
            if (sealedCapture is not null)
                return sealedCapture;
            var tail = new byte[ringCount];
            if (ringCount > 0)
            {
                int start = (ringPos - ringCount + ring.Length) % ring.Length;
                int first = Math.Min(ringCount, ring.Length - start);
                ring.AsSpan(start, first).CopyTo(tail);
                ring.AsSpan(0, ringCount - first).CopyTo(tail.AsSpan(first));
            }
            sealedCapture = new OutputCapture(observed, buffer.AsMemory(0, count).ToArray(), tail);
            return sealedCapture;
        }
    }

    public string Text()
    {
        byte[] snapshot;
        bool wasTruncated;
        lock (gate)
        {
            snapshot = new byte[count];
            buffer.AsSpan(0, count).CopyTo(snapshot);
            wasTruncated = observed > limit;
        }
        int length = snapshot.Length;
        if (wasTruncated)
            length = Utf8Boundary.TrimTrailingPartial(snapshot.AsSpan());
        return Encoding.UTF8.GetString(snapshot, 0, length);
    }
}
