using System.Xml.Linq;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// PodWin.Compose is a tested library that the app does not use. Connecting the two is a decision, written down in
/// "Compose boundary for multi-container stacks" in docs\runtime-architecture.rst, so it can't happen by accident.
/// These tests are the switch that holds the boundary: the change that connects the library must change them.
/// </summary>
public sealed class ComposeBoundaryTests
{
    private const string library = "PodWin.Compose";

    private static readonly string[] shippedProjects = ["PodWin.App", "PodWin.Presentation", "PodWin.Core", "PodWin.McpServer", "PodWin.CommandLine"];

    private static readonly string[] sourceExtensions = [".cs", ".xaml", ".csproj", ".props", ".targets", ".appxmanifest"];

    private static readonly string[] projectFolders = ["src", "tests", "tools"];

    public static TheoryData<string> ShippedProjects
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var project in shippedProjects)
                data.Add(project);
            return data;
        }
    }

    [Fact]
    public void OnlyTheTestsReferenceThePodWinComposeProject()
    {
        var referencing = ProjectFiles()
            .Where(path => XDocument.Load(path).Descendants("ProjectReference")
                .Select(reference => (string?)reference.Attribute("Include") ?? "")
                .Any(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')) == library))
            .Select(path => Path.GetRelativePath(SourceTree.Root(), path))
            .ToArray();

        Assert.Equal([Path.Combine("tests", "PodWin.Core.Tests", "PodWin.Core.Tests.csproj")], referencing);
    }

    [Theory]
    [MemberData(nameof(ShippedProjects))]
    public void NoFileOfAShippedProjectNamesPodWinCompose(string project)
    {
        var directory = Path.Combine(SourceTree.Root(), "src", project);
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => sourceExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Where(path => !IsBuildOutput(directory, path))
            .ToArray();

        Assert.NotEmpty(files);
        var naming = files
            .Where(path => File.ReadAllText(path).Contains(library, StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(SourceTree.Root(), path))
            .ToArray();
        Assert.Empty(naming);
    }

    [Fact]
    public void TheSolutionWidePropertyFilesDoNotAddPodWinCompose()
    {
        foreach (var file in new[] { "Directory.Build.props", "Directory.Packages.props" })
            Assert.DoesNotContain(library, SourceTree.Read(file), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheCompiledShippedLibrariesDoNotReferencePodWinCompose()
    {
        var assemblies = new[]
        {
            typeof(RuntimeSession).Assembly, typeof(MainViewModel).Assembly, typeof(SandboxMcpTools).Assembly
        };

        Assert.Equal(["PodWin.Core", "PodWin.Presentation", "PodWin.McpServer"], assemblies.Select(assembly => assembly.GetName().Name));
        foreach (var assembly in assemblies)
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference => reference.Name == library);
    }

    [Fact]
    public void TheArchitectureDocumentNamesTheTestsThatHoldTheBoundary()
    {
        var document = SourceTree.Read(@"docs\runtime-architecture.rst").ReplaceLineEndings("\n");
        var start = document.IndexOf("Compose boundary for multi-container stacks\n", StringComparison.Ordinal);

        Assert.True(start >= 0, @"The Compose section is missing from docs\runtime-architecture.rst.");
        var section = document[start..];
        var end = section.IndexOf("\nProvenance and scope\n", StringComparison.Ordinal);
        Assert.True(end > 0, "The Compose section must come before 'Provenance and scope'.");
        section = section[..end];
        foreach (var held in new[]
                 {
                     nameof(ComposeBoundaryTests),
                     $"{nameof(StoreReadinessTests)}.{nameof(StoreReadinessTests.ComposeCapabilityHidesTheDestinationEverywhere)}",
                     $"{nameof(ComposeRunnerTests)}.{nameof(ComposeRunnerTests.DefaultGateDeniesBeforeAnyPortCall)}"
                 })
            Assert.Contains(held, section, StringComparison.Ordinal);
    }

    [Fact]
    public void TheArchitectureDocumentSaysWhatTheLibraryReallyReferencesAndWhereTheLimitIsStated()
    {
        var document = SourceTree.Read(@"docs\runtime-architecture.rst").ReplaceLineEndings("\n");
        var start = document.IndexOf("Compose boundary for multi-container stacks\n", StringComparison.Ordinal);
        var section = System.Text.RegularExpressions.Regex.Replace(
            document[start..document.IndexOf("\nProvenance and scope\n", StringComparison.Ordinal)], @"\s+", " ");
        var project = XDocument.Load(Path.Combine(SourceTree.Root(), "src", library, library + ".csproj"));

        // What the library references is what the page says it references.
        Assert.Equal(["YamlDotNet"], project.Descendants("PackageReference").Select(reference => (string?)reference.Attribute("Include") ?? ""));
        Assert.Equal(["PodWin.Core"], project.Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension(((string?)reference.Attribute("Include") ?? "").Replace('\\', '/'))));
        Assert.Contains("depends on ``PodWin.Core`` and on the YamlDotNet package", section, StringComparison.Ordinal);
        Assert.DoesNotContain("depends only on", section, StringComparison.Ordinal);

        // The statements that the page tells the connecting change to update are where it says they are, and the text
        // that is submitted to the Store is not one of them.
        foreach (var statement in new[] { "README.rst", @"docs\user-guide.rst", @"docs\distribution\store-listing.md" })
            Assert.Contains("Compose", SourceTree.Read(statement), StringComparison.Ordinal);
        var submitted = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "store-submission"), "*", SearchOption.AllDirectories).ToArray();
        Assert.NotEmpty(submitted);
        Assert.All(submitted, path => Assert.DoesNotContain("compose", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase));
        Assert.Contains("the README, the user guide and ``store-listing.md`` keep saying that PodWin does not load or run Compose files", section, StringComparison.Ordinal);

        // What PodWin must not claim stays a list of things that it must not claim.
        Assert.Contains("**What PodWin must not claim.** That it is compatible with Docker Compose, in full or in part;", section, StringComparison.Ordinal);
    }

    private static IEnumerable<string> ProjectFiles() => projectFolders
        .Select(folder => Path.Combine(SourceTree.Root(), folder))
        .Where(Directory.Exists)
        .SelectMany(folder => Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories))
        .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    private static bool IsBuildOutput(string project, string path) =>
        Path.GetRelativePath(project, path).Split(Path.DirectorySeparatorChar)
            .Any(part => part is "bin" or "obj" or "artifacts");
}
