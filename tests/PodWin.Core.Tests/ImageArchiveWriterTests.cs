using System.Text;
using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

public sealed class ImageArchiveWriterTests
{
    private static readonly TinyImage image = new();

    private static (ImageArchivePlan Plan, OutputLayout Layout, byte[] Output) Written()
    {
        var archive = ImageArchiveBuilder.Flat(image).ToTar();
        var plan = ArchiveRun.Plan(archive);
        var layout = OutputLayout.Create(plan);
        return (plan, layout, ArchiveRun.Output(archive));
    }

    private static void Verify(ImageArchivePlan plan, OutputLayout layout, byte[] bytes) =>
        ImageArchiveWriter.Verify(new MemoryStream(bytes), plan, layout, null, CancellationToken.None);

    [Fact]
    public void AnUntouchedOutputPassesTheSecondRead()
    {
        var (plan, layout, output) = Written();

        Verify(plan, layout, output);
    }

    public static TheoryData<string> Changes() =>
        ["header-name", "header-size", "config", "manifest", "layer-first-byte", "layer-last-byte", "manifest-padding",
            "config-padding", "end-marker", "extra-byte", "cut-short", "cut-end-marker", "swapped-layers"];

    [Theory]
    [MemberData(nameof(Changes))]
    public void AnyChangeOfTheWrittenFileIsFoundByTheSecondRead(string change)
    {
        var (plan, layout, output) = Written();
        var bytes = output.ToArray();
        var layers = layout.Members.Where(member => member.Kind == OutputKind.Layer).ToArray();
        var config = layout.Members[0];
        var manifest = layout.Members[^1];
        switch (change)
        {
            case "header-name":
                bytes[layers[0].Offset + 3] ^= 1;
                break;
            case "header-size":
                bytes[layers[0].Offset + 124 + 5] ^= 1;
                break;
            case "config":
                bytes[config.DataOffset + 10] ^= 1;
                break;
            case "manifest":
                bytes[manifest.DataOffset + 2] ^= 1;
                break;
            case "layer-first-byte":
                bytes[layers[1].DataOffset] ^= 1;
                break;
            case "layer-last-byte":
                bytes[layers[2].DataOffset + layers[2].Length - 1] ^= 1;
                break;
            case "manifest-padding":
                bytes[manifest.DataOffset + manifest.Length] = 1;
                break;
            case "config-padding":
                bytes[config.DataOffset + config.Length] = 1;
                break;
            case "end-marker":
                bytes[^1] = 1;
                break;
            case "extra-byte":
                bytes = [.. bytes, 0];
                break;
            case "cut-short":
                bytes = bytes[..^513];
                break;
            case "cut-end-marker":
                bytes = bytes[..^1024];
                break;
            case "swapped-layers":
                // Two layers of the same size would still differ in their bytes.
                var a = layers[0];
                var b = layers[2];
                bytes.AsSpan((int)a.DataOffset, 8).CopyTo(bytes.AsSpan((int)b.DataOffset, 8));
                break;
        }

        Assert.NotEqual(output, bytes);
        Assert.Throws<InvalidDataException>(() => Verify(plan, layout, bytes));
    }

    [Fact]
    public void TheLayoutIsFixedByTheImageAndNotByTheArchive()
    {
        var plan = ArchiveRun.Plan(ImageArchiveBuilder.Flat(image).ToTar());
        var layout = OutputLayout.Create(plan);

        Assert.Equal(["config", "layer", "layer", "layer", "manifest"],
            layout.Members.Select(member => member.Kind.ToString().ToLowerInvariant()));
        long expectedOffset = 0;
        foreach (var member in layout.Members)
        {
            Assert.Equal(expectedOffset, member.Offset);
            expectedOffset += 512 + (member.Length + 511) / 512 * 512;
        }
        Assert.Equal(expectedOffset + 1024, layout.Length);
        Assert.Equal(
            "[{\"Config\":\"sha256:" + TestArchive.Sha256(image.Config) + "\",\"RepoTags\":[\"example.invalid/base:local\"," +
            "\"example.invalid/base:v2\"],\"Layers\":[" +
            string.Join(",", image.Layers.Select(layer => $"\"{TestArchive.Sha256(layer)}.tar\"")) + "]}]",
            Encoding.UTF8.GetString(layout.ManifestBytes));
    }

    [Theory]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", 0)]
    [InlineData("manifest.json", 1)]
    [InlineData("manifest.json", 511)]
    [InlineData("manifest.json", 512)]
    [InlineData("manifest.json", 8L * 1024 * 1024 * 1024 - 1)]
    public void TheHeaderMatchesAnIndependentWriterForAnyNameAndSize(string name, long size)
    {
        var expected = RawTar.Header(name, size);

        Assert.Equal(expected, UstarHeader.Create(name, size));
    }

