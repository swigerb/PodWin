using System.Runtime.Versioning;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>The check and the copy with real files in a temporary folder, as the app runs them.</summary>
[SupportedOSPlatform("windows")]
public sealed class SavedImageArchiveTests
{
    private static readonly TinyImage image = new();

    [Fact]
    public async Task StoreAcceptsAnImageArchiveAndHoldsTheValidatedBytesUntilCleanup()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "saved.TAR");
            var bytes = ImageArchiveBuilder.Flat(image).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);

            var checkResult = await staging.CheckAsync(new(source, "saved.TAR", bytes.Length), null, default);
            using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            Assert.Equal(["example.invalid/base:local", "example.invalid/base:v2"], check.Facts.Tags);
            // Checking reads the person's file and nothing else. The package cache is not even resolved.
            Assert.False(Directory.Exists(Path.Combine(workspace, "cache")));

            var result = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), null, default);
            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);
            Assert.NotEqual(source, archive.Path);
            ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(image), await File.ReadAllBytesAsync(archive.Path));
            Assert.Throws<IOException>(() => File.OpenWrite(archive.Path).Dispose());
            Assert.Throws<IOException>(() => File.Delete(archive.Path));
            Assert.Equal(ArchiveCleanupState.Succeeded, archive.Cleanup().State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(Path.GetDirectoryName(archive.Path))!));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(source));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task NoOneCanWriteMoveOrDeleteTheSourceBetweenTheCheckAndTheCopyAndTheCopyStillMatches()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "saved.tar");
            var bytes = ImageArchiveBuilder.Flat(image).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);
            var checkResult = await staging.CheckAsync(new(source, "saved.tar", bytes.Length), null, default);
            var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            try
            {
                var elsewhere = Path.Combine(workspace, "moved.tar");
                Assert.Throws<IOException>(() => File.WriteAllBytes(source, [1, 2, 3]));
                Assert.Throws<IOException>(() => File.AppendAllText(source, "more"));
                Assert.Throws<IOException>(() => File.OpenWrite(source).Dispose());
                Assert.Throws<IOException>(() => new FileStream(source, FileMode.Truncate).Dispose());
                Assert.Throws<IOException>(() => File.Move(source, elsewhere));
                Assert.Throws<IOException>(() => File.Delete(source));
                Assert.False(File.Exists(elsewhere));
                // Reading stays possible, and the file is as it was.
                Assert.Equal(bytes, await File.ReadAllBytesAsync(source));

                var result = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), null, default);
                using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);
                ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(image), await File.ReadAllBytesAsync(archive.Path));
                // The copy is made, and the check still holds the file until it is let go.
                Assert.Throws<IOException>(() => File.Delete(source));
            }
            finally { check.Dispose(); }

            // Once the check is let go, nothing holds the file.
            File.Delete(source);
            Assert.False(File.Exists(source));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Theory]
    [InlineData("docker-blobs+gz", "saved.tar.gz")]
    [InlineData("docker-blobs+gz", "saved.tgz")]
    [InlineData("oci-buildx+gzl+gz", "SAVED.TAR.GZ")]
    [InlineData("flat+gzl", "saved.tar")]
    [InlineData("oci-podman+gzl", "saved.tar")]
    public async Task AnArchiveThatGzipPackedIsCheckedAndCopiedAsTheSameImage(string layout, string fileName)
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            // Bigger than the buffers of the decoder, so that its refills meet a real file.
            var big = new RawTar().File("data/big", Enumerable.Range(0, 700_001).Select(i => (byte)(i * 31 % 251)).ToArray()).ToArray();
            var large = new TinyImage { Layers = [TinyImage.DefaultLayers()[0], big, TinyImage.DefaultLayers()[2]] };
            var source = Path.Combine(workspace, fileName);
            var bytes = ArchiveLayouts.Build(layout, large);
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);
            var reports = new List<ArchiveCopyProgress>();

            var checkResult = await staging.CheckAsync(
                new(source, fileName, bytes.Length), new ImmediateProgress(reports.Add), default);
            using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            Assert.Equal(ArchiveLayouts.CompressionOf(layout), check.Facts.Compression);
            Assert.Equal(large.Layers.Sum(layer => (long)layer.Length), check.Facts.UnpackedBytes);
            Assert.Equal(bytes.Length, check.Facts.SourceBytes);
            // The progress counts the bytes of the file, which are the packed bytes, up to the end of the file.
            Assert.Equal(bytes.Length, reports[^1].BytesCopied);
            Assert.All(reports, report => Assert.Equal((long)bytes.Length, report.TotalBytes));

            var result = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), null, default);
            using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);
            ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(large), await File.ReadAllBytesAsync(archive.Path));
            // The file stays held, and stays as it was.
            Assert.Throws<IOException>(() => File.Delete(source));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(source));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task ALayerThatIsLargerThanTheCopyBufferIsCopiedWithoutALoss()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            // 700,001 bytes: more than two copy buffers, and not a multiple of a block.
            var big = new RawTar().File("data/big", Enumerable.Range(0, 700_001).Select(i => (byte)(i * 31 % 251)).ToArray()).ToArray();
            var large = new TinyImage { Layers = [TinyImage.DefaultLayers()[0], big, TinyImage.DefaultLayers()[2]] };
            var source = Path.Combine(workspace, "large.tar");
            var bytes = ImageArchiveBuilder.Flat(large).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);
            var reports = new List<ArchiveCopyProgress>();

            var checkResult = await staging.CheckAsync(
                new(source, "large.tar", bytes.Length), new ImmediateProgress(reports.Add), default);
            using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            Assert.Equal(large.Layers.Sum(layer => (long)layer.Length), check.Facts.UnpackedBytes);
            // Checking reports how far it got in the file, never past its end, and ends at the end.
            Assert.Equal(bytes.Length, reports[^1].BytesCopied);
            Assert.All(reports, report => Assert.Equal((long)bytes.Length, report.TotalBytes));
            Assert.Equal(reports.Select(r => r.BytesCopied).Order(), reports.Select(r => r.BytesCopied));

            reports.Clear();
            var result = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), new ImmediateProgress(reports.Add), default);
            using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);
            ImageArchiveFormatsTests.AssertSameBytes(ArchiveRun.Expected(large), await File.ReadAllBytesAsync(archive.Path));
            // The copy and the read of the copy are two steps. Each counts from nothing up to the length of the file, and the
            // read of the copy is not added to the copy.
            var length = new FileInfo(archive.Path).Length;
            foreach (var step in reports.GroupBy(report => report.ReadingBack))
                Assert.Equal(step.Select(r => r.BytesCopied).Order(), step.Select(r => r.BytesCopied));
            Assert.All(reports, report => Assert.Equal(length, report.TotalBytes));
            Assert.All(reports, report => Assert.True(report.BytesCopied <= report.TotalBytes));
            Assert.Equal([false, true], reports.Select(report => report.ReadingBack).Distinct());
            Assert.Equal(length, reports.Where(report => !report.ReadingBack).Max(report => report.BytesCopied));
            Assert.Equal(length, reports[^1].BytesCopied);
            Assert.True(reports[^1].ReadingBack);
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task ACopyWhoseSourceReadsDifferentlyTheSecondTimeIsStoppedAndNothingIsLeftBehind()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "saved.tar");
            var bytes = ImageArchiveBuilder.Flat(image).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            // The source cannot change while the check holds it. This reads the second time from other bytes, as if it had:
            // one byte of the second layer is different, and the layer keeps its name and its size.
            var tampered = ImageArchiveBuilder.Flat(image);
            tampered.Layers[1].Data = [.. tampered.Layers[1].Data[..1100], 9, .. tampered.Layers[1].Data[1101..]];
            var otherBytes = tampered.ToTar();
            Assert.Equal(bytes.Length, otherBytes.Length);
            var staging = new StoreImageLoadStaging(() => workspace) { OpenSource = _ => new MemoryStream(otherBytes) };

            var checkResult = await staging.CheckAsync(new(source, "saved.tar", bytes.Length), null, default);
            using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            var result = await staging.StageAsync(check, ArchiveRun.PlentyOfSpace(check), null, default);

            Assert.Equal(ArchiveStageFailure.SourceChanged, result.Failure);
            Assert.Equal(new ImageArchiveRefusalInfo(ImageArchiveRefusal.SourceChanged), result.Refusal);
            Assert.Null(result.Staged);
            Assert.Equal(ArchiveCleanupState.Succeeded, result.Cleanup?.State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(workspace, "cache", "ImageLoadStaging")));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task AStopDuringTheCopyDeletesThePrivateFile()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var big = new RawTar().File("data/big", new byte[2_000_000]).ToArray();
            var large = new TinyImage { Layers = [big] };
            var source = Path.Combine(workspace, "large.tar");
            var bytes = ImageArchiveBuilder.Flat(large).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);
            var checkResult = await staging.CheckAsync(new(source, "large.tar", bytes.Length), null, default);
            using var check = Assert.IsAssignableFrom<IImageArchiveCheck>(checkResult.Check);
            using var stop = new CancellationTokenSource();

            // Stops when the copy has written about a megabyte.
            var result = await staging.StageAsync(
                check,
                ArchiveRun.PlentyOfSpace(check),
                new ImmediateProgress(report => { if (report.BytesCopied > 1_000_000) stop.Cancel(); }),
                stop.Token);

            Assert.Equal(ArchiveStageFailure.Canceled, result.Failure);
            Assert.Null(result.Staged);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(workspace, "cache", "ImageLoadStaging")));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task AStopDuringTheCheckReleasesTheFileAndReturnsCanceled()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var big = new RawTar().File("data/big", new byte[3_000_000]).ToArray();
            var large = new TinyImage { Layers = [big] };
            var source = Path.Combine(workspace, "large.tar");
            var bytes = ImageArchiveBuilder.Flat(large).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);
            using var stop = new CancellationTokenSource();

            var result = await staging.CheckAsync(
                new(source, "large.tar", bytes.Length),
                new ImmediateProgress(report => { if (report.BytesCopied > 1_000_000) stop.Cancel(); }),
                stop.Token);

            Assert.Equal(ArchiveStageFailure.Canceled, result.Failure);
            Assert.Null(result.Check);
            File.Delete(source);
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task AProgressReporterThatThrowsEndsTheCheckAndLetsGoOfTheFile()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "saved.tar");
            var bytes = ImageArchiveBuilder.Flat(image).ToTar();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);

            var result = await staging.CheckAsync(
                new(source, "saved.tar", bytes.Length),
                new ImmediateProgress(_ => throw new InvalidOperationException("The page is gone.")),
                default);

            Assert.Equal(ArchiveStageFailure.Failed, result.Failure);
            Assert.Null(result.Check);
            File.Delete(source);
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public async Task ACheckThatWasCanceledBeforeItStartedNeverOpensTheFile()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            using var stop = new CancellationTokenSource();
            await stop.CancelAsync();
            var staging = new StoreImageLoadStaging(() => workspace);

            var result = await staging.CheckAsync(
                new(Path.Combine(workspace, "missing.tar"), "missing.tar", 5), null, stop.Token);

            Assert.Equal(ArchiveStageFailure.Canceled, result.Failure);
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Fact]
    public void ACanceledScanStopsInsteadOfAcceptingTheArchive()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        using var input = new MemoryStream(ImageArchiveBuilder.Flat(image).ToTar());
        Assert.ThrowsAny<OperationCanceledException>(
            () => new ImageArchiveScanner(ImageArchiveLimits.Default, null, stop.Token).Scan(input));
    }

    // One refusal of each name, through the same calls and a real file as the app uses. Every other defect is run in memory.
    public static TheoryData<string, string> OneRefusalOfEachName()
    {
        var data = new TheoryData<string, string>();
        foreach (var group in ImageArchiveRefusalTests.Defects.GroupBy(defect => defect.Expected))
        {
            var defect = group.First();
            data.Add(ArchiveLayouts.All.First(defect.Applies), defect.Name);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(OneRefusalOfEachName))]
    public async Task EveryNamedRefusalReachesTheCallerThroughARealFileAndTheFileIsLetGo(string layout, string name)
    {
        var defect = ImageArchiveRefusalTests.Defects.Single(item => item.Name == name);
        var (bytes, limits) = defect.Build(layout);
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "bad.tar");
            await File.WriteAllBytesAsync(source, bytes);
            // The defects are built for an x64 PC, as ArchiveRun reads them, and the PC decides which image of an index of platforms
            // is read. So the test names the PC, and the machine that runs it does not decide.
            var staging = new StoreImageLoadStaging(
                () => throw new InvalidOperationException("A check must not resolve the package cache."))
            {
                Limits = limits,
                Host = RuntimeArchitecture.X64
            };

            var result = await staging.CheckAsync(new(source, "bad.tar", bytes.Length), null, default);

            Assert.Null(result.Check);
            Assert.Equal(
                defect.Expected == ImageArchiveRefusal.FileTooLarge ? ArchiveStageFailure.TooLarge : ArchiveStageFailure.UnsupportedFormat,
                result.Failure);
            var refusal = Assert.IsType<ImageArchiveRefusalInfo>(result.Refusal);
            Assert.Equal(defect.Expected, refusal.Reason);
            Assert.Equal(defect.Layer, refusal.Layer);
            // A refused file is not held.
            File.Delete(source);
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Theory]
    [InlineData(@"\\server\share\image.tar")]
    [InlineData(@"\\?\UNC\server\share\image.tar")]
    [InlineData(@"C:\source:stream.tar")]
    [InlineData(@"C:\source.tar.bz2")]
    [InlineData(@"C:\source.tar.zst")]
    [InlineData(@"C:\source.gz")]
    [InlineData("image.tar")]
    public void PickerRejectsNonlocalOrUnsupportedPathsBeforeFileMetadata(string path) =>
        Assert.False(StoreImageLoadStaging.IsLocalTarPath(path));

    [Theory]
    [InlineData(@"C:\source.tar")]
    [InlineData(@"C:\source.tar.gz")]
    [InlineData(@"C:\source.tgz")]
    [InlineData(@"C:\SOURCE.TAR.GZ")]
    [InlineData(@"C:\Source.Tgz")]
    public void PickerAcceptsATarAndATarThatGzipPacked(string path) =>
        Assert.True(StoreImageLoadStaging.IsLocalTarPath(path));

    [Fact]
    public async Task RemoteSelectionAndMismatchedConsentNeverOpenThePackageCache()
    {
        var staging = new StoreImageLoadStaging(() => throw new InvalidOperationException("Unexpected cache request"));
        var remote = new ImageLoadRequest(@"\\server\share\saved.tar", "saved.tar", 123);
        Assert.Equal(ArchiveStageFailure.InvalidPath, (await staging.CheckAsync(remote, null, default)).Failure);
        var different = remote with { SourcePath = Path.Combine(Path.GetTempPath(), "different.tar") };
        Assert.Equal(ArchiveStageFailure.InvalidPath, (await staging.CheckAsync(different, null, default)).Failure);
    }

    [Fact]
    public void RefusalExplainsTheSupportedLayoutWithoutEchoingArchiveBytes()
    {
        var model = new ImagesViewModel(LocalizationTests.English).Load;
        var message = model.Report(new(ImageLoadOutcome.Failed, ImageLoadRefusal.None,
            ArchiveStageFailure.UnsupportedFormat, null, new(ArchiveCleanupState.Succeeded))).Detail;
        Assert.Contains("one Linux image", message, StringComparison.Ordinal);
        Assert.Contains(".tar, .tar.gz or .tgz", message, StringComparison.Ordinal);
        Assert.Contains("user guide", message, StringComparison.Ordinal);
        Assert.DoesNotContain("0x", message, StringComparison.Ordinal);
    }

    private sealed class ImmediateProgress(Action<ArchiveCopyProgress> report) : IProgress<ArchiveCopyProgress>
    {
        public void Report(ArchiveCopyProgress value) => report(value);
    }
}
