using System.Text;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public sealed class SandboxOutputComposerTests
{
    private const int budget = 128;

    [Fact]
    public void NoisyStdoutCannotEraseStderrReserve()
    {
        // Both streams far exceed the budget, so stderr keeps its 32-byte reserve.
        Assert.Equal((96, 32), SandboxOutputComposer.Allocate(1000, 1000, budget));

        var result = Run(Ascii('o', 1000), Ascii('e', 1000), budget);

        Assert.Equal("eee" + SandboxOutputComposer.MarkerText + "e", result.StandardError);
        Assert.Equal(32, result.StandardErrorAccounting!.DeliveredBytes);
        Assert.Equal(3, result.StandardErrorAccounting!.HeadBytes);
        Assert.Equal(1, result.StandardErrorAccounting!.TailBytes);
    }

    [Fact]
    public void UnusedStderrReserveIsSharedWithStdout()
    {
        // Stderr needs only 10 bytes, so its unused reserve flows to stdout.
        Assert.Equal((118, 10), SandboxOutputComposer.Allocate(1000, 10, budget));

        var result = Run(Ascii('o', 1000), Ascii('e', 10), budget);

        Assert.Equal(118, result.StandardOutputAccounting!.DeliveredBytes);
        Assert.Equal(68, result.StandardOutputAccounting!.HeadBytes);
        Assert.Equal(22, result.StandardOutputAccounting!.TailBytes);
        Assert.Equal(10, result.StandardErrorAccounting!.DeliveredBytes);
        Assert.Equal(0, result.StandardErrorAccounting!.MarkerBytes);
    }

    [Fact]
    public void UnusedStdoutShareIsSharedWithStderr()
    {
        // Stdout needs only 10 bytes, so its unused share flows to stderr.
        Assert.Equal((10, 118), SandboxOutputComposer.Allocate(10, 1000, budget));

        var result = Run(Ascii('o', 10), Ascii('e', 1000), budget);

        Assert.Equal(118, result.StandardErrorAccounting!.DeliveredBytes);
        Assert.Equal(68, result.StandardErrorAccounting!.HeadBytes);
        Assert.Equal(22, result.StandardErrorAccounting!.TailBytes);
        Assert.Equal(10, result.StandardOutputAccounting!.DeliveredBytes);
    }

    [Fact]
    public void TailPreservesFinalErrorSummary()
    {
        const string summary = "ERROR: final summary!!";
        var stdout = Bytes(new string('a', 978) + summary);

        var result = Run(stdout, Ascii('e', 10), budget);

        Assert.StartsWith(new string('a', 68) + SandboxOutputComposer.MarkerText, result.StandardOutput);
        Assert.EndsWith(summary, result.StandardOutput);
        Assert.Equal(22, result.StandardOutputAccounting!.TailBytes);
    }

    [Fact]
    public void OutputWithinAllowanceIsUnchangedWithZeroOmitted()
    {
        var result = Run(Bytes("hello"), Bytes("world!"), budget);

        Assert.Equal("hello", result.StandardOutput);
        Assert.Equal("world!", result.StandardError);
        Assert.False(result.OutputTruncated);
        Assert.Equal(0, result.StandardOutputAccounting!.OmittedBytes);
        Assert.Equal(0, result.StandardErrorAccounting!.OmittedBytes);
        Assert.Equal(0, result.StandardOutputAccounting!.MarkerBytes);
        Assert.Equal(0, result.StandardErrorAccounting!.MarkerBytes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(27)]
    [InlineData(28)]
    [InlineData(29)]
    [InlineData(100)]
    [InlineData(65536)]
    public void DeliveredNeverExceedsAllowanceIncludingMarker(int allowance)
    {
        var random = new Random(415 + allowance);
        int maxSize = Math.Min(2 * allowance + 40, 70000);

        for (int i = 0; i < 25; i++)
        {
            var stdout = RandomAscii(random, random.Next(0, maxSize + 1));
            var stderr = RandomAscii(random, random.Next(0, maxSize + 1));

            var result = Run(stdout, stderr, allowance);

            int outDelivered = result.StandardOutputAccounting!.DeliveredBytes;
            int errDelivered = result.StandardErrorAccounting!.DeliveredBytes;
            Assert.True(outDelivered + errDelivered <= allowance,
                $"Delivered {outDelivered + errDelivered} bytes exceeds allowance {allowance}.");
            Assert.Equal(Encoding.UTF8.GetByteCount(result.StandardOutput), outDelivered);
            Assert.Equal(Encoding.UTF8.GetByteCount(result.StandardError), errDelivered);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(27)]
    [InlineData(28)]
    public void AllowanceAtOrBelowMarkerIsHeadOnlyWithoutMarker(int allowance)
    {
        var result = Run(Ascii('a', 1000), Ascii('e', 1000), allowance);

        foreach (var accounting in new[] { result.StandardOutputAccounting!, result.StandardErrorAccounting! })
        {
            Assert.Equal(0, accounting.MarkerBytes);
            Assert.Equal(0, accounting.TailBytes);
        }
        Assert.DoesNotContain(SandboxOutputComposer.MarkerText, result.StandardOutput);
        Assert.DoesNotContain(SandboxOutputComposer.MarkerText, result.StandardError);
        Assert.True(result.StandardOutputAccounting!.DeliveredBytes + result.StandardErrorAccounting!.DeliveredBytes <= allowance);
    }

    [Fact]
    public void HeadCutNeverSplitsMultibyteCharacter()
    {
        // The euro sign is three bytes. The 68-byte head cut lands inside it, so only the 67 ASCII bytes survive.
        var stdout = Bytes(new string('a', 67) + "€" + new string('b', 930));

        var result = Run(stdout, Ascii('e', 10), budget);

        Assert.Equal(new string('a', 67) + SandboxOutputComposer.MarkerText + new string('b', 22), result.StandardOutput);
        Assert.DoesNotContain('\uFFFD', result.StandardOutput);
        Assert.Equal(67, result.StandardOutputAccounting!.HeadBytes);
        Assert.Equal(117, result.StandardOutputAccounting!.DeliveredBytes);
    }

    [Fact]
    public void TailStartSkipsContinuationBytes()
    {
        // The 22-byte tail window starts on the last two bytes of the euro sign, which must be skipped.
        var stdout = Bytes(new string('a', 977) + "€" + new string('b', 20));

        var result = Run(stdout, Ascii('e', 10), budget);

        Assert.Equal(new string('a', 68) + SandboxOutputComposer.MarkerText + new string('b', 20), result.StandardOutput);
        Assert.DoesNotContain('\uFFFD', result.StandardOutput);
        Assert.Equal(20, result.StandardOutputAccounting!.TailBytes);
        Assert.Equal(116, result.StandardOutputAccounting!.DeliveredBytes);
    }

    [Fact]
    public void InvalidUtf8BecomesQuestionMarkAndNeverInflatesDelivered()
    {
        var stdout = Enumerable.Repeat((byte)0xFF, 1000).ToArray();

        var result = Run(stdout, Ascii('e', 10), budget);

        Assert.Equal(new string('?', 68) + SandboxOutputComposer.MarkerText + new string('?', 22), result.StandardOutput);
        Assert.Equal(118, result.StandardOutputAccounting!.DeliveredBytes);
    }

    [Fact]
    public void OmittedPlusRetainedEqualsObserved()
    {
        var result = Run(Ascii('o', 1000), Ascii('e', 1000), budget);

        foreach (var accounting in new[] { result.StandardOutputAccounting!, result.StandardErrorAccounting! })
        {
            Assert.Equal(accounting.ObservedBytes, accounting.OmittedBytes + accounting.RetainedBytes);
            Assert.True(accounting.Truncated);
        }
    }

    [Fact]
    public void StreamAccountingRejectsImpossibleCounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(-1, 0, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(10, -1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(10, 0, -1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(10, 0, 0, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(10, 0, 0, 0, -1));
        // Retained head + tail cannot exceed what was observed.
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(5, 4, 2, 0, 6));
        // Delivered bytes cannot exceed retained bytes plus the marker.
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(100, 10, 0, 0, 11));
        // A marker is only legal when bytes were actually omitted.
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecStreamAccounting(10, 5, 5, 28, 10));

        var valid = new ExecStreamAccounting(10, 4, 2, 0, 6);
        Assert.Equal(4, valid.OmittedBytes);
        Assert.True(valid.Truncated);
    }

    private static ExecResult Run(byte[] stdout, byte[] stderr, int allowance)
    {
        var outCapture = Capture(stdout, allowance);
        var errCapture = Capture(stderr, allowance);
        return SandboxOutputComposer.Compose(0, outCapture, errCapture, allowance);
    }

    private static OutputCapture Capture(byte[] data, int limit)
    {
        var collector = new BoundedOutputCollector(limit);
        collector.Append(data);
        return collector.Seal();
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Ascii(char c, int count) => Enumerable.Repeat((byte)c, count).ToArray();

    private static byte[] RandomAscii(Random random, int count)
    {
        var bytes = new byte[count];
        for (int i = 0; i < count; i++)
            bytes[i] = (byte)random.Next('a', 'z' + 1);
        return bytes;
    }
}