    [Fact]
    public void ALayerBelowTheLimitFitsTheSizeFieldOfAUstarHeader()
    {
        // Eleven octal digits hold at most 8 GiB minus one byte. This is why a layer must be smaller than 8 GiB.
        Assert.Equal(8L * 1024 * 1024 * 1024 - 1, ImageArchiveLimits.Default.MaxLayerBytes);
        var header = UstarHeader.Create("x.tar", ImageArchiveLimits.Default.MaxLayerBytes);
        Assert.Equal("77777777777", Encoding.ASCII.GetString(header, 124, 11));
        Assert.Equal(0, header[135]);
    }

    [Fact]
    public void TheCopyAndTheReadBackAreTwoStepsThatEachCountUpToTheLengthOfTheFile()
    {
        // A layer of 3 MiB makes reports in the middle of each step, which are 1 MiB apart.
        var big = new RawTar().File("data/big", Enumerable.Range(0, 3 * 1024 * 1024).Select(i => (byte)(i * 31 % 251)).ToArray()).ToArray();
        var archive = ImageArchiveBuilder.Flat(new TinyImage { Layers = [big] }).ToTar();
        var plan = ArchiveRun.Plan(archive);
        var layout = OutputLayout.Create(plan);
        var reports = new List<ArchiveCopyProgress>();
        using var output = new MemoryStream();

        ImageArchiveWriter.Write(output, plan, layout, new MemoryStream(archive), ImageArchiveLimits.Default,
            new Reporter(reports.Add), CancellationToken.None);
        ImageArchiveWriter.Verify(new MemoryStream(output.ToArray()), plan, layout, new Reporter(reports.Add), CancellationToken.None);

        // Every count is of the length of the file. Reading the copy back is not added to the copy: a file of 1 GiB used to end
        // at 2 GB copied.
        Assert.All(reports, report => Assert.Equal(layout.Length, report.TotalBytes));
        Assert.All(reports, report => Assert.InRange(report.BytesCopied, 0, layout.Length));
        var writing = reports.Where(report => !report.ReadingBack).ToList();
        var reading = reports.Where(report => report.ReadingBack).ToList();
        Assert.Equal(reports.OrderBy(report => report.ReadingBack), reports);
        Assert.InRange(writing.Count, 5, int.MaxValue);
        Assert.InRange(reading.Count, 5, int.MaxValue);
        Assert.Equal(writing.Select(r => r.BytesCopied).Order(), writing.Select(r => r.BytesCopied));
        Assert.Equal(reading.Select(r => r.BytesCopied).Order(), reading.Select(r => r.BytesCopied));
        Assert.Equal(layout.Length, writing[^1].BytesCopied);
        Assert.Equal(0, reading[0].BytesCopied);
        Assert.Equal(layout.Length, reading[^1].BytesCopied);
    }

    [Theory]
    [InlineData("changed-byte")]
    [InlineData("shorter-layer")]
    [InlineData("longer-layer")]
    [InlineData("layer-gone")]
    [InlineData("renamed-layer")]
    [InlineData("a-link-instead")]
    public void ASourceThatReadsDifferentlyTheSecondTimeStopsTheWriteAtTheFirstDifference(string change)
    {
        var model = ImageArchiveBuilder.Flat(image);
        var archive = model.ToTar();
        var plan = ArchiveRun.Plan(archive);
        var layout = OutputLayout.Create(plan);
        var other = ImageArchiveBuilder.Flat(image);
        var second = other.Layers[1];
        switch (change)
        {
            case "changed-byte":
                second.Data = [.. second.Data[..2000], 7, .. second.Data[2001..]];
                break;
            case "shorter-layer":
                second.Data = second.Data[..^512];
                break;
            case "longer-layer":
                second.Data = [.. second.Data, .. new byte[512]];
                break;
            case "layer-gone":
                other.Members.Remove(second);
                break;
            case "renamed-layer":
                second.Name = new string('9', 64) + ".tar";
                break;
            case "a-link-instead":
                second.Type = '2';
                second.Link = "x";
                second.Data = [];
                break;
        }

        using var output = new MemoryStream();
        var refusal = Assert.Throws<ImageArchiveRefusedException>(() => ImageArchiveWriter.Write(
            output, plan, layout, new MemoryStream(other.ToTar()), ImageArchiveLimits.Default, null, CancellationToken.None));

        Assert.Equal(ImageArchiveRefusal.SourceChanged, refusal.Reason);
    }

    private sealed class Reporter(Action<ArchiveCopyProgress> report) : IProgress<ArchiveCopyProgress>
    {
        public void Report(ArchiveCopyProgress value) => report(value);
    }
}
