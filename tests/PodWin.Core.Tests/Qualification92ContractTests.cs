using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class Qualification92ContractTests
{
    private const string symbol = "PODWIN_QUAL_IMAGE305";
    private static readonly HashSet<string> symbolAllowlist = new(
        [
            "Directory.Build.props",
            "src/PodWin.Core/RuntimeCapabilities.cs",
            "src/PodWin.Presentation/Qualification92SessionAdmission.cs",
            "src/PodWin.Presentation/ConnectionService.cs",
            "src/PodWin.App/ConnectionDialogsHost.cs",
            "src/PodWin.App/OperationErrorBoundary.cs",
            "src/PodWin.App/AppServices.cs",
            "src/PodWin.App/Program.cs",
            "src/PodWin.App/MainWindow.xaml.cs",
            "src/PodWin.App/Qualification92Isolation.cs",
            "tests/PodWin.Core.Tests/RuntimeCapabilitiesTests.cs",
            "tests/PodWin.Core.Tests/Wslc305FixtureTests.cs",
            "tests/PodWin.Core.Tests/RuntimePrerequisiteTests.cs",
            "tests/PodWin.Core.Tests/ImageMutationCommandTests.cs",
            "tests/PodWin.Core.Tests/MutationFailClosedMatrixTests.cs",
            "tests/PodWin.Core.Tests/WindowActivationTests.cs",
            "tests/PodWin.Core.Tests/Qualification92Tests.cs",
            "tests/PodWin.Core.Tests/Qualification92ContractTests.cs"
        ],
        StringComparer.Ordinal);

    [Fact]
    public void QualificationSymbolAppearsOnlyInTheReviewedAllowlist()
    {
        var offenders = RepoFiles()
            .Where(file =>
            {
                var relative = Relative(file);
                if (symbolAllowlist.Contains(relative))
                    return false;
                return File.ReadAllText(file).Contains(symbol, StringComparison.Ordinal);
            })
            .Select(Relative)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void QualificationDefineIsConfigurationBoundAndDoesNotDuplicateVersion()
    {
        var props = SourceTree.Read("Directory.Build.props").ReplaceLineEndings("\n");
        var groupStart = props.IndexOf(
            "<PropertyGroup Condition=\"'$(Configuration)' == 'Qualification'\">",
            StringComparison.Ordinal);
        Assert.True(groupStart >= 0);
        var groupEnd = props.IndexOf("</PropertyGroup>", groupStart, StringComparison.Ordinal);
        var group = props[groupStart..groupEnd];

        Assert.Contains("<DefineConstants>$(DefineConstants);PODWIN_QUAL_IMAGE305</DefineConstants>", group);
        Assert.Equal(1, Count(props, symbol));
        Assert.Equal(1, Regex.Count(props, @"<Version>1\.4\.0</Version>"));
    }

    [Fact]
    public void QualificationCannotEscapeDirectX64OrPublishTargets()
    {
        var project = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"));
        var root = project.Root!;
        var error = Assert.Single(root.Descendants("Error"), element =>
            (string?)element.Attribute("Condition") is { } condition &&
            condition.Contains("'$(Configuration)' == 'Qualification'", StringComparison.Ordinal));
        Assert.Equal(
            "Qualification is an owner-run Direct win-x64 candidate and cannot produce Store or other-architecture builds.",
            (string?)error.Attribute("Text"));
        Assert.Contains("'$(PodWinChannel)' != 'Direct'", (string?)error.Attribute("Condition"));
        Assert.Contains("'$(RuntimeIdentifier)' != 'win-x64'", (string?)error.Attribute("Condition"));

        var target = Assert.Single(root.Descendants("Target"), element =>
            (string?)element.Attribute("Name") == "RefusePodWinQualificationPackaging");
        Assert.Equal("PrepareForPublish;_GenerateAppxPackage", (string?)target.Attribute("BeforeTargets"));
        Assert.Equal("Qualification builds are owner-run candidates and cannot be published or packaged.",
            (string?)Assert.Single(target.Elements("Error")).Attribute("Text"));
    }

    [Fact]
    public void CandidateIsolationIsWiredBeforeNormalDirectServices()
    {
        var program = SourceTree.Read(@"src\PodWin.App\Program.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "#if PODWIN_DIRECT && !PODWIN_UI_SMOKE && !PODWIN_QUAL_IMAGE305\n" +
            "        Velopack.VelopackApp.Build()",
            program);
        Assert.Contains(
            "#elif PODWIN_QUAL_IMAGE305\n" +
            "                Qualification92SessionAdmission.SingleInstanceKey\n" +
            "#elif PODWIN_DIRECT\n" +
            "                \"PodWin.Direct\"",
            program);

        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "#if PODWIN_QUAL_IMAGE305\n" +
            "            Qualification92SessionAdmission.StorageRoot(",
            services);
        Assert.DoesNotContain("#elif PODWIN_QUAL_IMAGE305", SourceTree.Read(
            @"src\PodWin.App\ConnectionDialogsHost.cs"), StringComparison.Ordinal);
        Assert.Contains(
            "Qualification92DirectStartupStore",
            StoreStartupContractTests.ChannelView(
                services, "PODWIN_DIRECT", "PODWIN_QUAL_IMAGE305"));
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.Contains("new Qualification92UpdateBackend()", window, StringComparison.Ordinal);
    }

    [Fact]
    public void QualificationRefusalUsesTheExistingOperationBoundary()
    {
        var host = SourceTree.Read(@"src\PodWin.App\ConnectionDialogsHost.cs");
        var boundary = SourceTree.Read(@"src\PodWin.App\OperationErrorBoundary.cs");
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");

        Assert.Contains("Qualification92SessionAdmission.RequireAdmission(session);", host);
        Assert.Contains("Qualification92SessionAdmissionException", boundary);
        Assert.Contains("OperationFailedQualificationSession", resources);
        Assert.Contains("podwin-qual92-", resources);
    }

    [Fact]
    public void ProductionConfigurationAndWorkflowsDoNotAcquireTheTemporaryScaffold()
    {
        var forbidden = new[] { symbol, "-c Qualification", "Configuration=Qualification", "qual92" };
        var offenders = RepoFiles(Path.Combine(SourceTree.Root(), ".github"))
            .Concat(RepoFiles(Path.Combine(SourceTree.Root(), "tools")))
            .Select(file => new
            {
                Path = Relative(file),
                Text = File.ReadAllText(file)
            })
            .Where(item => forbidden.Any(value => item.Text.Contains(value, StringComparison.Ordinal)))
            .Select(item => item.Path)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(offenders);
        Assert.DoesNotContain(symbol,
            RepoFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.Core", "Contracts"))
                .Select(File.ReadAllText),
            StringComparer.Ordinal);
    }

    [Fact]
    public void ShippingFeatureGatesRemainUntouched()
    {
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        var property = services.IndexOf("private static bool SupportsImageTag", StringComparison.Ordinal);
        var end = services.IndexOf("internal static string WslcExecutable", property, StringComparison.Ordinal);
        var support = services[property..end];

        Assert.Contains("#if PODWIN_UI_SMOKE", support);
        Assert.DoesNotContain(symbol, support);
        Assert.Contains("true;", support);
        Assert.Contains("false;", support);
        Assert.Equal(1, Count(
            SourceTree.Read(@"src\PodWin.App\PodWin.App.csproj"), "ValidatePodWinChannel"));
    }

    private static int Count(string value, string search)
    {
        int count = 0;
        int start = 0;
        while ((start = value.IndexOf(search, start, StringComparison.Ordinal)) >= 0)
        {
            count++;
            start += search.Length;
        }
        return count;
    }

    private static IEnumerable<string> RepoFiles() => RepoFiles(SourceTree.Root());

    private static IEnumerable<string> RepoFiles(string root)
    {
        if (!Directory.Exists(root))
            yield break;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count != 0)
        {
            var directory = pending.Pop();
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (name is ".git" or "bin" or "obj" or "artifacts")
                    continue;
                pending.Push(child);
            }
            foreach (var file in Directory.EnumerateFiles(directory))
                yield return file;
        }
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(SourceTree.Root(), path).Replace('\\', '/');
}
