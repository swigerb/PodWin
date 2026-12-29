using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using PodWin.McpServer;

namespace PodWin.Core.Tests;

// Compacting a disk asks Windows to change a file that PodWin owns, so these tests pin where that can happen: one class
// calls Windows, one view model asks for it, an agent can't reach it, and it is off in the shipped app until the owner has
// proven it on a real PC.
public sealed class DiskCompactionContractTests
{
    private const string compactorFile = @"src\PodWin.Core\Storage\VirtualDiskCompactor.cs";
    private static readonly string[] projects = ["PodWin.Core", "PodWin.Presentation", "PodWin.App", "PodWin.Compose", "PodWin.McpServer", "PodWin.CommandLine"];

    private static string[] SourceFiles(string project) =>
        [.. Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", project), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal))];

    private static string[] SourceFiles() =>
        [.. projects
            .Where(project => Directory.Exists(Path.Combine(SourceTree.Root(), "src", project)))
            .SelectMany(SourceFiles)];

    private static string[] FilesThatMention(Regex pattern) =>
        [.. SourceFiles()
            .Where(file => pattern.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file))))
            .Select(file => Path.GetRelativePath(SourceTree.Root(), file))
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void OnlyTheVirtualDiskCompactorOpensAVirtualDiskOrAsksWindowsToCompactIt()
    {
        Assert.Equal([compactorFile], FilesThatMention(new(@"\bCompactVirtualDisk\b")));
        Assert.Equal([compactorFile], FilesThatMention(new(@"\bOpenVirtualDisk\b")));
        Assert.Equal([compactorFile], FilesThatMention(new(@"\bGetVirtualDiskOperationProgress\b")));
    }

    [Fact]
    public void NothingInPodWinAttachesCreatesResizesMergesOrChangesAVirtualDisk()
    {
        Assert.Empty(FilesThatMention(new(
            @"\b(AttachVirtualDisk|DetachVirtualDisk|CreateVirtualDisk|ExpandVirtualDisk|ResizeVirtualDisk|MergeVirtualDisk|" +
            @"MirrorVirtualDisk|SetVirtualDiskInformation|SetVirtualDiskMetadata|BreakMirrorVirtualDisk|ApplySnapshotVhdSet|" +
            @"ForkVirtualDisk|ModifyVhdSet)\b")));
    }

    [Fact]
    public void TheCompactionCodeNeverDeletesMovesReplacesOrCopiesAFile()
    {
        string[] files =
        [
            @"src\PodWin.Core\Storage\DiskCompaction.cs", compactorFile, @"src\PodWin.Core\Storage\DiskCompactionSource.cs",
            @"src\PodWin.Core\Storage\DiskFileProbe.cs", @"src\PodWin.Core\Storage\DiskCompactionQualification.cs",
            @"src\PodWin.Core\Storage\RegisteredSessionNames.cs", @"src\PodWin.Presentation\DiskCompactionText.cs",
            @"src\PodWin.Presentation\StorageInsightsViewModel.Compaction.cs"
        ];
        string[] forbidden =
        [
            ".Delete(", "DeleteFile", "RemoveDirectory", "DeleteAndVerify", "File.Move", "File.Replace", "File.Copy",
            "MoveFile", "ReplaceFile", "CopyFile", "SetEndOfFile", "SetFileInformationByHandle", "FILE_DISPOSITION",
            "FileMode.Create", "FileMode.Truncate", "FileMode.CreateNew", "FileMode.OpenOrCreate", "FileMode.Append",
            "FileOptions.DeleteOnClose", "FILE_FLAG_DELETE_ON_CLOSE"
        ];
        foreach (var file in files)
        {
            var code = SourceTree.ReadCode(file);
            foreach (var name in forbidden)
                Assert.False(code.Contains(name, StringComparison.Ordinal), $"{file} mentions {name}.");
        }
    }

    [Fact]
    public void OnlyTheStorageCardsViewModelAsksForACompactionAndTheCompactorHasOneCaller()
    {
        Assert.Equal(
        [
            @"src\PodWin.App\AppServices.Sandboxes.cs",
            @"src\PodWin.App\AppServices.cs",
            @"src\PodWin.App\NativeSmokeSandboxServices.cs",
            @"src\PodWin.Core\Storage\DiskCompaction.cs",
            @"src\PodWin.Core\Storage\VirtualDiskCompactor.cs"
        ], FilesThatMention(new(@"\bIVirtualDiskCompactor\b")));
        Assert.Equal(
        [
            @"src\PodWin.App\AppServices.cs",
            @"src\PodWin.Core\Storage\DiskCompaction.cs",
            @"src\PodWin.Presentation\StorageInsightsViewModel.cs"
        ], FilesThatMention(new(@"\bDiskCompactionService\b")));
        var service = SourceTree.ReadCode(@"src\PodWin.Core\Storage\DiskCompaction.cs");
        Assert.Equal(1, Regex.Count(service, @"compactor\.CompactAsync\("));
        var model = SourceTree.ReadCode(@"src\PodWin.Presentation\StorageInsightsViewModel.Compaction.cs");
        Assert.Equal(1, Regex.Count(model, @"\.CompactAsync\(review,"));
        // The review is the only way in: the call takes the reviewed disk, and it refuses a review that isn't ready.
        Assert.Contains("confirmation.ConfirmAsync(", model, StringComparison.Ordinal);
        Assert.Contains("if (!confirmed.IsReady)", service, StringComparison.Ordinal);
    }

    [Fact]
    public void NoMcpToolCanReachACompactionNeitherInItsSourceNorInItsCompiledReferences()
    {
        string[] forbidden =
        [
            "DiskCompaction", "VirtualDiskCompactor", "CompactVirtualDisk", "RegisteredSessionNames", "DiskFileProbe",
            "RetainedSandboxStorage", "StorageInsights"
        ];
        foreach (var file in SourceFiles("PodWin.McpServer"))
        {
            var code = File.ReadAllText(file);
            foreach (var name in forbidden)
                Assert.DoesNotContain(name, code, StringComparison.Ordinal);
        }

        var assembly = typeof(SandboxMcpTools).Assembly;
        using var stream = File.OpenRead(assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var references = new List<string>();
        foreach (var handle in metadata.TypeReferences)
        {
            var reference = metadata.GetTypeReference(handle);
            references.Add(metadata.GetString(reference.Namespace) + "." + metadata.GetString(reference.Name));
        }
        foreach (var handle in metadata.MemberReferences)
            references.Add(metadata.GetString(metadata.GetMemberReference(handle).Name));
        Assert.NotEmpty(references);
        foreach (var name in forbidden)
            Assert.DoesNotContain(references, reference => reference.Contains(name, StringComparison.Ordinal));
    }

    [Fact]
    public void ProductionDecidesFromTheQualificationTableAndOnlyTheInterfaceTestBuildTurnsCompactionOn()
    {
        var production = SourceTree.ReadCode(@"src\PodWin.App\AppServices.Sandboxes.cs");
        var app = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Contains("DiskCompactionAvailability.Evaluate(", production, StringComparison.Ordinal);
        Assert.Contains("HostArchitecture.Current()", production, StringComparison.Ordinal);
        Assert.Contains("WslcSdk.PackageVersion", production, StringComparison.Ordinal);
        Assert.DoesNotContain("DiskCompactionAvailability.On", production, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<IVirtualDiskCompactor, VirtualDiskCompactor>();", production, StringComparison.Ordinal);

        const string start = "#if !PODWIN_UI_SMOKE\n        services.AddSandboxServices(storagePaths);\n#else\n";
        var smokeStart = app.IndexOf(start, StringComparison.Ordinal);
        Assert.True(smokeStart >= 0, "The interface-test graph was not found.");
        smokeStart += start.Length;
        var smokeEnd = app.IndexOf("#endif", smokeStart, StringComparison.Ordinal);
        var smoke = app[smokeStart..smokeEnd];
        Assert.Contains("services.AddSingleton(DiskCompactionAvailability.On);", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("DiskCompactionAvailability.On", app.Remove(smokeStart, smokeEnd - smokeStart),
            StringComparison.Ordinal);
        // The interface-test build never carries the adapter that opens a disk, or the one that reads the session folder.
        Assert.DoesNotMatch(@"(?<!I)VirtualDiskCompactor\b", smoke);
        Assert.DoesNotMatch(@"(?<!I)DiskCompactionSource\b", smoke);
        Assert.Contains("services.AddSingleton<IVirtualDiskCompactor>(p => p.GetRequiredService<NativeSmokeSandboxServices>());",
            smoke, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<IDiskCompactionSource>(p => p.GetRequiredService<NativeSmokeSandboxServices>());",
            smoke, StringComparison.Ordinal);
    }

    [Fact]
    public void TheShippedQualificationTableHasNoRowUntilTheOwnerHasProvenCompactionOnARealPc()
    {
        var table = SourceTree.ReadCode(@"src\PodWin.Core\Storage\DiskCompactionQualification.cs");
        Assert.Matches(@"hosts\s*=\s*\[\s*\]\s*;", table);
        Assert.Equal(DiskCompactionUnavailableReason.NotProvenYet,
            DiskCompactionAvailability.Evaluate(RuntimeChannel.Store, RuntimeArchitecture.X64, 26300, "3.1.0").Reason);
    }

    [Fact]
    public void NoOtherPublicSurfaceOfTheCoreExposesAWayToCompactWithoutTheService()
    {
        var core = typeof(DiskCompactionService).Assembly;
        var callers = core.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.Name == "CompactAsync")
            .Select(method => method.DeclaringType!.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["DiskCompactionService", "IVirtualDiskCompactor", "VirtualDiskCompactor"], callers);
    }
}
