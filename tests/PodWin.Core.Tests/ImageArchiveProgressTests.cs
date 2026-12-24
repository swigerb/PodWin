using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

public sealed class ImageArchiveProgressTests
{
    // A clock that only moves when a test moves it, in milliseconds.
    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; private set; }

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Milliseconds;

        public void Advance(int milliseconds) => Milliseconds += milliseconds;
    }

    // A source that takes the given time for every read, as a slow disk does.
    private sealed class SlowSource(byte[] bytes, Clock clock, int milliseconds) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            clock.Advance(milliseconds);
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            clock.Advance(milliseconds);
            return base.Read(buffer);
        }
    }

    private sealed class Reports(Clock clock) : IProgress<ArchiveCopyProgress>
    {
        public List<(long Time, ArchiveCopyProgress Value)> All { get; } = [];

        public void Report(ArchiveCopyProgress value) => All.Add((clock.Milliseconds, value));
    }

    private const int mebibyte = 1024 * 1024;

    [Fact]
    public void ProgressMovesAboutEveryMebibyteWhileOneBigLayerIsRead()
    {
        // One layer of 5 MiB. The check said nothing between the start of the layer and the next member, which is its end.
        var big = new RawTar().File("data/big", new byte[5 * mebibyte]).ToArray();
        var archive = ArchiveLayouts.Build("flat", new TinyImage { Layers = [big] });
        var clock = new Clock();
        var reports = new Reports(clock);

        new ImageArchiveScanner(ImageArchiveLimits.Default, reports, CancellationToken.None, clock).Scan(new MemoryStream(archive));

        var positions = reports.All.Select(report => report.Value.BytesCopied).ToList();
        Assert.True(positions.Count(position => position < archive.Length) >= 4, string.Join(", ", positions));
        Assert.Equal(archive.Length, positions[^1]);
        Assert.All(reports.All, report => Assert.Equal(archive.Length, report.Value.TotalBytes));
        for (var i = 1; i < positions.Count - 1; i++)
            Assert.InRange(positions[i] - positions[i - 1], mebibyte, mebibyte + 256 * 1024);
    }

    [Fact]
    public void ProgressMovesEveryQuarterOfASecondWhenLessThanAMebibyteWasRead()
    {
        // A small archive on a slow disk: 100 ms for every read.
        var archive = ArchiveLayouts.Build("flat", new TinyImage());
        var clock = new Clock();
        var reports = new Reports(clock);
        using var source = new SlowSource(archive, clock, 100);

        new ImageArchiveScanner(ImageArchiveLimits.Default, reports, CancellationToken.None, clock).Scan(source);

        var times = reports.All.Select(report => report.Time).ToList();
        Assert.True(times.Count >= 3, $"{times.Count} reports for {clock.Milliseconds} ms.");
        for (var i = 1; i < times.Count - 1; i++)
            Assert.InRange(times[i] - times[i - 1], 250, 400);
        Assert.Equal(archive.Length, reports.All[^1].Value.BytesCopied);
    }

    [Fact]
    public void ASmallArchiveThatIsReadInNoTimeReportsOnlyItsEnd()
    {
        var archive = ArchiveLayouts.Build("flat", new TinyImage());
        var clock = new Clock();
        var reports = new Reports(clock);

        new ImageArchiveScanner(ImageArchiveLimits.Default, reports, CancellationToken.None, clock).Scan(new MemoryStream(archive));

        Assert.Equal(archive.Length, Assert.Single(reports.All).Value.BytesCopied);
    }
}
