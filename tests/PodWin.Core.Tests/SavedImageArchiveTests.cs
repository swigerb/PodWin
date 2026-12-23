using System.Formats.Tar;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

[SupportedOSPlatform("windows")]
public sealed class SavedImageArchiveTests
{
    [Fact]
    public async Task StoreAcceptsOneTaggedImageAndHoldsValidatedBytesUntilCleanup()
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "saved.TAR");
            var bytes = MakeArchive();
            await File.WriteAllBytesAsync(source, bytes);
            var staging = new StoreImageLoadStaging(() => workspace);
            var result = await staging.StageAsync(new(source, "saved.TAR", bytes.Length), null, default);
            Assert.Equal(ArchiveStageFailure.None, result.Failure);
            using var archive = Assert.IsAssignableFrom<IStagedArchive>(result.Staged);
            Assert.NotEqual(source, archive.Path);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(archive.Path));
            Assert.Throws<IOException>(() => File.OpenWrite(archive.Path).Dispose());
            Assert.Equal(ArchiveCleanupState.Succeeded, archive.Cleanup().State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(Path.GetDirectoryName(archive.Path))!));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(source));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Theory]
    [InlineData("rootfs")]
    [InlineData("bad-tar")]
    [InlineData("bad-header")]
    [InlineData("truncated")]
    [InlineData("trailing-data")]
    [InlineData("pax")]
    [InlineData("gnu")]
    [InlineData("duplicate")]
    [InlineData("bad-manifest")]
    [InlineData("duplicate-key")]
    [InlineData("oversize")]
    [InlineData("unreferenced")]
    [InlineData("missing-tag")]
    [InlineData("multiple-tags")]
    [InlineData("platform")]
    [InlineData("ambiguous-platform")]
    [InlineData("config-digest")]
    [InlineData("not-a-layer")]
    [InlineData("layer-digest")]
    [InlineData("traversal")]
    [InlineData("link")]
    [InlineData("unsafe-reference")]
    public async Task StoreRejectsUnsupportedBytesWithoutReturningALease(string defect)
    {
        var workspace = ArchiveStagerTests.NewWorkspace();
        try
        {
            var source = Path.Combine(workspace, "bad.tar");
            var bytes = MakeArchive(defect);
            await File.WriteAllBytesAsync(source, bytes);
            var result = await new StoreImageLoadStaging(() => workspace).StageAsync(
                new(source, "bad.tar", bytes.Length), null, default);
            Assert.Null(result.Staged);
            Assert.Equal(ArchiveStageFailure.UnsupportedFormat, result.Failure);
            Assert.Equal(ArchiveCleanupState.Succeeded, result.Cleanup?.State);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(workspace, "cache", "ImageLoadStaging")));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(source));
        }
        finally { ArchiveStagerTests.DeleteWorkspace(workspace); }
    }

    [Theory]
    [InlineData(@"\\server\share\image.tar")]
    [InlineData(@"\\?\UNC\server\share\image.tar")]
    [InlineData(@"C:\source:stream.tar")]
    [InlineData(@"C:\source.tar.gz")]
    [InlineData("image.tar")]
    public void PickerRejectsNonlocalOrUnsupportedPathsBeforeFileMetadata(string path) =>
        Assert.False(StoreImageLoadStaging.IsLocalTarPath(path));

    [Fact]
    public async Task RemoteSelectionAndMismatchedConsentNeverOpenThePackageCache()
    {
        var staging = new StoreImageLoadStaging(() => throw new InvalidOperationException("Unexpected cache request"));
        var remote = new ImageLoadRequest(@"\\server\share\saved.tar", "saved.tar", 123);
        Assert.Equal(ArchiveStageFailure.InvalidPath, (await staging.StageAsync(remote, null, default)).Failure);
        var different = remote with { SourcePath = Path.Combine(Path.GetTempPath(), "different.tar") };
        Assert.Equal(ArchiveStageFailure.InvalidPath, (await staging.StageAsync(different, null, default)).Failure);
    }

    [Fact]
    public async Task CanceledVerificationNeverAcceptsTheArchive()
    {
        using var canceled = new CancellationTokenSource();
        using var input = new MemoryStream(MakeArchive());
        await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SavedImageArchive.IsSupportedAsync(input, canceled.Token));
    }

    [Fact]
    public void RefusalExplainsTheSupportedLayoutWithoutEchoingArchiveBytes()
    {
        var model = new ImagesViewModel(LocalizationTests.English).Load;
        var message = model.Report(new(ImageLoadOutcome.Failed, ImageLoadRefusal.None,
            ArchiveStageFailure.UnsupportedFormat, null, new(ArchiveCleanupState.Succeeded))).Detail;
        Assert.Contains("Linux/amd64", message, StringComparison.Ordinal);
        Assert.Contains(".tar", message, StringComparison.Ordinal);
        Assert.DoesNotContain("0x", message, StringComparison.Ordinal);
    }

    private static byte[] MakeArchive(string? defect = null)
    {
        byte[] layer = Tar(writer =>
        {
            if (defect == "link")
                writer.WriteEntry(new UstarTarEntry(TarEntryType.SymbolicLink, "alias") { LinkName = "data" });
            AddFile(writer, defect == "traversal" ? "../data" : "data", [1, 2, 3]);
        });
        if (defect == "rootfs")
            return layer;
        if (defect == "bad-tar")
            return [1, 2, 3];
        if (defect == "not-a-layer")
            layer = new byte[1024];

        var layerId = Convert.ToHexStringLower(SHA256.HashData(layer));
        var diffId = defect == "layer-digest" ? new string('0', 64) : layerId;
        var arch = defect == "platform" ? "arm64" : "amd64";
        var alias = defect == "ambiguous-platform" ? "\"OS\":\"windows\"," : "";
        var config = Encoding.UTF8.GetBytes($$$"""
            {"os":"linux",{{{alias}}}"architecture":"{{{arch}}}","rootfs":{"type":"layers","diff_ids":["sha256:{{{diffId}}}"]},"config":{}}
            """);
        var configName = "sha256:" + (defect == "config-digest" ? new string('0', 64) :
            Convert.ToHexStringLower(SHA256.HashData(config)));
        var tag = defect switch
        {
            "missing-tag" => "\"example.invalid:1234/base\"",
            "multiple-tags" => "\"image:a\",\"image:b\"",
            _ => "\"example.invalid/base:local\""
        };
        var path = defect switch
        {
            "unsafe-reference" => "../" + layerId + ".tar",
            "unreferenced" => "other.tar",
            _ => layerId + ".tar"
        };
        var duplicate = defect == "duplicate-key" ? "\"Config\":\"other\"," : "";
        var manifest = $$$"""
            [{ {{{duplicate}}}"Config":"{{{configName}}}","RepoTags":[{{{tag}}}],"Layers":["{{{path}}}"]}]
            """;
        if (defect == "oversize")
            manifest += new string(' ', 65536);
        if (defect == "bad-manifest")
            manifest = "[";
        var bytes = Tar(writer =>
        {
            AddFile(writer, configName, config);
            AddFile(writer, layerId + ".tar", layer);
            AddFile(writer, "manifest.json", Encoding.UTF8.GetBytes(manifest));
            if (defect == "duplicate")
                AddFile(writer, "manifest.json", Encoding.UTF8.GetBytes(manifest));
        });
        if (defect == "bad-header")
            bytes[103] ^= 1;
        if (defect is "pax" or "gnu")
        {
            bytes[156] = defect == "pax" ? (byte)'x' : (byte)'L';
            bytes.AsSpan(148, 8).Fill((byte)' ');
            var checksum = bytes.Take(512).Sum(b => (int)b);
            Encoding.ASCII.GetBytes(Convert.ToString(checksum, 8).PadLeft(6, '0') + "\0 ").CopyTo(bytes, 148);
        }
        if (defect == "trailing-data")
            bytes[^1] = 1;
        return defect == "truncated" ? bytes[..^512] : bytes;
    }

    private static void AddFile(TarWriter writer, string name, byte[] bytes)
    {
        using var contents = new MemoryStream(bytes);
        writer.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = contents });
    }

    private static byte[] Tar(Action<TarWriter> write)
    {
        using var output = new MemoryStream();
        using (var writer = new TarWriter(output, TarEntryFormat.Ustar, leaveOpen: true))
            write(writer);
        return output.ToArray();
    }
}
