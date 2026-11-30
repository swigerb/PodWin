using System.Text;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class BoundedOutputCollectorTests
{
    [Fact]
    public void RetainsEverythingBelowTheLimit()
    {
        var collector = new BoundedOutputCollector(10);
        collector.Append(Encoding.UTF8.GetBytes("hello"));
        collector.Append(Encoding.UTF8.GetBytes("hello"));
        Assert.Equal("hellohello", collector.Text());
        Assert.False(collector.Truncated);
        Assert.Equal(10, collector.ByteCount);
    }

    [Fact]
    public void TruncatesAtTheLimitAndFlagsIt()
    {
        var collector = new BoundedOutputCollector(4);
        collector.Append(Encoding.UTF8.GetBytes("abcdefgh"));
        Assert.Equal("abcd", collector.Text());
        Assert.True(collector.Truncated);
        Assert.Equal(4, collector.ByteCount);
    }

    [Fact]
    public void IgnoresLaterChunksAfterTheLimitButStaysTruncated()
    {
        var collector = new BoundedOutputCollector(3);
        collector.Append(Encoding.UTF8.GetBytes("abc"));
        collector.Append(Encoding.UTF8.GetBytes("d"));
        Assert.Equal("abc", collector.Text());
        Assert.True(collector.Truncated);

        // An empty chunk appended after the limit does not change Truncated once it is true.
        var alreadyTruncated = new BoundedOutputCollector(3);
        alreadyTruncated.Append(Encoding.UTF8.GetBytes("abc"));
        alreadyTruncated.Append(Encoding.UTF8.GetBytes("d"));
        Assert.True(alreadyTruncated.Truncated);
        alreadyTruncated.Append(default);
        Assert.True(alreadyTruncated.Truncated);

        // An empty chunk never sets Truncated by itself.
        var notTruncated = new BoundedOutputCollector(3);
        notTruncated.Append(Encoding.UTF8.GetBytes("abc"));
        Assert.False(notTruncated.Truncated);
        notTruncated.Append(default);
        Assert.False(notTruncated.Truncated);
    }

    [Fact]
    public void NeverSplitsAMultiByteCharacterAtTheCut()
    {
        // "ab" + "é" + "z" is 5 bytes (é is 2 bytes).
        var bytes = Encoding.UTF8.GetBytes("abéz");

        // Limit 4: "a"(1) + "b"(1) + "é"(2) fits exactly, so the full é is retained.
        var limit4 = new BoundedOutputCollector(4);
        limit4.Append(bytes);
        Assert.Equal("abé", limit4.Text());
        Assert.True(limit4.Truncated);

        // Limit 3: the cut lands after the first byte of é; the partial é is dropped.
        var limit3 = new BoundedOutputCollector(3);
        limit3.Append(bytes);
        Assert.Equal("ab", limit3.Text());
        Assert.True(limit3.Truncated);
        Assert.DoesNotContain('\uFFFD', limit3.Text());
    }

    [Fact]
    public async Task ConcurrentAppendsNeverExceedTheLimit()
    {
        var collector = new BoundedOutputCollector(1000);
        var chunk = new byte[10];
        var tasks = new Task[8];
        for (int t = 0; t < tasks.Length; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                for (int i = 0; i < 200; i++)
                    collector.Append(chunk);
            });
        }
        await Task.WhenAll(tasks);
        Assert.Equal(1000, collector.ByteCount);
        Assert.True(collector.Truncated);
    }

    [Fact]
    public async Task ConcurrentAppendsCountEveryObservedByte()
    {
        var collector = new BoundedOutputCollector(1000);
        var chunk = new byte[10];
        var tasks = new Task[8];
        for (int t = 0; t < tasks.Length; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                for (int i = 0; i < 200; i++)
                    collector.Append(chunk);
            });
        }
        await Task.WhenAll(tasks);

        var capture = collector.Seal();
        Assert.Equal(16000, capture.ObservedBytes);
        Assert.Equal(SandboxOutputComposer.TailCapacity(1000), capture.Tail.Length);
    }

    [Fact]
    public void CollectorTailRingKeepsLastBytesAcrossChunkBoundaries()
    {
        // Limit 128 gives a 25-byte tail ring. Chunks of 7, 13, 100, 1 and 179 bytes total 300.
        var data = Enumerable.Range(0, 300).Select(i => (byte)(i % 256)).ToArray();
        var collector = new BoundedOutputCollector(128);
        int offset = 0;
        foreach (int size in new[] { 7, 13, 100, 1, 179 })
        {
            collector.Append(data.AsSpan(offset, size));
            offset += size;
        }

        var capture = collector.Seal();

        Assert.Equal(300, capture.ObservedBytes);
        Assert.Equal(data.AsSpan(0, 128).ToArray(), capture.Head.ToArray());
        Assert.Equal(data.AsSpan(275, 25).ToArray(), capture.Tail.ToArray());
    }

    [Fact]
    public void AppendAfterSealIsIgnoredAndUncounted()
    {
        var collector = new BoundedOutputCollector(10);
        collector.Append("abc"u8);
        var sealed1 = collector.Seal();

        collector.Append(new byte[100]);
        var sealed2 = collector.Seal();

        Assert.Same(sealed1, sealed2);
        Assert.Equal(3, sealed2.ObservedBytes);
        Assert.Equal("abc"u8.ToArray(), sealed2.Head.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RejectsNonPositiveLimit(int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedOutputCollector(limit));
    }
}
