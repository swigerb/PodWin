using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>Runs the reader and the writer on bytes in memory, the way the check and the copy run them on a file.</summary>
internal static class ArchiveRun
{
    public static ImageArchivePlan Plan(
        byte[] archive, ImageArchiveLimits? limits = null, RuntimeArchitecture host = RuntimeArchitecture.X64)
    {
        limits ??= ImageArchiveLimits.Default;
        using var source = new MemoryStream(archive);
        var scan = new ImageArchiveScanner(limits, null, CancellationToken.None).Scan(source);
        return new ImageArchiveResolver(limits, host).Resolve(scan, archive.Length);
    }

    /// <summary>The bytes that PodWin writes for the archive.</summary>
    public static byte[] Output(
        byte[] archive, ImageArchiveLimits? limits = null, RuntimeArchitecture host = RuntimeArchitecture.X64)
    {
        limits ??= ImageArchiveLimits.Default;
        var plan = Plan(archive, limits, host);
        var layout = OutputLayout.Create(plan);
        using var source = new MemoryStream(archive);
        using var output = new MemoryStream();
        ImageArchiveWriter.Write(output, plan, layout, source, limits, null, CancellationToken.None);
        return output.ToArray();
    }

    public static ImageArchiveRefusedException Refusal(
        byte[] archive, ImageArchiveLimits? limits = null, RuntimeArchitecture host = RuntimeArchitecture.X64) =>
        Assert.Throws<ImageArchiveRefusedException>(() => Plan(archive, limits, host));

    /// <summary>A disk-space result that says that two drives have room for anything, for tests that are not about disk space.</summary>
    public static ImageLoadDiskSpace PlentyOfSpace(IImageArchiveCheck check) =>
        ImageLoadDiskSpace.Calculate(check.Facts.UnpackedBytes, new(@"C:\", long.MaxValue / 4), new(@"D:\", long.MaxValue / 4));

    /// <summary>The one layout that PodWin writes for an image, built by the test and not by the writer.</summary>
    public static byte[] Expected(TinyImage image)
    {
        var config = image.Config;
        var configHash = TestArchive.Sha256(config);
        var tar = new RawTar().File("sha256:" + configHash, config);
        var written = new HashSet<string>();
        foreach (var layer in image.Layers)
        {
            var hash = TestArchive.Sha256(layer);
            if (written.Add(hash))
                tar.File(hash + ".tar", layer);
        }
        var manifest = TestArchive.DockerManifest(
            "sha256:" + configHash,
            image.Tags.OrderBy(tag => tag, StringComparer.Ordinal).Distinct(),
            image.Layers.Select(layer => TestArchive.Sha256(layer) + ".tar"));
        return tar.File("manifest.json", manifest).ToArray();
    }
}
