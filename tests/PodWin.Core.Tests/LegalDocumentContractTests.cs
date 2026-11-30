using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class LegalDocumentContractTests
{
    [Fact]
    public void AboutDocumentNamesMatchAppContentAndBuildWorkflowLists()
    {
        var aboutPaths = Enum.GetValues<LegalDocument>()
            .Select(LegalDocumentNames.GetContentPath)
            .ToArray();
        Assert.All(aboutPaths, path => Assert.False(string.IsNullOrWhiteSpace(path)));
        Assert.All(Enum.GetValues<LegalDocument>(), document =>
        {
            var contentPath = LegalDocumentNames.GetContentPath(document);
            var fileName = LegalDocumentNames.GetFileName(document);
            Assert.Equal(".txt", Path.GetExtension(contentPath), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(Path.GetFileName(contentPath), fileName, StringComparer.OrdinalIgnoreCase);
        });
        var requiredPayloadPaths = aboutPaths
            .Select(path => path!)
            .Append("LICENSE")
            .Append("NOTICE")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var project = XDocument.Load(ContractSource("PodWin.App.csproj"));
        var contentItems = project.Descendants()
            .Where(element => element.Name.LocalName == "Content")
            .ToArray();
        var includes = contentItems
            .SelectMany(element => ((string?)element.Attribute("Include") ?? "").Split(';'))
            .Where(include => !string.IsNullOrWhiteSpace(include))
            .ToArray();
        var explicitFiles = includes
            .Where(include => !include.Contains('*') && !include.Contains('?'))
            .Select(include => Path.GetFileName(include)!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targetPaths = contentItems
            .Select(element => (string?)element.Attribute("TargetPath"))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var declared = requiredPayloadPaths
            .Where(path =>
                (!path.Contains(Path.DirectorySeparatorChar) && explicitFiles.Contains(path)) ||
                targetPaths.Contains(path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (includes.Contains(@"Assets\**\*", StringComparer.OrdinalIgnoreCase))
            foreach (var path in requiredPayloadPaths.Where(path => path.StartsWith(
                "Assets" + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)))
                declared.Add(path);

        Assert.True(requiredPayloadPaths.SetEquals(declared),
            $"App content items differ from About: {string.Join(", ", declared)}");
        Assert.Contains(@"Assets\**\*", includes);

        var workflow = File.ReadAllText(ContractSource("build-and-test.yml"));
        var list = Regex.Match(workflow, @"foreach\s*\(\$legalFile\s+in\s+(?<items>[^)]*)\)");
        Assert.True(list.Success, "Build workflow legal-file list was not found.");
        var workflowPaths = Regex.Matches(list.Groups["items"].Value, @"'(?<path>[^']+)'")
            .Select(match => match.Groups["path"].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(requiredPayloadPaths.SetEquals(workflowPaths),
            $"Workflow legal-file list differs from About: {string.Join(", ", workflowPaths)}");
    }

    private static string ContractSource(string file) =>
        Path.Combine(AppContext.BaseDirectory, "Contracts", file);
}
