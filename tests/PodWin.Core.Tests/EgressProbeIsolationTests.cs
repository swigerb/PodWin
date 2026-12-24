using System.Text.RegularExpressions;
using PodWin.Qualification.EgressProbe;

namespace PodWin.Core.Tests;

public sealed class EgressProbeIsolationTests
{
    [Fact]
    public void QualificationProbeIsIsolatedFromProduct()
    {
        string root = SourceTree.Root();
        string relativeProject = @"tools\qualification\EgressProbe\EgressProbe.csproj";
        string projectPath = Path.Combine(root, relativeProject);
        Assert.True(File.Exists(projectPath), "The qualification probe project is missing.");

        string solution = SourceTree.Read("PodWin.slnx").Replace('\\', '/');
        Assert.DoesNotContain(
            relativeProject.Replace('\\', '/'), solution, StringComparison.OrdinalIgnoreCase);
        foreach (string productProject in Directory.EnumerateFiles(
                     Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(
                "EgressProbe", File.ReadAllText(productProject), StringComparison.OrdinalIgnoreCase);
        }
        foreach (string workflow in Directory.EnumerateFiles(
                     Path.Combine(root, ".github", "workflows"), "*.yml"))
        {
            Assert.DoesNotContain(
                "EgressProbe", File.ReadAllText(workflow), StringComparison.OrdinalIgnoreCase);
        }

        string project = File.ReadAllText(projectPath);
        Assert.DoesNotContain("<ProjectReference", project, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(
            new Regex(@"<ProjectReference[^>]+EgressProbe", RegexOptions.IgnoreCase),
            SourceTree.Read(@"tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj"));
        Assert.Contains("<OutputType>Exe</OutputType>", project, StringComparison.Ordinal);
        Assert.Contains(
            "<TargetFramework>net11.0-windows10.0.26100.0</TargetFramework>",
            project, StringComparison.Ordinal);
        Assert.Contains("<RuntimeIdentifier>win-x64</RuntimeIdentifier>", project, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(@"<PackageReference Include=""Microsoft\.WSL\.Containers""\s*/>"),
            project);
        Assert.Contains(
            $@"<PackageVersion Include=""Microsoft.WSL.Containers"" Version=""{WslcSdk.PackageVersion}"" />",
            SourceTree.Read("Directory.Packages.props"), StringComparison.Ordinal);
        foreach (string script in new[] { "echo.py", "sink.py", "source.py", "relay.py", "relay.pl" })
        {
            string path = Path.Combine(
                root, "tools", "qualification", "EgressProbe", "scripts", script);
            Assert.True(File.Exists(path));
            Assert.DoesNotContain(
                '\r',
                ProbeDecisions.NormalizeInContainerScript(File.ReadAllText(path)));
        }
        foreach (string script in Directory.EnumerateFiles(
                     Path.Combine(root, "tools", "qualification", "EgressProbe", "scripts"),
                     "*.*",
                     SearchOption.AllDirectories))
            Assert.DoesNotContain(
                '\r',
                ProbeDecisions.NormalizeInContainerScript(File.ReadAllText(script)));
        Assert.Contains(
            "tools/qualification/EgressProbe/scripts/** text eol=lf",
            SourceTree.Read(".gitattributes"),
            StringComparison.Ordinal);

        string processDispatch = SourceTree.Read(
            @"tools\qualification\EgressProbe\ProbeProcesses.cs");
        Assert.Contains(
            "ProbeDecisions.NormalizeInContainerCommand(command)",
            processDispatch,
            StringComparison.Ordinal);
        string sessionDispatch = SourceTree.Read(
            @"tools\qualification\EgressProbe\ProbeSession.cs");
        Assert.Contains(
            "ProbeDecisions.NormalizeInContainerCommand(",
            sessionDispatch,
            StringComparison.Ordinal);
        Assert.Contains(
            "init ?? [\"sleep\", \"2147483647\"]",
            sessionDispatch,
            StringComparison.Ordinal);

        string miniBroker = SourceTree.Read(
            @"tools\qualification\EgressProbe\MiniBroker.cs");
        int drainStart = miniBroker.IndexOf(
            "private async Task DrainStderrAsync",
            StringComparison.Ordinal);
        int drainEnd = miniBroker.IndexOf(
            "private void ValidateRelayHello",
            drainStart,
            StringComparison.Ordinal);
        Assert.True(drainStart >= 0 && drainEnd > drainStart);
        string drain = miniBroker[drainStart..drainEnd];
        Assert.Contains(
            "PwrpExactReadLoop.ReadStderrAsync",
            drain,
            StringComparison.Ordinal);
        Assert.Contains(
            "pipes.StandardError.ReadAsync",
            drain,
            StringComparison.Ordinal);
        Assert.DoesNotContain("TimeSpan", drain, StringComparison.Ordinal);
        Assert.Contains(
            "ProbeDecisions.ShouldReadRelayFrame(",
            miniBroker,
            StringComparison.Ordinal);

        string[] probeFiles = Directory.EnumerateFiles(
            Path.Combine(root, "tools", "qualification", "EgressProbe"),
            "*.cs",
            SearchOption.AllDirectories).ToArray();
        string probeCode = string.Join(Environment.NewLine, probeFiles.Select(File.ReadAllText));
        Assert.DoesNotMatch(
            new Regex("\\[\\s*\"(?:kill|pkill)\"\\s*,", RegexOptions.CultureInvariant),
            probeCode);

        string p4 = SourceTree.Read(
            @"tools\qualification\EgressProbe\ProbeSteps0To4.cs");
        Assert.Contains(
            "ProbeDecisions.P4StdinDisposeAdapter()",
            p4,
            StringComparison.Ordinal);

        string p9 = SourceTree.Read(
            @"tools\qualification\EgressProbe\ProbeSteps5To10.cs");
        Assert.DoesNotContain(
            "failure[\"relay-hash-equal\"] = false",
            p9,
            StringComparison.Ordinal);
        Assert.Contains(
            "ProbeDecisions.TryRecordRelayHash(",
            p9,
            StringComparison.Ordinal);
    }
}
